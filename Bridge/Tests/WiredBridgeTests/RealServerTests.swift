import CWiredBridge
import Foundation
@testable import WiredBridge
import WiredSwift
import XCTest

/// Whole sessions with the real server, on this machine.
final class RealServerTests: BridgeTestCase {
    private func server(strict: Bool = true) throws -> RealServer {
        let server = try RealServer(strict: strict)
        afterwards(server.remove)
        return server
    }

    private func person(_ nick: String, _ program: Program, _ session: UInt64, after: Int = 0) throws -> Int {
        let deadline = Date().addingTimeInterval(15)
        while Date() < deadline {
            for event in program.events[after...].reversed() where event.session == session {
                if event.name == "chat.person", event.object("person")["nick"] as? String == nick, ["joined", "changed"].contains(event.text("change")) {
                    return event.object("person")["id"] as! Int
                }
                if event.name == "chat.people", let found = event.list("people").first(where: { $0["nick"] as? String == nick }) { return found["id"] as! Int }
            }
            usleep(20_000)
        }
        XCTFail("\(nick) is not there")
        throw Program.Timeout()
    }

    func testChatBetweenTwoPeople() throws {
        let server = try server()
        let program = try program()
        let alice = program.connect(server.port, nick: "Alice")
        try program.online(alice)
        let about = program.all(alice, "server")[0]
        XCTAssertEqual(about.text("name"), "Bridge Trial")
        XCTAssertTrue(about.flag("postQuantum"))
        XCTAssertFalse(about.text("cipher").isEmpty)
        XCTAssertNotNil(about.json["banner"] ?? NSNull())
        XCTAssertNotEqual(program.all(alice, "trust.recorded")[0].text("postQuantumFingerprint"), "")

        let bob = program.connect(server.port, nick: "Bob")
        try program.online(bob)
        try program.wait(alice, "chat.person") { $0.text("change") == "joined" && $0.object("person")["nick"] as? String == "Bob" }
        // The icon is given once, and named afterwards.
        XCTAssertEqual(program.all(alice, "icon").count, 1)
        XCTAssertEqual(program.all(alice, "chat.people")[0].list("people")[0]["icon"] as? String, program.all(alice, "icon")[0].text("id"))

        let text = "Salut 👋 <b>é</b>\nsecond line"
        XCTAssertNil(try program.outcome(bob, "chat.say", ["chat": 1, "text": text]))
        XCTAssertNil(try program.outcome(bob, "chat.me", ["chat": 1, "text": "waves"]))
        let said = try program.wait(alice, "chat.message") { !$0.flag("action") }
        XCTAssertEqual(said.text("text"), text)
        XCTAssertFalse(said.flag("own"))
        XCTAssertEqual(said.object("person")["nick"] as? String, "Bob")
        XCTAssertTrue(try program.wait(bob, "chat.message").flag("own"))
        XCTAssertEqual(try program.wait(alice, "chat.message") { $0.flag("action") }.text("text"), "waves")

        XCTAssertNil(try program.outcome(bob, "identity.set", ["nick": "Robert", "status": "busy"]))
        XCTAssertEqual(try program.wait(alice, "chat.person") { $0.object("person")["nick"] as? String == "Robert" }.text("change"), "changed")
        XCTAssertEqual(try program.outcome(alice, "chat.say", ["chat": 1, "text": " \n"]), "empty")
        XCTAssertEqual(try program.outcome(alice, "chat.say", ["chat": 1, "text": String(repeating: "x", count: 70_000)]), "too_long")
        XCTAssertEqual(try program.outcome(alice, "chat.say", ["chat": 99, "text": "x"]), "not_on_chat")
        XCTAssertEqual(try program.outcome(alice, "chat.join", ["chat": 99]), "chat_not_found")
        XCTAssertEqual(try program.outcome(alice, "chat.topic", ["chat": 1, "text": "x"]), "permission_denied")

        wired_session_close(bob)
        XCTAssertEqual(try program.wait(alice, "chat.person") { $0.text("change") == "left" }.object("person")["nick"] as? String, "Robert")
    }

    /// A phone that puts the program away, then takes it out again.
    func testASuspendedSessionTakesUpEverythingAgain() throws {
        let server = try server()
        try server.addAccount("owner", password: "x")
        let program = try program()
        let witness = program.connect(server.port, login: "owner", password: "x", nick: "Witness")
        try program.online(witness)
        XCTAssertNil(try program.outcome(witness, "chat.create", ["name": "Second"]))
        let phone = program.connect(server.port, nick: "Phone")
        try program.online(phone)
        let second = try program.wait(phone, "chats") { $0.list("chats").count == 2 }.list("chats")[1]["id"] as! Int
        XCTAssertNil(try program.outcome(phone, "chat.join", ["chat": second]))

        XCTAssertNil(try program.outcome(phone, "connection.suspend"))
        try program.wait(phone, "connection") { $0.text("state") == "stopped" && $0.text("reason") == "suspended" }
        // The others see them leave at once.
        try program.wait(witness, "chat.person") { $0.text("change") == "left" && $0.object("person")["nick"] as? String == "Phone" }
        // Not tried again by itself, and doing it twice changes nothing.
        let attempts = program.all(phone, "connection").count
        XCTAssertNil(try program.outcome(phone, "connection.suspend"))
        usleep(700_000)
        XCTAssertEqual(program.all(phone, "connection").count, attempts)
        XCTAssertEqual(try program.outcome(phone, "chat.say", ["chat": 1, "text": "x"]), "not_connected")

        let before = program.all(phone, "chat.people").count
        XCTAssertNil(try program.outcome(phone, "connection.retry"))
        // Both chats, the one joined by hand included.
        let deadline = Date().addingTimeInterval(10)
        while program.all(phone, "chat.people").count < before + 2, Date() < deadline { usleep(20_000) }
        XCTAssertEqual(Set(program.all(phone, "chat.people").suffix(2).map { $0.number("chat") }), [1, second])
        XCTAssertNil(try program.outcome(phone, "chat.say", ["chat": second, "text": "back"]))
    }

