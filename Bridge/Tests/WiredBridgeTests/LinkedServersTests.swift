import CWiredBridge
import Foundation
@testable import WiredBridge
import WiredSwift
import XCTest

/// Two real servers that are linked, and share a board: everything through the C interface.
final class LinkedServersTests: BridgeTestCase {
    private let rights: [String: Any] = ["owner": "admin", "ownerRead": true, "ownerWrite": true, "group": "", "groupRead": false, "groupWrite": false, "everyoneRead": true, "everyoneWrite": true]
    private var bridge: Program!
    private var workshop: RealServer!, garden: RealServer!
    private var paul: UInt64 = 0, lea: UInt64 = 0

    private func begin() throws {
        (workshop, garden) = (try RealServer(), try RealServer(name: "Bridge Garden"))
        for server in [workshop!, garden!] { afterwards(server.remove) }
        bridge = try program()
        paul = bridge.connect(workshop.port, login: "admin", password: workshop.adminPassword, nick: "Paul")
        lea = bridge.connect(garden.port, login: "admin", password: garden.adminPassword, nick: "Lea")
        try bridge.online(paul)
        try bridge.online(lea)
    }

    private func read(_ text: String) throws -> [String: Any] {
        final class Kept { var data = Data() }
        let kept = Kept(), asked = [UInt8](try JSONSerialization.data(withJSONObject: ["text": text]))
        XCTAssertEqual(wired_ask("invitation.read", asked, asked.count, { context, bytes, length in
            Unmanaged<Kept>.fromOpaque(context!).takeUnretainedValue().data = Data(bytes: bytes!, count: length)
        }, Unmanaged.passUnretained(kept).toOpaque()), WIRED_OK)
        return try XCTUnwrap(JSONSerialization.jsonObject(with: kept.data) as? [String: Any])
    }

