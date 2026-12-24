// A program that uses the bridge as a Windows one would: through the C interface alone, and with a
// main thread that never runs the main queue of Swift (it only waits here).

import CWiredBridge
import Foundation
import SocketSwift
@testable import WiredBridge
import WiredSwift
import XCTest

struct Received {
    let session: UInt64
    let name: String
    let json: [String: Any]
    func text(_ key: String) -> String { json[key] as? String ?? "" }
    func number(_ key: String) -> Int { (json[key] as? NSNumber)?.intValue ?? -1 }
    func flag(_ key: String) -> Bool { json[key] as? Bool ?? false }
    func list(_ key: String) -> [[String: Any]] { json[key] as? [[String: Any]] ?? [] }
    func object(_ key: String) -> [String: Any] { json[key] as? [String: Any] ?? [:] }
}

enum Paths {
    static let repository = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
        .deletingLastPathComponent().deletingLastPathComponent()
    /// The one of the WiredSwift these tests are built with: a local copy, or what Swift fetched beside them.
    static let specification: URL = {
        let file = "Sources/WiredSwift/Resources/wired.xml"
        if let copy = ProcessInfo.processInfo.environment["WIRED_SWIFT_PATH"], !copy.isEmpty { return URL(fileURLWithPath: copy).appendingPathComponent(file) }
        var folder = Bundle(for: InterfaceTests.self).bundleURL
        while folder.pathComponents.count > 1 {
            folder.deleteLastPathComponent()
            let found = folder.appendingPathComponent("checkouts/WiredSwift/" + file)
            if FileManager.default.fileExists(atPath: found.path) { return found }
        }
        fatalError("wired.xml is not where Swift fetches WiredSwift: give WIRED_SWIFT_PATH")
    }()
    static let contract = repository.appendingPathComponent("Contract/contract.json")
}

/// Checks each event against the contract: C# reads nothing else.
struct ContractCheck {
    static let shared = ContractCheck()
    private let types: [String: [String: String]]
    private let events: [String: [String: String]]

    init() {
        let json = try! JSONSerialization.jsonObject(with: Data(contentsOf: Paths.contract)) as! [String: Any]
        types = json["types"] as! [String: [String: String]]
        events = json["events"] as! [String: [String: String]]
    }

    func problem(_ event: Received) -> String? {
        guard let fields = events[event.name] else { return "unknown event \(event.name)" }
        return problem(event.json, fields, event.name)
    }

    private func problem(_ json: [String: Any], _ fields: [String: String], _ path: String) -> String? {
        var known: Set<String> = []
        for (field, kind) in fields {
            let name = field.hasSuffix("?") ? String(field.dropLast()) : field
            known.insert(name)
            guard let value = json[name] else {
                if field.hasSuffix("?") { continue }
                return "\(path).\(name) is missing"
            }
            if let found = problem(value, kind, "\(path).\(name)") { return found }
        }
        let extra = Set(json.keys).subtracting(known)
        return extra.isEmpty ? nil : "\(path) has \(extra)"
    }

    private func problem(_ value: Any, _ kind: String, _ path: String) -> String? {
        if kind.hasPrefix("[") {
            guard let list = value as? [Any] else { return "\(path) is not a list" }
            let inner = String(kind.dropFirst().dropLast())
            return list.lazy.compactMap { problem($0, inner, path) }.first
        }
        if let type = types[kind] {
            guard let object = value as? [String: Any] else { return "\(path) is not an object" }
            return problem(object, type, path)
        }
        let isBool = CFGetTypeID(value as CFTypeRef) == CFBooleanGetTypeID()
        switch kind {
        case "string": return value is String ? nil : "\(path) is not a text"
        case "data": return (value as? String).flatMap { Data(base64Encoded: $0) } != nil ? nil : "\(path) is not data"
        case "bool": return isBool ? nil : "\(path) is not a boolean"
        case "uint32", "uint64":
            return !isBool && (value as? NSNumber).map { $0.stringValue.allSatisfy(\.isNumber) && (kind == "uint64" || $0.uint64Value <= UInt32.max) } == true
                ? nil : "\(path) is not a \(kind)"
        case "int64", "double": return !isBool && value is NSNumber ? nil : "\(path) is not a number"
        default: return "\(path): unknown type \(kind)"
        }
    }
}

