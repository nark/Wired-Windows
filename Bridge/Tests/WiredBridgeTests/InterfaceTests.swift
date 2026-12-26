import CWiredBridge
import Foundation
@testable import WiredBridge
import WiredSwift
import XCTest

/// What a program can do wrong, and must survive.
final class InterfaceTests: BridgeTestCase {
    func testVersion() {
        XCTAssertEqual(wired_bridge_version(), UInt32(WIRED_BRIDGE_VERSION_MAJOR) << 16 | UInt32(WIRED_BRIDGE_VERSION_MINOR))
    }

    func testWrongArgumentsAreRefused() throws {
        var engine: UInt64 = 5
        XCTAssertEqual(wired_engine_open(nil, { _, _, _, _, _ in }, nil, &engine), WIRED_INVALID_ARGUMENT)
        XCTAssertEqual(engine, 0)

        func open(_ change: (inout wired_engine_options) -> Void, folder: String? = "/tmp/never-used") -> Int32 {
            func with(_ pointer: UnsafePointer<CChar>?) -> Int32 {
                Paths.specification.path.withCString { specification in
                    var options = wired_engine_options()
                    options.size = UInt32(MemoryLayout<wired_engine_options>.size)
                    options.version_major = UInt32(WIRED_BRIDGE_VERSION_MAJOR)
                    options.data_folder = pointer
                    options.specification = specification
                    change(&options)
                    return wired_engine_open(&options, { _, _, _, _, _ in }, nil, &engine)
                }
            }
            return folder.map { $0.withCString(with) } ?? with(nil)
        }
        XCTAssertEqual(open({ $0.size = 4 }), WIRED_INCOMPATIBLE_VERSION)
        XCTAssertEqual(open({ $0.version_major += 1 }), WIRED_INCOMPATIBLE_VERSION)
        XCTAssertEqual(open({ _ in }, folder: nil), WIRED_INVALID_ARGUMENT)
        XCTAssertEqual(open({ _ in }, folder: ""), WIRED_INVALID_ARGUMENT)
        let key = [UInt8](repeating: 1, count: 40)
        key.withUnsafeBufferPointer { key in
            for length in [1, 31, 33, 40] { XCTAssertEqual(open({ $0.storage_key = key.baseAddress; $0.storage_key_length = length }), WIRED_INVALID_ARGUMENT) }
        }
        XCTAssertEqual(open({ $0.storage_key_length = 32 }), WIRED_INVALID_ARGUMENT, "a length without bytes")
        "/nowhere/wired.xml".withCString { path in XCTAssertEqual(open({ $0.specification = path }), WIRED_NO_SPECIFICATION) }
        XCTAssertEqual(bridgeCounts().engines, 0)
    }

    func testHandlesThatStandForNothing() throws {
        let program = try program()
        for handle: UInt64 in [0, 1 << 40, .max] {
            XCTAssertEqual(wired_engine_close(handle), WIRED_INVALID_HANDLE)
            XCTAssertEqual(wired_session_close(handle), WIRED_INVALID_HANDLE)
            XCTAssertEqual(wired_session_send(handle, "boards.open", nil, 0, nil), WIRED_INVALID_HANDLE)
        }
        // A session is not an engine, nor the other way round.
        let session = program.connect(1, reconnect: false)
        XCTAssertEqual(wired_engine_close(session), WIRED_INVALID_HANDLE)
        XCTAssertEqual(wired_session_close(program.engine), WIRED_INVALID_HANDLE)
        XCTAssertEqual(wired_session_close(session), WIRED_OK)
        XCTAssertEqual(wired_session_close(session), WIRED_INVALID_HANDLE)
        XCTAssertEqual(wired_session_send(session, "boards.open", nil, 0, nil), WIRED_INVALID_HANDLE)
        XCTAssertEqual(program.close(), WIRED_OK)
        XCTAssertEqual(program.close(), WIRED_INVALID_HANDLE)
        var opened: UInt64 = 0
        XCTAssertEqual(wired_session_open(program.engine, [0x7B, 0x7D], 2, nil, 0, &opened), WIRED_INVALID_HANDLE)
    }

