import Foundation
import WiredSwift
#if os(Windows)
import WinSDK
#endif

/// Downloads and uploads of a session: each has a connection and a thread of its own, as the
/// protocol asks. Runs on the queue of the engine; the work itself is in `Transfer`.
final class Transfers {
    static let atOnce = 3
    static let waitingAtMost = 10_000

    private unowned let session: Session
    private var running: [UInt64: Transfer] = [:]
    private var waiting: [Transfer] = []
    private var folders: [FolderTransfer] = []
    private static let numbers = Numbers()

    init(session: Session) { self.session = session }

    func download(_ command: TransferDownloadCommand, request: UInt64) {
        guard let path = Clean.path(command.path), !command.folder.isEmpty else { return session.finish(request, .init(code: "file_not_found")) }
        add(.init(direction: .download, remote: path, local: command.folder, size: command.size ?? 0), request)
    }

    func downloadFolder(_ command: TransferDownloadCommand, request: UInt64) {
        guard let path = Clean.path(command.path), !command.folder.isEmpty else { return session.finish(request, .init(code: "file_not_found")) }
        add(request) { FolderDownload(id: Self.numbers.next(), remote: path, local: command.folder, session: self.session, means: $0) }
    }

    func uploadFolder(_ command: TransferUploadCommand, request: UInt64) {
        guard let folder = Clean.path(command.folder), !command.file.isEmpty else { return session.finish(request, .init(code: "file_not_found")) }
        add(request) { FolderUpload(id: Self.numbers.next(), folder: folder, local: command.file, session: self.session, means: $0) }
    }

    private func add(_ request: UInt64, _ make: (FolderTransfer.Means) -> FolderTransfer) {
        guard let identity = session.acceptedIdentity else { return session.finish(request, .notConnected) }
        guard folders.count < 100 else { return session.finish(request, .init(code: "busy")) }
        let folder = make(.init(report: { [weak self, weak session] event, isOver in
            guard let self, let session else { return }
            session.emit(event)
            if isOver { self.folders.removeAll { $0.id == event.transfer } }
        }, start: { [weak self, weak session] order, report in
            guard let self, let session else { return nil }
            // Each file is a transfer like the others, that only the folder hears of.
            return Transfer(id: Self.numbers.next(), order: order, account: session.account, identity: identity, engine: session.engine) { [weak self] event, isOver in
                if isOver { self?.running[event.transfer] = nil }
                report(event, isOver)
                if isOver { self?.startNext() }
            }
        }, ready: { [weak self] in self?.startNext() }))
        guard !folders.contains(where: { $0.remote == folder.remote && $0.local == folder.local }) else { return session.finish(request, .init(code: "already_running")) }
        folders.append(folder)
        session.finish(request)
        session.emit(folder.snapshot)
        folder.begin()
    }

    func upload(_ command: TransferUploadCommand, request: UInt64) {
        guard let folder = Clean.path(command.folder), !command.file.isEmpty else { return session.finish(request, .init(code: "file_not_found")) }
        let name = URL(fileURLWithPath: command.file).lastPathComponent
        add(.init(direction: .upload, remote: folder.hasSuffix("/") ? folder + name : "\(folder)/\(name)", local: command.file, size: 0), request)
    }

    private func add(_ order: Transfer.Order, _ request: UInt64) {
        guard let identity = session.acceptedIdentity else { return session.finish(request, .notConnected) }
        guard waiting.count < Self.waitingAtMost else { return session.finish(request, .init(code: "busy")) }
        guard !(Array(running.values) + waiting).contains(where: { $0.order == order }) else {
            return session.finish(request, .init(code: "already_running"))
        }
        let session = session
        let transfer = Transfer(id: Self.numbers.next(), order: order, account: session.account, identity: identity, engine: session.engine) {
            // The thread of a transfer outlives a closed session by an instant.
            [weak self, weak session] event, isOver in
            guard let self, let session else { return }
            session.emit(event)
            if isOver, self.running.removeValue(forKey: event.transfer) != nil { self.startNext() }
        }
        waiting.append(transfer)
        session.finish(request)
        session.emit(transfer.snapshot)
        startNext()
    }

