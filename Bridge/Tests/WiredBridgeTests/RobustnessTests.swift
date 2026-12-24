import CWiredBridge
import Foundation
@testable import WiredBridge
import WiredSwift
import XCTest

/// What goes wrong around the program: servers that stop, disks that fill, programs closed too soon.
final class RobustnessTests: BridgeTestCase {
    private var server: RealServer!
    private var bridge: Program!
    private var alice: UInt64 = 0

    private func begin() throws {
        let made = try RealServer()
        server = made
        afterwards(made.remove)
        try made.addAccount("alice", password: "a")
        bridge = try program()
        try connect()
    }

    private func connect() throws {
        alice = bridge.connect(server.port, login: "alice", password: "a", nick: "Alice")
        try bridge.online(alice)
    }

    private func noise(_ count: Int) -> Data {
        var data = Data(count: count)
        data.withUnsafeMutableBytes { arc4random_buf($0.baseAddress!, count) }
        return data
    }

    private static let ends = ["finished", "failed", "cancelled"]
    private func end(after: Int, _ name: String? = nil, file: StaticString = #filePath, line: UInt = #line) throws -> Received {
        try bridge.wait(alice, "transfer", after: after, timeout: 90, file: file, line: line) { Self.ends.contains($0.text("state")) && (name == nil || $0.text("name") == name) }
    }

    private func isUnderWay(after: Int) throws {
        try bridge.wait(alice, "transfer", after: after, timeout: 30) { $0.text("state") == "running" && $0.number("done") > 0 }
    }

    /// The server goes in the middle: said at once, what came is kept, and asked for again it goes on from there.
    func testTheServerRestartsDuringTransfers() throws {
        try begin()
        let here = try temporaryFolder(), out = here.appendingPathComponent("out"), content = noise(400_000_000)
        try FileManager.default.createDirectory(at: out, withIntermediateDirectories: true)
        try content.write(to: server.files.appendingPathComponent("film.bin"))
        try content.write(to: here.appendingPathComponent("envoi.bin"))
        let orders: [(String, [String: Any], () -> URL)] = [
            ("transfer.download", ["path": "/film.bin", "folder": out.path, "size": content.count], { out.appendingPathComponent("film.bin") }),
            ("transfer.upload", ["file": here.appendingPathComponent("envoi.bin").path, "folder": "/"], { self.server.files.appendingPathComponent("envoi.bin") })
        ]
        for (command, fields, result) in orders {
            let before = bridge.count
            XCTAssertNil(try bridge.outcome(alice, command, fields))
            try isUnderWay(after: before)
            server.stop()
            let cut = try end(after: before)
            XCTAssertEqual(cut.text("state"), "failed", command)
            XCTAssertEqual(cut.text("reason"), "interrupted", command)
            XCTAssertLessThan(cut.number("done"), content.count)
            XCTAssertFalse(FileManager.default.fileExists(atPath: result().path), "an unfinished file never has its name")
            let restarted = bridge.count
            try server.start()
            try bridge.online(alice, after: restarted)
            let again = bridge.count
            XCTAssertNil(try bridge.outcome(alice, command, fields))
            let first = try bridge.wait(alice, "transfer", after: again) { $0.text("state") == "running" }
            XCTAssertGreaterThan(first.number("done"), 0, "\(command): from where it was")
            XCTAssertEqual(try end(after: again).text("state"), "finished", command)
            XCTAssertTrue(eventually { FileManager.default.contents(atPath: result().path) == content }, command)
        }
    }