final class Program {
    private let condition = NSCondition()
    private var kept: [Received] = []
    var events: [Received] { condition.lock(); defer { condition.unlock() }; return kept }
    private(set) var problems: [String] = []
    private var calls = 0
    private(set) var callsAfterClose = 0
    private var isClosed = false
    let folder: URL
    private(set) var engine: UInt64 = 0
    /// Called in the callback, on the thread of the bridge.
    var onEvent: ((Received) -> Void)?
    /// When false the events are counted, not kept.
    var keepsEvents = true

    static let storageKey = [UInt8](repeating: 7, count: 32)

    init(folder: URL? = nil, storageKey: [UInt8]? = Program.storageKey) throws {
        self.folder = folder ?? FileManager.default.temporaryDirectory.appendingPathComponent("wired-bridge-\(UUID().uuidString)")
        engine = try Self.open(self.folder.path, storageKey: storageKey, callback: programCallback, context: Unmanaged.passUnretained(self).toOpaque())
    }

    static func open(_ folder: String, storageKey: [UInt8]?, callback: @escaping wired_event_callback, context: UnsafeMutableRawPointer?) throws -> UInt64 {
        var engine: UInt64 = 0
        let result = folder.withCString { folder in
            Paths.specification.path.withCString { specification in
                "Bridge Tests".withCString { name in
                    "1.0".withCString { version in
                        (storageKey ?? []).withUnsafeBufferPointer { key in
                            var options = wired_engine_options()
                            options.size = UInt32(MemoryLayout<wired_engine_options>.size)
                            options.version_major = UInt32(WIRED_BRIDGE_VERSION_MAJOR)
                            options.data_folder = folder
                            options.specification = specification
                            options.application_name = name
                            options.application_version = version
                            options.application_build = version
                            options.storage_key = key.baseAddress
                            options.storage_key_length = key.count
                            return wired_engine_open(&options, callback, context, &engine)
                        }
                    }
                }
            }
        }
        XCTAssertEqual(result, WIRED_OK)
        return engine
    }

    fileprivate func receive(_ session: UInt64, _ name: String, _ data: Data) {
        let event = Received(session: session, name: name, json: (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] ?? [:])
        let problem = keepsEvents ? ContractCheck.shared.problem(event) : nil
        onEvent?(event)
        condition.lock()
        calls += 1
        if isClosed { callsAfterClose += 1 }
        if keepsEvents { kept.append(event) }
        if let problem { problems.append(problem) }
        condition.broadcast()
        condition.unlock()
    }

    @discardableResult
    func close() -> Int32 {
        let result = wired_engine_close(engine)
        condition.lock(); isClosed = true; condition.unlock()
        return result
    }

    func connect(_ port: Int, login: String = "guest", password: String = "", nick: String = "Tester", reconnect: Bool = true,
                 tuning: [String: Double] = ["firstRetry": 0.1, "lastRetry": 0.4], more: [String: Any] = [:]) -> UInt64 {
        var session: UInt64 = 0
        let configuration: [String: Any] = ["host": "127.0.0.1", "port": port, "login": login, "nick": nick, "status": "testing",
                                            "reconnect": reconnect, "tuning": tuning].merging(more) { $1 }
        let json = [UInt8](try! JSONSerialization.data(withJSONObject: configuration)), secret = [UInt8](password.utf8)
        XCTAssertEqual(wired_session_open(engine, json, json.count, secret, secret.count, &session), WIRED_OK)
        return session
    }

    @discardableResult
    func send(_ session: UInt64, _ command: String, _ fields: [String: Any] = [:]) -> UInt64 {
        var request: UInt64 = 0
        let json = [UInt8](try! JSONSerialization.data(withJSONObject: fields))
        XCTAssertEqual(command.withCString { wired_session_send(session, $0, json, json.count, &request) }, WIRED_OK, command)
        return request
    }

