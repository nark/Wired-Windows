// The C interface: see wired_bridge.h, which is what a program reads. The functions have another name in
// Swift, where those of the header are visible too.

import CWiredBridge
import Foundation
import WiredSwift

@_cdecl("wired_bridge_version")
public func exportBridgeVersion() -> UInt32 {
    UInt32(WIRED_BRIDGE_VERSION_MAJOR) << 16 | UInt32(WIRED_BRIDGE_VERSION_MINOR)
}

private func text(_ pointer: UnsafePointer<CChar>?) -> String? {
    pointer.flatMap { String(validatingUTF8: $0) }
}

/// nil when the length and the pointer do not go together, or when there is too much.
private func bytes(_ pointer: UnsafePointer<UInt8>?, _ length: Int, limit: Int) -> Data? {
    guard length >= 0, length <= limit else { return nil }
    guard length > 0 else { return Data() }
    return pointer.map { Data(bytes: $0, count: length) }
}

/// The logger of the library writes on the standard output, and its lines name files and people.
private let quietLogger: Void = Logger.setDestinations([])

@_cdecl("wired_engine_open")
public func exportEngineOpen(_ options: UnsafePointer<wired_engine_options>?, _ callback: wired_event_callback?,
                              _ context: UnsafeMutableRawPointer?, _ engine: UnsafeMutablePointer<UInt64>?) -> Int32 {
    engine?.pointee = 0
    guard let options, let callback, let engine else { return WIRED_INVALID_ARGUMENT }
    // Read before the rest: a shorter structure must not be read beyond its end.
    let head = UnsafeRawPointer(options).loadUnaligned(as: UInt32.self)
    guard head >= UInt32(MemoryLayout<wired_engine_options>.size) else { return WIRED_INCOMPATIBLE_VERSION }
    let given = options.pointee
    guard given.version_major == UInt32(WIRED_BRIDGE_VERSION_MAJOR) else { return WIRED_INCOMPATIBLE_VERSION }
    guard let folder = text(given.data_folder), !folder.isEmpty else { return WIRED_INVALID_ARGUMENT }
    guard let key = bytes(given.storage_key, given.storage_key_length, limit: 32), key.isEmpty || key.count == 32 else {
        return WIRED_INVALID_ARGUMENT
    }
    _ = quietLogger

    let specification: P7Spec?
    if given.specification != nil {
        guard let path = text(given.specification) else { return WIRED_INVALID_ARGUMENT }
        specification = P7Spec(withPath: path)
    } else {
        specification = WiredProtocolSpec.bundledSpec()
    }
    guard let specification, specification.messagesByName["wired.send_login"] != nil else { return WIRED_NO_SPECIFICATION }

    let created = Engine(
        spec: specification,
        dataFolder: URL(fileURLWithPath: folder, isDirectory: true),
        storageKey: key.isEmpty ? nil : key,
        application: .init(name: text(given.application_name) ?? "Wired", version: text(given.application_version) ?? "",
                           build: text(given.application_build) ?? ""),
        callback: { session, event, json in
            event.withCString { name in
                json.withUnsafeBytes { buffer in
                    callback(context, session, name, buffer.bindMemory(to: UInt8.self).baseAddress, buffer.count)
                }
            }
        })
    engine.pointee = Registry.shared.add(created)
    return WIRED_OK
}

@_cdecl("wired_engine_close")
public func exportEngineClose(_ engine: UInt64) -> Int32 {
    guard let found = Registry.shared.engine(engine) else { return WIRED_INVALID_HANDLE }
    guard !found.isOnQueue else { return WIRED_IN_CALLBACK }
    guard let removed = Registry.shared.removeEngine(engine) else {
        // Another thread is closing it: the promise on the callback holds for this caller too.
        found.close([])
        return WIRED_INVALID_HANDLE
    }
    removed.engine.close(removed.sessions)
    return WIRED_OK
}

