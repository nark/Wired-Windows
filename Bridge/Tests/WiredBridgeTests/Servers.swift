import Foundation
import SocketSwift
import WiredSwift
import XCTest

func freePort() throws -> Int {
    let socket = try Socket.tcpListening(port: 0, address: "127.0.0.1")
    defer { socket.close() }
    return Int(try socket.port())
}

/// The real server, built from the same sources, on 127.0.0.1 only and in a folder of its own.
final class RealServer {
    let folder: URL
    let port: Int
    private(set) var adminPassword = ""
    private var process: Process?
    var files: URL { folder.appendingPathComponent("files") }

    private var specification = Paths.specification

    /// `version`: of the protocol, for a server that is not of today.
    init(strict: Bool = true, version: String? = nil, name: String = "Bridge Trial") throws {
        guard let path = ProcessInfo.processInfo.environment["WIRED3_SERVER"] else { throw XCTSkip("WIRED3_SERVER does not name the server to try with") }
        folder = FileManager.default.temporaryDirectory.appendingPathComponent("wired-bridge-server-\(UUID().uuidString)")
        port = try freePort()
        try FileManager.default.createDirectory(at: folder.appendingPathComponent("etc"), withIntermediateDirectories: true)
        try FileManager.default.createDirectory(at: files, withIntermediateDirectories: true)
        try """
        [server]
        files = \(files.path)
        name = \(name)
        description = A server for the tests of the bridge
        port = \(port)
        listen_address = 127.0.0.1

        [settings]
        register_with_trackers = no
        trackers = []
        reindex_interval = 0

        [advanced]
        compression = ALL
        cipher = SECURE_ONLY
        checksum = SECURE_ONLY

        [security]
        strict_identity = \(strict ? "yes" : "no")
        """.write(to: folder.appendingPathComponent("etc/config.ini"), atomically: true, encoding: .utf8)
        if let version {
            let now = try String(contentsOf: Paths.specification, encoding: .utf8)
            specification = folder.appendingPathComponent("wired.xml")
            try now.replacingOccurrences(of: #"version="3\.\d+">"#, with: "version=\"\(version)\">", options: .regularExpression, range: now.range(of: #"version="3\.\d+">"#, options: .regularExpression)).write(to: specification, atomically: true, encoding: .utf8)
        }
        try start(path)
    }

    func start(_ path: String? = nil) throws {
        let log = folder.appendingPathComponent("output.log")
        if !FileManager.default.fileExists(atPath: log.path) { FileManager.default.createFile(atPath: log.path, contents: nil, attributes: [.posixPermissions: 0o600]) }
        let output = try FileHandle(forWritingTo: log)
        output.seekToEndOfFile()
        let process = Process()
        process.executableURL = URL(fileURLWithPath: path ?? ProcessInfo.processInfo.environment["WIRED3_SERVER"]!)
        process.arguments = ["--working-directory", folder.path, "--spec", specification.path]
        process.currentDirectoryURL = folder
        process.standardOutput = output
        process.standardError = output
        try process.run()
        self.process = process
        let isListening = eventually(20) {
            guard let socket = try? Socket(.inet) else { return false }
            defer { socket.close() }
            return (try? socket.connect(port: Port(self.port), address: "127.0.0.1")) != nil
        }
        guard isListening else { throw XCTSkip("the server did not start: \(String((try? String(contentsOf: log, encoding: .utf8))?.suffix(600) ?? ""))") }
        let text = try String(contentsOf: log, encoding: .utf8)
        if let start = text.range(of: "INITIAL ADMIN PASSWORD: ") { adminPassword = String(text[start.upperBound...].prefix(16)) }
        guard !adminPassword.isEmpty else { throw XCTSkip("the server gave no password for its administrator") }
    }

    func stop() {
        process?.terminate()
        process?.waitUntilExit()
        process = nil
    }

    /// Freezes it, as a computer that sleeps, and wakes it.
    func freeze(_ isFrozen: Bool) { if let process { kill(process.processIdentifier, isFrozen ? SIGSTOP : SIGCONT) } }

    func remove() {
        freeze(false)
        stop()
        try? FileManager.default.removeItem(at: folder)
    }

    /// An account able to do what these tests need.
    func addAccount(_ name: String, password: String) throws {
        let connection = Connection(withSpec: P7Spec(withPath: Paths.specification.path))
        connection.interactive = false
        connection.deliveryQueue = DispatchQueue(label: "test.admin")
        let url = Url(withString: "wired://localhost")
        (url.hostname, url.port, url.login, url.password) = ("127.0.0.1", port, "admin", adminPassword)
        try connection.connect(withUrl: url)
        defer { connection.disconnect() }
        let message = P7Message(withName: "wired.account.create_user", spec: connection.spec)
        for (field, value) in ["name": name, "password": password.sha256(), "full_name": name, "comment": "", "group": "", "color": UInt32(0)] as [String: Any] {
            message.addParameter(field: "wired.account.\(field)", value: value)
        }
        message.addParameter(field: "wired.account.groups", value: [String]())
        for privilege in ["user.get_info", "message.send_messages", "message.send_offline_messages", "board.read_boards", "board.add_threads", "board.add_posts",
                          "board.add_boards", "transfer.download_files", "transfer.upload_files", "transfer.upload_anywhere", "file.list_files",
                          "file.get_info", "file.create_directories", "file.move_files", "file.delete_files", "chat.set_topic", "chat.create_public_chats", "attachment.upload",
                          "chat.create_chats", "chat.add_reactions", "board.add_reactions", "board.edit_own_threads_and_posts", "board.delete_own_threads_and_posts", "account.change_password", "file.search_files", "board.search_boards"] {
            message.addParameter(field: "wired.account.\(privilege)", value: true)
        }
        try exchange(message, on: connection)
    }

    /// Asks something as the administrator.
    func asAdministrator(_ name: String, _ fields: [String: Any]) throws { try ask(name, fields, login: "admin", password: adminPassword) }

    func ask(_ name: String, _ fields: [String: Any], login: String, password: String) throws {
        let connection = Connection(withSpec: P7Spec(withPath: Paths.specification.path))
        connection.interactive = false
        connection.deliveryQueue = DispatchQueue(label: "test.admin")
        let url = Url(withString: "wired://localhost")
        (url.hostname, url.port, url.login, url.password) = ("127.0.0.1", port, login, password)
        try connection.connect(withUrl: url)
        defer { connection.disconnect() }
        let message = P7Message(withName: name, spec: connection.spec)
        for (field, value) in fields { message.addParameter(field: field, value: value) }
        try exchange(message, on: connection)
    }

    private func exchange(_ message: P7Message, on connection: Connection) throws {
        connection.send(message: message)
        while true {
            let answer = try connection.socket.readMessage(timeout: 10, enforceDeadline: true)
            if answer.name == "wired.error" { throw NSError(domain: answer.string(forField: "wired.error.string") ?? "wired.error", code: 1) }
            if answer.name == "wired.okay" || answer.uint32(forField: "wired.transaction") != nil { return }
        }
    }
}

/// A server that does what the test wants, honest or not. One thread per connection.
final class FakeServer {
    struct Peer {
        let socket: P7Socket
        let spec: P7Spec

