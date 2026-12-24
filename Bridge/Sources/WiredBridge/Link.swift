import Foundation
import WiredSwift

/// Who connects, and where. Never written anywhere, nor shown in a text.
struct Account: CustomStringConvertible, CustomDebugStringConvertible {
    let host: String
    let port: Int
    let login: String
    var password: String
    var nick: String
    var status: String
    /// The picture the user chose. nil: that of Wired.
    var picture: Data?
    var reconnects: Bool

    init?(_ configuration: WireSessionConfiguration, password: String) {
        let host = configuration.host.trimmingCharacters(in: .whitespaces)
        // Names and IPv4 addresses. Anything else would be read as another part of an address.
        guard !host.isEmpty, host.utf8.count <= 253, (1...65_535).contains(configuration.port),
              host.unicodeScalars.allSatisfy({ $0.properties.isAlphabetic || $0.properties.numericType != nil || "-._".unicodeScalars.contains($0) }),
              configuration.login.utf8.count <= Bounds.name, !configuration.login.contains("\0"), !password.contains("\0") else { return nil }
        self.host = host.lowercased()
        port = Int(configuration.port)
        login = configuration.login.isEmpty ? "guest" : configuration.login
        self.password = password
        let nick = Clean.line(configuration.nick)
        self.nick = nick.isEmpty ? "Wired" : nick
        status = Clean.line(configuration.status, Bounds.status)
        reconnects = configuration.reconnect
        picture = configuration.picture.flatMap { $0.isEmpty || $0.count > Bounds.icon ? nil : $0 }
    }

    var address: String { "\(host):\(port)" }
    /// "guest" is shared by everyone who has no account: it identifies nobody.
    var isIdentifying: Bool { Conversation.identifying(login) != nil }
    var description: String { address }
    var debugDescription: String { address }

    /// Not made from a text: a login or a password may hold any character.
    var url: Url {
        let url = Url(withString: "wired://localhost")
        url.hostname = host
        url.port = port
        url.login = login
        url.password = password
        return url
    }
}

/// A yes that stays, readable from any thread.
final class Flag: @unchecked Sendable {
    private let lock = NSLock()
    private var value = false
    func set() { lock.lock(); value = true; lock.unlock() }
    var isSet: Bool { lock.lock(); defer { lock.unlock() }; return value }
}

/// Both identities a server showed.
struct ShownIdentity: Equatable {
    var classical = ""
    var postQuantum = ""
}

func withPool<Result>(_ body: () throws -> Result) rethrows -> Result {
    #if canImport(ObjectiveC)
    return try autoreleasepool(invoking: body)
    #else
    return try body()
    #endif
}

/// What a connection tells the server of the program. Also counts the connections alive.
final class Presentation: ClientInfoDelegate {
    private let application: Engine.Application
    init(_ application: Engine.Application) { self.application = application }
    func clientInfoApplicationName(for connection: Connection) -> String? { application.name }
    func clientInfoApplicationVersion(for connection: Connection) -> String? { application.version }
    func clientInfoApplicationBuild(for connection: Connection) -> String? { application.build }
}

final class CountedConnection: Connection {
    override init(withSpec spec: P7Spec, delegate: ConnectionDelegate? = nil) {
        super.init(withSpec: spec, delegate: delegate)
        LiveCount.connections.add(1)
    }
    deinit { LiveCount.connections.add(-1) }
}

/// One connection to a server, from its first byte to its last. It works on threads of its own and
/// speaks to its session on the queue of the engine.
final class Link: NSObject, ConnectionDelegate, @unchecked Sendable {
    enum Failure: Equatable {
        /// The server refused the login, and said why.
        case login(code: String, detail: String)
        /// It closed while the password was being checked: what a wrong one looks like.
        case credentials
        case identity
        case network(code: String, detail: String)
    }

    struct Greeting {
        let login: P7Message
        let early: [P7Message]
        let identity: ShownIdentity
    }

    enum Decision { case accept, refuse }

    let connection: CountedConnection
    private let presentation: Presentation
    private let account: Account
    private let queue: DispatchQueue
    private let delivery = DispatchQueue(label: "fr.read-write.wired.bridge.login")
    private let outgoing = DispatchQueue(label: "fr.read-write.wired.bridge.send")
    private let connectTimeout: Double
    /// Messages read and not handled yet. Full, the reading stops, and the server with it.
    private let room = DispatchSemaphore(value: 256)