@_cdecl("wired_session_open")
public func exportSessionOpen(_ engine: UInt64, _ configuration: UnsafePointer<UInt8>?, _ configurationLength: Int,
                               _ password: UnsafePointer<UInt8>?, _ passwordLength: Int,
                               _ session: UnsafeMutablePointer<UInt64>?) -> Int32 {
    session?.pointee = 0
    guard let session, let json = bytes(configuration, configurationLength, limit: Bounds.command),
          let secret = bytes(password, passwordLength, limit: Bounds.status) else { return WIRED_INVALID_ARGUMENT }
    guard Registry.shared.engine(engine) != nil else { return WIRED_INVALID_HANDLE }
    guard let decoded = try? JSONDecoder().decode(WireSessionConfiguration.self, from: json) else { return WIRED_INVALID_JSON }
    guard let password = String(data: secret, encoding: .utf8), let account = Account(decoded, password: password) else {
        return WIRED_INVALID_ARGUMENT
    }
    guard let added = Registry.shared.addSession(to: engine, { Session(engine: $0, id: $1, account: account, tuning: decoded.tuning) }) else {
        return Registry.shared.engine(engine) == nil ? WIRED_INVALID_HANDLE : WIRED_BUSY
    }
    session.pointee = added.id
    added.engine.queue.async { added.session.start(forgetting: decoded.forgets == true) }
    return WIRED_OK
}

@_cdecl("wired_session_close")
public func exportSessionClose(_ session: UInt64) -> Int32 {
    guard let removed = Registry.shared.removeSession(session) else { return WIRED_INVALID_HANDLE }
    removed.session.isClosed.set()
    removed.engine.queue.async { removed.session.shutDown() }
    return WIRED_OK
}

@_cdecl("wired_session_send")
public func exportSessionSend(_ session: UInt64, _ command: UnsafePointer<CChar>?, _ json: UnsafePointer<UInt8>?,
                               _ jsonLength: Int, _ request: UnsafeMutablePointer<UInt64>?) -> Int32 {
    request?.pointee = 0
    guard let name = text(command), let content = bytes(json, jsonLength, limit: Bounds.command) else { return WIRED_INVALID_ARGUMENT }
    guard let found = Registry.shared.session(session) else { return WIRED_INVALID_HANDLE }
    let decoded: BridgeCommand
    do {
        guard let known = try BridgeCommand(name: name, json: content.isEmpty ? Data("{}".utf8) : content) else { return WIRED_UNKNOWN_COMMAND }
        decoded = known
    } catch {
        return WIRED_INVALID_JSON
    }
    guard let number = found.session.reserveRequest() else { return WIRED_BUSY }
    request?.pointee = number
    found.engine.queue.async { found.session.perform(decoded, request: number) }
    return WIRED_OK
}

@_cdecl("wired_ask")
public func exportAsk(_ question: UnsafePointer<CChar>?, _ json: UnsafePointer<UInt8>?, _ jsonLength: Int,
                      _ answer: wired_answer_callback?, _ context: UnsafeMutableRawPointer?) -> Int32 {
    guard let answer, let name = text(question), let content = bytes(json, jsonLength, limit: Bounds.command) else { return WIRED_INVALID_ARGUMENT }
    let found: Data
    do {
        guard let known = try BridgeQuestion(name: name, json: content) else { return WIRED_UNKNOWN_COMMAND }
        found = try known.answer()
    } catch {
        return WIRED_INVALID_JSON
    }
    found.withUnsafeBytes { answer(context, $0.bindMemory(to: UInt8.self).baseAddress, $0.count) }
    return WIRED_OK
}

@_cdecl("wired_bridge_counts")
public func exportBridgeCounts(_ engines: UnsafeMutablePointer<UInt32>?, _ sessions: UnsafeMutablePointer<UInt32>?,
                                _ connections: UnsafeMutablePointer<UInt32>?) {
    let counts = Registry.shared.counts
    engines?.pointee = UInt32(clamping: counts.engines)
    sessions?.pointee = UInt32(clamping: counts.sessions)
    connections?.pointee = UInt32(clamping: LiveCount.connections.value)
}