    /// The first event that fits, received already or not. `after`: only those after that count.
    @discardableResult
    func wait(_ session: UInt64, _ name: String, after: Int = 0, timeout: TimeInterval = 15, file: StaticString = #filePath, line: UInt = #line,
              where fits: (Received) -> Bool = { _ in true }) throws -> Received {
        let deadline = Date().addingTimeInterval(timeout)
        condition.lock(); defer { condition.unlock() }
        var seen = after
        while true {
            while seen < kept.count {
                let event = kept[seen]
                seen += 1
                if event.session == session, event.name == name, fits(event) { return event }
            }
            guard condition.wait(until: deadline) else {
                XCTFail("no \(name); the last: \(kept.suffix(6).map { "\($0.session) \($0.name) \($0.json)".prefix(260) })", file: file, line: line)
                throw Timeout()
            }
        }
    }
    struct Timeout: Error {}

    func state(_ session: UInt64, _ state: String, after: Int = 0, timeout: TimeInterval = 15, file: StaticString = #filePath, line: UInt = #line) throws -> Received {
        try wait(session, "connection", after: after, timeout: timeout, file: file, line: line) { $0.text("state") == state }
    }

    /// nil when it succeeded, the code of the refusal otherwise.
    func outcome(_ session: UInt64, _ command: String, _ fields: [String: Any] = [:], timeout: TimeInterval = 15,
                 file: StaticString = #filePath, line: UInt = #line) throws -> String? {
        let request = send(session, command, fields)
        let deadline = Date().addingTimeInterval(timeout)
        condition.lock(); defer { condition.unlock() }
        var seen = 0
        while true {
            while seen < kept.count {
                let event = kept[seen]
                seen += 1
                if event.name.hasPrefix("request."), event.number("request") == Int(request) { return event.name == "request.done" ? nil : event.text("code") }
            }
            guard condition.wait(until: deadline) else { XCTFail("no answer to \(command)", file: file, line: line); throw Timeout() }
        }
    }

    var count: Int { condition.lock(); defer { condition.unlock() }; return kept.count }
    var callCount: Int { condition.lock(); defer { condition.unlock() }; return calls }
    func all(_ session: UInt64, _ name: String) -> [Received] {
        condition.lock(); defer { condition.unlock() }
        return kept.filter { $0.session == session && $0.name == name }
    }

    /// Connected, and in the main chat.
    func online(_ session: UInt64, after: Int = 0, timeout: TimeInterval = 20, file: StaticString = #filePath, line: UInt = #line) throws {
        _ = try state(session, "online", after: after, timeout: timeout, file: file, line: line)
        try wait(session, "chat.people", after: after, file: file, line: line) { $0.number("chat") == 1 }
    }
}

private let programCallback: wired_event_callback = { context, session, name, json, length in
    let data = json.map { Data(bytes: $0, count: length) } ?? Data()
    Unmanaged<Program>.fromOpaque(context!).takeUnretainedValue().receive(session, String(cString: name!), data)
}

func bridgeCounts() -> (engines: UInt32, sessions: UInt32, connections: UInt32) {
    var engines: UInt32 = 0, sessions: UInt32 = 0, connections: UInt32 = 0
    wired_bridge_counts(&engines, &sessions, &connections)
    return (engines, sessions, connections)
}

func eventually(_ timeout: TimeInterval = 10, _ condition: () -> Bool) -> Bool {
    let deadline = Date().addingTimeInterval(timeout)
    while Date() < deadline {
        if condition() { return true }
        usleep(20_000)
    }
    return condition()
}

/// Each test starts from nothing and must leave nothing.
class BridgeTestCase: XCTestCase {
    private(set) var programs: [Program] = []
    private(set) var cleanups: [() -> Void] = []

    func program(folder: URL? = nil, storageKey: [UInt8]? = Program.storageKey) throws -> Program {
        let made = try Program(folder: folder, storageKey: storageKey)
        programs.append(made)
        return made
    }

    func afterwards(_ body: @escaping () -> Void) { cleanups.append(body) }

    func temporaryFolder() throws -> URL {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("wired-bridge-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        afterwards { try? FileManager.default.removeItem(at: url) }
        return url
    }

    override func tearDown() {
        for program in programs {
            _ = program.close()
            XCTAssertEqual(program.problems, [], "events that are not those of the contract")
            XCTAssertEqual(program.callsAfterClose, 0)
        }
        cleanups.reversed().forEach { $0() }
        XCTAssertTrue(eventually(20) { bridgeCounts() == (0, 0, 0) }, "left alive: \(bridgeCounts())")
        programs.forEach { try? FileManager.default.removeItem(at: $0.folder) }
        programs = []
        cleanups = []
        super.tearDown()
    }
}
