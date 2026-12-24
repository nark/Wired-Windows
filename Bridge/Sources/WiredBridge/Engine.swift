import CWiredBridge
import Foundation
import WiredSwift

/// The numbers given to the program, and what they stand for.
final class Registry: @unchecked Sendable {
    static let shared = Registry()
    private let lock = NSLock()
    private var last: UInt64 = 0
    private var engines: [UInt64: Engine] = [:]
    private var sessions: [UInt64: (engine: Engine, session: Session)] = [:]

    func add(_ engine: Engine) -> UInt64 {
        lock.lock(); defer { lock.unlock() }
        last += 1
        engines[last] = engine
        return last
    }

    /// nil when the engine is closed, or holds too many sessions already.
    func addSession(to engine: UInt64, _ make: (Engine, UInt64) -> Session) -> (id: UInt64, engine: Engine, session: Session)? {
        lock.lock(); defer { lock.unlock() }
        guard let found = engines[engine], sessions.values.filter({ $0.engine === found }).count < Bounds.sessions else { return nil }
        last += 1
        let session = make(found, last)
        sessions[last] = (found, session)
        return (last, found, session)
    }

    func engine(_ id: UInt64) -> Engine? {
        lock.lock(); defer { lock.unlock() }
        return engines[id]
    }

    func session(_ id: UInt64) -> (engine: Engine, session: Session)? {
        lock.lock(); defer { lock.unlock() }
        return sessions[id]
    }

    /// From here on, the number stands for nothing.
    func removeSession(_ id: UInt64) -> (engine: Engine, session: Session)? {
        lock.lock(); defer { lock.unlock() }
        return sessions.removeValue(forKey: id)
    }

    func removeEngine(_ id: UInt64) -> (engine: Engine, sessions: [Session])? {
        lock.lock(); defer { lock.unlock() }
        guard let engine = engines.removeValue(forKey: id) else { return nil }
        let own = sessions.filter { $0.value.engine === engine }
        for id in own.keys { sessions[id] = nil }
        return (engine, own.values.map(\.session))
    }

    var counts: (engines: Int, sessions: Int) {
        lock.lock(); defer { lock.unlock() }
        return (engines.count, sessions.count)
    }
}

/// How many connections are alive, whoever still holds them.
final class LiveCount: @unchecked Sendable {
    static let connections = LiveCount()
    private let lock = NSLock()
    private var count = 0
    func add(_ change: Int) { lock.lock(); count += change; lock.unlock() }
    var value: Int { lock.lock(); defer { lock.unlock() }; return count }
}

/// Everything the sessions share. All of their state lives on `queue`, which also calls the
/// program: one event at a time, in order.
final class Engine: @unchecked Sendable {
    struct Application {
        let name: String, version: String, build: String
    }

    let queue = DispatchQueue(label: "fr.read-write.wired.bridge")
    let spec: P7Spec
    let identities: KnownServerIdentities
    let offlineKeys: OfflineKeys?
    let application: Application

    private static let queueKey = DispatchSpecificKey<ObjectIdentifier>()
    private var callback: ((UInt64, String, Data) -> Void)?
    private let encoder = JSONEncoder()

    init(spec: P7Spec, dataFolder: URL, storageKey: Data?, application: Application, callback: @escaping (UInt64, String, Data) -> Void) {
        self.spec = spec
        self.application = application
        self.callback = callback
        identities = KnownServerIdentities(fileURL: dataFolder.appendingPathComponent("known-servers.json"))
        offlineKeys = storageKey.map { OfflineKeys(fileURL: dataFolder.appendingPathComponent("offline-keys.json"), storageKey: $0) }
        queue.setSpecific(key: Self.queueKey, value: ObjectIdentifier(self))
    }

    var isOnQueue: Bool { DispatchQueue.getSpecific(key: Self.queueKey) == ObjectIdentifier(self) }

    /// Called on `queue`.
    func emit<Event: BridgeEvent>(_ event: Event, session: UInt64) {
        guard let callback else { return }
        // Only a number that is not one can fail here, and none is sent.
        guard let json = try? encoder.encode(event) else { return }
        callback(session, Event.name, json)
    }

    /// Returns once nothing is delivered any more.
    func close(_ sessions: [Session]) {
        queue.sync {
            sessions.forEach { $0.shutDown() }
            callback = nil
        }
    }
}