    func testWrongConfigurationsAndCommands() throws {
        let program = try program()
        func open(_ json: String, password: [UInt8] = []) -> Int32 {
            var session: UInt64 = 0
            let bytes = [UInt8](json.utf8)
            let result = wired_session_open(program.engine, bytes, bytes.count, password, password.count, &session)
            if result == WIRED_OK { wired_session_close(session) }
            return result
        }
        func configuration(host: String = "127.0.0.1", port: String = "1", login: String = "guest") -> String {
            #"{"host":"\#(host)","port":\#(port),"login":"\#(login)","nick":"","status":"","reconnect":false}"#
        }
        XCTAssertEqual(open(configuration()), WIRED_OK)
        for json in ["", "{", "[]", "null", "{}", configuration(port: "-1"), configuration(port: "\"4871\""), configuration(port: "1e99")] {
            XCTAssertEqual(open(json), WIRED_INVALID_JSON, json)
        }
        for host in ["", " ", "a b", "user@host", "host/path", "host:4871", "::1", "[::1]", "a\\u0000b", String(repeating: "a", count: 300)] {
            XCTAssertEqual(open(configuration(host: host)), WIRED_INVALID_ARGUMENT, host)
        }
        XCTAssertEqual(open(configuration(port: "0")), WIRED_INVALID_ARGUMENT)
        XCTAssertEqual(open(configuration(port: "65536")), WIRED_INVALID_ARGUMENT)
        XCTAssertEqual(open(configuration(login: String(repeating: "x", count: 300))), WIRED_INVALID_ARGUMENT)
        XCTAssertEqual(open(configuration(), password: [0xFF, 0xFE]), WIRED_INVALID_ARGUMENT, "not UTF-8")
        XCTAssertEqual(open(configuration(), password: [0x61, 0, 0x61]), WIRED_INVALID_ARGUMENT)
        var session: UInt64 = 0
        XCTAssertEqual(wired_session_open(program.engine, nil, 10, nil, 0, &session), WIRED_INVALID_ARGUMENT)
        XCTAssertEqual(wired_session_open(program.engine, nil, -1, nil, 0, &session), WIRED_INVALID_ARGUMENT)

        session = program.connect(1, reconnect: false)
        func send(_ command: String?, _ json: String) -> Int32 {
            let bytes = [UInt8](json.utf8)
            guard let command else { return wired_session_send(session, nil, bytes, bytes.count, nil) }
            return wired_session_send(session, command, bytes, bytes.count, nil)
        }
        XCTAssertEqual(send(nil, "{}"), WIRED_INVALID_ARGUMENT)
        XCTAssertEqual(send("", "{}"), WIRED_UNKNOWN_COMMAND)
        XCTAssertEqual(send("chat.shout", "{}"), WIRED_UNKNOWN_COMMAND)
        XCTAssertEqual(send("chat.say", "{}"), WIRED_INVALID_JSON)
        XCTAssertEqual(send("chat.say", #"{"chat":-1,"text":"x"}"#), WIRED_INVALID_JSON)
        XCTAssertEqual(send("chat.say", String(repeating: "[", count: 100_000)), WIRED_INVALID_JSON)
        XCTAssertEqual(send("chat.say", String(repeating: " ", count: Bounds.command + 1)), WIRED_INVALID_ARGUMENT)
        [CChar](arrayLiteral: -1, -2, 0).withUnsafeBufferPointer { XCTAssertEqual(wired_session_send(session, $0.baseAddress, nil, 0, nil), WIRED_INVALID_ARGUMENT) }
        // One it does not know yet is the only thing a newer program meets with an older bridge.
        XCTAssertEqual(send("chat.say", #"{"chat":1,"text":"x","added later":1}"#), WIRED_OK)
    }

    func testEveryFunctionButOneCanBeCalledFromTheCallback() throws {
        let server = try FakeServer(identity: nil) { peer, _ in try peer.login(); try peer.welcome(); _ = try? peer.read() }
        afterwards(server.stop)
        let program = try program()
        var results: [Int32] = []
        program.onEvent = { event in
            guard event.name == "chat.people", results.isEmpty else { return }
            results.append(wired_engine_close(program.engine))
            results.append(wired_session_send(event.session, "boards.open", nil, 0, nil))
            results.append(wired_session_close(event.session))
        }
        let session = program.connect(server.port)
        try program.online(session)
        XCTAssertEqual(results, [WIRED_IN_CALLBACK, WIRED_OK, WIRED_OK])
        let count = program.callCount
        usleep(300_000)
        XCTAssertEqual(program.callCount, count, "nothing is told of a session closed in the callback")
    }

    /// The engine closes while its callback runs: closing waits for it, and nothing follows.
    func testClosingWaitsForTheCallbackUnderWay() throws {
        let program = try program()
        let entered = DispatchSemaphore(value: 0)
        var isOver = false
        program.onEvent = { _ in
            entered.signal()
            usleep(300_000)
            isOver = true
        }
        _ = program.connect(1, reconnect: true)
        entered.wait()
        XCTAssertEqual(program.close(), WIRED_OK)
        XCTAssertTrue(isOver)
        let count = program.callCount
        usleep(500_000)
        XCTAssertEqual(program.callCount, count)
    }

    func testClosingFromSeveralThreads() throws {
        let program = try program()
        for _ in 0..<5 { _ = program.connect(1) }
        let results = NSLock()
        var ok = 0
        DispatchQueue.concurrentPerform(iterations: 8) { _ in
            let result = wired_engine_close(program.engine)
            results.withLock { if result == WIRED_OK { ok += 1 } }
        }
        XCTAssertEqual(ok, 1)
    }

    /// Sessions opened, used and closed at any moment of their life.
    func testManySessionsAtOnce() throws {
        let server = try FakeServer(identity: nil) { peer, _ in
            try peer.login(); try peer.welcome()
            while true { peer.write("wired.okay", transaction: try peer.read().uint32(forField: "wired.transaction")) }
        }
        afterwards(server.stop)
        let program = try program()
        DispatchQueue.concurrentPerform(iterations: 8) { thread in
            for turn in 0..<12 {
                let session = program.connect(server.port, nick: "T\(thread)")
                program.send(session, "chat.say", ["chat": 1, "text": "hello"])
                usleep(UInt32.random(in: 0...(turn.isMultiple(of: 3) ? 60_000 : 3_000)))
                program.send(session, "connection.retry")
                XCTAssertEqual(wired_session_close(session), WIRED_OK)
            }
        }
        XCTAssertTrue(eventually(30) { bridgeCounts().connections == 0 }, "\(bridgeCounts())")
    }

    func testNoMoreSessionsThanAllowed() throws {
        let program = try program()
        let sessions = (0..<Bounds.sessions).map { _ in program.connect(1, reconnect: false) }
        var one: UInt64 = 0
        let json = [UInt8](#"{"host":"127.0.0.1","port":1,"login":"","nick":"","status":"","reconnect":false}"#.utf8)
        XCTAssertEqual(wired_session_open(program.engine, json, json.count, nil, 0, &one), WIRED_BUSY)
        wired_session_close(sessions[0])
        XCTAssertEqual(wired_session_open(program.engine, json, json.count, nil, 0, &one), WIRED_OK)
    }

    func testRequestsWithoutAConnectionAreToldSo() throws {
        let program = try program()
        let session = program.connect(1, reconnect: false)
        _ = try program.state(session, "stopped")
        XCTAssertEqual(try program.outcome(session, "chat.say", ["chat": 1, "text": "x"]), "not_connected")
        XCTAssertEqual(try program.outcome(session, "conversation.send", ["conversation": "none", "text": "x"]), "not_connected")
        XCTAssertEqual(try program.outcome(session, "transfer.download", ["path": "/a", "folder": "/tmp"]), "not_connected")
        XCTAssertNil(try program.outcome(session, "identity.set", ["nick": "Other", "status": ""]))
        XCTAssertNil(try program.outcome(session, "conversation.restore", ["id": "1", "nick": "Alice"]))
    }

    func testTheContractIsWhatWasGenerated() throws {
        let check = Process()
        check.executableURL = URL(fileURLWithPath: "/usr/bin/env")
        check.arguments = ["python3", Paths.repository.appendingPathComponent("Contract/generate.py").path, "--check"]
        try check.run()
        check.waitUntilExit()
        XCTAssertEqual(check.terminationStatus, 0)
    }

    // MARK: The pieces

    func testCleanTexts() {
        XCTAssertEqual(Clean.line("a\u{202E}gpj.exe\n\u{7}\u{0}"), "agpj.exe")
        XCTAssertEqual(Clean.text("a\r\nb\tc\u{1B}[2J"), "a\nb\tc[2J")
        XCTAssertEqual(Clean.line("👨‍👩‍👧 é"), "👨‍👩‍👧 é")
        XCTAssertEqual(Clean.line("ééé", 5).utf8.count, 4, "cut between two characters")
        XCTAssertEqual(Clean.line("a" + String(repeating: "\u{301}", count: 100_000), 256).utf8.count, 255)
        for date in [Double.infinity, -.infinity, .nan, 1e300, -1e300] { _ = Date(timeIntervalSince1970: date).milliseconds }
        XCTAssertEqual(Date(timeIntervalSince1970: 1.5).milliseconds, 1500)
        XCTAssertNil(Clean.path("a\0b"))
        XCTAssertNil(Clean.path(""))
    }

    /// Up to beta 28, a server that was restarted sends the replies of a thread in any order.
    func testRepliesAreInOrder() {
        func post(_ id: String, _ time: Int64) -> WirePost { .init(id: id, nick: "", text: "", own: false, time: time, attachments: []) }
        XCTAssertEqual(Session.inOrder([post("d", 30), post("b", 10), post("", 99), post("c", 10), post("a", 5)]).map(\.id), ["", "a", "b", "c", "d"])
        let many = (0..<2_000).map { post("\($0)", Int64($0 / 10)) }
        // Those of the same date keep the order they came in.
        let shuffled = many.indices.sorted { ($0 * 7_919) % 2_003 < ($1 * 7_919) % 2_003 }.map { many[$0] }
        let sorted = Session.inOrder(shuffled)
        XCTAssertEqual(sorted.map(\.time), many.map(\.time))
        for (one, next) in zip(sorted, sorted.dropFirst()) where one.time == next.time {
            XCTAssertLessThan(shuffled.firstIndex(of: one)!, shuffled.firstIndex(of: next)!)
        }
        XCTAssertEqual(Session.inOrder([]), [])
    }

    func testWaitsBetweenTries() {
        var retry = Retry(first: 2, last: 60)
        XCTAssertEqual((0..<7).map { _ in retry.next(spread: 1) }, [2, 4, 8, 16, 32, 60, 60])
        for _ in 0..<100 { _ = retry.next() }
        XCTAssertEqual(retry.next(spread: 1), 60)
        retry.reset()
        XCTAssertEqual(retry.next(spread: 1), 2)
    }

    func testAPasswordNeverShowsInAText() throws {
        let configuration = WireSessionConfiguration(host: "Example.org", port: 4871, login: "a@b/c", nick: "", status: "", reconnect: true)
        let account = try XCTUnwrap(Account(configuration, password: "p@ss/w:rd%"))
        XCTAssertFalse("\(account) \(String(reflecting: account))".contains("rd%"))
        XCTAssertEqual(account.url.hostname, "example.org")
        XCTAssertEqual(account.url.login, "a@b/c")
        XCTAssertEqual(account.url.password, "p@ss/w:rd%")
    }

    func testNumberedNames() {
        XCTAssertEqual(LocalFiles.numbered("photo.jpg", 2), "photo (2).jpg")
        XCTAssertEqual(LocalFiles.numbered("README", 3), "README (3)")
        XCTAssertEqual(LocalFiles.numbered(".profile", 2), ".profile (2)")
    }

    func testOfflineMessagesOpenWithTheKeysOfTheirDeviceAlone() throws {
        let folder = try temporaryFolder()
        let file = folder.appendingPathComponent("offline-keys.json")
        let keys = OfflineKeys(fileURL: file, storageKey: Data(Program.storageKey))
        let pair = try keys.loadOrCreate(account: "host:1|alice")
        let key = pair.key.publicKey.rawRepresentation
        for kemKey in [nil, pair.kemKey.publicKey] {
            let body = try OfflineCrypto.seal("héllo", for: .init(key: key, kemKey: kemKey))
            XCTAssertEqual(keys.open(body, account: "host:1|alice"), "héllo")
            XCTAssertNil(keys.open(body, account: "host:1|bob"))
            var damaged = [UInt8](Data(base64Encoded: body)!)
            damaged[damaged.count - 1] ^= 1
            XCTAssertNil(keys.open(Data(damaged).base64EncodedString(), account: "host:1|alice"))
            for length in [0, 1, 32, 33, 60, 61, 1100, damaged.count - 1] {
                XCTAssertNil(keys.open(Data(damaged.prefix(length)).base64EncodedString(), account: "host:1|alice"))
            }
        }
        XCTAssertNil(keys.open("not base64", account: "host:1|alice"))
        // Damaged devices are left out, unless all are.
        XCTAssertEqual(try OfflineCrypto.copies(of: "x", for: [.init(key: Data([1]), kemKey: nil), .init(key: key, kemKey: nil), .init(key: key, kemKey: Data([1]))]).count, 1)
        XCTAssertThrowsError(try OfflineCrypto.copies(of: "x", for: [.init(key: Data([1]), kemKey: nil)]))

        // Nothing private is readable in the file, and a wrong key replaces nothing.
        let saved = try Data(contentsOf: file)
        XCTAssertFalse(saved.range(of: Data(pair.key.rawRepresentation.base64EncodedString().utf8)) != nil)
        XCTAssertEqual(try FileManager.default.attributesOfItem(atPath: file.path)[.posixPermissions] as? Int, 0o600)
        let stranger = OfflineKeys(fileURL: file, storageKey: Data(repeating: 9, count: 32))
        XCTAssertThrowsError(try stranger.loadOrCreate(account: "host:1|alice"))
        try Data("damaged".utf8).write(to: file)
        XCTAssertThrowsError(try keys.loadOrCreate(account: "host:1|alice"))
        XCTAssertEqual(try Data(contentsOf: file), Data("damaged".utf8))
    }
}