        func write(_ name: String, _ fields: [String: Any] = [:], transaction: UInt32? = nil) {
            let message = P7Message(withName: name, spec: spec)
            for (field, value) in fields { message.addParameter(field: field, value: value) }
            if let transaction { message.addParameter(field: "wired.transaction", value: transaction) }
            _ = socket.write(message)
        }

        func read() throws -> P7Message { try socket.readMessage(timeout: 20, enforceDeadline: true) }

        /// Everything until the login, included.
        func login(serverName: String = "Fake", info: [String: Any] = [:]) throws {
            var isWaiting = true
            while isWaiting {
                let message = try read()
                let transaction = message.uint32(forField: "wired.transaction")
                switch message.name {
                case "wired.client_info":
                    var fields: [String: Any] = [
                        "wired.info.application.name": "Fake", "wired.info.application.version": "1", "wired.info.application.build": "1",
                        "wired.info.os.name": "None", "wired.info.os.version": "0", "wired.info.arch": "none", "wired.info.supports_rsrc": false,
                        "wired.info.name": serverName, "wired.info.description": "", "wired.info.banner": Data(),
                        "wired.info.start_time": Date(), "wired.info.files.count": UInt64(0), "wired.info.files.size": UInt64(0)
                    ]
                    fields.merge(info) { $1 }
                    write("wired.server_info", fields, transaction: transaction)
                case "wired.send_login":
                    write("wired.login", ["wired.user.id": UInt32(77)], transaction: transaction)
                    write("wired.account.privileges", ["wired.account.name": "guest", "wired.account.user.get_info": true], transaction: transaction)
                    isWaiting = false
                default:
                    write("wired.okay", transaction: transaction)
                }
            }
        }