    private let lock = NSLock()
    private var isEnded = false
    private var loginReply: P7Message?
    private var hasProvedIdentity = false
    private var isIdentityRefused = false
    private var identity = ShownIdentity()
    private var heardAt = Date()
    private var waitingWrites = 0

    /// All called on `queue`. `judge` alone is called while the connection waits, on its thread.
    var judge: ((ShownIdentity, _ strict: Bool) -> Decision)?
    var onOpen: ((Greeting) -> Void)?
    var onFailure: ((Failure) -> Void)?
    var onMessage: ((P7Message) -> Void)?
    var onLost: (() -> Void)?

    init(engine: Engine, account: Account, connectTimeout: Double) {
        presentation = Presentation(engine.application)
        self.account = account
        self.connectTimeout = connectTimeout
        queue = engine.queue
        connection = CountedConnection(withSpec: engine.spec)
        super.init()
        connection.interactive = false
        connection.deliveryQueue = delivery
        connection.incomingMessageLimit = Bounds.networkMessage
        connection.clientInfoDelegate = presentation
        connection.nick = account.nick
        connection.status = account.status
        if let picture = account.picture { connection.icon = picture.base64EncodedString() }
    }

    private func locked<Result>(_ body: () -> Result) -> Result {
        lock.lock(); defer { lock.unlock() }
        return body()
    }

    var silence: TimeInterval { locked { Date().timeIntervalSince(heardAt) } }

    // MARK: Opening

    /// Installs the check of the server's identity. The library asks for the post-quantum one
    /// first, and tells how strict the server is only with the other: both are judged there.
    static func installTrust(on connection: Connection, judge: @escaping (ShownIdentity, _ strict: Bool) -> Bool) {
        final class Noted: @unchecked Sendable { var postQuantum = "" }
        let noted = Noted()
        connection.postQuantumTrustHandler = { fingerprint in
            noted.postQuantum = fingerprint ?? ""
            return true
        }
        connection.serverTrustHandler = { fingerprint, _, strict in
            judge(ShownIdentity(classical: fingerprint, postQuantum: noted.postQuantum), strict)
        }
    }

    func start() {
        Self.installTrust(on: connection) { [weak self] shown, strict in
            guard let self, !self.locked({ self.isEnded }) else { return false }
            let isAccepted = self.judge?(shown, strict) == .accept
            self.locked {
                self.identity = shown
                if isAccepted { self.hasProvedIdentity = true } else { self.isIdentityRefused = true }
            }
            return isAccepted
        }
        connection.addDelegate(self)
        let thread = Thread { [self] in
            withPool { run() }
        }
        thread.name = "wired.link"
        thread.start()
    }

    /// Before the login is over, a refusal comes here.
    func connectionDidLogin(connection: Connection, message: P7Message) {
        locked { loginReply = message }
        // The library would wait for the rights of an account that was just refused.
        if message.name != "wired.login" { connection.abort() }
    }

    func connectionDidReceiveMessage(connection: Connection, message: P7Message) {}
    func connectionDidReceiveError(connection: Connection, message: P7Message) {}

    private func run() {
        let limit = DispatchWorkItem { [weak self] in self?.connection.abort() }
        DispatchQueue.global().asyncAfter(deadline: .now() + connectTimeout, execute: limit)
        let started = Date()
        do {
            try connection.connect(withUrl: account.url)
            limit.cancel()
            delivery.sync {}
        } catch {
            limit.cancel()
            release()
            let failure = failure(for: error, isLate: Date().timeIntervalSince(started) >= connectTimeout)
            finish { $0.onFailure?(failure) }
            return
        }
        guard let reply = locked({ loginReply }), reply.name == "wired.login" else {
            release()
            let failure = failure(for: NetworkError.invalidResponse, isLate: false)
            finish { $0.onFailure?(failure) }
            return
        }
        let greeting = Greeting(login: reply, early: connection.takeEarlyMessages(), identity: locked { identity })
        locked { heardAt = Date() }
        queue.async { [self] in
            if !locked({ isEnded }) { onOpen?(greeting) }
        }
        read()
        release()
        finish { $0.onLost?() }
    }

    /// Gives back what the connection holds, once nothing uses it: a write under way ends first,
    /// at once since the connection is aborted, and what waited on the queue of the login is let go.
    private func release() {
        connection.abort()
        outgoing.sync { connection.disconnect() }
        delivery.sync { connection.removeDelegate(self) }
    }