    func testAWrongPasswordIsSaidAndNotTriedAgain() throws {
        let server = try server()
        try server.addAccount("alice", password: "right one")
        let program = try program()
        let wrong = program.connect(server.port, login: "alice", password: "wrong one")
        XCTAssertTrue(["credentials_suspected", "login_refused"].contains(try program.state(wrong, "stopped").text("reason")))
        let nobody = program.connect(server.port, login: "nobody", password: "x")
        XCTAssertTrue(["credentials_suspected", "login_refused"].contains(try program.state(nobody, "stopped").text("reason")))
        usleep(500_000)
        XCTAssertEqual(program.all(wrong, "connection").filter { $0.text("state") == "connecting" }.count, 1)
        try program.online(program.connect(server.port, login: "alice", password: "right one"))
        // Neither the password nor its hash in what the bridge keeps or tells.
        for file in try FileManager.default.contentsOfDirectory(at: program.folder, includingPropertiesForKeys: nil) {
            let content = try String(contentsOf: file, encoding: .utf8)
            XCTAssertFalse(content.contains("right one") || content.contains("right one".sha256()))
        }
        XCTAssertFalse(program.events.contains { "\($0.json)".contains("right one") })
    }

    /// After a cut: the chats joined by hand are joined again, the people found
    /// again, the conversations too, and nothing said meanwhile is lost in silence.
    func testComingBackAfterTheServerRestarted() throws {
        let server = try server()
        try server.addAccount("alice", password: "a")
        try server.addAccount("bob", password: "b")
        try server.asAdministrator("wired.chat.create_public_chat", ["wired.chat.name": "Second"])
        try server.asAdministrator("wired.chat.create_public_chat", ["wired.chat.name": "Third"])
        let program = try program()
        let alice = program.connect(server.port, login: "alice", password: "a", nick: "Alice")
        let bob = program.connect(server.port, login: "bob", password: "b", nick: "Bob")
        try program.online(alice)
        try program.online(bob)
        let chats = try program.wait(alice, "chats") { $0.list("chats").count == 3 }.list("chats")
        let second = try XCTUnwrap(chats.first { $0["name"] as? String == "Second" }?["id"] as? Int)
        XCTAssertNil(try program.outcome(alice, "chat.join", ["chat": second]))
        XCTAssertNil(try program.outcome(alice, "conversation.open", ["user": try person("Bob", program, alice)]))
        let conversation = try program.wait(alice, "conversation")
        XCTAssertEqual(conversation.text("login"), "bob")
        XCTAssertEqual(conversation.text("presence"), "connected")

        let before = program.count
        server.stop()
        _ = try program.state(alice, "waiting", after: before)
        XCTAssertEqual(try program.wait(alice, "conversation", after: before).text("presence"), "unknown")
        XCTAssertEqual(try program.outcome(alice, "chat.say", ["chat": 1, "text": "lost?"]), "not_connected")
        try server.start()
        try program.online(alice, after: before)
        try program.online(bob, after: before)
        // Joined again by itself: the one chosen, not the third.
        try program.wait(alice, "chat.people", after: before) { $0.number("chat") == second }
        let now = try XCTUnwrap(program.all(alice, "chats").last).list("chats")
        XCTAssertEqual(now.filter { $0["joined"] as? Bool == true }.count, 2)

        // Bob has another number: the message finds him by his account.
        XCTAssertNil(try program.outcome(alice, "conversation.send", ["conversation": conversation.text("id"), "text": "Still there?"]))
        let received = try program.wait(bob, "conversation.message", after: before)
        XCTAssertEqual(received.text("text"), "Still there?")
        XCTAssertFalse(received.flag("offline"))
        XCTAssertEqual(program.all(alice, "conversation.message").last?.text("conversation"), conversation.text("id"))

        // Left by choice: it does not come back.
        XCTAssertNil(try program.outcome(alice, "chat.leave", ["chat": second]))
        let again = program.count
        server.stop()
        _ = try program.state(alice, "waiting", after: again)
        try server.start()
        try program.online(alice, after: again)
        usleep(500_000)
        XCTAssertFalse(program.events[again...].contains { $0.session == alice && $0.name == "chat.people" && $0.number("chat") == second })
    }

    func testAMessageDoesNotGoToSomeoneWhoTookTheName() throws {
        let server = try server()
        try server.addAccount("alice", password: "a")
        try server.addAccount("bob", password: "b")
        let program = try program()
        let alice = program.connect(server.port, login: "alice", password: "a", nick: "Alice")
        let bob = program.connect(server.port, login: "bob", password: "b", nick: "Bob")
        try program.online(alice)
        try program.online(bob)
        XCTAssertNil(try program.outcome(alice, "conversation.open", ["user": try person("Bob", program, alice)]))
        let conversation = try program.wait(alice, "conversation").text("id")
        wired_session_close(bob)
        try program.wait(alice, "conversation") { $0.text("presence") == "absent" }

        // Someone else with the same name: the message waits for the right one.
        try server.addAccount("mallory", password: "m")
        let guest = program.connect(server.port, login: "mallory", password: "m", nick: "Bob")
        try program.online(guest)
        XCTAssertNil(try program.outcome(alice, "conversation.send", ["conversation": conversation, "text": "secret"]))
        let sent = try program.wait(alice, "conversation.message")
        XCTAssertTrue(sent.flag("offline") && sent.flag("encrypted"))
        usleep(300_000)
        XCTAssertEqual(program.all(guest, "conversation.message").count, 0)

        // What the guest writes goes to a conversation of its own.
        XCTAssertNil(try program.outcome(guest, "conversation.open", ["user": try person("Alice", program, guest)]))
        XCTAssertNil(try program.outcome(guest, "conversation.send", ["conversation": try program.wait(guest, "conversation").text("id"), "text": "It is me, Bob"]))
        let written = try program.wait(alice, "conversation.message") { $0.text("text") == "It is me, Bob" }
        XCTAssertNotEqual(written.text("conversation"), conversation)

        // "guest" identifies nobody: once gone, no message can be left.
        let visitor = program.connect(server.port, nick: "Visitor")
        try program.online(visitor)
        XCTAssertNil(try program.outcome(alice, "conversation.open", ["user": try person("Visitor", program, alice)]))
        let passing = try program.wait(alice, "conversation") { $0.text("nick") == "Visitor" }
        XCTAssertNil(passing.json["login"])
        wired_session_close(visitor)
        try program.wait(alice, "conversation") { $0.text("nick") == "Visitor" && $0.text("presence") == "absent" }
        XCTAssertEqual(try program.outcome(alice, "conversation.send", ["conversation": passing.text("id"), "text": "x"]), "correspondent_gone")
    }

