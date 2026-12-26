import CWiredBridge
import Foundation
@testable import WiredBridge
import WiredSwift
import XCTest

/// What names the user, what completes a nickname, and the searches in the files.
final class NamingTests: BridgeTestCase {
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
        alice = bridge.connect(made.port, login: "alice", password: "a", nick: "Jean")
        bob = bridge.connect(made.port, login: "bob", password: "b", nick: "Bob")
        try bridge.online(alice)
        try bridge.online(bob)
    }

    // MARK: The questions

    private func ask(_ question: String, _ json: [String: Any]) throws -> [String: Any] {
        final class Kept { var data = Data(), calls = 0 }
        let kept = Kept(), asked = [UInt8](try JSONSerialization.data(withJSONObject: json))
        let result = wired_ask(question, asked, asked.count, { context, bytes, length in
            let kept = Unmanaged<Kept>.fromOpaque(context!).takeUnretainedValue()
            kept.data = Data(bytes: bytes!, count: length)
            kept.calls += 1
        }, Unmanaged.passUnretained(kept).toOpaque())
        XCTAssertEqual(result, WIRED_OK, question)
        XCTAssertEqual(kept.calls, 1)
        return try XCTUnwrap(JSONSerialization.jsonObject(with: kept.data) as? [String: Any])
    }

    private func number(_ json: [String: Any], _ key: String) -> Int { (json[key] as? NSNumber)?.intValue ?? -1 }

    /// The table that every client reads, through the C interface: the places in UTF-16 are those of the text.
    func testTheTableOfMentions() throws {
        let root = Paths.specification.deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        let table = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: root.appendingPathComponent("Tests/WiredSwiftTests/Fixtures/mentions.json"))) as? [String: Any])
        let mentions = try XCTUnwrap(table["mentions"] as? [[String: Any]]), completions = try XCTUnwrap(table["completions"] as? [[String: Any]])
        XCTAssertGreaterThan(mentions.count, 30)
        for line in mentions {
            let text = line["text"] as! String
            let answer = try ask("mentions.find", ["text": text, "nick": line["nick"]!, "others": line["others"] ?? []])
            let found = (answer["places"] as! [[String: Any]]).map { (text as NSString).substring(with: NSRange(location: number($0, "start"), length: number($0, "length"))) }
            XCTAssertEqual(found, line["found"] as? [String], "\(line["nick"]!) in \(text)")
        }
        XCTAssertGreaterThan(completions.count, 15)
        for line in completions {
            let typed = line["typed"] as! NSString, bar = typed.range(of: "|").location, text = typed.replacingOccurrences(of: "|", with: "")
            let expected = line["found"] as? [String] ?? []
            var question: [String: Any] = ["text": text, "cursor": bar, "nicks": line["nicks"]!, "asked": line["asked"] ?? false]
            XCTAssertEqual(try ask("mentions.complete", question)["nicks"] as? [String], expected, typed as String)
            guard let result = line["result"] as? String else { continue }
            question["chosen"] = expected[0]
            let answer = try ask("mentions.complete", question)
            XCTAssertEqual((answer["text"] as! NSString).replacingCharacters(in: NSRange(location: number(answer, "cursor"), length: 0), with: "|"), result, typed as String)
        }
    }

    func testQuestionsThatAreNotOnes() {
        var calls = 0
        func ask(_ name: String?, _ json: String, length: Int? = nil, answers: Bool = true) -> Int32 {
            let bytes = [UInt8](json.utf8)
            return withUnsafeMutablePointer(to: &calls) { calls in
                wired_ask(name, bytes, length ?? bytes.count, answers ? { context, _, _ in context!.assumingMemoryBound(to: Int.self).pointee += 1 } : nil, calls)
            }
        }
        let good = #"{"text":"a","nick":"b"}"#
        XCTAssertEqual(ask("mentions.find", good), WIRED_OK)
        XCTAssertEqual(ask(nil, good), WIRED_INVALID_ARGUMENT)
        XCTAssertEqual(ask("mentions.find", good, answers: false), WIRED_INVALID_ARGUMENT)
        XCTAssertEqual(ask("mentions.find", good, length: -1), WIRED_INVALID_ARGUMENT)
        XCTAssertEqual(ask("mentions.find", good, length: 1 << 40), WIRED_INVALID_ARGUMENT)
        XCTAssertEqual(ask("from.the.future", good), WIRED_UNKNOWN_COMMAND)
        for wrong in ["", "{", "[]", "{}", #"{"text":1,"nick":"b"}"#] { XCTAssertEqual(ask("mentions.find", wrong), WIRED_INVALID_JSON, wrong) }
        // A place beyond the text, or in the middle of a sign made of two, completes nothing.
        for cursor in [3, 9, 4_000_000_000] { XCTAssertEqual(ask("mentions.complete", #"{"text":"@🔥","cursor":\#(cursor),"nicks":["🔥"],"asked":true}"#), WIRED_OK) }
        XCTAssertEqual(ask("mentions.complete", #"{"text":"@🔥","cursor":2,"nicks":["🔥"],"asked":true}"#), WIRED_OK)
        XCTAssertEqual(calls, 5)
    }

    // MARK: With a server

    func testBeingNamedInAChat() throws {
        try begin()
        func says(_ text: String, from session: UInt64? = nil, action: Bool = false) throws -> Bool {
            let before = bridge.count
            XCTAssertNil(try bridge.outcome(session ?? bob, action ? "chat.me" : "chat.say", ["chat": 1, "text": text]))
            return try bridge.wait(alice, "chat.message", after: before) { $0.text("text") == text }.flag("mention")
        }
        XCTAssertTrue(try says("Jean, tu viens ?"))
        XCTAssertTrue(try says("merci @jean"))
        XCTAssertTrue(try says("cherche Jean", action: true))
        XCTAssertFalse(try says("les jeans de Jeanne"))
        XCTAssertFalse(try says("Jean, c'est moi", from: alice), "one's own words")
        XCTAssertNil(bridge.all(bob, "chat.message").first { $0.text("text") == "Jean, tu viens ?" }?.json["mention"], "nothing for the others")
        // Someone comes whose name begins with it.
        let paul = bridge.connect(server.port, nick: "Jean Paul")
        try bridge.online(paul)
        try bridge.wait(alice, "chat.person") { $0.object("person")["nick"] as? String == "Jean Paul" }
        XCTAssertFalse(try says("bonjour @Jean Paul"))
        XCTAssertTrue(try says("bonjour @Jean Paul, et Jean"))
        // With another name, it is that one.
        XCTAssertNil(try bridge.outcome(alice, "identity.set", ["nick": "Rosa", "status": ""]))
        XCTAssertFalse(try says("Jean, encore là ?"))
        XCTAssertTrue(try says("rosa !"))
        XCTAssertNil(try bridge.outcome(bob, "identity.set", ["nick": "ROSA", "status": ""]))
        try bridge.wait(alice, "chat.person") { $0.object("person")["nick"] as? String == "ROSA" }
        XCTAssertFalse(try says("Rosa sur un autre ordinateur"), "the same name")
    }

    func testBeingNamedOnTheBoards() throws {
        try begin()
        try server.asAdministrator("wired.board.add_board", [
            "wired.board.board": "News", "wired.board.owner": "admin", "wired.board.owner.read": true, "wired.board.owner.write": true,
            "wired.board.group": "", "wired.board.group.read": true, "wired.board.group.write": true, "wired.board.everyone.read": true, "wired.board.everyone.write": true])
        XCTAssertNil(try bridge.outcome(alice, "boards.open"))
        XCTAssertNil(try bridge.outcome(bob, "boards.open"))
        func starts(_ subject: String, _ text: String) throws -> Received {
            XCTAssertNil(try bridge.outcome(bob, "thread.create", ["board": "News", "subject": subject, "text": text]))
            return try bridge.wait(alice, "thread.changed") { $0.text("change") == "added" && $0.text("subject") == subject }
        }
        let first = try starts("Samedi", "> cité\nQui vient, @Jean ?")
        XCTAssertTrue(first.flag("mention"))
        XCTAssertEqual(first.text("text"), "Qui vient, @Jean ?")
        XCTAssertNil(first.json["post"])
        XCTAssertTrue(try starts("Pour Jean", "rien").flag("mention"))
        XCTAssertFalse(try starts("Jeanne", "les jeans").flag("mention"))
        func replies(_ text: String) throws -> Received {
            let before = bridge.count
            XCTAssertNil(try bridge.outcome(bob, "thread.reply", ["thread": first.text("thread"), "subject": "Samedi", "text": text]))
            return try bridge.wait(alice, "thread.changed", after: before) { $0.text("change") == "replied" }
        }
        XCTAssertFalse(try replies("> Qui vient, @Jean ?\nmoi").flag("mention"), "a quote names nobody again")
        let named = try replies("et toi jean")
        XCTAssertTrue(named.flag("mention"))
        XCTAssertNil(try bridge.outcome(alice, "thread.open", ["thread": first.text("thread")]))
        let posts = try bridge.wait(alice, "thread.posts") { $0.flag("last") }.list("posts")
        XCTAssertEqual(posts.map { $0["mention"] as? Bool ?? false }, [true, false, true])
        XCTAssertEqual(posts.last?["id"] as? String, named.text("post"))
        XCTAssertNil(try bridge.outcome(bob, "thread.open", ["thread": first.text("thread")]))
        XCTAssertTrue(try bridge.wait(bob, "thread.posts") { $0.flag("last") }.list("posts").allSatisfy { $0["mention"] == nil }, "one's own posts")
    }

    // MARK: Searching in a folder

    private func search(_ text: String, in folder: String?) throws -> Received {
        let before = bridge.count
        XCTAssertNil(try bridge.outcome(alice, "files.search", ["text": text].merging(folder.map { ["folder": $0] } ?? [:]) { $1 }))
        return try bridge.wait(alice, "files.found", after: before) { $0.flag("last") }
    }

    func testSearchingInAFolder() throws {
        try begin()
        for path in ["/Album", "/Album/Été", "/Album 2"] { XCTAssertNil(try bridge.outcome(alice, "files.createFolder", ["path": path])) }
        let source = try temporaryFolder().appendingPathComponent("pivoine.txt")
        try Data("x".utf8).write(to: source)
        for folder in ["/", "/Album/Été", "/Album 2"] {
            let before = bridge.count
            XCTAssertNil(try bridge.outcome(alice, "transfer.upload", ["file": source.path, "folder": folder]))
            XCTAssertEqual(try bridge.wait(alice, "transfer", after: before) { ["finished", "failed"].contains($0.text("state")) }.text("state"), "finished")
        }
        func paths(_ found: Received) -> [String] { found.list("entries").compactMap { ($0["path"] as? String)?.precomposedStringWithCanonicalMapping }.sorted() }
        XCTAssertTrue(eventually(20) { (try? self.search("pivoine", in: nil)).map { paths($0).count == 3 } == true })
        let album = try search("pivoine", in: "/Album")
        XCTAssertEqual(paths(album), ["/Album/Été/pivoine.txt"])
        XCTAssertEqual(album.text("folder"), "/Album")
        XCTAssertNil(album.json["limit"])
        XCTAssertEqual(paths(try search("pivoine", in: "/")).count, 3)
        // The name of the folder one is in is no result, nor a reason for one.
        XCTAssertEqual(paths(try search("album", in: "/Album")), [])
        XCTAssertEqual(try bridge.outcome(alice, "files.search", ["text": "x", "folder": ""]), "file_not_found")
    }

    // MARK: Searches that other servers answer in their way

    private func fake(_ serve: @escaping (FakeServer.Peer, Int) throws -> Void) throws -> FakeServer {
        let server = try FakeServer(identity: nil, serve)
        afterwards(server.stop)
        return server
    }

    private func found(_ paths: [String], to transaction: UInt32?, by peer: FakeServer.Peer) {
        for path in paths { peer.write("wired.file.search_list", ["wired.file.path": path, "wired.file.type": UInt32(0), "wired.file.data_size": UInt64(1), "wired.file.rsrc_size": UInt64(0)], transaction: transaction) }
        peer.write("wired.file.search_list.done", transaction: transaction)
    }

    /// One that is slow answers after the one that was asked for later: it is too late.
    func testALateSearchNeverTakesThePlaceOfTheNextOne() throws {
        let server = try fake { peer, _ in
            try peer.login()
            try peer.welcome()
            var first: UInt32?
            while true {
                let message = try peer.read()
                let transaction = message.uint32(forField: "wired.transaction")
                guard message.name == "wired.file.search" else { peer.write("wired.okay", transaction: transaction); continue }
                if message.string(forField: "wired.file.query") == "lente" { first = transaction; continue }
                self.found(["/vite.txt"], to: transaction, by: peer)
                self.found(["/lente.txt"], to: first, by: peer)
            }
        }
        let program = try self.program()
        let session = program.connect(server.port)
        try program.online(session)
        let slow = program.send(session, "files.search", ["text": "lente"])
        XCTAssertNil(try program.outcome(session, "files.search", ["text": "vite"]))
        try program.wait(session, "request.done") { $0.number("request") == Int(slow) }
        XCTAssertEqual(program.all(session, "files.found").map { $0.text("text") }, ["vite"])
    }

    /// A server that does not know about folders searches everywhere, and gives a thousand results at most.
    func testAnOlderServerSearchesEverywhere() throws {
        let server = try fake { peer, _ in
            try peer.login()
            try peer.welcome()
            while true {
                let message = try peer.read()
                let transaction = message.uint32(forField: "wired.transaction")
                guard message.name == "wired.file.search" else { peer.write("wired.okay", transaction: transaction); continue }
                let isWhole = message.string(forField: "wired.file.path") == nil
                let elsewhere = message.string(forField: "wired.file.query") == "peu" ? 3 : 998
                self.found((0..<elsewhere).map { "/B/peu mot \($0).txt" } + ["/A/peu mot.txt", "/A/C/peu mot.txt"], to: transaction, by: peer)
                XCTAssertEqual(isWhole, message.string(forField: "wired.file.query") == "tout")
            }
        }
        let program = try self.program()
        let session = program.connect(server.port)
        try program.online(session)
        func search(_ text: String, _ folder: String?) throws -> (count: Int, limit: String?) {
            let before = program.count
            XCTAssertNil(try program.outcome(session, "files.search", ["text": text].merging(folder.map { ["folder": $0] } ?? [:]) { $1 }))
            let last = try program.wait(session, "files.found", after: before) { $0.flag("last") }
            return (program.events[before...].filter { $0.name == "files.found" }.reduce(0) { $0 + $1.list("entries").count }, last.json["limit"] as? String)
        }
        XCTAssertTrue(try search("peu", "/A") == (2, nil))
        XCTAssertTrue(try search("mot", "/A") == (2, "elsewhere"), "some of the folder may be missing")
        XCTAssertTrue(try search("tout", nil) == (1_000, "reached"))
    }
}