    /// The program is closed, or ends, during a download: the next one goes on with it.
    func testAProgramClosedDuringATransferGoesOnTheNextDay() throws {
        try begin()
        let out = try temporaryFolder(), content = noise(400_000_000)
        try content.write(to: server.files.appendingPathComponent("film.bin"))
        var before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "transfer.download", ["path": "/film.bin", "folder": out.path, "size": content.count]))
        try isUnderWay(after: before)
        let start = Date()
        bridge.close()
        XCTAssertLessThan(Date().timeIntervalSince(start), 1, "the window does not stay")
        XCTAssertTrue(eventually { bridgeCounts().connections == 0 })
        XCTAssertEqual(try FileManager.default.contentsOfDirectory(atPath: out.path).filter { !$0.hasSuffix(".wiredpart") }, [])
        bridge = try program()
        try connect()
        before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "transfer.download", ["path": "/film.bin", "folder": out.path, "size": content.count]))
        XCTAssertGreaterThan(try bridge.wait(alice, "transfer", after: before) { $0.text("state") == "running" }.number("done"), 0)
        XCTAssertEqual(try end(after: before).text("state"), "finished")
        XCTAssertEqual(try Data(contentsOf: out.appendingPathComponent("film.bin")), content)
        XCTAssertEqual(try FileManager.default.contentsOfDirectory(atPath: out.path), ["film.bin"])
    }

    /// A folder is cut in the same way, and nothing of it is fetched twice.
    func testTheServerRestartsDuringAFolder() throws {
        try begin()
        let out = try temporaryFolder(), album = server.files.appendingPathComponent("Album")
        try FileManager.default.createDirectory(at: album, withIntermediateDirectories: true)
        for index in 0..<60 { try noise(8_000_000).write(to: album.appendingPathComponent("photo \(index).bin")) }
        var before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "transfer.download", ["path": "/Album", "folder": out.path, "whole": true]))
        try bridge.wait(alice, "transfer", after: before, timeout: 60) { $0.number("filesDone") >= 3 }
        server.stop()
        let cut = try end(after: before)
        XCTAssertEqual(cut.text("state"), "failed", cut.text("reason"))
        XCTAssertLessThan(cut.number("filesDone"), 60)
        let restarted = bridge.count
        try server.start()
        try bridge.online(alice, after: restarted)
        before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "transfer.download", ["path": "/Album", "folder": out.path, "whole": true]))
        XCTAssertGreaterThanOrEqual(try bridge.wait(alice, "transfer", after: before) { $0.text("state") == "running" }.number("filesDone"), 3)
        let last = try end(after: before)
        XCTAssertEqual([last.text("state"), "\(last.number("filesDone"))", "\(last.number("skipped"))"], ["finished", "60", "0"])
        for index in 0..<60 {
            XCTAssertEqual(try Data(contentsOf: out.appendingPathComponent("Album/photo \(index).bin")), try Data(contentsOf: album.appendingPathComponent("photo \(index).bin")))
        }
    }

    /// A small disk of its own, which three downloads fill together.
    func testADiskThatFillsUp() throws {
        try begin()
        let here = try temporaryFolder(), image = here.appendingPathComponent("small.dmg"), disk = here.appendingPathComponent("disk")
        try FileManager.default.createDirectory(at: disk, withIntermediateDirectories: true)
        func hdiutil(_ arguments: String...) -> Bool {
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/usr/bin/hdiutil")
            (process.arguments, process.standardOutput, process.standardError) = (arguments, FileHandle.nullDevice, FileHandle.nullDevice)
            guard (try? process.run()) != nil else { return false }
            process.waitUntilExit()
            return process.terminationStatus == 0
        }
        guard hdiutil("create", "-size", "60m", "-fs", "HFS+", "-volname", "WiredTrial", "-layout", "NONE", image.path),
              hdiutil("attach", image.path, "-nobrowse", "-mountpoint", disk.path) else { throw XCTSkip("no small disk could be made") }
        afterwards { _ = hdiutil("detach", disk.path, "-force") }

        // Too large to begin with: said before the first byte.
        try noise(90_000_000).write(to: server.files.appendingPathComponent("large.bin"))
        var before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "transfer.download", ["path": "/large.bin", "folder": disk.path]))
        XCTAssertEqual(try end(after: before).text("reason"), "disk_full")

        let content = noise(30_000_000)
        for name in ["a", "b", "c"] { try content.write(to: server.files.appendingPathComponent("\(name).bin")) }
        before = bridge.count
        for name in ["a", "b", "c"] { XCTAssertNil(try bridge.outcome(alice, "transfer.download", ["path": "/\(name).bin", "folder": disk.path, "size": content.count])) }
        var refused: [String] = []
        for name in ["a", "b", "c"] {
            let last = try bridge.wait(alice, "transfer", after: before, timeout: 60) { $0.text("remotePath") == "/\(name).bin" && Self.ends.contains($0.text("state")) }
            if last.text("state") == "finished" {
                XCTAssertEqual(try Data(contentsOf: disk.appendingPathComponent("\(name).bin")), content, "one that is said to be there is whole")
            } else {
                XCTAssertEqual(last.text("reason"), "disk_full")
                refused.append(name)
            }
        }
        XCTAssertFalse(refused.isEmpty)
        // The chat never felt it.
        XCTAssertNil(try bridge.outcome(alice, "chat.say", ["chat": 1, "text": "toujours là"], timeout: 5))
        // Room is made: one of those goes on, and is whole.
        for name in try FileManager.default.contentsOfDirectory(atPath: disk.path) where !name.hasPrefix(".") && !name.hasPrefix("\(refused[0]).bin") {
            try FileManager.default.removeItem(at: disk.appendingPathComponent(name))
        }
        before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "transfer.download", ["path": "/\(refused[0]).bin", "folder": disk.path, "size": content.count]))
        XCTAssertEqual(try end(after: before).text("state"), "finished")
        XCTAssertEqual(try Data(contentsOf: disk.appendingPathComponent("\(refused[0]).bin")), content)
    }

    /// An account that comes from Wired 2.5: its old password opens the door once, to choose another.
    func testAServerThatDemandsANewPassword() throws {
        try begin()
        wired_session_close(alice)
        server.stop()
        let sqlite = Process()
        sqlite.executableURL = URL(fileURLWithPath: "/usr/bin/sqlite3")
        sqlite.arguments = [server.folder.appendingPathComponent("wired3.db").path, "UPDATE users SET password = '\("ancien".sha1())', password_salt = NULL, is_legacy = 1 WHERE username = 'alice';"]
        try sqlite.run()
        sqlite.waitUntilExit()
        XCTAssertEqual(sqlite.terminationStatus, 0)
        try server.start()
        let first = bridge.connect(server.port, login: "alice", password: "ancien", nick: "Alice")
        try bridge.online(first)
        XCTAssertTrue(bridge.all(first, "server")[0].flag("passwordMustChange"))
        XCTAssertNil(try bridge.outcome(first, "password.change", ["password": "tout neuf"]))
        // The same session comes back with it by itself.
        let before = bridge.count
        server.stop()
        try server.start()
        try bridge.online(first, after: before)
        XCTAssertFalse(try bridge.wait(first, "server", after: before).flag("passwordMustChange"), "asked once")
    }

    func testAFileJustAddedIsFound() throws {
        try begin()
        let here = try temporaryFolder(), photo = here.appendingPathComponent("pivoine.txt")
        try Data("x".utf8).write(to: photo)
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "transfer.upload", ["file": photo.path, "folder": "/"]))
        XCTAssertEqual(try end(after: before).text("state"), "finished")
        var found: [String] = []
        XCTAssertTrue(eventually(20) {
            let asked = self.bridge.count
            guard (try? self.bridge.outcome(self.alice, "files.search", ["text": "pivoine"])) == .some(nil),
                  let answer = try? self.bridge.wait(self.alice, "files.found", after: asked, where: { $0.flag("last") }) else { return false }
            found = answer.list("entries").compactMap { $0["path"] as? String }
            return !found.isEmpty
        }, "not found after twenty seconds")
        XCTAssertEqual(found, ["/pivoine.txt"])
    }
}