    func testMessagesLeftWhileAwayStayOnTheServerUntilSaved() throws {
        let server = try server()
        try server.addAccount("alice", password: "a")
        try server.addAccount("bob", password: "b")
        let sender = try program(), folder = try temporaryFolder()
        // Bob comes once, for his keys.
        var receiver = try program(folder: folder)
        try receiver.online(receiver.connect(server.port, login: "bob", password: "b", nick: "Bob"))
        XCTAssertTrue(eventually { FileManager.default.fileExists(atPath: folder.appendingPathComponent("offline-keys.json").path) })
        usleep(300_000)
        receiver.close()

        let alice = sender.connect(server.port, login: "alice", password: "a", nick: "Alice")
        try sender.online(alice)
        XCTAssertNil(try sender.outcome(alice, "conversation.restore", ["id": "kept", "nick": "Bob", "login": "bob"]))
        XCTAssertNil(try sender.outcome(alice, "conversation.send", ["conversation": "kept", "text": "à demain 🌙"]))
        XCTAssertTrue(try sender.wait(alice, "conversation.message").flag("offline"))
        XCTAssertNil(try sender.outcome(alice, "conversation.restore", ["id": "none", "nick": "Carol", "login": "carol"]))
        XCTAssertNotNil(try sender.outcome(alice, "conversation.send", ["conversation": "none", "text": "x"]))

        // Received twice as long as nothing says that it is saved.
        for round in 1...3 {
            receiver = try program(folder: folder)
            let bob = receiver.connect(server.port, login: "bob", password: "b", nick: "Bob")
            try receiver.online(bob)
            guard round < 3 else {
                usleep(700_000)
                XCTAssertEqual(receiver.all(bob, "conversation.message").count, 0, "deleted once confirmed")
                break
            }
            let message = try receiver.wait(bob, "conversation.message")
            XCTAssertEqual(message.text("text"), "à demain 🌙")
            XCTAssertTrue(message.flag("offline") && message.flag("encrypted") && message.flag("readable"))
            XCTAssertEqual(try receiver.wait(bob, "conversation").text("login"), "alice")
            if round == 2 { XCTAssertNil(try receiver.outcome(bob, "message.saved", ["message": message.text("message")])) }
            receiver.close()
        }
    }

    func testAMessageThatCannotBeReadIsNotDeleted() throws {
        let server = try server()
        try server.addAccount("alice", password: "a")
        try server.addAccount("bob", password: "b")
        let program = try program()
        let alice = program.connect(server.port, login: "alice", password: "a", nick: "Alice")
        try program.online(alice)
        // Bob comes once, for the server to know a device of his.
        let first = program.connect(server.port, login: "bob", password: "b", nick: "Bob")
        try program.online(first)
        XCTAssertTrue(eventually { FileManager.default.fileExists(atPath: program.folder.appendingPathComponent("offline-keys.json").path) })
        usleep(300_000)
        wired_session_close(first)
        try program.wait(alice, "chat.person") { $0.text("change") == "left" }
        // Damaged, or encrypted for a key that was lost.
        try server.ask("wired.message.send_offline_message", [
            "wired.message.offline.recipient_login": "bob", "wired.message.message": Data(count: 200).base64EncodedString(), "wired.message.offline.encrypted": true], login: "alice", password: "a")
        let bob = program.connect(server.port, login: "bob", password: "b", nick: "Bob")
        let message = try program.wait(bob, "conversation.message")
        XCTAssertFalse(message.flag("readable"))
        XCTAssertEqual(message.text("text"), "")
        XCTAssertEqual(try program.outcome(bob, "message.saved", ["message": message.text("message")]), "not_readable")
        XCTAssertEqual(try program.outcome(bob, "message.saved", ["message": "another"]), "message_not_found")
    }

    func testTypingAbsenceAndAnnouncements() throws {
        let server = try server()
        try server.addAccount("alice", password: "a")
        let program = try program()
        let alice = program.connect(server.port, login: "alice", password: "a", nick: "Alice")
        let admin = program.connect(server.port, login: "admin", password: server.adminPassword, nick: "Boss")
        try program.online(alice)
        try program.online(admin)
        _ = try person("Boss", program, alice)
        XCTAssertNil(try program.outcome(alice, "chat.typing", ["chat": 1, "typing": true]))
        let typing = try program.wait(admin, "chat.typingChanged")
        XCTAssertTrue(typing.flag("typing"))
        XCTAssertEqual(typing.text("nick"), "Alice")
        XCTAssertNil(try program.outcome(alice, "chat.typing", ["chat": 1, "typing": false]))
        try program.wait(admin, "chat.typingChanged") { !$0.flag("typing") }
        XCTAssertNil(try program.outcome(alice, "chat.typing", ["chat": 99, "typing": true]), "not a word when it cannot be told")
        XCTAssertEqual(program.all(alice, "chat.typingChanged").count, 0, "one's own typing is not news")

        XCTAssertNil(try program.outcome(alice, "idle.set"))
        try program.wait(admin, "chat.person") { $0.object("person")["nick"] as? String == "Alice" && $0.object("person")["idle"] as? Bool == true }

        XCTAssertEqual(try program.outcome(alice, "broadcast.send", ["text": "x"]), "permission_denied")
        XCTAssertNil(try program.outcome(admin, "broadcast.send", ["text": "Maintenance ce soir"]))
        let told = try program.wait(alice, "broadcast")
        XCTAssertEqual(told.text("text"), "Maintenance ce soir")
        XCTAssertEqual(told.object("person")["nick"] as? String, "Boss")
    }

