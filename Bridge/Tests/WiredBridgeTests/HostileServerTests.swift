import CWiredBridge
import Foundation
import SocketSwift
@testable import WiredBridge
import WiredSwift
import XCTest

final class HostileServerTests: BridgeTestCase {
    private func fake(_ identity: ServerIdentityProvider? = nil, _ serve: @escaping (FakeServer.Peer, Int) throws -> Void) throws -> FakeServer {
        let server = try FakeServer(identity: identity, serve)
        afterwards(server.stop)
        return server
    }

    // MARK: Silent, gone, or something else

    func testAServerThatAcceptsAndSaysNothing() throws {
        let hold = DispatchSemaphore(value: 0)
        let server = try FakeServer(raw: { _, _ in hold.wait() })
        afterwards { for _ in 0..<50 { hold.signal() }; server.stop() }
        let program = try program()
        let session = program.connect(server.port, tuning: ["connectTimeout": 0.6, "firstRetry": 0.1, "lastRetry": 0.1])
        XCTAssertEqual(try program.state(session, "waiting").text("reason"), "timeout")
        // Given up in the middle of the next try: at once for the program.
        _ = try program.state(session, "connecting", after: program.count)
        let start = Date()
        program.close()
        XCTAssertLessThan(Date().timeIntervalSince(start), 0.5)
    }

    func testWhatAnswersIsNotAWiredServer() throws {
        let answers: [[UInt8]] = [
            Array("HTTP/1.1 400 Bad Request\r\n\r\n".utf8), [0, 0, 0, 0], [0xFF, 0xFF, 0xFF, 0xFF] + [UInt8](repeating: 0x41, count: 64),
            [0, 0, 0, 4, 0, 0, 0, 0], [0, 0, 0, 12, 0, 0, 0x07, 0xD1, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]
        ]
        let server = try FakeServer(raw: { socket, number in
            let answer = answers[(number - 1) % answers.count]
            _ = try? answer.withUnsafeBytes { try socket.write($0.baseAddress!, size: $0.count) }
            usleep(100_000)
        })
        afterwards(server.stop)
        let program = try program()
        let session = program.connect(server.port, tuning: ["connectTimeout": 3, "firstRetry": 0.05, "lastRetry": 0.05])
        XCTAssertTrue(eventually(40) { server.connectionCount > answers.count })
        XCTAssertEqual(program.all(session, "connection").filter { $0.text("state") == "online" }.count, 0)
        XCTAssertGreaterThanOrEqual(program.all(session, "connection").filter { $0.text("state") == "waiting" }.count, answers.count)
    }

    func testNobodyListens() throws {
        let port = try freePort()
        let program = try program()
        let once = program.connect(port, reconnect: false)
        XCTAssertEqual(try program.state(once, "stopped").text("reason"), "refused_by_host")
        let again = program.connect(port)
        XCTAssertEqual(try program.wait(again, "connection") { $0.number("attempt") == 3 && $0.text("state") == "waiting" }.text("reason"), "refused_by_host")
    }

    func testAServerThatFreezesOnceConnected() throws {
        let server = try fake { peer, number in
            try peer.login()
            try peer.welcome()
            // Answers nothing any more, not even the pings.
            if number == 1 { usleep(5_000_000) } else { while true { peer.write("wired.ping", transaction: try peer.read().uint32(forField: "wired.transaction")) } }
        }
        let program = try program()
        let session = program.connect(server.port, tuning: ["pingAfter": 0.2, "silenceTimeout": 0.8, "firstRetry": 0.1, "lastRetry": 0.1])
        try program.online(session)
        XCTAssertEqual(try program.state(session, "waiting").text("reason"), "silent")
        try program.online(session, after: program.count - 1)
        // One that answers the pings is kept, however quiet it is.
        let count = program.count
        usleep(1_500_000)
        XCTAssertFalse(program.events[count...].contains { $0.name == "connection" && $0.text("state") == "waiting" })
    }