    private func links(_ session: UInt64) throws -> Received {
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(session, "links.list"))
        return try bridge.wait(session, "links", after: before)
    }

    private func boards(_ session: UInt64) throws -> [[String: Any]] {
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(session, "boards.open"))
        return try bridge.wait(session, "boards", after: before).list("boards")
    }

    /// Those of the other server.
    private func remote(_ session: UInt64) throws -> [[String: Any]] { try boards(session).filter { $0["origin"] != nil } }

    private func invite() throws -> Received {
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(paul, "links.invite", ["address": "127.0.0.1:\(workshop.port)"]))
        return try bridge.wait(paul, "links.invited", after: before)
    }

    func testAnInvitationIsReadWithoutAServer() throws {
        let prints = try XCTUnwrap(ServerFingerprints(identity: String(repeating: "ab", count: 32), postQuantum: String(repeating: "cd", count: 32)))
        let made = try XCTUnwrap(ServerInvitation(number: UUID(), token: Data(repeating: 9, count: 32), address: try XCTUnwrap(ServerAddress("garden.example:4900")), fingerprints: prints, name: "Shared\u{202E} Garden"))
        for text in [made.code, "« \(made.code.lowercased()) »\n", made.url] {
            let found = try read(text)
            XCTAssertEqual(found["name"] as? String, "Shared Garden", "what turns the reading round is taken away")
            XCTAssertEqual(found["address"] as? String, "garden.example:4900")
            XCTAssertEqual(found["fingerprint"] as? String, prints.identity)
            XCTAssertEqual(found["postQuantumFingerprint"] as? String, prints.postQuantum)
        }
        for text in ["", "hello", String(made.code.dropLast(3)), "wired://garden.example/", String(repeating: "A", count: 100_000)] { XCTAssertTrue(try read(text).isEmpty) }
    }

    func testTwoServersAreLinkedAndShareABoard() throws {
        try begin()
        for path in ["Tools", "Tools/Lathes"] { XCTAssertNil(try bridge.outcome(paul, "board.create", ["path": path, "rights": rights])) }
        XCTAssertNil(try bridge.outcome(paul, "thread.create", ["board": "Tools", "subject": "Which drill?", "text": "For oak."]))

        XCTAssertEqual(try bridge.outcome(paul, "links.invite", ["address": "not an address"]), "invalid_address")
        // One that is cancelled links nothing.
        let first = try invite()
        XCTAssertEqual(try links(paul).list("invitations").count, 1)
        XCTAssertNil(try bridge.outcome(paul, "links.cancel", ["invitation": first.object("invitation")["id"]!]))
        XCTAssertEqual(try bridge.outcome(lea, "links.accept", ["code": first.text("code"), "address": "127.0.0.1:\(garden.port)"], timeout: 60), "invitation_cancelled")
        XCTAssertEqual(try bridge.outcome(lea, "links.accept", ["code": "WIRED1ABC", "address": "127.0.0.1:\(garden.port)"]), "invitation_invalid")

        let invited = try invite(), before = bridge.count
        XCTAssertEqual(try read(invited.text("code"))["name"] as? String, "Bridge Trial")
        XCTAssertNil(try bridge.outcome(lea, "links.accept", ["code": invited.text("url"), "address": "127.0.0.1:\(garden.port)"], timeout: 60))
        try bridge.wait(paul, "links.changed", after: before)
        XCTAssertEqual(try bridge.outcome(lea, "links.accept", ["code": invited.text("code"), "address": "127.0.0.1:\(garden.port)"], timeout: 60), "invitation_used")
        let link = try XCTUnwrap(try links(paul).list("links").first)
        XCTAssertEqual(link["address"] as? String, "127.0.0.1:\(garden.port)")
        let identifier = try XCTUnwrap(link["id"] as? String)

        XCTAssertEqual(try shares("Tools")["writable"] as? Bool, true, "what is proposed for a board that is not shared")
        XCTAssertNil(try bridge.outcome(paul, "board.share", ["path": "Tools", "links": [identifier], "writable": false]))
        XCTAssertEqual(try shares("Tools")["links"] as? [String], [identifier])
        XCTAssertEqual(try shares("Tools")["writable"] as? Bool, false)
        XCTAssertEqual(try links(paul).list("links").first?["sharedBoards"] as? [String], ["Tools"])

        // All who write there know who else reads it.
        XCTAssertTrue(eventually(20) { (try? self.boards(self.paul).first { $0["path"] as? String == "Tools/Lathes" })??["sharedWith"] as? [String] != nil })
        XCTAssertTrue(try boards(paul).allSatisfy { ($0["sharedWith"] != nil) == (($0["path"] as? String)?.hasPrefix("Tools") == true) })

        // Shown at once, for both.
        XCTAssertTrue(eventually(20) { ((try? self.links(self.lea).list("links").first?["offered"]) as? NSNumber)?.intValue ?? 0 > 0 })
        let there = try XCTUnwrap(try links(lea).list("links").first)
        XCTAssertEqual(there["offeredBoards"] as? [String], ["Tools"])
        XCTAssertEqual(there["shown"] as? Bool, true)
        XCTAssertNil(try bridge.outcome(lea, "board.create", ["path": "Seeds", "rights": rights]))
        XCTAssertNil(try bridge.outcome(lea, "board.share", ["path": "Seeds", "links": [there["id"]!]]))
        XCTAssertTrue(eventually(20) { ((try? self.links(self.paul).list("links").first?["offered"]) as? NSNumber)?.intValue == 1 })
        XCTAssertEqual(try links(paul).list("links").first?["shown"] as? Bool, true)
        XCTAssertTrue(eventually(20) { (try? self.remote(self.paul).count) == 2 })
        XCTAssertNil(try bridge.outcome(paul, "links.hide", ["link": identifier]))
        XCTAssertTrue(try remote(paul).isEmpty)
        XCTAssertNil(try bridge.outcome(paul, "links.show", ["link": identifier]))
        XCTAssertEqual(try remote(paul).count, 2)
        let branch = try remote(lea)
        XCTAssertEqual(branch.map { $0["path"] as? String }, ["Shared by Bridge Trial", "Shared by Bridge Trial/Tools", "Shared by Bridge Trial/Tools/Lathes"])
        XCTAssertTrue(branch.allSatisfy { $0["origin"] as? String == "Bridge Trial" && $0["available"] as? Bool == true && $0["writable"] as? Bool == false })

        var from = bridge.count
        XCTAssertNil(try bridge.outcome(lea, "board.threads", ["board": "Shared by Bridge Trial/Tools"]))
        let thread = try XCTUnwrap(try bridge.wait(lea, "threads", after: from).list("threads").first)
        XCTAssertEqual(thread["nick"] as? String, "Paul")
        XCTAssertEqual(thread["author"] as? String, "Bridge Trial")
        let id = try XCTUnwrap(thread["id"] as? String)

        // What is written there comes here, with where it is from.
        from = bridge.count
        XCTAssertNil(try bridge.outcome(paul, "thread.reply", ["thread": id, "subject": "Which drill?", "text": "Slowly."]))
        XCTAssertEqual(try bridge.wait(lea, "thread.changed", after: from) { $0.text("change") == "replied" }.text("author"), "Bridge Trial")
        from = bridge.count
        XCTAssertNil(try bridge.outcome(lea, "thread.open", ["thread": id]))
        let posts = try bridge.wait(lea, "thread.posts", after: from).list("posts")
        XCTAssertEqual(posts.map { $0["text"] as? String }, ["For oak.", "Slowly."])
        XCTAssertEqual(posts.last?["author"] as? String, "Bridge Trial")
        XCTAssertEqual(try bridge.outcome(lea, "thread.reply", ["thread": id, "subject": "A vice", "text": "No."]), "permission_denied")
        // One of there is reported to those who look after this one.
        try garden.addAccount("ann", password: "a")
        let ann = bridge.connect(garden.port, login: "ann", password: "a", nick: "Ann"), told = bridge.count
        try bridge.online(ann)
        XCTAssertNil(try bridge.outcome(ann, "report.send", ["reason": "spam", "nick": "Paul", "author": "Bridge Trial", "thread": id, "quote": "Which drill?\nFor oak."]))
        XCTAssertTrue(String(describing: try bridge.wait(lea, "conversation.message", after: told).json).contains("linked server"))

        // The root is that of the administrator here.
        XCTAssertNil(try bridge.outcome(lea, "board.rename", ["path": "Shared by Bridge Trial", "to": "Workshop"]))
        XCTAssertEqual(try remote(lea).first?["path"] as? String, "Workshop")
        XCTAssertEqual(try bridge.outcome(lea, "board.delete", ["path": "Workshop/Tools"]), "permission_denied")
        XCTAssertNil(try bridge.outcome(lea, "board.delete", ["path": "Workshop"]))
        XCTAssertTrue(try remote(lea).isEmpty)

        XCTAssertNil(try bridge.outcome(lea, "links.unlink", ["link": there["id"]!]))
        XCTAssertTrue(eventually(20) { (try? self.links(self.paul).list("links").isEmpty) == true })
        XCTAssertEqual(try bridge.outcome(paul, "links.unlink", ["link": identifier]), "link_not_found")

        from = bridge.count
        XCTAssertNil(try bridge.outcome(paul, "acts.list", ["count": 100]))
        let kinds = Set(try bridge.wait(paul, "acts", after: from).list("acts").compactMap { $0["kind"] as? String })
        for kind in ["created_invitation", "cancelled_invitation", "linked_server", "opened_share", "unlinked_server"] { XCTAssertTrue(kinds.contains("federation." + kind), kind) }
    }

    /// What someone writes there is recorded here, and told to them once it is.
    func testWritingInABoardOfAnotherServer() throws {
        try begin()
        XCTAssertNil(try bridge.outcome(paul, "board.create", ["path": "Tools", "rights": rights]))
        XCTAssertNil(try bridge.outcome(paul, "thread.create", ["board": "Tools", "subject": "Which drill?", "text": "For oak."]))
        let invited = try invite()
        XCTAssertNil(try bridge.outcome(lea, "links.accept", ["code": invited.text("code"), "address": "127.0.0.1:\(garden.port)"], timeout: 60))
        let link = try XCTUnwrap(try links(paul).list("links").first?["id"])
        XCTAssertNil(try bridge.outcome(paul, "board.share", ["path": "Tools", "links": [link], "writable": true]))
        let there = "Shared by Bridge Trial/Tools"
        XCTAssertTrue(eventually(20) { (try? self.boards(self.lea).first { $0["path"] as? String == there })??["writable"] as? Bool == true })
        XCTAssertEqual(try remote(lea).first?["writable"] as? Bool, false, "the root holds no thread")

        // A thread, a reply to it, and both changed.
        XCTAssertNil(try bridge.outcome(lea, "thread.create", ["board": there, "subject": "A vice", "text": "For a door."]))
        // The answer comes first, the news of it after.
        var found: [String: Any]?
        XCTAssertTrue(eventually(20) { found = (try? self.threads(self.lea, there))?.first { $0["subject"] as? String == "A vice" }; return found != nil })
        let made = try XCTUnwrap(found)
        XCTAssertEqual(made["own"] as? Bool, true)
        XCTAssertNil(made["author"])
        let id = try XCTUnwrap(made["id"] as? String)
        XCTAssertNil(try bridge.outcome(lea, "thread.reply", ["thread": id, "subject": "A vice", "text": "Upright."]))
        let post = try XCTUnwrap(try posts(lea, id).last)
        XCTAssertEqual(post["own"] as? Bool, true)
        let number = try XCTUnwrap(post["id"] as? String)
        XCTAssertNil(try bridge.outcome(lea, "thread.edit", ["thread": id, "post": number, "subject": "A vice", "text": "Upright, é."]))
        XCTAssertNil(try bridge.outcome(lea, "thread.edit", ["thread": id, "subject": "A large vice", "text": "For a door."]))
        XCTAssertNil(try bridge.outcome(lea, "thread.react", ["thread": id, "post": number, "emoji": "👍"]))

        // On the server that has the board: from whom, and theirs to moderate.
        let here = try XCTUnwrap(try threads(paul, "Tools").first { $0["id"] as? String == id })
        XCTAssertEqual(here["subject"] as? String, "A large vice")
        XCTAssertEqual(here["nick"] as? String, "Lea")
        XCTAssertEqual(here["own"] as? Bool, false)
        let from = try XCTUnwrap(here["author"] as? String)
        XCTAssertEqual(try posts(paul, id).last?["text"] as? String, "Upright, é.")
        XCTAssertEqual(try posts(paul, id).last?["author"] as? String, from)
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(paul, "boards.search", ["text": "Upright"]))
        XCTAssertEqual(try bridge.wait(paul, "boards.found", after: before).list("hits").first?["author"] as? String, from)
        let other = try XCTUnwrap(try threads(lea, there).first { $0["subject"] as? String == "Which drill?" }?["id"])
        XCTAssertEqual(try bridge.outcome(lea, "thread.delete", ["thread": other]), "permission_denied")
        XCTAssertNil(try bridge.outcome(paul, "thread.edit", ["thread": id, "post": number, "subject": "A vice", "text": "Moderated."]))
        // Theirs still, but no longer their words: with where they were changed.
        XCTAssertTrue(eventually(20) { (try? self.posts(self.lea, id).last?["text"] as? String) == "Moderated." })
        let moderated = try XCTUnwrap(try posts(lea, id).last)
        XCTAssertEqual(moderated["own"] as? Bool, true)
        XCTAssertEqual(moderated["author"] as? String, "Bridge Trial")
        XCTAssertNil(try posts(lea, id).first?["author"])
        XCTAssertNil(try bridge.outcome(paul, "thread.edit", ["thread": id, "subject": "A large vice", "text": "For a gate."]))
        XCTAssertTrue(eventually(20) { (try? self.posts(self.lea, id).first?["text"] as? String) == "For a gate." })
        XCTAssertEqual(try posts(lea, id).first?["author"] as? String, "Bridge Trial")
        XCTAssertNil(try bridge.outcome(lea, "thread.delete", ["thread": id, "post": number]))
        XCTAssertEqual(try posts(paul, id).count, 1)

        // No longer allowed, then the other server away.
        XCTAssertNil(try bridge.outcome(paul, "board.share", ["path": "Tools", "links": [link], "writable": false]))
        XCTAssertTrue(eventually(20) { (try? self.boards(self.lea).first { $0["path"] as? String == there })??["writable"] as? Bool == false })
        XCTAssertEqual(try bridge.outcome(lea, "thread.reply", ["thread": id, "subject": "A vice", "text": "Again."]), "permission_denied")
        XCTAssertNil(try bridge.outcome(paul, "board.share", ["path": "Tools", "links": [link], "writable": true]))
        XCTAssertTrue(eventually(20) { (try? self.boards(self.lea).first { $0["path"] as? String == there })??["writable"] as? Bool == true })
        workshop.stop()
        XCTAssertEqual(try bridge.outcome(lea, "thread.reply", ["thread": id, "subject": "A vice", "text": "Lost?"], timeout: 30), "link_unreachable")
    }

    private func shares(_ board: String) throws -> [String: Any] {
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(paul, "board.shares", ["path": board]))
        return try bridge.wait(paul, "board.shares", after: before).json
    }

    private func threads(_ session: UInt64, _ board: String) throws -> [[String: Any]] {
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(session, "board.threads", ["board": board]))
        return try bridge.wait(session, "threads", after: before).list("threads")
    }

    private func posts(_ session: UInt64, _ thread: String) throws -> [[String: Any]] {
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(session, "thread.open", ["thread": thread]))
        return try bridge.wait(session, "thread.posts", after: before).list("posts")
    }

    // MARK: Chats

    private func chat(_ session: UInt64, _ isWanted: ([String: Any]) -> Bool) -> [String: Any]? {
        (bridge.all(session, "chats").last?.list("chats") ?? []).first(where: isWanted)
    }

    /// Two people in one chat, each on their server: who is who, what they may do, and a cut.
    func testAPublicChatOfAnotherServer() throws {
        try begin()
        let invited = try invite()
        XCTAssertNil(try bridge.outcome(lea, "links.accept", ["code": invited.text("code"), "address": "127.0.0.1:\(garden.port)"], timeout: 60))
        let link = try XCTUnwrap(try links(paul).list("links").first?["id"])
        XCTAssertNil(try bridge.outcome(paul, "chat.create", ["name": "Bench talk"]))
        XCTAssertTrue(eventually(10) { self.chat(self.paul) { $0["name"] as? String == "Bench talk" } != nil })
        let here = try XCTUnwrap(chat(paul) { $0["name"] as? String == "Bench talk" }?["id"] as? NSNumber)
        XCTAssertNil(try bridge.outcome(paul, "chat.join", ["chat": here]))

        var before = bridge.count
        XCTAssertNil(try bridge.outcome(paul, "chat.shares", ["chat": here]))
        let proposed = try bridge.wait(paul, "chat.shares", after: before)
        XCTAssertEqual(proposed.json["links"] as? [String], [])
        XCTAssertEqual(proposed.json["writable"] as? Bool, true)
        XCTAssertNil(try bridge.outcome(paul, "chat.share", ["chat": here, "links": [link], "writable": true]))
        XCTAssertTrue(eventually(20) { self.chat(self.lea) { $0["origin"] != nil } != nil && self.chat(self.paul) { $0["sharedWith"] != nil } != nil })
        let shared = try XCTUnwrap(chat(lea) { $0["origin"] != nil }), there = try XCTUnwrap(shared["id"] as? NSNumber)
        XCTAssertEqual(shared["origin"] as? String, "Bridge Trial")
        XCTAssertEqual(shared["name"] as? String, "Bench talk")
        XCTAssertEqual([shared["available"] as? Bool, shared["writable"] as? Bool], [true, true])
        XCTAssertEqual(try links(paul).list("links").first?["sharedChats"] as? [String], ["Bench talk"])

        // Who is in it, and from where.
        before = bridge.count
        XCTAssertNil(try bridge.outcome(lea, "chat.join", ["chat": there]))
        let people = try bridge.wait(lea, "chat.people", after: before).list("people")
        let theirs = try XCTUnwrap(people.first { $0["nick"] as? String == "Paul" })
        XCTAssertEqual(theirs["author"] as? String, "Bridge Trial")
        XCTAssertNil(people.first { $0["nick"] as? String == "Lea" }?["author"])
        let visitor = try XCTUnwrap(try bridge.wait(paul, "chat.person", after: before).json["person"] as? [String: Any])
        XCTAssertEqual(visitor["nick"] as? String, "Lea")
        XCTAssertNotNil(visitor["author"])

        // Said on one, heard on both.
        before = bridge.count
        XCTAssertNil(try bridge.outcome(lea, "chat.say", ["chat": there, "text": "Hello é"]))
        let heard = try bridge.wait(paul, "chat.message", after: before)
        XCTAssertEqual(heard.text("text"), "Hello é")
        XCTAssertNotNil((heard.json["person"] as? [String: Any])?["author"])
        XCTAssertEqual(try bridge.wait(lea, "chat.message", after: before).json["own"] as? Bool, true)
        XCTAssertNil(try bridge.outcome(lea, "chat.react", ["chat": there, "message": try bridge.wait(lea, "chat.message", after: before).text("message"), "emoji": "👍", "add": true]))

        // Nobody there can be written to, nor put out by a server which is not theirs.
        let number = try XCTUnwrap(theirs["id"])
        XCTAssertEqual(try bridge.outcome(lea, "conversation.open", ["user": number]), "user_not_found")
        XCTAssertEqual(try bridge.outcome(lea, "person.kick", ["chat": there, "user": number, "nick": "Paul", "reason": ""]), "permission_denied")
        before = bridge.count
        XCTAssertNil(try bridge.outcome(lea, "person.info", ["user": number]))
        let details = try bridge.wait(lea, "person.details", after: before)
        XCTAssertEqual(details.json["author"] as? String, "Bridge Trial")
        XCTAssertEqual(details.text("login") + details.text("address") + details.text("host"), "")

        // Away and back: one is still in it.
        workshop.stop()
        XCTAssertTrue(eventually(40) { self.chat(self.lea) { $0["origin"] != nil }?["available"] as? Bool == false })
        XCTAssertEqual(chat(lea) { $0["origin"] != nil }?["joined"] as? Bool, true)
        XCTAssertEqual(try bridge.outcome(lea, "chat.say", ["chat": there, "text": "Lost?"]), "link_unreachable")

        // Hidden from here.
        let link2 = try XCTUnwrap(try links(lea).list("links").first?["id"])
        XCTAssertNil(try bridge.outcome(lea, "links.hide", ["link": link2]))
        XCTAssertTrue(eventually(10) { self.chat(self.lea) { $0["origin"] != nil } == nil })
        XCTAssertEqual(try links(lea).list("links").first?["shown"] as? Bool, false)
    }

    /// Put out of a chat of another server, one is still connected to one's own, and comes back to it after a cut.
    func testPutOutOfAChatOfAnotherServer() throws {
        try begin()
        let invited = try invite()
        XCTAssertNil(try bridge.outcome(lea, "links.accept", ["code": invited.text("code"), "address": "127.0.0.1:\(garden.port)"], timeout: 60))
        let link = try XCTUnwrap(try links(paul).list("links").first?["id"])
        XCTAssertNil(try bridge.outcome(paul, "chat.share", ["chat": 1, "links": [link]]))
        XCTAssertTrue(eventually(20) { self.chat(self.lea) { $0["origin"] != nil } != nil })
        let there = try XCTUnwrap(chat(lea) { $0["origin"] != nil }?["id"] as? NSNumber)
        for act in ["person.kick", "person.ban"] {
            var before = bridge.count
            XCTAssertNil(try bridge.outcome(lea, "chat.join", ["chat": there]))
            let visitor = try XCTUnwrap(try bridge.wait(paul, "chat.person", after: before).json["person"] as? [String: Any])
            before = bridge.count
            var fields: [String: Any] = ["user": try XCTUnwrap(visitor["id"]), "nick": "Lea", "reason": "Enough"]
            if act == "person.kick" { fields["chat"] = 1 }
            XCTAssertNil(try bridge.outcome(paul, act, fields))
            XCTAssertEqual(try bridge.wait(lea, "chat.person", after: before).json["reason"] as? String, "Enough")
            XCTAssertTrue(eventually(5) { self.chat(self.lea) { $0["origin"] != nil }?["joined"] as? Bool == false })
        }
        XCTAssertEqual(try bridge.outcome(lea, "chat.join", ["chat": there]), "permission_denied")
        XCTAssertNil(try bridge.outcome(lea, "links.list"), "still connected")

        // The ban is in the list, under their name, and is lifted from there.
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(paul, "bans.list"))
        let ban = try XCTUnwrap(try bridge.wait(paul, "bans", after: before).list("bans").first)
        XCTAssertTrue((ban["address"] as? String)?.hasPrefix("Lea · ") == true)
        XCTAssertNil(try bridge.outcome(paul, "ban.remove", ban))
        XCTAssertNil(try bridge.outcome(lea, "chat.join", ["chat": there]))
    }

    private func files(_ session: UInt64, _ path: String) throws -> [[String: Any]] {
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(session, "files.list", ["path": path]))
        return try bridge.wait(session, "files", after: before) { $0.text("path") == path && $0.flag("last") }.list("entries")
    }

    func testAFolderOfAnotherServer() throws {
        try begin()
        let plans = workshop.files.appendingPathComponent("Plans/Lathes")
        try FileManager.default.createDirectory(at: plans, withIntermediateDirectories: true)
        let content = Data((0..<300_000).map { UInt8(truncatingIfNeeded: $0 &* 7) })
        try content.write(to: plans.appendingPathComponent("Headstock.pdf"))
        try Data("Two turns.".utf8).write(to: plans.deletingLastPathComponent().appendingPathComponent("Notes.txt"))
        let invited = try invite()
        XCTAssertNil(try bridge.outcome(lea, "links.accept", ["code": invited.text("code"), "address": "127.0.0.1:\(garden.port)"], timeout: 60))
        let link = try XCTUnwrap(try links(paul).list("links").first?["id"])

        var before = bridge.count
        XCTAssertNil(try bridge.outcome(paul, "folder.shares", ["path": "/Plans"]))
        XCTAssertEqual(try bridge.wait(paul, "folder.shares", after: before).json["links"] as? [String], [])
        XCTAssertEqual(try bridge.outcome(paul, "folder.share", ["path": "/", "links": [link]]), "permission_denied")
        XCTAssertNil(try bridge.outcome(paul, "folder.share", ["path": "/Plans", "links": [link]]))
        XCTAssertEqual(try links(paul).list("links").first?["sharedFolders"] as? [String], ["/Plans"])
        XCTAssertTrue(eventually(20) { (try? self.files(self.paul, "/").first { $0["name"] as? String == "Plans" })??["sharedWith"] as? [String] == ["Bridge Garden"] })

        // There, under the name of its server, to be read.
        XCTAssertTrue(eventually(20) { (try? self.files(self.lea, "/").contains { $0["origin"] != nil }) == true })
        let there = try XCTUnwrap(try links(lea).list("links").first)
        XCTAssertEqual(there["offeredFolders"] as? [String], ["Plans"])
        XCTAssertEqual((there["offeredFolderCount"] as? NSNumber)?.intValue, 1)
        let root = "/" + (try XCTUnwrap(there["branch"] as? String))
        let branch = try XCTUnwrap(try files(lea, "/").first { $0["path"] as? String == root })
        XCTAssertEqual(branch["origin"] as? String, "Bridge Trial")
        XCTAssertEqual(branch["available"] as? Bool, true)
        XCTAssertNil(branch["sharedWith"])
        XCTAssertEqual(Set(try files(lea, "\(root)/Plans").compactMap { $0["name"] as? String }), ["Lathes", "Notes.txt"])
        before = bridge.count
        XCTAssertNil(try bridge.outcome(lea, "files.preview", ["path": "\(root)/Plans/Notes.txt"]))
        XCTAssertEqual(Data(base64Encoded: try bridge.wait(lea, "files.previewed", after: before).text("data")), Data("Two turns.".utf8))
        XCTAssertEqual(try bridge.outcome(lea, "files.createFolder", ["path": "\(root)/Plans/New"]), "permission_denied")

        // All of it, with where it comes from.
        let local = garden.folder.appendingPathComponent("received")
        try FileManager.default.createDirectory(at: local, withIntermediateDirectories: true)
        before = bridge.count
        XCTAssertNil(try bridge.outcome(lea, "transfer.download", ["path": "\(root)/Plans", "folder": local.path, "whole": true, "origin": "Bridge Trial"]))
        let done = try bridge.wait(lea, "transfer", after: before) { ["finished", "failed"].contains($0.text("state")) }
        XCTAssertEqual(done.text("state"), "finished")
        XCTAssertEqual(done.text("origin"), "Bridge Trial")
        XCTAssertEqual(try Data(contentsOf: local.appendingPathComponent("Plans/Lathes/Headstock.pdf")), content)

        // All that server shares: under its name, as on screen.
        before = bridge.count
        XCTAssertNil(try bridge.outcome(lea, "transfer.download", ["path": root, "folder": local.path, "whole": true, "origin": "Bridge Trial"]))
        XCTAssertEqual(try bridge.wait(lea, "transfer", after: before) { ["finished", "failed"].contains($0.text("state")) }.text("name"), "Bridge Trial")
        XCTAssertEqual(try Data(contentsOf: local.appendingPathComponent("Bridge Trial/Plans/Lathes/Headstock.pdf")), content)
        XCTAssertEqual(FolderDownload.shown("/Shared by a-b (host)", "a/b"), "a/b (host)")
        XCTAssertEqual(FolderDownload.shown("/Shared by ..Hidden", "..Hidden"), "Hidden")
        for (path, origin) in [("/The neighbours", "A"), ("/Shared by A/Plans", "A"), ("/Shared by Alone", "A"), ("/Shared by A", nil)] as [(String, String?)] {
            XCTAssertNil(FolderDownload.shown(path, origin), path)
        }

        // No longer shared.
        XCTAssertNil(try bridge.outcome(paul, "folder.share", ["path": "/Plans", "links": []]))
        XCTAssertTrue(eventually(20) { (try? self.files(self.lea, "/").contains { $0["origin"] != nil }) == false })
    }

    func testTheActsOfTheProtocolAllHaveAName() throws {
        let values = WiredServerEvent.allCases.map(\.rawValue)
        XCTAssertEqual(values.filter { Session.actNames[$0] == nil }, [])
    }
}