    func testThoseWhoAreAwayCanBeWrittenTo() throws {
        let server = try server()
        try server.addAccount("bob", password: "b")
        let program = try program()
        let bob = program.connect(server.port, login: "bob", password: "b", nick: "Bobby")
        try program.online(bob)
        XCTAssertTrue(eventually { FileManager.default.fileExists(atPath: program.folder.appendingPathComponent("offline-keys.json").path) })
        usleep(300_000)
        wired_session_close(bob)
        usleep(500_000)
        let admin = program.connect(server.port, login: "admin", password: server.adminPassword, nick: "Boss")
        try program.online(admin)
        let absent = try program.wait(admin, "absent") { $0.list("people").contains { $0["login"] as? String == "bob" } }
        XCTAssertEqual(absent.list("people").first { $0["login"] as? String == "bob" }?["nick"] as? String, "Bobby")
        XCTAssertFalse(absent.list("people").contains { ["guest", "admin"].contains($0["login"] as? String) })

        XCTAssertEqual(try program.outcome(admin, "conversation.openAccount", ["login": "guest", "nick": "Guest"]), "correspondent_gone")
        XCTAssertNil(try program.outcome(admin, "conversation.openAccount", ["login": "bob", "nick": "Bobby"]))
        let conversation = try program.wait(admin, "conversation")
        XCTAssertEqual(conversation.text("presence"), "absent")
        XCTAssertNil(try program.outcome(admin, "conversation.send", ["conversation": conversation.text("id"), "text": "pour plus tard"]))
        XCTAssertTrue(try program.wait(admin, "conversation.message").flag("offline"))

        // He comes back: found by his account, for a conversation that is on screen.
        let again = program.connect(server.port, login: "bob", password: "b", nick: "Bobby")
        try program.online(again)
        XCTAssertEqual(try program.wait(again, "conversation.message").text("text"), "pour plus tard")
        _ = try person("Bobby", program, admin)
        XCTAssertNil(try program.outcome(admin, "conversation.find", ["conversation": conversation.text("id")]))
        try program.wait(admin, "conversation") { $0.text("presence") == "connected" && $0.text("id") == conversation.text("id") }
        XCTAssertNil(try program.outcome(admin, "conversation.find", ["conversation": "unknown"]))
    }

    func testPicturesAndFilesInMessages() throws {
        let server = try server()
        try server.addAccount("alice", password: "a")
        try server.addAccount("bob", password: "b")
        let program = try program(), here = try temporaryFolder()
        let alice = program.connect(server.port, login: "alice", password: "a", nick: "Alice")
        let bob = program.connect(server.port, login: "bob", password: "b", nick: "Bob")
        try program.online(alice)
        try program.online(bob)
        let picture = here.appendingPathComponent("image é.png"), large = here.appendingPathComponent("large.bin")
        let png = try XCTUnwrap(Data(base64Encoded: "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="))
        try png.write(to: picture)
        let content = Data((0..<700_000).map { UInt8(truncatingIfNeeded: $0 &* 7 ^ $0 >> 7) })
        try content.write(to: large)
        XCTAssertNil(try program.outcome(alice, "chat.say", ["chat": 1, "text": "", "files": [picture.path, large.path]]))
        let said = try program.wait(bob, "chat.message")
        XCTAssertEqual(said.list("attachments").map { $0["name"] as? String }, ["image é.png", "large.bin"])
        XCTAssertEqual(said.list("attachments").map { $0["size"] as? Int }, [png.count, 700_000])
        XCTAssertEqual(said.list("attachments")[0]["mediaType"] as? String, "image/png")
        let first = said.list("attachments")[0]["id"] as! String, second = said.list("attachments")[1]["id"] as! String

        XCTAssertNil(try program.outcome(bob, "attachment.show", ["attachment": first, "whole": true]))
        XCTAssertEqual(try program.wait(bob, "attachment.shown").text("data"), png.base64EncodedString())
        if said.list("attachments")[0]["preview"] as? Bool == true { XCTAssertNil(try program.outcome(bob, "attachment.show", ["attachment": first, "whole": false])) }
        for name in ["large.bin", "large (2).bin"] {
            let before = program.count
            XCTAssertNil(try program.outcome(bob, "attachment.save", ["attachment": second, "name": "large.bin", "folder": program.folder.path, "sha256": content.sha256().toHexString()]))
            let path = try program.wait(bob, "attachment.saved", after: before).text("path")
            XCTAssertEqual(URL(fileURLWithPath: path).lastPathComponent, name)
            XCTAssertEqual(try Data(contentsOf: URL(fileURLWithPath: path)), content)
        }

        // In a private message, shown on the side of who sent it too.
        XCTAssertNil(try program.outcome(alice, "conversation.open", ["user": try person("Bob", program, alice)]))
        let conversation = try program.wait(alice, "conversation").text("id")
        XCTAssertNil(try program.outcome(alice, "conversation.send", ["conversation": conversation, "text": "voici", "files": [picture.path]]))
        XCTAssertEqual(try program.wait(alice, "conversation.message").list("attachments").count, 1)
        XCTAssertEqual(try program.wait(bob, "conversation.message").list("attachments").first?["name"] as? String, "image é.png")
        wired_session_close(bob)
        try program.wait(alice, "conversation") { $0.text("presence") == "absent" }
        XCTAssertEqual(try program.outcome(alice, "conversation.send", ["conversation": conversation, "text": "x", "files": [picture.path]]), "no_files_offline")

        // What cannot go is said, and the message with it does not leave alone.
        let empty = here.appendingPathComponent("empty"), huge = here.appendingPathComponent("huge")
        FileManager.default.createFile(atPath: empty.path, contents: nil)
        try Data(count: 17_000_000).write(to: huge)
        let messages = program.all(alice, "chat.message").count
        for (path, code) in [(empty.path, "empty_file"), (huge.path, "file_too_large"), (here.path, "cannot_read"), ("/nowhere", "cannot_read")] {
            XCTAssertEqual(try program.outcome(alice, "chat.say", ["chat": 1, "text": "x", "files": [path]]), code)
        }
        XCTAssertEqual(try program.outcome(alice, "chat.say", ["chat": 1, "text": "x", "files": [String](repeating: picture.path, count: 9)]), "too_many_files")
        XCTAssertEqual(try program.outcome(alice, "chat.say", ["chat": 1, "text": " "]), "empty")
        XCTAssertEqual(program.all(alice, "chat.message").count, messages)
    }