    func testAskingWhetherTheServerIsStillThere() throws {
        let server = try fake { peer, number in
            try peer.login()
            try peer.welcome()
            while number == 1 {
                let message = try peer.read()
                if message.name == "wired.send_ping" { break }
                peer.write("wired.okay", transaction: message.uint32(forField: "wired.transaction"))
            }
            usleep(4_000_000)
        }
        let program = try program()
        let session = program.connect(server.port, tuning: ["pingAfter": 30, "silenceTimeout": 1, "firstRetry": 30, "lastRetry": 30])
        try program.online(session)
        XCTAssertEqual(try program.outcome(session, "connection.verify"), "not_connected")
        XCTAssertEqual(try program.state(session, "waiting").text("reason"), "silent")
        // The network is back: no need to wait for the thirty seconds.
        XCTAssertNil(try program.outcome(session, "connection.retry"))
        _ = try program.wait(session, "connection", after: program.count - 3, timeout: 5) { $0.text("state") == "online" }
    }

    func testAServerThatClosesWhileThePasswordIsChecked() throws {
        let folder = try temporaryFolder()
        let identity = try FakeIdentity(strict: true, folder: folder)
        // Reads the password of the account, and says that it is not that one.
        let server = try fake(identity) { _, _ in }
        let program = try program()
        let session = program.connect(server.port, password: "not the empty one")
        XCTAssertEqual(try program.state(session, "stopped").text("reason"), "credentials_suspected")
        usleep(600_000)
        XCTAssertEqual(server.connectionCount, 1, "a wrong password is not given again and again")
    }

    func testARefusedLoginIsNotTriedAgain() throws {
        for (reply, reason) in [("wired.banned", "banned"), ("wired.error", "login_refused")] {
            let server = try fake { peer, _ in
                while true {
                    let message = try peer.read()
                    let transaction = message.uint32(forField: "wired.transaction")
                    guard message.name == "wired.send_login" else {
                        peer.write("wired.okay", transaction: transaction)
                        continue
                    }
                    peer.write(reply, reply == "wired.error" ? ["wired.error": UInt32(4), "wired.error.string": "no"] : [:], transaction: transaction)
                    // Says nothing more, and keeps the connection open.
                    usleep(3_000_000)
                    return
                }
            }
            let program = try program()
            let start = Date()
            let session = program.connect(server.port)
            XCTAssertEqual(try program.state(session, "stopped").text("reason"), reason)
            XCTAssertLessThan(Date().timeIntervalSince(start), 2.5)
            usleep(300_000)
            XCTAssertEqual(server.connectionCount, 1)
        }
    }

    // MARK: Identity

    func testAChangedIdentityIsPutToTheUser() throws {
        let folder = try temporaryFolder()
        let first = try FakeIdentity(strict: false, folder: folder.appendingPathComponent("1"))
        let second = try FakeIdentity(strict: false, folder: folder.appendingPathComponent("2"))
        let third = try FakeIdentity(strict: false, folder: folder.appendingPathComponent("3"))
        let port = try freePort()
        var server = try PortServer(port, first)
        afterwards { server.stop() }
        let program = try program()
        let session = program.connect(port)
        XCTAssertEqual(try program.wait(session, "trust.recorded").text("fingerprint"), first.fingerprint)
        try program.online(session)

        // Another identity: the connection stops there, and nothing is recorded.
        server.stop()
        server = try PortServer(port, second)
        let question = try program.wait(session, "trust.question")
        XCTAssertTrue(question.flag("canAccept"))
        XCTAssertEqual(question.text("reason"), "identity_changed")
        XCTAssertEqual(question.text("recorded"), first.fingerprint)
        XCTAssertEqual(question.text("shown"), second.fingerprint)
        XCTAssertNotEqual(question.text("recordedPostQuantum"), question.text("shownPostQuantum"))
        usleep(500_000)
        XCTAssertEqual(program.all(session, "trust.question").count, 1, "one question, not one per try")
        XCTAssertEqual(try program.outcome(session, "trust.answer", ["question": "another", "accept": true]), "no_such_question")

        // While the user thinks, yet another one: accepting the second does not accept the third.
        server.stop()
        server = try PortServer(port, third)
        XCTAssertNil(try program.outcome(session, "trust.answer", ["question": question.text("question"), "accept": true]))
        let other = try program.wait(session, "trust.question") { $0.text("question") != question.text("question") }
        XCTAssertEqual(other.text("shown"), third.fingerprint)
        XCTAssertEqual(other.text("recorded"), first.fingerprint)

        let before = program.count
        XCTAssertNil(try program.outcome(session, "trust.answer", ["question": other.text("question"), "accept": true]))
        try program.online(session, after: before)
        XCTAssertEqual(try program.wait(session, "trust.recorded", after: before).text("fingerprint"), third.fingerprint)

        // It is remembered by the next start, which has no question to ask.
        program.close()
        let next = try self.program(folder: program.folder)
        let again = next.connect(port)
        try next.online(again)
        XCTAssertEqual(next.all(again, "trust.question").count + next.all(again, "trust.recorded").count, 0)
    }