    private func finish(_ tell: @escaping (Link) -> Void) {
        queue.async { [self] in
            let wasEnded = locked { () -> Bool in defer { isEnded = true }; return isEnded }
            if !wasEnded { tell(self) }
            forget()
        }
    }

    private func forget() {
        judge = nil; onOpen = nil; onFailure = nil; onMessage = nil; onLost = nil
    }

    private func failure(for error: Error, isLate: Bool) -> Failure {
        if locked({ isIdentityRefused }) { return .identity }
        if let reply = locked({ loginReply }), reply.name != "wired.login" {
            if reply.name == "wired.banned" { return .login(code: "banned", detail: "") }
            let refusal = ServerRefusal(reply, spec: connection.spec)
            return .login(code: refusal.code == "login_failed" ? "login_refused" : refusal.code, detail: refusal.detail)
        }
        if isLate { return .network(code: "timeout", detail: "") }
        if let network = error as? NetworkError {
            switch network {
            case .connectionReset, .brokenPipe, .connectionAborted:
                return locked { hasProvedIdentity } ? .credentials : .network(code: "closed", detail: "")
            case .connectionRefused: return .network(code: "refused_by_host", detail: "")
            case .connectionTimedOut: return .network(code: "timeout", detail: "")
            case .dnsFailure, .invalidAddress: return .network(code: "name_not_found", detail: "")
            case .hostUnreachable, .networkUnreachable: return .network(code: "unreachable", detail: "")
            // How the library tells of a name it could not resolve: 11, or 11001 to 11004 for Windows.
            case .unknown(let errno) where errno == 11 || (11_001...11_004).contains(errno): return .network(code: "name_not_found", detail: "")
            default: break
            }
        }
        // The errors of the exchange are internal to the library: only their names can be read.
        switch Mirror(reflecting: error).children.first?.label {
        case "addressResolutionFailed": return .network(code: "name_not_found", detail: "")
        case "keyExchangeFailed" where locked({ hasProvedIdentity }): return .credentials
        case "readFailed": return .network(code: "timeout", detail: "")
        case "handshakeFailed", "keyExchangeFailed": return .network(code: "incompatible_server", detail: "")
        default: break
        }
        return .network(code: "failed", detail: Clean.line((error as? WiredError)?.message ?? error.localizedDescription, Bounds.status))
    }

    // MARK: Reading

    private func read() {
        while !locked({ isEnded }) {
            let isGoingOn = withPool { () -> Bool in
                guard let message = try? connection.readMessage() else { return false }
                locked { heardAt = Date() }
                if message.name == "wired.send_ping" {
                    let reply = P7Message(withName: "wired.ping", spec: connection.spec)
                    if let transaction = message.uint32(forField: "wired.transaction") {
                        reply.addParameter(field: "wired.transaction", value: transaction)
                    }
                    _ = send(reply)
                    return true
                }
                room.wait()
                // The semaphore outlives the link: the system stops a program that frees one in use.
                queue.async { [self, room] in
                    defer { room.signal() }
                    if !locked({ isEnded }) { withPool { onMessage?(message) } }
                }
                return true
            }
            guard isGoingOn else { return }
        }
    }

    // MARK: Writing

    /// Puts a message on its way. Returns false when too many wait already.
    func send(_ message: P7Message) -> Bool {
        let hasRoom = locked { () -> Bool in
            guard !isEnded, waitingWrites < Bounds.requests else { return false }
            waitingWrites += 1
            return true
        }
        guard hasRoom else { return false }
        outgoing.async { [self] in
            withPool {
                if connection.socket?.write(message) != true { connection.abort() }
            }
            locked { waitingWrites -= 1 }
        }
        return true
    }

    /// Ends the connection. Nothing more is told to the session.
    func close() {
        locked { isEnded = true }
        forget()
        connection.abort()
    }

    /// Ends the connection as if the server had: the session is told.
    func drop() {
        connection.abort()
    }
}

/// An error of the server, in the short form given to the program: "permission_denied".
struct ServerRefusal {
    let code: String
    let detail: String

    init(_ message: P7Message, spec: P7Spec) {
        let name = spec.error(forMessage: message)?.name ?? ""
        code = name.hasPrefix("wired.error.") ? String(name.dropFirst("wired.error.".count)) : "server_error"
        let text = Clean.line(message.string(forField: "wired.error.string"), Bounds.status)
        detail = text == name ? "" : text
    }
}