    func testTheFolderOnScreenTellsItsChanges() throws {
        let server = try server()
        try server.addAccount("alice", password: "a")
        let program = try program()
        let alice = program.connect(server.port, login: "alice", password: "a", nick: "Alice")
        try program.online(alice)
        XCTAssertNil(try program.outcome(alice, "files.createFolder", ["path": "/Here"]))
        XCTAssertNil(try program.outcome(alice, "files.watch", ["path": "/Here"]))
        usleep(300_000)
        XCTAssertNil(try program.outcome(alice, "files.createFolder", ["path": "/Here/New"]))
        XCTAssertEqual(try program.wait(alice, "files.changed").text("path"), "/Here")
    }

    /// Two people look at the same folders. What one does shows to the other, in each folder on screen.
    func testTheFoldersOnScreenOfSomeoneElse() throws {
        let server = try server()
        try server.addAccount("alice", password: "a")
        try server.addAccount("bob", password: "b")
        let program = try program()
        let alice = program.connect(server.port, login: "alice", password: "a", nick: "Alice"), bob = program.connect(server.port, login: "bob", password: "b", nick: "Bob")
        let boss = program.connect(server.port, login: "admin", password: server.adminPassword, nick: "Boss")
        for one in [alice, bob, boss] { try program.online(one) }
        for path in ["/A", "/A/In", "/B"] { XCTAssertNil(try program.outcome(alice, "files.createFolder", ["path": path])) }
        XCTAssertNil(try program.outcome(alice, "files.createFolder", ["path": "/Box", "kind": "uploads"]))
        XCTAssertEqual(try program.outcome(alice, "files.createFolder", ["path": "/Odd", "kind": "odd"]), "not_supported")
        XCTAssertNil(try program.outcome(bob, "files.list", ["path": "/"]))
        XCTAssertEqual(try program.wait(bob, "files").list("entries").first { $0["name"] as? String == "Box" }?["kind"] as? String, "uploads")
        XCTAssertNil(try program.outcome(bob, "files.watchAll", ["paths": ["/", "/A", "/A/In", "/B"]]))
        usleep(300_000)
        func heard(_ path: String, deleted: Bool = false) throws { _ = try program.wait(bob, "files.changed") { $0.text("path") == path && $0.flag("deleted") == deleted } }

        XCTAssertNil(try program.outcome(alice, "files.createFolder", ["path": "/A/In/New"]))
        try heard("/A/In")
        XCTAssertNil(try program.outcome(alice, "files.move", ["path": "/A/In/New", "to": "/B/New"]))
        try heard("/B")
        XCTAssertEqual(try program.outcome(bob, "files.link", ["path": "/B/New", "to": "/A/Link"]), "permission_denied")
        XCTAssertNil(try program.outcome(boss, "files.link", ["path": "/B/New", "to": "/A/Link"]))
        try heard("/A")
        XCTAssertNil(try program.outcome(boss, "files.label", ["path": "/B/New", "label": 3]))
        XCTAssertNil(try program.outcome(bob, "files.list", ["path": "/B"]))
        XCTAssertEqual(try program.wait(bob, "files") { $0.text("path") == "/B" }.list("entries").first?["label"] as? Int, 3)
        XCTAssertNil(try program.outcome(alice, "files.delete", ["path": "/A/In"]))
        try heard("/A/In", deleted: true)
        // No longer on screen: nothing more is told of it.
        XCTAssertNil(try program.outcome(bob, "files.watchAll", ["paths": ["/"]]))
        usleep(300_000)
        let told = program.all(bob, "files.changed").count
        XCTAssertNil(try program.outcome(alice, "files.createFolder", ["path": "/B/Later"]))
        usleep(1_000_000)
        XCTAssertEqual(program.all(bob, "files.changed").filter { $0.text("path") == "/B" }.count, program.all(bob, "files.changed").prefix(told).filter { $0.text("path") == "/B" }.count)
    }

    func testFilesInTheBoards() throws {
        let server = try server()
        try server.addAccount("alice", password: "a")
        try server.addAccount("bob", password: "b")
        try server.asAdministrator("wired.board.add_board", [
            "wired.board.board": "News", "wired.board.owner": "admin", "wired.board.owner.read": true, "wired.board.owner.write": true,
            "wired.board.group": "", "wired.board.group.read": true, "wired.board.group.write": true, "wired.board.everyone.read": true, "wired.board.everyone.write": true])
        let program = try program(), here = try temporaryFolder()
        let alice = program.connect(server.port, login: "alice", password: "a", nick: "Alice"), bob = program.connect(server.port, login: "bob", password: "b", nick: "Bob")
        try program.online(alice)
        try program.online(bob)
        let plan = here.appendingPathComponent("plan [1] é.txt")
        try Data("ici".utf8).write(to: plan)
        XCTAssertNil(try program.outcome(alice, "boards.open"))
        XCTAssertEqual(try program.outcome(alice, "thread.create", ["board": "News", "subject": "x", "text": " "]), "empty")
        XCTAssertEqual(try program.outcome(alice, "thread.create", ["board": "News", "subject": "x", "text": "y", "files": [here.path]]), "cannot_read")
        XCTAssertNil(try program.outcome(alice, "thread.create", ["board": "News", "subject": "Plan", "text": "Voici", "files": [plan.path]]))
        XCTAssertNil(try program.outcome(bob, "board.threads", ["board": "News"]))
        let threads = try program.wait(bob, "threads") { $0.flag("last") }.list("threads")
        XCTAssertEqual(threads.count, 1, "what was refused left nothing")
        let id = try XCTUnwrap(threads[0]["id"] as? String)
        XCTAssertNil(try program.outcome(bob, "thread.reply", ["thread": id, "subject": "Plan", "text": "", "files": [plan.path, plan.path]]))
        XCTAssertNil(try program.outcome(bob, "thread.open", ["thread": id]))
        let posts = try program.wait(bob, "thread.posts") { $0.flag("last") }.list("posts")
        let files = posts.map { $0["attachments"] as? [[String: Any]] ?? [] }
        XCTAssertEqual(files.map(\.count), [1, 2])
        let first = try XCTUnwrap(files[0][0]["id"] as? String)
        XCTAssertEqual(files[0][0]["name"] as? String, "plan [1] é.txt")
        XCTAssertEqual(posts[0]["text"] as? String, "Voici\n\n[plan _1_ é.txt](attachment://\(first.lowercased()))")
        XCTAssertNil(try program.outcome(bob, "attachment.save", ["attachment": first, "name": "plan.txt", "folder": program.folder.path, "sha256": ""]))
        XCTAssertEqual(try Data(contentsOf: program.folder.appendingPathComponent("plan.txt")), Data("ici".utf8))
    }