    private func startNext() {
        while running.count < Self.atOnce, !waiting.isEmpty {
            let next = waiting.removeFirst()
            running[next.id] = next
            next.start()
        }
        // The files of a folder leave their turn to those asked for one by one, and to the other folders.
        while running.count < Self.atOnce, let index = folders.firstIndex(where: \.hasNext), let next = folders[index].next() {
            folders.append(folders.remove(at: index))
            running[next.id] = next
            next.start()
        }
    }

    /// `discard`: what came is not kept to go on later.
    func cancel(_ id: UInt64, discard: Bool, request: UInt64) {
        if let index = waiting.firstIndex(where: { $0.id == id }) {
            let transfer = waiting.remove(at: index)
            transfer.snapshot.state = "cancelled"
            session.emit(transfer.snapshot)
        } else if let folder = folders.first(where: { $0.id == id }) {
            folder.discards = discard
            folder.stop("cancelled")
        } else if let transfer = running[id] {
            transfer.cancel(discard: discard)
        } else {
            return session.finish(request, .init(code: "transfer_not_found"))
        }
        session.finish(request)
    }

    /// Those that run have connections of their own, and tell by themselves if these are lost too.
    /// Those that wait would start without knowing whether the server is still the same.
    func sessionEnded() {
        for transfer in waiting {
            transfer.snapshot.state = "failed"
            transfer.snapshot.reason = "not_connected"
            session.emit(transfer.snapshot)
        }
        waiting = []
        folders.forEach { $0.stop("not_connected") }
    }

    func cancelAll() {
        for transfer in waiting {
            transfer.snapshot.state = "cancelled"
            session.emit(transfer.snapshot)
        }
        waiting = []
        folders.forEach { $0.stop("cancelled") }
        running.values.forEach { $0.cancel() }
    }
}

final class Transfer: @unchecked Sendable {
    struct Order: Equatable {
        enum Direction { case download, upload }
        let direction: Direction
        /// The path on the server, as the server writes it.
        let remote: String
        /// The folder of a download, the file of an upload.
        let local: String
        let size: UInt64
        /// How to name it here, when that was decided before.
        var name: String?
    }

    struct Failure: Error { let reason: String }

    let id: UInt64
    let order: Order
    /// On the queue until the start, on the thread of the transfer afterwards.
    var snapshot: TransferEvent
    private let account: Account
    private let identity: ShownIdentity
    private let engine: Engine
    private let report: (TransferEvent, _ isOver: Bool) -> Void
    private let isCancelled = Flag()
    private let isDiscarded = Flag()
    private let connection: CountedConnection
    private let presentation: Presentation

    private static let silence: TimeInterval = 120
    /// A server that limits uploads reads them slowly, and answers once it has read everything: nothing moves for a long
    /// time, and all is well. The system notices by itself a server that is gone.
    private static let slowServer: TimeInterval = 3_600
    #if os(Windows)
    /// How long a block may stay without progress. The library cannot tell there whether the server still answers.
    private static let stall = slowServer
    #else
    private static let stall = silence
    #endif
    private static let reportInterval: TimeInterval = 0.25
    /// Two transfers must not write in the same file.
    private static let destinations = Destinations()

    init(id: UInt64, order: Order, account: Account, identity: ShownIdentity, engine: Engine, report: @escaping (TransferEvent, Bool) -> Void) {
        self.id = id
        self.order = order
        self.account = account
        self.identity = identity
        self.engine = engine
        self.report = report
        presentation = Presentation(engine.application)
        connection = CountedConnection(withSpec: engine.spec)
        // From the start: a transfer that fails before it connects ends its connection too.
        connection.deliveryQueue = DispatchQueue(label: "fr.read-write.wired.bridge.transfer")
        snapshot = TransferEvent(transfer: id, upload: order.direction == .upload, name: Clean.fileName(ofPath: order.remote), state: "waiting",
                                 position: 0, done: 0, total: order.size, speed: 0,
                                 localPath: order.direction == .upload ? order.local : "", remotePath: order.remote)
    }

