import CWiredBridge
import Foundation
@testable import WiredBridge
import WiredSwift
import XCTest

/// What people do every day besides talking, with the real server on this machine.
final class DailyLifeTests: BridgeTestCase {
    private var server: RealServer!
    private var bridge: Program!
    private var alice: UInt64 = 0, bob: UInt64 = 0

    private func begin() throws {
        let made = try RealServer()
        server = made
        afterwards(made.remove)
        try made.addAccount("alice", password: "a")
        try made.addAccount("bob", password: "b")
        bridge = try program()
        alice = bridge.connect(made.port, login: "alice", password: "a", nick: "Alice")
        bob = bridge.connect(made.port, login: "bob", password: "b", nick: "Bob")
        try bridge.online(alice)
        try bridge.online(bob)
    }

    /// An account may keep its nickname: what is asked for is refused, and the one in use is the one that counts.
    func testANicknameThatIsKept() throws {
        try begin()
        let boss = bridge.connect(server.port, login: "admin", password: server.adminPassword, nick: "Boss")
        try bridge.online(boss)
        let account: [String: Any] = ["name": "desk", "isGroup": false, "fullName": "Workshop desk", "comment": "", "mainGroup": "", "groups": [String](), "color": 0, "created": 0, "changed": 0, "lastLogin": 0, "editedBy": "",
                                      "downloads": 0, "uploads": 0, "downloaded": 0, "uploaded": 0, "privileges": ["wired.account.user.cannot_set_nick", "wired.account.message.send_messages"], "known": [String]()]
        XCTAssertNil(try bridge.outcome(boss, "account.save", ["account": account, "password": "d"]))
        let desk = bridge.connect(server.port, login: "desk", password: "d", nick: "Rosalie")
        try bridge.online(desk)
        _ = try number(of: "Workshop desk", seenBy: desk)
        XCTAssertEqual(try bridge.outcome(desk, "identity.set", ["nick": "Rosalie", "status": "Back soon"]), "permission_denied")
        XCTAssertNil(try bridge.outcome(desk, "identity.set", ["nick": "Workshop desk", "status": "Back soon"]))
        // Named by the nickname that shows, and by no other.
        for (text, isNamed) in [("@Rosalie are you there?", false), ("@Workshop desk are you there?", true)] {
            let before = bridge.count
            XCTAssertNil(try bridge.outcome(alice, "chat.say", ["chat": 1, "text": text]))
            XCTAssertEqual(try bridge.wait(desk, "chat.message", after: before) { $0.text("text") == text }.flag("mention"), isNamed, text)
        }
        // One of which nothing shows is refused to all, and the one before stays.
        XCTAssertEqual(try bridge.outcome(bob, "identity.set", ["nick": "\u{200B}\u{200B}", "status": ""]), "invalid_message")
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "chat.say", ["chat": 1, "text": "@Bob hello"]))
        XCTAssertTrue(try bridge.wait(bob, "chat.message", after: before).flag("mention"))
    }

    private func number(of nick: String, seenBy session: UInt64) throws -> Int {
        var found: Int?
        _ = eventually {
            for event in self.bridge.events.reversed() where event.session == session && found == nil {
                if event.name == "chat.person", event.object("person")["nick"] as? String == nick, event.text("change") != "left" { found = event.object("person")["id"] as? Int }
                if event.name == "chat.people" { found = event.list("people").first { $0["nick"] as? String == nick }?["id"] as? Int }
            }
            return found != nil
        }
        return try XCTUnwrap(found, nick)
    }

    func testReactionsInAChat() throws {
        try begin()
        XCTAssertNil(try bridge.outcome(alice, "chat.say", ["chat": 1, "text": "Du pain ?"]))
        let message = try bridge.wait(bob, "chat.message").text("message")
        XCTAssertFalse(message.isEmpty)
        XCTAssertNil(try bridge.outcome(bob, "chat.react", ["chat": 1, "message": message, "emoji": "👍", "add": true]))
        let mine = try bridge.wait(bob, "chat.reactions").list("reactions")
        XCTAssertEqual(mine.count, 1)
        XCTAssertEqual(mine[0]["own"] as? Bool, true)
        XCTAssertEqual(mine[0]["nicks"] as? [String], ["Bob"])
        let seen = try bridge.wait(alice, "chat.reactionChanged")
        XCTAssertEqual([seen.text("emoji"), seen.text("nick"), seen.text("message")], ["👍", "Bob", message])
        XCTAssertTrue(seen.flag("added"))
        // Another one takes its place, for everyone.
        var before = bridge.count
        XCTAssertNil(try bridge.outcome(bob, "chat.react", ["chat": 1, "message": message, "emoji": "❤️", "add": true]))
        XCTAssertEqual(try bridge.wait(bob, "chat.reactions", after: before).list("reactions").map { $0["emoji"] as? String }, ["❤️"])
        try bridge.wait(alice, "chat.reactionChanged", after: before) { $0.text("emoji") == "👍" && $0.number("count") == 0 && !$0.flag("added") }
        before = bridge.count
        XCTAssertNil(try bridge.outcome(bob, "chat.react", ["chat": 1, "message": message, "emoji": "❤️", "add": false]))
        XCTAssertEqual(try bridge.wait(bob, "chat.reactions", after: before).list("reactions").count, 0)
        XCTAssertNotNil(try bridge.outcome(bob, "chat.react", ["chat": 1, "message": "nothing", "emoji": "❤️", "add": true]))
        XCTAssertEqual(try bridge.outcome(bob, "chat.react", ["chat": 1, "message": message, "emoji": "", "add": true]), "empty")
    }

    func testAPrivateChat() throws {
        try begin()
        let bobNumber = try number(of: "Bob", seenBy: alice)
        XCTAssertNil(try bridge.outcome(alice, "chat.create"))
        let chat = try XCTUnwrap(bridge.all(alice, "chats").last?.list("chats").first { $0["privateChat"] as? Bool == true })
        XCTAssertEqual(chat["joined"] as? Bool, true)
        let id = try XCTUnwrap(chat["id"] as? Int)
        XCTAssertFalse(bridge.events.contains { $0.session == bob && $0.name == "chats" && $0.list("chats").contains { $0["id"] as? Int == id } }, "nobody else hears of it")
        XCTAssertNil(try bridge.outcome(alice, "chat.invite", ["chat": id, "user": bobNumber]))
        var invitation = try bridge.wait(bob, "chat.invitation")
        XCTAssertEqual(invitation.text("nick"), "Alice")
        XCTAssertNil(try bridge.outcome(bob, "chat.answer", ["chat": id, "user": invitation.number("user"), "accept": false]))
        XCTAssertEqual(try bridge.wait(alice, "chat.declined").text("nick"), "Bob")
        XCTAssertEqual(try bridge.outcome(bob, "chat.answer", ["chat": id, "user": invitation.number("user"), "accept": true]), "chat_not_found", "answered once")

        let before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "chat.invite", ["chat": id, "user": bobNumber]))
        invitation = try bridge.wait(bob, "chat.invitation", after: before)
        XCTAssertNil(try bridge.outcome(bob, "chat.answer", ["chat": id, "user": invitation.number("user"), "accept": true]))
        XCTAssertEqual(try bridge.wait(bob, "chat.people", after: before).list("people").count, 2)
        XCTAssertNil(try bridge.outcome(bob, "chat.say", ["chat": id, "text": "entre nous"]))
        try bridge.wait(alice, "chat.message") { $0.number("chat") == id && $0.text("text") == "entre nous" }
        // Left, it is no longer in the list. For the other, it goes on.
        XCTAssertNil(try bridge.outcome(bob, "chat.leave", ["chat": id]))
        XCTAssertFalse(try XCTUnwrap(bridge.all(bob, "chats").last).list("chats").contains { $0["id"] as? Int == id })
        try bridge.wait(alice, "chat.person", after: before) { $0.number("chat") == id && $0.text("change") == "left" }

        // The connection goes: the messages stay, and it is said to be over.
        let cut = bridge.count
        server.stop()
        try bridge.wait(alice, "chats", after: cut) { $0.list("chats").contains { $0["id"] as? Int == id && $0["gone"] as? Bool == true } }
        try server.start()
        try bridge.online(alice, after: cut)
        XCTAssertEqual(try bridge.outcome(alice, "chat.join", ["chat": id]), "chat_not_found")

        // The server counts from the beginning again. An invitation to the same number is another chat.
        try bridge.online(bob, after: cut)
        let again = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "chat.create"))
        let second = try XCTUnwrap(bridge.all(alice, "chats").last?.list("chats").last { $0["privateChat"] as? Bool == true && $0["joined"] as? Bool == true }?["id"] as? Int)
        let now = try number(of: "Bob", seenBy: alice)
        XCTAssertNil(try bridge.outcome(alice, "chat.invite", ["chat": second, "user": now]))
        XCTAssertEqual(try bridge.wait(bob, "chat.invitation", after: again).number("chat"), second)
    }

    func testANewPublicChat() throws {
        try begin()
        XCTAssertEqual(try bridge.outcome(alice, "chat.create", ["name": " "]), "empty")
        XCTAssertNil(try bridge.outcome(alice, "chat.create", ["name": "Atelier"]))
        let chat = try XCTUnwrap(try bridge.wait(bob, "chats") { $0.list("chats").contains { $0["name"] as? String == "Atelier" } }.list("chats").last)
        XCTAssertNil(chat["privateChat"])
        let id = chat["id"] as! Int
        XCTAssertEqual(try bridge.outcome(alice, "chat.delete", ["chat": id]), "permission_denied")
        XCTAssertEqual(try bridge.outcome(alice, "chat.delete", ["chat": 1]), "chat_not_found", "never the main one")
        let boss = bridge.connect(server.port, login: "admin", password: server.adminPassword, nick: "Boss")
        try bridge.online(boss)
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(boss, "chat.delete", ["chat": id]))
        try bridge.wait(bob, "chats", after: before) { !$0.list("chats").contains { $0["id"] as? Int == id } }
    }

    func testModeration() throws {
        try begin()
        let bobNumber = try number(of: "Bob", seenBy: alice)
        XCTAssertEqual(try bridge.outcome(alice, "person.kick", ["chat": 1, "user": bobNumber, "nick": "Bob", "reason": ""]), "permission_denied")
        let boss = bridge.connect(server.port, login: "admin", password: server.adminPassword, nick: "Boss")
        try bridge.online(boss)
        // The number went to someone else meanwhile, or one means oneself.
        XCTAssertEqual(try bridge.outcome(boss, "person.kick", ["chat": 1, "user": bobNumber, "nick": "Robert", "reason": ""]), "user_not_found")
        XCTAssertEqual(try bridge.outcome(boss, "person.disconnect", ["user": bridge.all(boss, "server")[0].number("user"), "nick": "Boss", "reason": ""]), "user_not_found")
        XCTAssertNil(try bridge.outcome(boss, "person.kick", ["chat": 1, "user": bobNumber, "nick": "Bob", "reason": "trop de bruit"]))
        let kicked = try bridge.wait(alice, "chat.person") { $0.text("change") == "kicked" }
        XCTAssertEqual([kicked.text("by"), kicked.text("reason")], ["Boss", "trop de bruit"])
        let gone = bridge.count
        XCTAssertNil(try bridge.outcome(bob, "chat.join", ["chat": 1]))
        // One only acts on someone who is there: Boss may hear that Bob is back a little after Bob does.
        try bridge.wait(boss, "chat.person", after: gone) { $0.text("change") == "joined" && $0.object("person")["nick"] as? String == "Bob" }
        XCTAssertNil(try bridge.outcome(boss, "person.disconnect", ["user": bobNumber, "nick": "Bob", "reason": ""]))
        XCTAssertEqual(try bridge.state(bob, "stopped").text("reason"), "disconnected_by_server")
        let until = Int(Date().timeIntervalSince1970 * 1000) + 3_600_000
        XCTAssertNil(try bridge.outcome(boss, "person.ban", ["user": try number(of: "Alice", seenBy: boss), "nick": "Alice", "reason": "", "until": until]))
        XCTAssertEqual(try bridge.state(alice, "stopped").text("reason"), "banned")
    }

    /// All the threads at once, by board, with what tells whether they were read.
    func testAllThreadsAtOnce() throws {
        try begin()
        for path in ["Vide", "Wired", "Wired/Aide"] {
            try server.asAdministrator("wired.board.add_board", [
                "wired.board.board": path, "wired.board.owner": "admin", "wired.board.owner.read": true, "wired.board.owner.write": true,
                "wired.board.group": "", "wired.board.group.read": true, "wired.board.group.write": true, "wired.board.everyone.read": true, "wired.board.everyone.write": true])
        }
        XCTAssertNil(try bridge.outcome(alice, "boards.open"))
        XCTAssertNil(try bridge.outcome(bob, "boards.open"))
        for board in ["Wired", "Wired/Aide"] { XCTAssertNil(try bridge.outcome(alice, "thread.create", ["board": board, "subject": "Dans \(board)", "text": "x"])) }
        let added = try bridge.wait(bob, "thread.changed") { $0.text("change") == "added" && $0.object("summary")["board"] as? String == "Wired/Aide" }
        XCTAssertEqual(added.object("summary")["own"] as? Bool, false)
        let thread = added.text("thread")
        XCTAssertNil(try bridge.outcome(bob, "thread.reply", ["thread": thread, "subject": "", "text": "réponse"]))
        let replied = try bridge.wait(alice, "thread.changed") { $0.text("change") == "replied" }
        XCTAssertFalse(replied.text("lastReply").isEmpty)
        XCTAssertEqual(try bridge.wait(bob, "thread.changed") { $0.text("change") == "replied" }.json["own"] as? Bool, true)
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "threads.all"))
        let lists = bridge.events[before...].filter { $0.name == "threads" && $0.session == alice }
        XCTAssertTrue(lists.allSatisfy { $0.flag("first") && $0.flag("last") })
        let help = try XCTUnwrap(lists.first { $0.text("board") == "Wired/Aide" }?.list("threads").first)
        XCTAssertEqual(help["lastReply"] as? String, replied.text("lastReply"))
        XCTAssertNotNil(lists.first { $0.text("board") == "Wired" })
        XCTAssertNil(lists.first { $0.text("board") == "Vide" }, "nothing is said of a board without threads")
    }

    /// Reactions given while one was away are asked for on the way back.
    func testReactionsReadAgain() throws {
        try begin()
        XCTAssertNil(try bridge.outcome(alice, "chat.say", ["chat": 1, "text": "bonjour"]))
        let message = try bridge.wait(bob, "chat.message") { $0.text("text") == "bonjour" }.text("message")
        XCTAssertNil(try bridge.outcome(bob, "chat.react", ["chat": 1, "message": message, "emoji": "🎉", "add": true]))
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "chat.reactions", ["chat": 1, "message": message]))
        XCTAssertEqual(try bridge.wait(alice, "chat.reactions", after: before).list("reactions").first?["emoji"] as? String, "🎉")
        // One the server has forgotten has none.
        let after = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "chat.reactions", ["chat": 1, "message": "inconnu"]))
        XCTAssertEqual(try bridge.wait(alice, "chat.reactions", after: after).list("reactions").count, 0)
    }

    /// The settings of the server change while one is connected: nothing is cut, and the choice counts at the next loss.
    func testComingBackByItselfIsDecidedWithoutCutting() throws {
        try begin()
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "connection.reconnects", ["on": false]))
        XCTAssertFalse(bridge.events[before...].contains { $0.name == "connection" })
        server.stop()
        XCTAssertEqual(try bridge.state(alice, "stopped", after: before).text("reason"), "lost")
        XCTAssertEqual(try bridge.state(bob, "waiting", after: before).text("state"), "waiting")
    }

    func testPasswordAndPicture() throws {
        try begin()
        XCTAssertEqual(try bridge.outcome(alice, "password.change", ["password": ""]), "empty")
        XCTAssertNil(try bridge.outcome(alice, "password.change", ["password": "nouveau é"]))
        let picture = Data(repeating: 7, count: 900)
        XCTAssertNil(try bridge.outcome(alice, "identity.picture", ["data": picture.base64EncodedString()]))
        let shown = try bridge.wait(bob, "icon") { $0.text("data") == picture.base64EncodedString() }.text("id")
        XCTAssertEqual(shown.count, 16)
        func change() -> [String: Any]? { bridge.events.last { $0.session == self.bob && $0.object("person")["nick"] as? String == "Alice" }?.object("person") }
        XCTAssertTrue(eventually { change()?["icon"] as? String == shown }, "those who are there see it at once")
        XCTAssertNil(try bridge.outcome(alice, "identity.set", ["nick": "Alice", "status": "au jardin"]))
        XCTAssertTrue(eventually { change()?["status"] as? String == "au jardin" && change()?["icon"] as? String == shown }, "and it stays")
        XCTAssertEqual(try bridge.outcome(alice, "identity.picture", ["data": Data(count: 200_000).base64EncodedString()]), "file_too_large")
        // Back after a cut: with the new password, and the picture.
        let before = bridge.count
        server.stop()
        try server.start()
        try bridge.online(alice, after: before)
        try bridge.online(bob, after: before)
        let icon = try bridge.wait(bob, "icon") { $0.text("data") == picture.base64EncodedString() }.text("id")
        XCTAssertTrue(eventually { self.bridge.events[before...].contains { event in
            event.session == self.bob && (event.list("people") + [event.object("person")]).contains { $0["nick"] as? String == "Alice" && $0["icon"] as? String == icon }
        } })
        let old = bridge.connect(server.port, login: "alice", password: "a", nick: "Old")
        XCTAssertTrue(["credentials_suspected", "login_refused"].contains(try bridge.state(old, "stopped").text("reason")))
        XCTAssertFalse(bridge.events.contains { "\($0.json)".contains("nouveau é") })
    }

    func testChangingAndDeletingPosts() throws {
        try begin()
        try server.asAdministrator("wired.board.add_board", [
            "wired.board.board": "News", "wired.board.owner": "admin", "wired.board.owner.read": true, "wired.board.owner.write": true,
            "wired.board.group": "", "wired.board.group.read": true, "wired.board.group.write": true, "wired.board.everyone.read": true, "wired.board.everyone.write": true])
        let here = try temporaryFolder(), plan = here.appendingPathComponent("plan.txt")
        try Data("ici".utf8).write(to: plan)
        XCTAssertNil(try bridge.outcome(alice, "boards.open"))
        XCTAssertNil(try bridge.outcome(bob, "boards.open"))
        XCTAssertNil(try bridge.outcome(alice, "thread.create", ["board": "News", "subject": "Un", "text": "début", "files": [plan.path]]))
        XCTAssertNil(try bridge.outcome(bob, "board.threads", ["board": "News"]))
        let thread = try XCTUnwrap(try bridge.wait(bob, "threads") { $0.flag("last") }.list("threads").first?["id"] as? String)
        func posts(_ session: UInt64) throws -> [[String: Any]] {
            let before = bridge.count
            XCTAssertNil(try bridge.outcome(session, "thread.open", ["thread": thread]))
            return try bridge.wait(session, "thread.posts", after: before) { $0.flag("last") }.list("posts")
        }
        XCTAssertNil(try bridge.outcome(bob, "thread.reply", ["thread": thread, "subject": "Un", "text": "réponce"]))
        let reply = try XCTUnwrap(try posts(bob)[1]["id"] as? String)
        XCTAssertNil(try bridge.outcome(bob, "thread.edit", ["thread": thread, "post": reply, "subject": "Un", "text": "réponse"]))
        XCTAssertNil(try bridge.outcome(alice, "thread.edit", ["thread": thread, "subject": "Deux", "text": "début, corrigé"]))
        XCTAssertEqual(try bridge.outcome(alice, "thread.edit", ["thread": thread, "post": reply, "subject": "Un", "text": "pas à moi"]), "permission_denied")
        XCTAssertEqual(try bridge.outcome(alice, "thread.edit", ["thread": thread, "subject": "Deux", "text": " "]), "empty")
        let changed = try posts(alice)
        XCTAssertEqual(changed.map { $0["text"] as? String }, ["début, corrigé", "réponse"])
        XCTAssertEqual((changed[0]["attachments"] as? [Any])?.count, 1, "its file stays")
        try bridge.wait(bob, "thread.changed") { $0.text("subject") == "Deux" }

        // Its files: one more, one instead of another, none. The last one is only heard by the servers from beta 28 on.
        func files(_ post: [String: Any]) -> [(id: String, name: String)] { (post["attachments"] as? [[String: Any]] ?? []).map { ($0["id"] as? String ?? "", $0["name"] as? String ?? "") } }
        let other = here.appendingPathComponent("autre [1].txt")
        try Data("là".utf8).write(to: other)
        let first = try XCTUnwrap(files(changed[0]).first?.id)
        XCTAssertNil(try bridge.outcome(alice, "thread.edit", ["thread": thread, "subject": "Deux", "text": "début, corrigé", "keep": [first], "files": [other.path]]))
        let both = try posts(alice)[0]
        XCTAssertEqual(files(both).map(\.name).sorted(), ["autre [1].txt", "plan.txt"])
        let second = try XCTUnwrap(files(both).first { $0.name != "plan.txt" }?.id)
        XCTAssertTrue((both["text"] as? String)?.contains("(attachment://\(second.lowercased()))") == true)
        XCTAssertNil(try bridge.outcome(alice, "thread.edit", ["thread": thread, "subject": "Deux", "text": "début, corrigé", "keep": [second]]))
        XCTAssertEqual(try files(posts(alice)[0]).map(\.name), ["autre [1].txt"])
        XCTAssertNil(try bridge.outcome(alice, "thread.edit", ["thread": thread, "subject": "Deux", "text": "début, corrigé", "keep": [String]()]))
        XCTAssertEqual(try files(posts(alice)[0]).count, 0, "an empty list says that none is left; needs a server of 3.0 beta 28")
        XCTAssertEqual(try bridge.outcome(alice, "thread.edit", ["thread": thread, "subject": "Deux", "text": "x", "keep": ["pas un numéro"]]), "too_many_files")

        // Reactions: on the thread itself, and on a reply.
        for post in [nil, reply] {
            let before = bridge.count
            var target: [String: Any] = ["thread": thread]
            if let post { target["post"] = post }
            XCTAssertNil(try bridge.outcome(alice, "thread.react", target.merging(["emoji": "🌱"]) { $1 }))
            let own = try bridge.wait(alice, "thread.reactions", after: before)
            XCTAssertEqual(own.list("reactions").first?["own"] as? Bool, true)
            XCTAssertEqual(own.json["post"] as? String, post)
            try bridge.wait(bob, "thread.reactionChanged", after: before) { $0.text("emoji") == "🌱" && $0.text("nick") == "Alice" && ($0.json["post"] as? String)?.lowercased() == post?.lowercased() }
            let asked = bridge.count
            XCTAssertNil(try bridge.outcome(bob, "thread.reactions", target))
            XCTAssertEqual(try bridge.wait(bob, "thread.reactions", after: asked).list("reactions").first?["own"] as? Bool, false)
        }
        XCTAssertNil(try bridge.outcome(bob, "board.threads", ["board": "News"]))
        XCTAssertEqual(try bridge.wait(bob, "threads", after: bridge.count - 3) { $0.flag("last") }.list("threads").first?["emojis"] as? [String], ["🌱"], "seen without opening it")
        XCTAssertEqual(try bridge.outcome(alice, "thread.reactions", ["thread": "x"]), "thread_not_found")

        XCTAssertEqual(try bridge.outcome(alice, "thread.delete", ["thread": thread, "post": reply]), "permission_denied")
        XCTAssertNil(try bridge.outcome(bob, "thread.delete", ["thread": thread, "post": reply]))
        XCTAssertEqual(try posts(alice).count, 1)
        XCTAssertNil(try bridge.outcome(alice, "thread.delete", ["thread": thread]))
        try bridge.wait(bob, "thread.changed") { $0.text("change") == "deleted" }
        XCTAssertEqual(try bridge.outcome(bob, "thread.open", ["thread": thread]), "thread_not_found")
    }

    func testSearchingAndPreviewing() throws {
        try begin()
        XCTAssertNil(try bridge.outcome(alice, "files.createFolder", ["path": "/Été"]))
        let here = try temporaryFolder(), photo = here.appendingPathComponent("photo du jardin.txt")
        try Data("contenu é".utf8).write(to: photo)
        XCTAssertNil(try bridge.outcome(alice, "transfer.upload", ["file": photo.path, "folder": "/Été"]))
        try bridge.wait(alice, "transfer") { $0.text("state") == "finished" }
        XCTAssertNil(try bridge.outcome(alice, "files.preview", ["path": "/Été/photo du jardin.txt"]))
        XCTAssertEqual(try bridge.wait(alice, "files.previewed").text("data"), Data("contenu é".utf8).base64EncodedString())
        XCTAssertNotNil(try bridge.outcome(alice, "files.preview", ["path": "/Été"]))
        XCTAssertEqual(try bridge.outcome(alice, "files.search", ["text": " "]), "empty")
        XCTAssertNil(try bridge.outcome(alice, "files.search", ["text": "jardin"]))
        // The index may take its time: what is checked is that the answer is whole, and of this search.
        XCTAssertTrue(try bridge.wait(alice, "files.found") { $0.flag("last") && $0.text("text") == "jardin" }.list("entries").allSatisfy { ($0["name"] as? String)?.contains("jardin") == true })

        try server.asAdministrator("wired.board.add_board", [
            "wired.board.board": "News", "wired.board.owner": "admin", "wired.board.owner.read": true, "wired.board.owner.write": true,
            "wired.board.group": "", "wired.board.group.read": true, "wired.board.group.write": true, "wired.board.everyone.read": true, "wired.board.everyone.write": true])
        XCTAssertNil(try bridge.outcome(alice, "boards.open"))
        XCTAssertNil(try bridge.outcome(alice, "thread.create", ["board": "News", "subject": "Semis", "text": "On plante de l’ail en janvier"]))
        XCTAssertNil(try bridge.outcome(bob, "boards.search", ["text": "janvier"]))
        let hits = try bridge.wait(bob, "boards.found").list("hits")
        XCTAssertEqual(hits.map { $0["subject"] as? String }, ["Semis"])
        XCTAssertTrue((hits.first?["snippet"] as? String)?.contains("janvier") == true)
    }

    func testSendingAWholeFolder() throws {
        try begin()
        let manager = FileManager.default, here = try temporaryFolder(), album = here.appendingPathComponent("Album d’été")
        try manager.createDirectory(at: album.appendingPathComponent("a/b"), withIntermediateDirectories: true)
        try manager.createDirectory(at: album.appendingPathComponent("vide"), withIntermediateDirectories: true)
        for index in 0..<20 { try Data(repeating: UInt8(index), count: 1 + index * 700).write(to: album.appendingPathComponent("photo \(index).bin")) }
        let big = Data((0..<2_000_000).map { UInt8(truncatingIfNeeded: $0 &* 31 ^ $0 >> 8) })
        try big.write(to: album.appendingPathComponent("a/b/film.bin"))
        // Neither what is hidden, nor what a link leads to.
        try Data("x".utf8).write(to: album.appendingPathComponent(".secret"))
        try manager.createSymbolicLink(at: album.appendingPathComponent("lien"), withDestinationURL: URL(fileURLWithPath: "/etc"))
        func send(_ path: String, _ folder: String) throws -> Received {
            let before = bridge.count
            XCTAssertNil(try bridge.outcome(alice, "transfer.upload", ["file": path, "folder": folder, "whole": true]))
            return try bridge.wait(alice, "transfer", after: before, timeout: 90) { ["finished", "failed", "cancelled"].contains($0.text("state")) }
        }
        var end = try send(album.path, "/")
        XCTAssertEqual(end.text("state"), "finished", end.text("reason"))
        XCTAssertEqual([end.number("files"), end.number("filesDone"), end.number("skipped")], [21, 21, 1])
        XCTAssertEqual(end.number("done"), end.number("total"))
        let there = server.files.appendingPathComponent("Album d’été")
        XCTAssertEqual(try Data(contentsOf: there.appendingPathComponent("a/b/film.bin")), big)
        for index in 0..<20 { XCTAssertEqual(try Data(contentsOf: there.appendingPathComponent("photo \(index).bin")).count, 1 + index * 700) }
        XCTAssertTrue(manager.fileExists(atPath: there.appendingPathComponent("vide").path))
        XCTAssertFalse(manager.fileExists(atPath: there.appendingPathComponent(".secret").path) || manager.fileExists(atPath: there.appendingPathComponent("lien").path))

        // Again, after one was lost and another changed: completed, and nothing written over.
        try manager.removeItem(at: there.appendingPathComponent("a/b/film.bin"))
        try Data("autre".utf8).write(to: there.appendingPathComponent("photo 3.bin"))
        end = try send(album.path, "/")
        XCTAssertEqual(end.text("state"), "finished", end.text("reason"))
        XCTAssertEqual([end.number("filesDone"), end.number("skipped")], [20, 2])
        XCTAssertEqual(try Data(contentsOf: there.appendingPathComponent("a/b/film.bin")), big)
        XCTAssertEqual(try Data(contentsOf: there.appendingPathComponent("photo 3.bin")), Data("autre".utf8))

        XCTAssertEqual(try send(album.appendingPathComponent("photo 1.bin").path, "/").text("reason"), "cannot_read", "not a folder")
        XCTAssertEqual(try send(album.path, "/nowhere").text("state"), "failed")
    }
}