    func testAWholeFolder() throws {
        let server = try server()
        try server.addAccount("alice", password: "a")
        let manager = FileManager.default, root = server.files.appendingPathComponent("Album")
        for folder in ["été/2025", "Vide", "Box"] { try manager.createDirectory(at: root.appendingPathComponent(folder), withIntermediateDirectories: true) }
        for index in 0..<40 { try Data(repeating: UInt8(index), count: index * 500).write(to: root.appendingPathComponent("photo \(index).bin")) }
        let big = Data((0..<3_000_000).map { UInt8(truncatingIfNeeded: $0 &* 31 ^ $0 >> 8) })
        try big.write(to: root.appendingPathComponent("été/2025/film.bin"))
        // Someone else's drop box: neither its files nor their names.
        try Data("secret".utf8).write(to: root.appendingPathComponent("Box/secret.txt"))
        try server.asAdministrator("wired.file.set_type", ["wired.file.path": "/Album/Box", "wired.file.type": UInt32(3)])
        try server.asAdministrator("wired.file.set_permissions", [
            "wired.file.path": "/Album/Box", "wired.file.owner": "admin", "wired.file.owner.read": true, "wired.file.owner.write": true, "wired.file.group": "",
            "wired.file.group.read": false, "wired.file.group.write": false, "wired.file.everyone.read": false, "wired.file.everyone.write": true])
        let program = try program(), here = try temporaryFolder()
        let alice = program.connect(server.port, login: "alice", password: "a", nick: "Alice")
        try program.online(alice)
        func get(_ path: String, _ folder: String) throws -> Received {
            let before = program.count
            XCTAssertNil(try program.outcome(alice, "transfer.download", ["path": path, "folder": folder, "whole": true]))
            return try program.wait(alice, "transfer", after: before, timeout: 90) { ["finished", "failed", "cancelled"].contains($0.text("state")) }
        }
        func check(_ name: String, line: UInt = #line) throws {
            let copy = here.appendingPathComponent(name)
            XCTAssertEqual(try Data(contentsOf: copy.appendingPathComponent("été/2025/film.bin")), big, line: line)
            for index in 0..<40 { XCTAssertEqual(try Data(contentsOf: copy.appendingPathComponent("photo \(index).bin")).count, index * 500, line: line) }
            XCTAssertTrue(manager.fileExists(atPath: copy.appendingPathComponent("Vide").path), line: line)
            XCTAssertFalse(manager.fileExists(atPath: copy.appendingPathComponent("Box").path), line: line)
            XCTAssertEqual(try manager.subpathsOfDirectory(atPath: here.path).filter { $0.hasSuffix("wiredpart") }, [], line: line)
        }
        var end = try get("/Album", here.path)
        XCTAssertEqual(end.text("state"), "finished", end.text("reason"))
        XCTAssertEqual(end.number("files"), 41)
        XCTAssertEqual(end.number("filesDone"), 41)
        XCTAssertEqual(end.number("skipped"), 1)
        XCTAssertEqual(end.number("done"), end.number("total"))
        XCTAssertEqual(end.text("localPath"), here.appendingPathComponent("Album").path)
        try check("Album")
        // One transfer is told of, not one for each file.
        XCTAssertEqual(Set(program.all(alice, "transfer").map { $0.number("transfer") }).count, 1)

        // Interrupted, then asked for again: what came is not fetched twice.
        let mark = Data("127.0.0.1:\(server.port)\n/Album\nfolder".utf8).sha256().toHexString().prefix(12)
        let working = here.appendingPathComponent("Album.\(mark).wiredpart")
        try manager.createDirectory(at: working, withIntermediateDirectories: true)
        try Data(repeating: 99, count: 39 * 500).write(to: working.appendingPathComponent("photo 39.bin"))
        try Data(repeating: 99, count: 5).write(to: working.appendingPathComponent("photo 38.bin"))
        end = try get("/Album", here.path)
        XCTAssertEqual(end.text("state"), "finished", end.text("reason"))
        XCTAssertEqual(end.text("name"), "Album (2)")
        XCTAssertEqual(try Data(contentsOf: here.appendingPathComponent("Album (2)/photo 39.bin")).first, 99, "kept as it was")
        XCTAssertEqual(try Data(contentsOf: here.appendingPathComponent("Album (2)/photo 38.bin")).first, 38, "another version: fetched again")
        try check("Album (2)")

        XCTAssertEqual(try get("/nowhere", here.path).text("reason"), "file_not_found")
        XCTAssertEqual(try get("/Album", "/nowhere").text("reason"), "folder_missing")
        XCTAssertEqual(try get("/Album/Vide", here.path).text("state"), "finished")

        // Cancelled while it runs, it leaves no file under its final name.
        let before = program.count
        XCTAssertNil(try program.outcome(alice, "transfer.download", ["path": "/Album", "folder": here.path, "whole": true]))
        XCTAssertEqual(try program.outcome(alice, "transfer.download", ["path": "/Album", "folder": here.path, "whole": true]), "already_running")
        let running = try program.wait(alice, "transfer", after: before)
        XCTAssertNil(try program.outcome(alice, "transfer.cancel", ["transfer": running.number("transfer")]))
        try program.wait(alice, "transfer", after: before) { $0.text("state") == "cancelled" }
        XCTAssertFalse(manager.fileExists(atPath: here.appendingPathComponent("Album (3)").path))
    }