    func testRefusingAnIdentityStopsThere() throws {
        let folder = try temporaryFolder()
        let port = try freePort()
        var server = try PortServer(port, try FakeIdentity(strict: false, folder: folder.appendingPathComponent("1")))
        afterwards { server.stop() }
        let program = try program()
        let session = program.connect(port)
        try program.online(session)
        server.stop()
        server = try PortServer(port, try FakeIdentity(strict: false, folder: folder.appendingPathComponent("2")))
        let question = try program.wait(session, "trust.question")
        XCTAssertNil(try program.outcome(session, "trust.answer", ["question": question.text("question"), "accept": false]))
        XCTAssertEqual(try program.state(session, "stopped").text("reason"), "identity_refused")
        let before = program.count
        XCTAssertNil(try program.outcome(session, "connection.retry"))
        XCTAssertEqual(try program.wait(session, "trust.question", after: before).text("shown"), question.text("shown"), "asked again when the user tries again")
    }

    func testAStrictServerOrOneWithoutIdentityIsNeverAcceptedByAnAnswer() throws {
        let folder = try temporaryFolder()
        for (index, next) in [try FakeIdentity(strict: true, folder: folder.appendingPathComponent("a")), nil].enumerated() {
            let port = try freePort()
            var server = try PortServer(port, try FakeIdentity(strict: true, folder: folder.appendingPathComponent("known\(index)")))
            afterwards { server.stop() }
            let program = try program()
            let session = program.connect(port)
            try program.online(session)
            server.stop()
            server = try PortServer(port, next)
            let question = try program.wait(session, "trust.question")
            XCTAssertFalse(question.flag("canAccept"))
            XCTAssertEqual(question.text("reason"), index == 0 ? "identity_strict" : "identity_missing")
            XCTAssertEqual(try program.outcome(session, "trust.answer", ["question": question.text("question"), "accept": true]), "not_acceptable")
            // Only by asking to forget the server, which is another gesture.
            let before = program.count
            XCTAssertNil(try program.outcome(session, "trust.forget"))
            XCTAssertNil(try program.outcome(session, "connection.retry"))
            try program.online(session, after: before)
        }
    }

    func testAPostQuantumIdentityThatDisappearsIsNoticed() throws {
        let folder = try temporaryFolder()
        let port = try freePort()
        var server = try PortServer(port, try FakeIdentity(strict: false, folder: folder))
        afterwards { server.stop() }
        let program = try program()
        let session = program.connect(port)
        try program.online(session)
        server.stop()
        // The same classical identity, as whoever could forge the older kind of signature would show.
        server = try PortServer(port, try FakeIdentity(strict: false, postQuantum: false, folder: folder))
        let question = try program.wait(session, "trust.question")
        XCTAssertFalse(question.flag("canAccept"))
        XCTAssertEqual(question.text("reason"), "identity_missing")
        XCTAssertEqual(question.text("recorded"), question.text("shown"))
    }

    func testAnUnreadableFileOfIdentitiesAcceptsNobody() throws {
        let folder = try temporaryFolder()
        try Data("damaged".utf8).write(to: folder.appendingPathComponent("known-servers.json"))
        let server = try fake(try FakeIdentity(strict: false, folder: folder.appendingPathComponent("id"))) { _, _ in }
        let program = try program(folder: folder)
        let session = program.connect(server.port)
        XCTAssertEqual(try program.state(session, "stopped").text("reason"), "identities_unreadable")
        XCTAssertEqual(try program.outcome(session, "trust.forget"), "not_saved")
        XCTAssertEqual(try String(contentsOf: folder.appendingPathComponent("known-servers.json"), encoding: .utf8), "damaged")
    }