    func cancel(discard: Bool = false) {
        if discard { isDiscarded.set() }
        isCancelled.set()
        connection.abort()
    }

    func start() {
        let thread = Thread { [self] in withPool { run() } }
        thread.name = "wired.transfer"
        thread.start()
    }

    private func tell(isOver: Bool = false) {
        let event = snapshot
        engine.queue.async { [report] in report(event, isOver) }
    }

    private func run() {
        do {
            guard !isCancelled.isSet else { throw Failure(reason: "cancelled") }
            if order.direction == .download { try download() } else { try upload() }
            snapshot.state = "finished"
        } catch {
            snapshot.state = isCancelled.isSet ? "cancelled" : "failed"
            if !isCancelled.isSet { snapshot.reason = (error as? Failure)?.reason ?? "interrupted" }
        }
        if isCancelled.isSet, order.direction == .upload { dropWhatWaitsToLeave() }
        connection.disconnect()
        connection.deliveryQueue.sync {}
        // Only what this program was receiving, under the name it gave it.
        if snapshot.state == "cancelled", isDiscarded.isSet, order.direction == .download, snapshot.localPath.hasSuffix(".wiredpart") {
            try? FileManager.default.removeItem(atPath: snapshot.localPath)
        }
        snapshot.speed = 0
        tell(isOver: true)
    }

    /// What the system still holds of an upload given up is of no use, and a server that reads slowly would only see the end
    /// after it: the place would stay taken for minutes. On the other systems, the library sees to it.
    private func dropWhatWaitsToLeave() {
        #if os(Windows)
        guard let socket = connection.socket?.getNativeSocket() else { return }
        var atOnce = linger(l_onoff: 1, l_linger: 0)
        _ = withUnsafeBytes(of: &atOnce) { setsockopt(SOCKET(bitPattern: Int64(socket.fileDescriptor)), SOL_SOCKET, SO_LINGER, $0.bindMemory(to: CChar.self).baseAddress, Int32($0.count)) }
        #endif
    }

    // MARK: Connection

    private func connect() throws {
        snapshot.state = "connecting"
        tell()
        connection.interactive = false
        connection.incomingMessageLimit = Bounds.networkMessage
        connection.clientInfoDelegate = presentation
        connection.nick = account.nick
        connection.status = account.status
        // The very server the user is connected to. Nothing is asked, and nothing is learnt.
        let expected = identity
        Link.installTrust(on: connection) { shown, _ in shown == expected }

        let limit = DispatchWorkItem { [weak connection] in connection?.abort() }
        DispatchQueue.global().asyncAfter(deadline: .now() + 60, execute: limit)
        defer { limit.cancel() }
        do {
            try connection.connect(withUrl: account.url)
        } catch {
            throw Failure(reason: "not_connected")
        }
    }

    private func ask(_ name: String, _ fields: [String: Any]) throws {
        let message = P7Message(withName: name, spec: engine.spec)
        for (field, value) in fields { message.addParameter(field: field, value: value) }
        message.addParameter(field: "wired.transaction", value: UInt32(1_000_000))
        guard connection.socket?.write(message) == true else { throw Failure(reason: "interrupted") }
    }