    func testBoards() throws {
        let server = try server()
        try server.addAccount("alice", password: "a")
        try server.asAdministrator("wired.board.add_board", [
            "wired.board.board": "News", "wired.board.owner": "admin", "wired.board.owner.read": true, "wired.board.owner.write": true,
            "wired.board.group": "", "wired.board.group.read": true, "wired.board.group.write": true, "wired.board.everyone.read": true, "wired.board.everyone.write": true])
        let program = try program()
        let alice = program.connect(server.port, login: "alice", password: "a", nick: "Alice")
        try program.online(alice)
        XCTAssertEqual(program.all(alice, "boards").count, 0, "nothing is asked before the user opens them")
        XCTAssertNil(try program.outcome(alice, "boards.open"))
        XCTAssertEqual(try program.wait(alice, "boards").list("boards").first { $0["path"] as? String == "News" }?["writable"] as? Bool, true)
        XCTAssertNil(try program.outcome(alice, "thread.create", ["board": "News", "subject": "Hello", "text": "First **post**"]))
        XCTAssertNil(try program.outcome(alice, "board.threads", ["board": "News"]))
        let thread = try program.wait(alice, "threads") { $0.flag("last") && !$0.list("threads").isEmpty }.list("threads")[0]
        XCTAssertEqual(thread["subject"] as? String, "Hello")
        XCTAssertEqual(thread["own"] as? Bool, true)
        let id = try XCTUnwrap(thread["id"] as? String)
        XCTAssertNil(try program.outcome(alice, "thread.reply", ["thread": id, "subject": "Hello", "text": "A reply"]))
        XCTAssertNil(try program.outcome(alice, "thread.open", ["thread": id]))
        XCTAssertEqual(try program.wait(alice, "thread.posts") { $0.flag("last") }.list("posts").map { $0["text"] as? String }, ["First **post**", "A reply"])
        try program.wait(alice, "thread.changed") { $0.text("change") == "replied" }
        XCTAssertEqual(try program.outcome(alice, "thread.open", ["thread": UUID().uuidString]), "thread_not_found")
        XCTAssertEqual(try program.outcome(alice, "thread.open", ["thread": "../../etc"]), "thread_not_found")
        XCTAssertNotNil(try program.outcome(alice, "board.threads", ["board": "Nowhere"]))
    }

    func testFilesAndTransfers() throws {
        let server = try server()
        try server.addAccount("alice", password: "a")
        for index in 0..<600 { try Data("x".utf8).write(to: server.files.appendingPathComponent("file \(index).txt")) }
        let big = Data((0..<6_000_000).map { UInt8(truncatingIfNeeded: $0 &* 31 ^ $0 >> 8) })
        try big.write(to: server.files.appendingPathComponent("big é.bin"))
        let program = try program(), here = try temporaryFolder()
        let alice = program.connect(server.port, login: "alice", password: "a", nick: "Alice")
        try program.online(alice)

        XCTAssertNil(try program.outcome(alice, "files.list", ["path": "/"]))
        let parts = program.all(alice, "files")
        let there = try FileManager.default.contentsOfDirectory(atPath: server.files.path).filter { !$0.hasPrefix(".") }.count
        XCTAssertEqual(parts.map { $0.list("entries").count }.reduce(0, +), there)
        XCTAssertGreaterThan(parts.count, 1)
        XCTAssertEqual(parts.map { $0.flag("first") }, [true] + [Bool](repeating: false, count: parts.count - 1))
        XCTAssertEqual(parts.map { $0.flag("last") }, [Bool](repeating: false, count: parts.count - 1) + [true])
        XCTAssertNotNil(try program.outcome(alice, "files.list", ["path": "/nowhere"]))
        XCTAssertNil(try program.outcome(alice, "files.createFolder", ["path": "/New"]))
        XCTAssertNil(try program.outcome(alice, "files.move", ["path": "/file 0.txt", "to": "/New/moved.txt"]))
        XCTAssertNil(try program.outcome(alice, "files.details", ["path": "/New/moved.txt"]))
        XCTAssertEqual(try program.wait(alice, "files.info").object("entry")["size"] as? Int, 1)
        XCTAssertEqual(try program.outcome(alice, "files.delete", ["path": "/"]), "file_not_found")

        func end(_ after: Int) throws -> Received { try program.wait(alice, "transfer", after: after, timeout: 60) { ["finished", "failed", "cancelled"].contains($0.text("state")) } }
        // Down, twice: the second does not replace the first.
        for name in ["big é.bin", "big é (2).bin"] {
            let before = program.count
            XCTAssertNil(try program.outcome(alice, "transfer.download", ["path": "/big é.bin", "folder": here.path, "size": big.count]))
            let last = try end(before)
            XCTAssertEqual(last.text("state"), "finished", last.text("reason"))
            XCTAssertEqual(last.number("done"), big.count)
            XCTAssertEqual(last.text("localPath"), here.appendingPathComponent(name).path)
            XCTAssertEqual(try Data(contentsOf: here.appendingPathComponent(name)), big)
        }
        // What an interrupted download left is continued.
        let mark = Data("127.0.0.1:\(server.port)\n/big é.bin\n\(big.count)".utf8).sha256().toHexString().prefix(12)
        let partial = here.appendingPathComponent("big é.bin.\(mark).wiredpart")
        try big.prefix(4_000_000).write(to: partial)
        var before = program.count
        XCTAssertNil(try program.outcome(alice, "transfer.download", ["path": "/big é.bin", "folder": here.path, "size": big.count]))
        XCTAssertEqual(try end(before).text("state"), "finished")
        XCTAssertEqual(try program.wait(alice, "transfer", after: before) { $0.text("state") == "running" }.number("done"), 4_000_000)
        XCTAssertEqual(try Data(contentsOf: here.appendingPathComponent("big é (3).bin")), big)
        XCTAssertFalse(FileManager.default.fileExists(atPath: partial.path))

        // Up, and the server has all of it.
        let source = here.appendingPathComponent("sent.bin")
        try big.write(to: source)
        before = program.count
        XCTAssertNil(try program.outcome(alice, "transfer.upload", ["file": source.path, "folder": "/New"]))
        XCTAssertEqual(try end(before).text("state"), "finished", program.all(alice, "transfer").last?.text("reason") ?? "")
        XCTAssertEqual(try Data(contentsOf: server.files.appendingPathComponent("New/sent.bin")), big)

        before = program.count
        XCTAssertNil(try program.outcome(alice, "transfer.upload", ["file": here.path, "folder": "/New"]))
        XCTAssertEqual(try end(before).text("reason"), "cannot_read", "a folder")
        before = program.count
        XCTAssertNil(try program.outcome(alice, "transfer.download", ["path": "/nowhere", "folder": here.path]))
        XCTAssertEqual(try end(before).text("state"), "failed")
        before = program.count
        XCTAssertNil(try program.outcome(alice, "transfer.download", ["path": "/New/moved.txt", "folder": "/nowhere"]))
        XCTAssertEqual(try end(before).text("reason"), "folder_missing")
        XCTAssertEqual(try program.outcome(alice, "transfer.cancel", ["transfer": 1 << 40]), "transfer_not_found")
    }