    // MARK: What it says

    func testHugeAndMalformedFields() throws {
        let long = String(repeating: "é\u{202E}\u{7}", count: 400_000)
        let server = try fake { peer, _ in
            try peer.login(serverName: long, info: ["wired.info.description": long, "wired.info.banner": Data(count: 3_000_000), "wired.info.start_time": Date(timeIntervalSince1970: 1e300)])
            try peer.welcome(people: [(id: 5, nick: long)], chat: long)
            // Of nobody, in no chat, without what they should hold.
            for name in ["wired.chat.say", "wired.chat.me", "wired.chat.user_join", "wired.chat.user_leave", "wired.chat.user_status", "wired.chat.user_icon",
                         "wired.chat.user_kick", "wired.chat.user_ban", "wired.chat.user_disconnect", "wired.chat.topic", "wired.chat.typing", "wired.user.offline_list", "wired.user.offline_list.done", "wired.chat.public_chat_created", "wired.chat.public_chat_deleted",
                         "wired.message.message", "wired.message.broadcast", "wired.message.offline_message", "wired.board.thread_added", "wired.board.thread_changed",
                         "wired.board.thread_deleted", "wired.board.board_added", "wired.file.file_list", "wired.okay", "wired.error", "wired.login", "wired.user.info",
                         "wired.transfer.download", "wired.chat.chat_list.done", "wired.ping", "wired.send_ping"] {
                peer.write(name)
                peer.write(name, ["wired.chat.id": UInt32.max, "wired.user.id": UInt32.max], transaction: .max)
            }
            peer.write("wired.chat.topic", ["wired.chat.id": UInt32(1), "wired.user.nick": long, "wired.chat.topic.topic": long, "wired.chat.topic.time": Date(timeIntervalSince1970: .infinity)])
            peer.write("wired.chat.say", ["wired.chat.id": UInt32(1), "wired.user.id": UInt32(5), "wired.chat.say": long,
                                          "wired.attachment.descriptors": [String](repeating: "{\"id\":\"\(UUID().uuidString)\",\"name\":\"a\\u202eb\",\"size\":18446744073709551615}", count: 1_000) + ["{", long]])
            peer.write("wired.chat.user_icon", ["wired.chat.id": UInt32(1), "wired.user.id": UInt32(5), "wired.user.icon": Data(count: 2_000_000)])
            peer.write("wired.message.message", ["wired.user.id": UInt32(5), "wired.message.message": long])
            while true {
                let message = try peer.read()
                if message.name == "wired.user.get_info" {
                    peer.write("wired.user.info", ["wired.user.id": UInt32(5), "wired.user.login": long], transaction: message.uint32(forField: "wired.transaction"))
                }
            }
        }
        let program = try program()
        let session = program.connect(server.port)
        try program.online(session)
        XCTAssertLessThanOrEqual(program.all(session, "server")[0].text("name").utf8.count, Bounds.name)
        XCTAssertNil(program.all(session, "server")[0].json["banner"], "too large to be one")
        let said = try program.wait(session, "chat.message") { $0.object("person")["id"] as? Int == 5 }
        XCTAssertLessThanOrEqual(said.text("text").utf8.count, Bounds.text)
        XCTAssertFalse(said.text("text").contains("\u{7}"))
        XCTAssertEqual(said.list("attachments").count, Bounds.attachments)
        XCTAssertEqual(said.list("attachments").first?["name"] as? String, "ab")
        let message = try program.wait(session, "conversation.message")
        XCTAssertLessThanOrEqual(message.text("text").utf8.count, Bounds.text)
        XCTAssertEqual(program.all(session, "connection").filter { $0.text("state") == "waiting" }.count, 0, "still connected")
    }

    func testAMessageLargerThanAllowedEndsTheConnection() throws {
        let server = try fake { peer, number in
            try peer.login()
            try peer.welcome()
            if number == 1 { peer.write("wired.chat.say", ["wired.chat.id": UInt32(1), "wired.user.id": UInt32(5), "wired.chat.say": String(repeating: "x", count: 40_000_000)]) }
            usleep(3_000_000)
        }
        let program = try program()
        let session = program.connect(server.port)
        try program.online(session)
        XCTAssertEqual(try program.state(session, "waiting", timeout: 30).text("reason"), "lost")
        XCTAssertEqual(program.all(session, "chat.message").count, 0)
    }

