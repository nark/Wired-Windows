import Foundation
@testable import WiredBridge
import WiredSwift
import XCTest

/// The limits of the transfers: in the accounts, and as those who wait for their turn see them.
final class LimitsTests: BridgeTestCase {
    private var server: RealServer!
    private var bridge: Program!
    private var boss: UInt64 = 0, alice: UInt64 = 0

    private func begin() throws {
        let made = try RealServer()
        server = made
        afterwards(made.remove)
        try made.addAccount("alice", password: "a")
        bridge = try program()
        boss = bridge.connect(made.port, login: "admin", password: made.adminPassword, nick: "Boss")
        alice = bridge.connect(made.port, login: "alice", password: "a", nick: "Alice")
        try bridge.online(boss)
        try bridge.online(alice)
    }

    private func account(_ name: String, isGroup: Bool) throws -> [String: Any] {
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(boss, "account.read", ["name": name, "isGroup": isGroup]))
        return try bridge.wait(boss, "account", after: before).object("account")
    }

    private func limits(_ account: [String: Any]) -> [String: Int] {
        Dictionary(uniqueKeysWithValues: (account["limits"] as? [[String: Any]] ?? []).map { (($0["name"] as! String).replacingOccurrences(of: "wired.account.transfer.", with: ""), ($0["value"] as! NSNumber).intValue) })
    }

    private func given(_ values: [String: Int]) -> [[String: Any]] { values.map { ["name": "wired.account.transfer." + $0.key, "value": $0.value] } }
    private let none = ["download_limit": 0, "upload_limit": 0, "download_speed_limit": 0, "upload_speed_limit": 0]

    func testLimitsOfAccountsAndGroups() throws {
        try begin()
        var one = try account("alice", isGroup: false)
        XCTAssertEqual(limits(one), none)
        // To the byte: a limit may be under a thousand of them.
        one["limits"] = given(["download_limit": 2, "upload_limit": 0, "download_speed_limit": 500, "upload_speed_limit": 102_400])
        XCTAssertNil(try bridge.outcome(boss, "account.save", ["account": one, "former": "alice"]))
        let wanted = ["download_limit": 2, "upload_limit": 0, "download_speed_limit": 500, "upload_speed_limit": 102_400]
        XCTAssertEqual(limits(try account("alice", isGroup: false)), wanted)
        // Saved by who says nothing of them, they stay.
        var other = try account("alice", isGroup: false)
        other["limits"] = nil
        other["comment"] = "autre"
        XCTAssertNil(try bridge.outcome(boss, "account.save", ["account": other, "former": "alice"]))
        XCTAssertEqual(limits(try account("alice", isGroup: false)), wanted)
        // Only what is a limit goes under that name.
        other["limits"] = [["name": "wired.account.color", "value": 5], ["name": "nothing", "value": 1]]
        XCTAssertNil(try bridge.outcome(boss, "account.save", ["account": other, "former": "alice"]))
        XCTAssertEqual(try account("alice", isGroup: false)["color"] as? Int, 0)

        var group = one
        for (key, value) in ["name": "lents", "isGroup": true, "limits": given(["upload_limit": 1, "upload_speed_limit": 999])] as [String: Any] { group[key] = value }
        XCTAssertNil(try bridge.outcome(boss, "account.save", ["account": group]))
        XCTAssertEqual(limits(try account("lents", isGroup: true)), none.merging(["upload_limit": 1, "upload_speed_limit": 999]) { $1 })
        XCTAssertEqual(limits(try account("admin", isGroup: false)), none)
    }

    private func end(_ transfer: Int, timeout: TimeInterval = 60) throws -> Received {
        try bridge.wait(alice, "transfer", timeout: timeout) { $0.number("transfer") == transfer && ["finished", "failed", "cancelled"].contains($0.text("state")) }
    }

    /// One place, slow enough for the others to be seen waiting.
    func testWaitingInTheQueueOfTheServer() throws {
        try begin()
        XCTAssertNil(try bridge.outcome(boss, "settings.save", ["downloads": 1, "downloadSpeed": 200_000]))
        let content = Data((0..<600_000).map { UInt8(truncatingIfNeeded: $0 &* 31) })
        for name in ["a", "b", "c"] { try content.write(to: server.files.appendingPathComponent(name)) }
        let here = try temporaryFolder()
        func fetch(_ name: String) throws -> Int {
            let before = bridge.count
            XCTAssertNil(try bridge.outcome(alice, "transfer.download", ["path": "/" + name, "folder": here.path, "size": content.count]))
            return try bridge.wait(alice, "transfer", after: before) { $0.text("name") == name }.number("transfer")
        }
        let first = try fetch("a")
        try bridge.wait(alice, "transfer") { $0.number("transfer") == first && $0.text("state") == "running" }
        let second = try fetch("b")
        XCTAssertEqual(try bridge.wait(alice, "transfer") { $0.number("transfer") == second && $0.text("state") == "queued" }.number("position"), 1)
        let third = try fetch("c")
        XCTAssertEqual(try bridge.wait(alice, "transfer") { $0.number("transfer") == third && $0.text("state") == "queued" }.number("position"), 2)
        // Given up while it waits: the one behind moves up at once.
        let before = bridge.count, start = Date()
        XCTAssertNil(try bridge.outcome(alice, "transfer.cancel", ["transfer": second]))
        XCTAssertEqual(try end(second).text("state"), "cancelled")
        try bridge.wait(alice, "transfer", after: before) { $0.number("transfer") == third && $0.text("state") == "queued" && $0.number("position") == 1 }
        XCTAssertLessThan(Date().timeIntervalSince(start), 2.8)
        XCTAssertEqual(try end(first).text("state"), "finished")
        XCTAssertEqual(try end(third).text("state"), "finished")
        for name in ["a", "c"] { XCTAssertEqual(try Data(contentsOf: here.appendingPathComponent(name)), content) }
        XCTAssertFalse(bridge.all(alice, "transfer").contains { $0.text("state") == "queued" && $0.number("position") == 0 })
        XCTAssertEqual(bridge.all(alice, "transfer").last { $0.number("transfer") == second }?.text("state"), "cancelled", "nothing comes after the end")
    }

    /// All has left this computer, and the server is still reading: neither a speed nor a failure is told.
    func testAnUploadReadSlowly() throws {
        try begin()
        XCTAssertNil(try bridge.outcome(boss, "settings.save", ["uploadSpeed": 10_000]))
        let source = try temporaryFolder().appendingPathComponent("lent.bin")
        let content = Data((0..<60_000).map { UInt8(truncatingIfNeeded: $0 &* 7) })
        try content.write(to: source)
        XCTAssertNil(try bridge.outcome(alice, "transfer.upload", ["file": source.path, "folder": "/"]))
        let transfer = try bridge.wait(alice, "transfer").number("transfer"), start = Date()
        XCTAssertEqual(try end(transfer).text("state"), "finished")
        XCTAssertGreaterThan(Date().timeIntervalSince(start), 4)
        XCTAssertEqual(try Data(contentsOf: server.files.appendingPathComponent("lent.bin")), content)
        // One that is given up in the middle of a block leaves its place at once: the server does not go on reading it.
        XCTAssertNil(try bridge.outcome(boss, "settings.save", ["uploads": 1, "uploadSpeed": 1_000]))
        func send(_ name: String) throws -> Int {
            let file = source.deletingLastPathComponent().appendingPathComponent(name)
            try Data((0..<400_000).map { UInt8(truncatingIfNeeded: $0 &* 2_654_435_761 >> 13) }).write(to: file)
            let before = bridge.count
            XCTAssertNil(try bridge.outcome(alice, "transfer.upload", ["file": file.path, "folder": "/"]))
            return try bridge.wait(alice, "transfer", after: before) { $0.text("name") == name }.number("transfer")
        }
        let long = try send("long.bin")
        try bridge.wait(alice, "transfer") { $0.number("transfer") == long && $0.text("state") == "running" }
        let next = try send("suivant.bin")
        try bridge.wait(alice, "transfer") { $0.number("transfer") == next && $0.text("state") == "queued" }
        usleep(1_500_000)
        let given = Date()
        XCTAssertNil(try bridge.outcome(alice, "transfer.cancel", ["transfer": long]))
        XCTAssertEqual(try end(long).text("state"), "cancelled")
        try bridge.wait(alice, "transfer") { $0.number("transfer") == next && $0.text("state") == "running" }
        XCTAssertLessThan(Date().timeIntervalSince(given), 5)
        XCTAssertNil(try bridge.outcome(alice, "transfer.cancel", ["transfer": next]))
        XCTAssertEqual(try end(next).text("state"), "cancelled")
    }
}