    /// Reads until the message awaited. In the queue of the server, which can last hours, the
    /// server speaks from time to time; after a long silence it is taken for gone.
    private func wait(for name: String, atMost longest: TimeInterval = Transfer.silence) throws -> P7Message {
        var heard = Date()
        let watch = DispatchSource.makeTimerSource(queue: .global())
        let lock = NSLock()
        watch.schedule(deadline: .now() + 5, repeating: 5)
        watch.setEventHandler { [weak connection] in
            lock.lock(); let silence = Date().timeIntervalSince(heard); lock.unlock()
            if silence > longest { connection?.abort() }
        }
        watch.resume()
        defer { watch.cancel() }

        while !isCancelled.isSet {
            guard let message = try? connection.readMessage() else { throw Failure(reason: "interrupted") }
            lock.lock(); heard = Date(); lock.unlock()
            switch message.name ?? "" {
            case name:
                return message
            case "wired.transfer.queue":
                snapshot.position = message.uint32(forField: "wired.transfer.queue_position") ?? 0
                // At zero the place is ours, and the transfer is about to begin.
                snapshot.state = snapshot.position > 0 ? "queued" : "connecting"
                tell()
            case "wired.send_ping":
                let reply = P7Message(withName: "wired.ping", spec: engine.spec)
                if let transaction = message.uint32(forField: "wired.transaction") { reply.addParameter(field: "wired.transaction", value: transaction) }
                _ = connection.socket?.write(reply)
            case "wired.error":
                throw Failure(reason: ServerRefusal(message, spec: engine.spec).code)
            default:
                continue
            }
        }
        throw Failure(reason: "cancelled")
    }

    /// Tells how far it is, four times a second at most.
    private struct Progress {
        private var since = Date(), told = Date(), bytes = 0

        mutating func add(_ count: Int) -> Double? {
            bytes += count
            let now = Date()
            guard now.timeIntervalSince(told) >= Transfer.reportInterval else { return nil }
            told = now
            let elapsed = now.timeIntervalSince(since)
            let speed = Double(bytes) / elapsed
            // The speed of the last seconds, not of the whole: links change.
            if elapsed > 5 { since = now; bytes = 0 }
            return speed
        }
    }

    private func moved(_ count: Int, _ progress: inout Progress) {
        snapshot.done = snapshot.done.addingReportingOverflow(UInt64(count)).partialValue
        guard let speed = progress.add(count) else { return }
        snapshot.speed = speed
        tell()
    }

    // MARK: Download

    private func download() throws {
        let manager = FileManager.default
        var isFolder: ObjCBool = false
        guard manager.fileExists(atPath: order.local, isDirectory: &isFolder), isFolder.boolValue else { throw Failure(reason: "folder_missing") }
        // The name comes from the network: it could be a device, leave the folder, or read as another.
        let received = order.remote.split(separator: "/").last.map(String.init) ?? ""
        let name = order.name ?? LocalFiles.usable(received)
        let folder = URL(fileURLWithPath: order.local, isDirectory: true)

        // What an interrupted download received is kept, and continued for the same file only.
        let mark = Data("\(account.address)\n\(order.remote)\n\(order.size)".utf8).sha256().toHexString().prefix(12)
        let partial = folder.appendingPathComponent(LocalFileName.usable(for: String(name.prefix(180)) + ".\(mark).wiredpart"))
        guard Self.destinations.take(partial.path) else { throw Failure(reason: "already_running") }
        defer { Self.destinations.release(partial.path) }
        snapshot.localPath = partial.path

        try connect()
        let offset = File.sizeOfRegularFile(partial.path) ?? 0
        try ask("wired.transfer.download_file", ["wired.file.path": order.remote, "wired.transfer.data_offset": offset, "wired.transfer.rsrc_offset": UInt64(0)])
        let start = try wait(for: "wired.transfer.download")
        var remaining = start.uint64(forField: "wired.transfer.data") ?? 0
        var resource = start.uint64(forField: "wired.transfer.rsrc") ?? 0
        let (total, isTooLarge) = offset.addingReportingOverflow(remaining)
        guard !isTooLarge, total <= UInt64(Int64.max) else { throw Failure(reason: "invalid_answer") }
        guard LocalFiles.hasRoom(for: remaining, in: folder) else { throw Failure(reason: "disk_full") }

        if offset == 0 {
            try? manager.removeItem(at: partial)
            guard manager.createFile(atPath: partial.path, contents: nil) else { throw Failure(reason: "cannot_write") }
            MarkOfTheWeb.set(on: partial.path, host: account.host)
        }
        guard let handle = try? LocalFiles.writing(partial) else { throw Failure(reason: "cannot_write") }
        defer { try? handle.close() }
        guard (try? handle.seekToEnd()) == offset else { throw Failure(reason: "cannot_write") }

        snapshot.done = offset
        snapshot.total = total
        snapshot.state = "running"
        tell()
        var progress = Progress()
        while remaining > 0 {
            let count = try withPool { () -> Int in
                let data = try block()
                // Never more than was announced.
                let accepted = UInt64(data.count) > remaining ? data.prefix(Int(remaining)) : data
                do { try handle.write(contentsOf: accepted) } catch {
                    // There was room for it when it began: others filled the disk meanwhile.
                    throw Failure(reason: LocalFiles.hasRoom(for: remaining, in: folder) ? "cannot_write" : "disk_full")
                }
                return accepted.count
            }
            remaining -= UInt64(count)
            moved(count, &progress)
        }
        // The resource fork of an old Mac file has no place here.
        while resource > 0 { resource -= min(resource, UInt64(try withPool { try block().count })) }
        do { try handle.close() } catch { throw Failure(reason: "cannot_write") }

        guard let destination = LocalFiles.place(partial, as: name, in: folder) else { throw Failure(reason: "cannot_write") }
        snapshot.localPath = destination.path
        snapshot.name = destination.lastPathComponent
    }