    /// Fast server, slow program: everything arrives in order, and the memory does not grow.
    func testManyEventsForASlowProgram() throws {
        let total = 30_000
        // Not one that compresses: thousands would fit in the buffers of the network.
        let text = Data((0..<1_500).map { _ in UInt8.random(in: 0...255) }).base64EncodedString()
        let sent = NSLock()
        var written = 0
        let server = try fake { peer, _ in
            try peer.login()
            try peer.welcome()
            for index in 0..<total {
                peer.write("wired.chat.say", ["wired.chat.id": UInt32(1), "wired.user.id": UInt32(5), "wired.chat.say": "\(index) \(text)"])
                sent.withLock { written = index + 1 }
            }
            usleep(10_000_000)
        }
        let program = try program()
        program.keepsEvents = false
        var next = 0, isInOrder = true
        let half = DispatchSemaphore(value: 0), done = DispatchSemaphore(value: 0), goOn = DispatchSemaphore(value: 0)
        program.onEvent = { event in
            guard event.name == "chat.message" else { return }
            if Int(event.text("text").prefix { $0 != " " }) != next { isInOrder = false }
            next += 1
            if next == 100 { half.signal(); goOn.wait() }
            if next == total { done.signal() }
        }
        _ = program.connect(server.port, tuning: ["pingAfter": 60, "silenceTimeout": 120])
        half.wait()
        usleep(1_500_000)
        let ahead = sent.withLock { written }
        // What the system and the bridge hold: 256 messages, and the buffers of the network.
        XCTAssertLessThan(ahead, 3_000, "the server was let send \(ahead) messages to a program that had read 100")
        let memory = residentMemory()
        goOn.signal()
        XCTAssertEqual(done.wait(timeout: .now() + 90), .success)
        XCTAssertTrue(isInOrder)
        XCTAssertLessThan(residentMemory() - memory, 60 * 1024 * 1024)
        print("events: the server was \(ahead) messages ahead while the program was busy; memory \(memory >> 20) MB then \(residentMemory() >> 20) MB")
    }