    /// Those who look after the server get it as a private message.
    func testAReportGoesToThoseWhoLookAfterTheServer() throws {
        let server = try RealServer()
        afterwards(server.remove)
        try server.addAccount("alice", password: "a")
        try server.addAccount("bob", password: "b")
        let bridge = try program()
        let admin = bridge.connect(server.port, login: "admin", password: server.adminPassword, nick: "Paul")
        try bridge.online(admin)
        let alice = bridge.connect(server.port, login: "alice", password: "a", nick: "Alice"), bob = bridge.connect(server.port, login: "bob", password: "b", nick: "Bob")
        try bridge.online(alice)
        try bridge.online(bob)
        XCTAssertEqual(try bridge.wait(alice, "server").json["reports"] as? Bool, true)
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "report.send", ["reason": "harassment", "nick": "Bob", "quote": "You again?\n[picture: me.png]", "comment": "Every day."]))
        let told = try bridge.wait(admin, "conversation.message", after: before)
        let text = String(describing: told.json)
        for part in ["Bob", "You again?", "me.png", "Every day."] { XCTAssertTrue(text.contains(part), "\(part) is not in \(text)") }
        XCTAssertEqual(try bridge.outcome(alice, "report.send", ["reason": "dislike", "nick": "Bob"]), "invalid_command")
        XCTAssertEqual(try bridge.outcome(alice, "report.send", ["reason": "spam", "nick": "Bob", "thread": "not one"]), "thread_not_found")
        XCTAssertEqual(try bridge.outcome(alice, "report.send", ["reason": "spam", "nick": "Bob", "thread": UUID().uuidString]), "thread_not_found")
    }

    func testCancellingATransferAndClosingDuringOthers() throws {
        let server = try server()
        try server.addAccount("alice", password: "a")
        let file = server.files.appendingPathComponent("large.bin")
        FileManager.default.createFile(atPath: file.path, contents: nil)
        let handle = try FileHandle(forWritingTo: file)
        try handle.truncate(atOffset: 3_000_000_000)
        try handle.close()
        for index in 0..<5 { try FileManager.default.linkItem(at: file, to: server.files.appendingPathComponent("large \(index).bin")) }
        let program = try program(), here = try temporaryFolder()
        let alice = program.connect(server.port, login: "alice", password: "a", nick: "Alice")
        try program.online(alice)
        for index in 0..<5 { XCTAssertNil(try program.outcome(alice, "transfer.download", ["path": "/large \(index).bin", "folder": here.path])) }
        XCTAssertEqual(try program.outcome(alice, "transfer.download", ["path": "/large 0.bin", "folder": here.path]), "already_running")
        let running = try program.wait(alice, "transfer") { $0.text("state") == "running" && $0.number("done") > 0 }
        XCTAssertNil(try program.outcome(alice, "transfer.cancel", ["transfer": running.number("transfer")]))
        let end = try program.wait(alice, "transfer") { $0.text("state") == "cancelled" }
        XCTAssertEqual(end.number("transfer"), running.number("transfer"))
        XCTAssertTrue(FileManager.default.fileExists(atPath: end.text("localPath")), "what came is kept, to go on later")
        // The chat goes on meanwhile.
        XCTAssertNil(try program.outcome(alice, "chat.say", ["chat": 1, "text": "still here"], timeout: 5))
        let start = Date()
        program.close()
        XCTAssertLessThan(Date().timeIntervalSince(start), 1)
    }

    func testAFrozenServerIsLeftAndFoundAgain() throws {
        let server = try server()
        let program = try program()
        let session = program.connect(server.port, tuning: ["pingAfter": 0.3, "silenceTimeout": 1, "connectTimeout": 1, "firstRetry": 0.2, "lastRetry": 0.2])
        try program.online(session)
        server.freeze(true)
        XCTAssertEqual(try program.state(session, "waiting").text("reason"), "silent")
        _ = try program.wait(session, "connection") { $0.text("reason") == "timeout" }
        let before = program.count
        server.freeze(false)
        try program.online(session, after: before)
    }

    func testManyConnectionsLeaveNothingBehind() throws {
        let server = try server()
        let program = try program()
        program.keepsEvents = false
        func cycle(_ count: Int) {
            for _ in 0..<count {
                let seen = DispatchSemaphore(value: 0)
                program.onEvent = { if $0.name == "chat.people" { seen.signal() } }
                let session = program.connect(server.port)
                XCTAssertEqual(seen.wait(timeout: .now() + 10), .success)
                wired_session_close(session)
            }
            XCTAssertTrue(eventually { bridgeCounts().connections == 0 })
        }
        func descriptors() -> Int { (0..<1_024).filter { fcntl($0, F_GETFD) != -1 }.count }
        cycle(20)
        let before = descriptors()
        cycle(100)
        XCTAssertLessThanOrEqual(descriptors(), before + 2)
    }
}