    private func block() throws -> Data {
        guard !isCancelled.isSet, let data = try? connection.socket?.readOOB(timeout: Self.silence) else { throw Failure(reason: "interrupted") }
        // Empty blocks without end would keep this thread busy for nothing.
        guard !data.isEmpty else { throw Failure(reason: "invalid_answer") }
        return data
    }

    // MARK: Upload

    private func upload() throws {
        guard let size = File.sizeOfRegularFile(order.local), let handle = FileHandle(forReadingAtPath: order.local) else {
            throw Failure(reason: "cannot_read")
        }
        defer { try? handle.close() }
        snapshot.total = size
        try connect()
        try ask("wired.transfer.upload_file", ["wired.file.path": order.remote, "wired.transfer.data_size": size, "wired.transfer.rsrc_size": UInt64(0)])
        // The server says where to start: after what it holds of an interrupted upload.
        let offset = try wait(for: "wired.transfer.upload_ready").uint64(forField: "wired.transfer.data_offset") ?? 0
        guard offset <= size else { throw Failure(reason: "invalid_answer") }
        var remaining = size - offset
        try ask("wired.transfer.upload", [
            "wired.file.path": order.remote, "wired.transfer.data": remaining, "wired.transfer.rsrc": UInt64(0),
            "wired.transfer.finderinfo": Data(count: 32).base64EncodedData()
        ])
        guard (try? handle.seek(toOffset: offset)) != nil else { throw Failure(reason: "cannot_read") }

        snapshot.done = offset
        snapshot.state = "running"
        tell()
        var progress = Progress(), sizer = TransferBlockSizer()
        while remaining > 0 {
            guard !isCancelled.isSet else { throw Failure(reason: "cancelled") }
            let count = try withPool { () -> Int in
                guard let data = try? handle.read(upToCount: Int(min(remaining, UInt64(sizer.size)))), !data.isEmpty else { throw Failure(reason: "cannot_read") }
                guard let socket = connection.socket, (try? socket.writeOOB(data: data, timeout: Self.stall)) != nil else { throw Failure(reason: "interrupted") }
                return data.count
            }
            sizer.sent(count)
            remaining -= UInt64(count)
            moved(count, &progress)
        }
        try confirmUpload()
    }

    /// The server says nothing when it has everything: it answers a question once it is done.
    private func confirmUpload() throws {
        // Nothing leaves this computer any more.
        snapshot.speed = 0
        tell()
        try ask("wired.send_ping", [:])
        _ = try wait(for: "wired.ping", atMost: Self.slowServer)
    }
}