    func testAnswersThatNeverCome() throws {
        let server = try fake { peer, _ in
            try peer.login()
            try peer.welcome()
            usleep(8_000_000)
        }
        let program = try program()
        let session = program.connect(server.port, tuning: ["pingAfter": 60, "silenceTimeout": 120])
        try program.online(session)
        let folder = [UInt8](#"{"path":"/"}"#.utf8)
        func send() -> Int32 { wired_session_send(session, "files.list", folder, folder.count, nil) }
        var busy = 0
        for _ in 0..<(Bounds.requests + 50) where send() == WIRED_BUSY { busy += 1 }
        XCTAssertGreaterThan(busy, 0)
        XCTAssertLessThan(busy, 200)
        // The end of the connection answers all of them, and there is room again.
        server.stop()
        XCTAssertTrue(eventually { program.all(session, "request.failed").filter { $0.text("code") == "not_connected" }.count >= Bounds.requests - 200 })
        XCTAssertEqual(try program.outcome(session, "boards.open"), "not_connected")
    }

    // MARK: What it sends as files

    private func download(_ path: String, _ serve: @escaping (FakeServer.Peer, _ offset: UInt64, _ transaction: UInt32?) throws -> Void) throws -> (Received, URL) {
        let folder = try temporaryFolder().appendingPathComponent("inside")
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let server = try fake { peer, number in
            try peer.login()
            if number == 1 {
                try peer.welcome()
                usleep(20_000_000)
                return
            }
            while true {
                let message = try peer.read()
                if message.name == "wired.transfer.download_file" {
                    try serve(peer, message.uint64(forField: "wired.transfer.data_offset") ?? 0, message.uint32(forField: "wired.transaction"))
                    usleep(500_000)
                    return
                }
            }
        }
        let program = try program()
        let session = program.connect(server.port)
        try program.online(session)
        XCTAssertNil(try program.outcome(session, "transfer.download", ["path": path, "folder": folder.path]))
        return (try program.wait(session, "transfer") { ["finished", "failed", "cancelled"].contains($0.text("state")) }, folder)
    }

    private func announce(_ peer: FakeServer.Peer, _ size: UInt64, _ transaction: UInt32?) {
        peer.write("wired.transfer.download", ["wired.file.path": "x", "wired.transfer.data": size, "wired.transfer.rsrc": UInt64(0),
                                               "wired.transfer.finderinfo": Data()], transaction: transaction)
    }

    func testAFileNameCannotLeaveTheFolder() throws {
        for path in ["/..", "/a/../..", "/\u{202E}gpj.exe", "/a\u{1}b"] {
            let (end, folder) = try download(path) { peer, _, transaction in
                self.announce(peer, 4, transaction)
                try peer.socket.writeOOB(data: Data("evil".utf8))
            }
            XCTAssertEqual(end.text("state"), "finished", path)
            XCTAssertEqual(try FileManager.default.contentsOfDirectory(atPath: folder.path).count, 1)
            XCTAssertEqual(try FileManager.default.contentsOfDirectory(atPath: folder.deletingLastPathComponent().path), ["inside"])
            XCTAssertFalse(end.text("localPath").unicodeScalars.contains("\u{202E}"))
        }
    }

    func testSizesThatDoNotHold() throws {
        var (end, folder) = try download("/big") { peer, _, transaction in self.announce(peer, .max, transaction) }
        XCTAssertEqual(end.text("reason"), "invalid_answer")
        (end, folder) = try download("/huge") { peer, _, transaction in self.announce(peer, UInt64(Int64.max) - 1, transaction) }
        XCTAssertEqual(end.text("reason"), "disk_full")
        XCTAssertEqual(try FileManager.default.contentsOfDirectory(atPath: folder.path), [])

        // More than announced: the rest is not written.
        (end, folder) = try download("/more") { peer, _, transaction in
            self.announce(peer, 3, transaction)
            try peer.socket.writeOOB(data: Data("abcdef".utf8))
        }
        XCTAssertEqual(end.text("state"), "finished")
        XCTAssertEqual(try String(contentsOf: folder.appendingPathComponent("more"), encoding: .utf8), "abc")

        // Less than announced: the file does not take its name.
        (end, folder) = try download("/less") { peer, _, transaction in
            self.announce(peer, 100, transaction)
            try peer.socket.writeOOB(data: Data("abc".utf8))
            peer.socket.disconnect()
        }
        XCTAssertEqual(end.text("state"), "failed")
        XCTAssertEqual(end.text("reason"), "interrupted")
        XCTAssertFalse(FileManager.default.fileExists(atPath: folder.appendingPathComponent("less").path))
    }

    func testAServerWithoutTheRightIdentityGetsNoTransfer() throws {
        let folder = try temporaryFolder()
        let port = try freePort()
        var server = try PortServer(port, try FakeIdentity(strict: false, folder: folder.appendingPathComponent("1")), keepsFirst: true)
        afterwards { server.stop() }
        let program = try program()
        let session = program.connect(port)
        try program.online(session)
        // The session goes on with the first; new connections reach another.
        server.stopListening()
        let impostor = try PortServer(port, try FakeIdentity(strict: false, folder: folder.appendingPathComponent("2")))
        afterwards(impostor.stop)
        XCTAssertNil(try program.outcome(session, "transfer.download", ["path": "/a", "folder": folder.path]))
        let end = try program.wait(session, "transfer") { $0.text("state") == "failed" }
        XCTAssertEqual(end.text("reason"), "not_connected")
        XCTAssertEqual(impostor.logins, 0)
        _ = server
    }

    /// Attachments: a server that gives another file, or one without end.
    func testAttachmentsThatAreNotWhatWasSaid() throws {
        let id = UUID().uuidString
        let mode = NSLock()
        var endless = false
        let server = try fake { peer, _ in
            try peer.login()
            try peer.welcome()
            while true {
                let message = try peer.read()
                let transaction = message.uint32(forField: "wired.transaction")
                guard message.name == "wired.attachment.get_data" else { peer.write("wired.okay", transaction: transaction); continue }
                let isEndless = mode.withLock { endless }
                peer.write("wired.attachment.data", ["wired.attachment.id": id, "wired.attachment.offset": UInt64(0),
                                                     "wired.attachment.data": isEndless ? Data(count: 900_000) : Data("evil".utf8), "wired.attachment.complete": !isEndless], transaction: transaction)
            }
        }
        let program = try program(), folder = try temporaryFolder()
        let session = program.connect(server.port)
        try program.online(session)
        let wanted = Data("good".utf8).sha256().toHexString()
        XCTAssertEqual(try program.outcome(session, "attachment.save", ["attachment": id, "name": "a.txt", "folder": folder.path, "sha256": wanted]), "invalid_answer")
        XCTAssertEqual(try FileManager.default.contentsOfDirectory(atPath: folder.path), [])
        // The name leaves neither the folder nor the reader in doubt.
        XCTAssertNil(try program.outcome(session, "attachment.save", ["attachment": id, "name": "../../\u{202E}gpj.exe", "folder": folder.path, "sha256": Data("evil".utf8).sha256().toHexString()]))
        XCTAssertEqual(URL(fileURLWithPath: try program.wait(session, "attachment.saved").text("path")).deletingLastPathComponent().path, folder.path)
        mode.withLock { endless = true }
        XCTAssertEqual(try program.outcome(session, "attachment.show", ["attachment": id, "whole": true]), "invalid_answer")
        XCTAssertEqual(try program.outcome(session, "attachment.show", ["attachment": "../x", "whole": true]), "file_not_found")
    }

    private func residentMemory() -> Int {
        var info = mach_task_basic_info()
        var count = mach_msg_type_number_t(MemoryLayout<mach_task_basic_info>.size / MemoryLayout<natural_t>.size)
        _ = withUnsafeMutablePointer(to: &info) {
            $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) { task_info(mach_task_self_, task_flavor_t(MACH_TASK_BASIC_INFO), $0, &count) }
        }
        return Int(info.resident_size)
    }
}