        /// Answers what the bridge asks at login: one chat, with the people given.
        func welcome(people: [(id: UInt32, nick: String)] = [], chat: String = "Main") throws {
            while true {
                let message = try read()
                let transaction = message.uint32(forField: "wired.transaction")
                switch message.name {
                case "wired.chat.get_chats":
                    write("wired.chat.chat_list", ["wired.chat.id": UInt32(1), "wired.chat.name": chat], transaction: transaction)
                    write("wired.chat.chat_list.done", transaction: transaction)
                case "wired.chat.join_chat":
                    for person in [(id: UInt32(77), nick: "Tester")] + people {
                        write("wired.chat.user_list", ["wired.chat.id": UInt32(1), "wired.user.id": person.id, "wired.user.nick": person.nick,
                                                       "wired.user.status": "", "wired.user.idle": false, "wired.user.icon": Data()], transaction: transaction)
                    }
                    write("wired.chat.user_list.done", ["wired.chat.id": UInt32(1)], transaction: transaction)
                    return
                default:
                    write("wired.okay", transaction: transaction)
                }
            }
        }
    }

    private final class Accounts: SocketPasswordDelegate {
        func passwordForUsername(username: String) -> String? { "".sha256() }
        func passwordSaltForUsername(username: String) -> String? { nil }
        func isLegacyUser(username: String) -> Bool { false }
    }

    let listener: Socket
    let port: Int
    private let accounts = Accounts()
    private let lock = NSLock()
    private var isStopped = false
    private var peers: [P7Socket] = []
    private var raw: [Socket] = []
    private(set) var connectionCount = 0

    /// `identity`: nil for a server that proves none.
    init(identity: ServerIdentityProvider?, _ serve: @escaping (Peer, _ number: Int) throws -> Void) throws {
        listener = try Socket.tcpListening(port: 0, address: "127.0.0.1")
        port = Int(try listener.port())
        accept { [accounts] native, number in
            let socket = P7Socket(socket: native, spec: P7Spec(withPath: Paths.specification.path))
            socket.passwordProvider = accounts
            socket.identityProvider = identity
            self.lock.withLock { self.peers.append(socket) }
            defer { socket.disconnect() }
            try socket.accept(compression: .ALL, cipher: .SECURE_ONLY, checksum: .SECURE_ONLY)
            try serve(Peer(socket: socket, spec: socket.spec), number)
        }
    }

    /// Bytes only: what answers may not even be a server.
    init(raw serve: @escaping (Socket, _ number: Int) throws -> Void) throws {
        listener = try Socket.tcpListening(port: 0, address: "127.0.0.1")
        port = Int(try listener.port())
        accept { native, number in
            defer { native.close() }
            try serve(native, number)
        }
    }

    private func accept(_ serve: @escaping (Socket, Int) throws -> Void) {
        Thread { [listener] in
            while let native = try? listener.accept() {
                let number = self.lock.withLock { () -> Int? in
                    guard !self.isStopped else { return nil }
                    self.connectionCount += 1
                    return self.connectionCount
                }
                guard let number else { return }
                Thread { try? serve(native, number) }.start()
            }
        }.start()
    }

    func stop() {
        lock.lock()
        isStopped = true
        let open = peers
        peers = []
        lock.unlock()
        open.forEach { $0.disconnect() }
        listener.close()
    }
}

/// The identity of a server, whose post-quantum half and strictness are chosen.
final class FakeIdentity: ServerIdentityProvider {
    private let identity: ServerIdentity
    let strictIdentity: Bool
    private let isPostQuantum: Bool

    init(strict: Bool, postQuantum: Bool = true, folder: URL) throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        identity = try XCTUnwrap(ServerIdentity(workingDirectory: folder.path))
        strictIdentity = strict
        isPostQuantum = postQuantum
    }

    var fingerprint: String { identity.fingerprint }
    var identityPublicKey: Data { identity.identityPublicKey }
    func signWithIdentity(data: Data) -> Data? { identity.signWithIdentity(data: data) }
    var postQuantumIdentityPublicKey: Data? { isPostQuantum ? identity.postQuantumIdentityPublicKey : nil }
    func signWithPostQuantumIdentity(data: Data) -> Data? { isPostQuantum ? identity.signWithPostQuantumIdentity(data: data) : nil }
}