/// The files being written, in every session.
private final class Destinations: @unchecked Sendable {
    private let lock = NSLock()
    private var paths: Set<String> = []
    func take(_ path: String) -> Bool { lock.lock(); defer { lock.unlock() }; return paths.insert(path.lowercased()).inserted }
    func release(_ path: String) { lock.lock(); paths.remove(path.lowercased()); lock.unlock() }
}

extension File {
    /// nil for a folder, a device, or what does not exist.
    static func sizeOfRegularFile(_ path: String) -> UInt64? {
        guard let attributes = try? FileManager.default.attributesOfItem(atPath: path),
              attributes[.type] as? FileAttributeType == .typeRegular else { return nil }
        return (attributes[.size] as? NSNumber)?.uint64Value
    }
}

enum LocalFiles {
    /// Beyond 260 letters, Windows wants a path that says it is long. Foundation takes care of it for
    /// most of what it does; `writing`, `makeFolder` and the mark of the web are the exceptions.
    static func long(_ path: String) -> String {
        #if os(Windows)
        let path = path.replacingOccurrences(of: "/", with: "\\")
        if path.hasPrefix("\\\\?\\") { return path }
        return path.hasPrefix("\\\\") ? "\\\\?\\UNC\\" + path.dropFirst(2) : "\\\\?\\" + path
        #else
        return path
        #endif
    }

    static func writing(_ file: URL) throws -> FileHandle { try FileHandle(forWritingTo: URL(fileURLWithPath: long(file.path))) }

    /// In a folder that is there already.
    static func makeFolder(_ folder: URL) throws {
        var isFolder: ObjCBool = false
        if FileManager.default.fileExists(atPath: folder.path, isDirectory: &isFolder), isFolder.boolValue { return }
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false)
    }

    /// True as well when the system does not say.
    static func hasRoom(for size: UInt64, in folder: URL) -> Bool {
        guard let free = (try? FileManager.default.attributesOfFileSystem(forPath: folder.path))?[.systemFreeSize] as? NSNumber else { return true }
        return free.uint64Value >= size
    }

    /// A name from the network: it could be a device, leave the folder, or read as another.
    /// Composed: a server on a Mac tells "é" as an "e" and its accent, which for Windows is another name than the "é" one types.
    static func usable(_ name: String) -> String {
        LocalFileName.usable(for: String(String.UnicodeScalarView(name.unicodeScalars.map { Clean.isDirection($0) || $0.value < 0x20 ? "_" : $0 })).precomposedStringWithCanonicalMapping)
    }

    /// Gives its name to a file that is complete. Never over one that is there: another name is found.
    static func place(_ partial: URL, as name: String, in folder: URL) -> URL? {
        let manager = FileManager.default
        for attempt in 1...1_000 {
            let destination = folder.appendingPathComponent(attempt == 1 ? name : numbered(name, attempt))
            guard !manager.fileExists(atPath: destination.path) else { continue }
            do {
                try manager.moveItem(at: partial, to: destination)
                return destination
            } catch where manager.fileExists(atPath: destination.path) {
                continue
            } catch {
                return nil
            }
        }
        return nil
    }

    static func numbered(_ name: String, _ number: Int) -> String {
        let stem = (name as NSString).deletingPathExtension, ending = (name as NSString).pathExtension
        return LocalFileName.usable(for: ending.isEmpty || stem.isEmpty ? "\(name) (\(number))" : "\(stem) (\(number)).\(ending)")
    }
}

/// Tells Windows that a file comes from the network, as a browser does: SmartScreen and Office then
/// look at it before it opens. Set before the first byte, on the name it is received under.
enum MarkOfTheWeb {
    static func set(on path: String, host: String) {
        #if os(Windows)
        let content = "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=about:internet\r\n"
        guard let file = "\(LocalFiles.long(path)):Zone.Identifier".withCString(encodedAs: UTF16.self, { name in
            "wb".withCString(encodedAs: UTF16.self) { mode in _wfopen(name, mode) }
        }) else { return }
        _ = Array(content.utf8).withUnsafeBufferPointer { fwrite($0.baseAddress, 1, $0.count, file) }
        fclose(file)
        #endif
    }
}