/// A polite server on a port chosen beforehand, to put another in its place.
final class PortServer {
    private let listener: Socket
    private let lock = NSLock()
    private var peers: [P7Socket] = []
    private var isStopped = false
    private(set) var logins = 0

    private final class Accounts: SocketPasswordDelegate {
        func passwordForUsername(username: String) -> String? { "".sha256() }
        func passwordSaltForUsername(username: String) -> String? { nil }
        func isLegacyUser(username: String) -> Bool { false }
    }
    private let accounts = Accounts()

    init(_ port: Int, _ identity: ServerIdentityProvider?, keepsFirst: Bool = false) throws {
        listener = try Socket.tcpListening(port: Port(port), address: "127.0.0.1")
        Thread { [self, listener] in
            while let native = try? listener.accept() {
                guard !lock.withLock({ isStopped }) else { native.close(); return }
                Thread { [self] in
                    let socket = P7Socket(socket: native, spec: P7Spec(withPath: Paths.specification.path))
                    lock.withLock { peers.append(socket) }
                    socket.passwordProvider = accounts
                    socket.identityProvider = identity
                    defer { socket.disconnect() }
                    guard (try? socket.accept(compression: .ALL, cipher: .SECURE_ONLY, checksum: .SECURE_ONLY)) != nil else { return }
                    let peer = FakeServer.Peer(socket: socket, spec: socket.spec)
                    guard (try? peer.login()) != nil else { return }
                    lock.withLock { logins += 1 }
                    try? peer.welcome()
                    while let message = try? peer.read() { peer.write("wired.okay", transaction: message.uint32(forField: "wired.transaction")) }
                }.start()
            }
        }.start()
    }

    func stopListening() {
        lock.withLock { isStopped = true }
        // Wakes the thread that waits for the next connection.
        if let port = try? listener.port(), let socket = try? Socket(.inet) { try? socket.connect(port: port, address: "127.0.0.1"); socket.close() }
        listener.close()
    }

    func stop() {
        stopListening()
        lock.lock(); let open = peers; peers = []; lock.unlock()
        open.forEach { $0.disconnect() }
    }
}
