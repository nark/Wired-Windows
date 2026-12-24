import CWiredBridge
import Foundation
@testable import WiredBridge
import WiredSwift
import XCTest

/// What those in charge of a server do, with the real one on this machine.
final class AdministrationTests: BridgeTestCase {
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

    private static let open: [String: Any] = ["owner": "admin", "ownerRead": true, "ownerWrite": true, "group": "", "groupRead": false, "groupWrite": false, "everyoneRead": true, "everyoneWrite": true]
    private static let closed: [String: Any] = open.merging(["everyoneRead": false, "everyoneWrite": false]) { $1 }

    private func ask(_ session: UInt64, _ command: String, _ fields: [String: Any] = [:], for event: String, file: StaticString = #filePath, line: UInt = #line) throws -> Received {
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(session, command, fields), command, file: file, line: line)
        return try bridge.wait(session, event, after: before, file: file, line: line)
    }

    func testWhatIsSaidOfAFile() throws {
        try begin()
        XCTAssertNil(try bridge.outcome(boss, "files.createFolder", ["path": "/Dossier"]))
        XCTAssertNil(try bridge.outcome(boss, "files.comment", ["path": "/Dossier", "text": "À lire é\nd'abord"]))
        XCTAssertNil(try bridge.outcome(boss, "files.label", ["path": "/Dossier", "label": 4]))
        var info = try ask(boss, "files.details", ["path": "/Dossier"], for: "files.info")
        XCTAssertEqual(info.text("comment"), "À lire é\nd'abord")
        XCTAssertEqual(info.number("label"), 4)
        XCTAssertNil(info.json["rights"], "an ordinary folder has none of its own")
        XCTAssertNil(try bridge.outcome(boss, "files.kind", ["path": "/Dossier", "kind": "dropbox"]))
        XCTAssertNil(try bridge.outcome(boss, "files.setRights", ["path": "/Dossier", "rights": Self.closed.merging(["everyoneWrite": true]) { $1 }]))
        info = try ask(boss, "files.details", ["path": "/Dossier"], for: "files.info")
        XCTAssertEqual(info.object("entry")["kind"] as? String, "dropbox")
        XCTAssertEqual(info.object("rights")["owner"] as? String, "admin")
        XCTAssertEqual(info.object("rights")["everyoneRead"] as? Bool, false)
        XCTAssertEqual(info.object("rights")["everyoneWrite"] as? Bool, true)
        // For another one it is closed, and these acts are refused.
        XCTAssertEqual(try bridge.outcome(alice, "files.list", ["path": "/Dossier"]), "permission_denied")
        // One may write there: the server lets them comment it too. Not an ordinary folder.
        XCTAssertNil(try bridge.outcome(boss, "files.createFolder", ["path": "/Autre"]))
        XCTAssertEqual(try bridge.outcome(alice, "files.comment", ["path": "/Autre", "text": "x"]), "permission_denied")
        XCTAssertEqual(try bridge.outcome(boss, "files.kind", ["path": "/Dossier", "kind": "nonsense"]), "not_supported")
    }

    func testBoardsAreMadeAndMoved() throws {
        try begin()
        XCTAssertNil(try bridge.outcome(alice, "boards.open"))
        XCTAssertNil(try bridge.outcome(boss, "boards.open"))
        let visitor = bridge.connect(server.port, nick: "Visiteur")
        try bridge.online(visitor)
        XCTAssertEqual(try bridge.outcome(visitor, "board.create", ["path": "Jardin", "rights": Self.open]), "permission_denied")
        for path in ["Jardin", "Atelier", "Jardin/Semis"] { XCTAssertNil(try bridge.outcome(boss, "board.create", ["path": path, "rights": Self.open]), path) }
        XCTAssertEqual(try bridge.outcome(boss, "board.create", ["path": "Jardin", "rights": Self.open]), "board_exists")
        try bridge.wait(alice, "board.changed")
        func boards() throws -> [String] { try ask(alice, "boards.open", for: "boards").list("boards").compactMap { $0["path"] as? String }.sorted() }
        XCTAssertTrue(Set(try boards()).isSuperset(of: ["Atelier", "Jardin", "Jardin/Semis"]))

        XCTAssertNil(try bridge.outcome(alice, "thread.create", ["board": "Jardin/Semis", "subject": "Ail", "text": "Maintenant ?"]))
        let id = try XCTUnwrap(try ask(alice, "board.threads", ["board": "Jardin/Semis"], for: "threads").list("threads").first?["id"] as? String)
        XCTAssertEqual(try bridge.outcome(alice, "thread.move", ["thread": id, "board": "Atelier"]), "permission_denied")
        XCTAssertNil(try bridge.outcome(boss, "thread.move", ["thread": id, "board": "Atelier"]))
        XCTAssertEqual(try ask(alice, "board.threads", ["board": "Atelier"], for: "threads").list("threads").count, 1)

        XCTAssertNil(try bridge.outcome(boss, "board.rename", ["path": "Jardin/Semis", "to": "Jardin/Graines"]))
        XCTAssertNil(try bridge.outcome(boss, "board.move", ["path": "Jardin/Graines", "to": "Atelier/Graines"]))
        XCTAssertTrue(try boards().contains("Atelier/Graines"))

        XCTAssertNil(try bridge.outcome(boss, "board.setRights", ["path": "Jardin", "rights": Self.closed]))
        let rights = try ask(boss, "board.rights", ["path": "Jardin"], for: "board.rights").object("rights")
        XCTAssertEqual([rights["everyoneRead"] as? Bool, rights["ownerRead"] as? Bool], [false, true])
        XCTAssertFalse(try ask(alice, "boards.open", for: "boards").list("boards").contains { $0["path"] as? String == "Jardin" && $0["readable"] as? Bool == true })
        XCTAssertNil(try bridge.outcome(boss, "board.delete", ["path": "Atelier/Graines"]))
        XCTAssertFalse(try boards().contains("Atelier/Graines"))
    }

    func testAccounts() throws {
        try begin()
        XCTAssertEqual(try bridge.outcome(alice, "accounts.list"), "permission_denied")
        var list = try ask(boss, "accounts.list", for: "accounts")
        XCTAssertTrue(Set(list.list("users").compactMap { $0["name"] as? String }).isSuperset(of: ["admin", "guest", "alice"]))
        func account(_ name: String, isGroup: Bool = false, _ privileges: [String], _ others: [String: Any] = [:]) -> [String: Any] {
            ["name": name, "isGroup": isGroup, "fullName": "", "comment": "", "mainGroup": "", "groups": [String](), "color": 0, "created": 0, "changed": 0, "lastLogin": 0, "editedBy": "",
             "downloads": 0, "uploads": 0, "downloaded": 0, "uploaded": 0, "privileges": privileges, "known": [String]()].merging(others) { $1 }
        }
        XCTAssertNil(try bridge.outcome(boss, "account.save", ["account": account("jardiniers", isGroup: true, ["wired.account.chat.set_topic"])]))
        XCTAssertEqual(try bridge.outcome(boss, "account.save", ["account": account("zoe", [])]), "no_password")
        XCTAssertNil(try bridge.outcome(boss, "account.save", ["account": account("zoe", ["wired.account.message.send_messages"], ["fullName": "Zoé", "mainGroup": "jardiniers", "color": 4]), "password": "secret z"]))
        XCTAssertEqual(try bridge.outcome(boss, "account.save", ["account": account("zoe", []), "password": "x"]), "account_exists")
        var zoe = try ask(boss, "account.read", ["name": "zoe", "isGroup": false], for: "account").object("account")
        XCTAssertEqual([zoe["fullName"] as? String, zoe["mainGroup"] as? String, zoe["editedBy"] as? String], ["Zoé", "jardiniers", "admin"])
        XCTAssertEqual(zoe["color"] as? Int, 4)
        XCTAssertTrue((zoe["privileges"] as? [String])?.contains("wired.account.message.send_messages") == true)
        XCTAssertGreaterThan((zoe["known"] as? [String])?.count ?? 0, 40)
        let session = bridge.connect(server.port, login: "zoe", password: "secret z", nick: "Zoé")
        try bridge.online(session)

        // Changed, without a password: the one it has stays. The rights count at once for who is there.
        let before = bridge.count
        zoe["privileges"] = ["wired.account.user.get_info"]
        zoe["fullName"] = "Zoé du jardin"
        XCTAssertNil(try bridge.outcome(boss, "account.save", ["account": zoe, "former": "zoe"]))
        try bridge.wait(session, "privileges", after: before) { event in (event.json["names"] as? [String]).map { $0.contains("wired.account.user.get_info") && !$0.contains("wired.account.message.send_messages") } ?? false }
        try bridge.online(bridge.connect(server.port, login: "zoe", password: "secret z", nick: "Zoé 2"))
        // Another name and another password.
        zoe["name"] = "zoe2"
        XCTAssertNil(try bridge.outcome(boss, "account.save", ["account": zoe, "former": "zoe", "password": "autre"]))
        try bridge.online(bridge.connect(server.port, login: "zoe2", password: "autre", nick: "Zoé 3"))

        XCTAssertNil(try bridge.outcome(boss, "account.delete", ["name": "zoe2", "isGroup": false]))
        XCTAssertNil(try bridge.outcome(boss, "account.delete", ["name": "jardiniers", "isGroup": true]))
        list = try ask(boss, "accounts.list", for: "accounts")
        XCTAssertFalse((list.list("users") + list.list("groups")).contains { ["zoe", "zoe2", "jardiniers"].contains($0["name"] as? String) })
        // Neither a password nor its hash in what is told.
        XCTAssertFalse(bridge.events.contains { event in ["secret z", "autre".sha256(), "secret z".sha256()].contains { "\(event.json)".contains($0) } })
    }

    func testBansLogActsAndSettings() throws {
        try begin()
        for command in ["bans.list", "log.open", "settings.read"] { XCTAssertEqual(try bridge.outcome(alice, command), "permission_denied", command) }
        let until = (Int(Date().timeIntervalSince1970) + 86_400) * 1000 + 537
        XCTAssertNil(try bridge.outcome(boss, "ban.add", ["address": "203.0.113.7", "until": until]))
        XCTAssertNil(try bridge.outcome(boss, "ban.add", ["address": "198.51.100.*"]))
        var bans = try ask(boss, "bans.list", for: "bans").list("bans")
        XCTAssertEqual(Set(bans.compactMap { $0["address"] as? String }), ["203.0.113.7", "198.51.100.*"])
        for ban in bans { XCTAssertNil(try bridge.outcome(boss, "ban.remove", ban), "\(ban)") }
        bans = try ask(boss, "bans.list", for: "bans").list("bans")
        XCTAssertEqual(bans.count, 0)
        XCTAssertNotNil(try bridge.outcome(boss, "ban.add", ["address": "not an address"]))

        let log = try ask(boss, "log.open", for: "log")
        XCTAssertTrue(log.flag("first"))
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "files.createFolder", ["path": "/Pour le journal"]))
        try bridge.online(bridge.connect(server.port, nick: "Visiteur"))
        try bridge.wait(boss, "log", after: before) { !$0.flag("first") && !$0.list("lines").isEmpty }
        XCTAssertNil(try bridge.outcome(boss, "log.close"))

        let acts = try ask(boss, "acts.list", ["count": 100], for: "acts").list("acts")
        XCTAssertTrue(acts.contains { $0["kind"] as? String == "file.created_directory" && $0["login"] as? String == "alice" && ($0["parameters"] as? [String])?.contains("/Pour le journal") == true }, "\(acts.suffix(5))")

        let settings = try ask(boss, "settings.read", for: "settings")
        XCTAssertEqual(settings.text("name"), "Bridge Trial")
        XCTAssertNil(try bridge.outcome(boss, "settings.save", ["name": "Le Jardin", "downloads": 3]))
        XCTAssertEqual(try bridge.outcome(boss, "settings.save", ["name": " "]), "empty")
        let now = try ask(boss, "settings.read", for: "settings")
        XCTAssertEqual([now.text("name"), now.text("description")], ["Le Jardin", settings.text("description")], "what was not named stays")
        XCTAssertEqual(now.number("downloads"), 3)
        // Those who are there see the new name.
        try bridge.wait(alice, "server") { $0.text("name") == "Le Jardin" }
    }

    func testATracker() throws {
        try begin()
        XCTAssertNil(try bridge.outcome(boss, "settings.save", ["isTracker": true, "categories": ["Jardins", "Musique"]]))
        let found = try ask(boss, "tracker.list", for: "tracker.servers")
        XCTAssertEqual(found.json["categories"] as? [String], ["Jardins", "Musique"])
        XCTAssertEqual(found.list("servers").count, 0, "nobody registered")
        // Visitors of this tracker may add their server to it.
        var guest = try ask(boss, "account.read", ["name": "guest", "isGroup": false], for: "account").object("account")
        guest["privileges"] = try XCTUnwrap(guest["privileges"] as? [String]) + ["wired.account.tracker.register_servers"]
        XCTAssertNil(try bridge.outcome(boss, "account.save", ["account": guest, "former": "guest"]))
        // Another server of this machine makes itself known to it.
        let other = try RealServer()
        afterwards(other.remove)
        let second = bridge.connect(other.port, login: "admin", password: other.adminPassword, nick: "Boss")
        try bridge.online(second)
        XCTAssertNil(try bridge.outcome(second, "settings.save", ["registers": true, "trackers": ["wired://guest@127.0.0.1:\(server.port)/Jardins"], "name": "Voisin"]))
        var servers: [[String: Any]] = []
        XCTAssertTrue(eventually(20) {
            servers = (try? self.ask(self.boss, "tracker.list", for: "tracker.servers").list("servers")) ?? []
            return !servers.isEmpty
        }, "no server came to the tracker")
        XCTAssertEqual(servers.first?["name"] as? String, "Voisin")
        XCTAssertEqual(servers.first?["category"] as? String, "Jardins")
        XCTAssertTrue((servers.first?["url"] as? String)?.contains(":\(other.port)") == true, "\(servers)")
    }

    func testWhatEachOneIsDoing() throws {
        try begin()
        XCTAssertEqual(try bridge.outcome(alice, "activity.read"), "permission_denied")
        func people() throws -> [[String: Any]] { try ask(boss, "activity.read", for: "activity").list("people") }
        func nick(_ one: [String: Any]) -> String? { (one["person"] as? [String: Any])?["nick"] as? String }
        XCTAssertEqual(Set(try people().compactMap(nick)), ["Boss", "Alice"])
        XCTAssertTrue(try people().allSatisfy { $0["transfer"] == nil && $0["path"] == nil && ($0["since"] as? Int64 ?? 0) > 0 })
        FileManager.default.createFile(atPath: server.files.appendingPathComponent("grand é.bin").path, contents: nil)
        let handle = try FileHandle(forWritingTo: server.files.appendingPathComponent("grand é.bin"))
        try handle.truncate(atOffset: 3_000_000_000)
        try handle.close()
        XCTAssertNil(try bridge.outcome(alice, "transfer.download", ["path": "/grand é.bin", "folder": try temporaryFolder().path]))
        let running = try bridge.wait(alice, "transfer") { $0.text("state") == "running" && $0.number("done") > 0 }
        var seen: [String: Any]?
        XCTAssertTrue(eventually { seen = try? people().first { $0["transfer"] != nil && ($0["done"] as? UInt64 ?? 0) > 0 }; return seen != nil }, "the file being fetched is seen")
        XCTAssertEqual(seen?["transfer"] as? String, "download")
        XCTAssertEqual((seen?["path"] as? String)?.precomposedStringWithCanonicalMapping, "/grand é.bin")
        XCTAssertEqual(seen?["total"] as? UInt64, 3_000_000_000)
        XCTAssertEqual(seen.flatMap(nick), "Alice")
        // Those in charge can cut that connection alone.
        let person = try XCTUnwrap(seen?["person"] as? [String: Any])
        XCTAssertNil(try bridge.outcome(boss, "person.disconnect", ["user": person["id"]!, "nick": "Alice", "reason": "trop gros"]))
        try bridge.wait(alice, "transfer") { $0.text("state") == "failed" && $0.number("transfer") == running.number("transfer") }
        XCTAssertTrue(eventually { (try? people())?.count == 2 }, "and is gone with it")
    }

    func testATransferGivenUpForGood() throws {
        try begin()
        FileManager.default.createFile(atPath: server.files.appendingPathComponent("large.bin").path, contents: nil)
        let handle = try FileHandle(forWritingTo: server.files.appendingPathComponent("large.bin"))
        try handle.truncate(atOffset: 3_000_000_000)
        try handle.close()
        for discard in [false, true] {
            let out = try temporaryFolder(), before = bridge.count
            XCTAssertNil(try bridge.outcome(alice, "transfer.download", ["path": "/large.bin", "folder": out.path]))
            let running = try bridge.wait(alice, "transfer", after: before) { $0.text("state") == "running" && $0.number("done") > 0 }
            XCTAssertNil(try bridge.outcome(alice, "transfer.cancel", ["transfer": running.number("transfer"), "discard": discard]))
            try bridge.wait(alice, "transfer", after: before) { $0.text("state") == "cancelled" }
            XCTAssertEqual(try FileManager.default.contentsOfDirectory(atPath: out.path).count, discard ? 0 : 1)
        }
    }

    func testEventsAsTheyComeAndThoseOfAWeek() throws {
        try begin()
        XCTAssertEqual(try bridge.outcome(alice, "acts.first"), "permission_denied")
        XCTAssertEqual(try bridge.outcome(alice, "acts.watch", ["on": true]), "permission_denied")
        XCTAssertNil(try bridge.outcome(boss, "acts.watch", ["on": true]))
        XCTAssertNil(try bridge.outcome(boss, "acts.watch", ["on": true]), "asked twice")
        let first = try XCTUnwrap(try ask(boss, "acts.first", for: "acts.first").json["time"] as? Int)
        XCTAssertLessThan(abs(Double(first) / 1000 - Date().timeIntervalSince1970), 120)

        let before = bridge.count
        XCTAssertNil(try bridge.outcome(boss, "files.createFolder", ["path": "/Suivi"]))
        let live = try bridge.wait(boss, "act", after: before) { $0.object("act")["kind"] as? String == "file.created_directory" }
        XCTAssertEqual(live.object("act")["login"] as? String, "admin")
        let week = try ask(boss, "acts.list", ["count": 1, "from": first - 1000, "days": 7], for: "acts")
        XCTAssertEqual(week.json["from"] as? Int, first - 1000)
        XCTAssertTrue(week.list("acts").contains { $0["kind"] as? String == "file.created_directory" && ($0["parameters"] as? [String])?.contains("/Suivi") == true })
        XCTAssertNil(week.json["truncated"])
        XCTAssertTrue(try ask(boss, "acts.list", ["count": 1, "from": first - 30 * 86_400_000, "days": 7], for: "acts").list("acts").isEmpty, "nothing happened then, and it is said")

        XCTAssertNil(try bridge.outcome(boss, "acts.watch", ["on": false]))
        XCTAssertNil(try bridge.outcome(boss, "acts.watch", ["on": false]))
        XCTAssertNil(try bridge.outcome(boss, "files.createFolder", ["path": "/Seul"]))
        XCTAssertNil(try bridge.outcome(boss, "acts.first"))
        XCTAssertFalse(bridge.all(boss, "act").contains { ($0.object("act")["parameters"] as? [String])?.contains("/Seul") == true })
    }

    func testAccountsChangedByAnother() throws {
        try begin()
        XCTAssertEqual(try bridge.outcome(alice, "accounts.watch", ["on": true]), "permission_denied")
        XCTAssertNil(try bridge.outcome(boss, "accounts.watch", ["on": true]))
        let before = bridge.count
        try server.addAccount("bob", password: "b")
        try bridge.wait(boss, "accounts.changed", after: before)
        XCTAssertNil(try bridge.outcome(boss, "accounts.watch", ["on": false]))
    }

    func testTheServerSaysWhoItIsAndItsIdentityIsForgotten() throws {
        try begin()
        let told = try bridge.wait(boss, "server")
        // Whichever of the two came first recorded it.
        XCTAssertEqual(told.text("fingerprint"), try XCTUnwrap((bridge.all(boss, "trust.recorded") + bridge.all(alice, "trust.recorded")).first).text("fingerprint"))
        XCTAssertFalse(told.text("postQuantumFingerprint").isEmpty)
        XCTAssertEqual(told.text("protocolVersion"), told.text("ownVersion"))
        XCTAssertEqual(told.json["olderKeys"] as? Bool, false)
        // Known already: nothing is recorded, until the user asks to forget.
        let known = bridge.connect(server.port, nick: "Encore")
        try bridge.online(known)
        XCTAssertTrue(bridge.all(known, "trust.recorded").isEmpty)
        let new = bridge.connect(server.port, nick: "Neuf", more: ["forgets": true])
        try bridge.online(new)
        XCTAssertEqual(try bridge.wait(new, "trust.recorded").text("fingerprint"), told.text("fingerprint"))
    }

    func testAServerOfAnotherVersionSaysSo() throws {
        let made = try RealServer(version: "3.2")
        server = made
        afterwards(made.remove)
        bridge = try program()
        let visitor = bridge.connect(made.port)
        try bridge.online(visitor)
        let told = try bridge.wait(visitor, "server")
        XCTAssertEqual(told.text("protocolVersion"), "3.2")
        XCTAssertNotEqual(told.text("ownVersion"), "3.2")
    }
}
