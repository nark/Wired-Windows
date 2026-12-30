import Foundation
import WiredSwift

/// A folder with all it holds, shown as one transfer whose files take their turn among the others.
/// Runs on the queue of the engine, except the work on the disk. See the two below.
class FolderTransfer {
    static let disk = DispatchQueue(label: "fr.read-write.wired.bridge.folders")
    static let deepest = 32
    private static let reportInterval: TimeInterval = 0.25

    /// What the transfers of the session lend to a folder.
    struct Means {
        let report: (TransferEvent, _ isOver: Bool) -> Void
        let start: (Transfer.Order, @escaping (TransferEvent, Bool) -> Void) -> Transfer?
        let ready: () -> Void
    }

    let id: UInt64, remote: String, local: String
    var snapshot: TransferEvent
    unowned let session: Session
    private let means: Means
    private var toFetch: ArraySlice<Transfer.Order> = []
    private var running: [UInt64: (transfer: Transfer, event: TransferEvent)] = [:]
    private var moved: UInt64 = 0, count = 0
    var skipped: UInt32 = 0
    /// Cancelled for good: what came goes too.
    var discards = false
    private(set) var ending: String?
    private var isOver = false
    private var told = Date.distantPast

    init(id: UInt64, remote: String, local: String, name: String, isUpload: Bool, origin: String? = nil, session: Session, means: Means) {
        (self.id, self.remote, self.local, self.session, self.means) = (id, remote, local, session, means)
        snapshot = TransferEvent(transfer: id, upload: isUpload, name: name, state: "waiting", position: 0, done: 0, total: 0, speed: 0,
                                 localPath: local, remotePath: remote, files: 0, filesDone: 0, skipped: 0, origin: origin)
    }

    /// Finds what there is to do, then calls `go`, or `stop`.
    func begin() {}
    /// Once everything is there. The reason when that fails.
    func complete() -> String? { nil }
    /// What is refused for one file. The others go on.
    var refusals: Set<String> { [] }

    func go(_ orders: [Transfer.Order], there: (count: Int, size: UInt64)) {
        guard ending == nil else { return endIfDone() }
        (count, moved) = there
        snapshot.files = UInt32(clamping: orders.count + there.count)
        snapshot.state = "running"
        toFetch = orders[...]
        tell(isNow: true)
        means.ready()
        endIfDone()
    }

    var hasNext: Bool { ending == nil && !toFetch.isEmpty }

    /// The next one to start, among all the transfers of the session.
    func next() -> Transfer? {
        guard hasNext, let order = toFetch.popFirst(), let transfer = means.start(order, { [weak self] in self?.heard($0, $1) }) else { return nil }
        running[transfer.id] = (transfer, transfer.snapshot)
        return transfer
    }

    private func heard(_ event: TransferEvent, _ isOver: Bool) {
        guard running[event.transfer] != nil else { return }
        running[event.transfer]?.event = event
        guard isOver else { return tell() }
        running[event.transfer] = nil
        if event.state == "finished" {
            moved = moved.addingReportingOverflow(event.done).partialValue
            count += 1
        } else if let reason = event.reason, refusals.contains(reason) {
            skipped += 1
        } else if ending == nil {
            return stop(event.reason ?? "interrupted")
        }
        tell()
        endIfDone()
    }

    /// What was done stays, to go on later.
    func stop(_ reason: String) {
        guard ending == nil, !isOver else { return }
        ending = reason
        toFetch = []
        running.values.forEach { $0.transfer.cancel() }
        endIfDone()
    }

    func endIfDone() {
        guard !isOver, running.isEmpty else { return }
        if ending == nil {
            guard snapshot.state == "running" || snapshot.state == "queued", toFetch.isEmpty else { return }
            ending = complete()
        }
        snapshot.state = ending == nil ? "finished" : ending == "cancelled" ? "cancelled" : "failed"
        snapshot.reason = ending == "cancelled" ? nil : ending
        isOver = true
        if discards, snapshot.state == "cancelled" { clean() }
        tell(isNow: true)
    }

    func clean() {}

    func tell(isNow: Bool = false) {
        guard isNow || Date().timeIntervalSince(told) >= Self.reportInterval else { return }
        told = Date()
        let events = running.values.map(\.event)
        if !isOver, !events.isEmpty {
            let queued = events.filter { $0.state == "queued" }
            snapshot.state = queued.count == events.count ? "queued" : "running"
            snapshot.position = queued.map(\.position).min() ?? 0
        }
        snapshot.done = events.reduce(moved) { $0.addingReportingOverflow($1.done).partialValue }
        snapshot.speed = isOver ? 0 : events.reduce(0) { $0 + $1.speed }
        snapshot.filesDone = UInt32(clamping: count)
        snapshot.skipped = skipped
        means.report(snapshot, isOver)
    }
}

/// The server is asked for one folder after the other: each time it checks the rights again, and no
/// list is cut short. Everything is received in a folder of its own, which takes its name at the end;
/// asked for again after an interruption, what is already there is not fetched twice.
final class FolderDownload: FolderTransfer {
    private struct Item { let remote: String, folder: URL, name: String, size: UInt64 }
    private struct Plan { var folders: [URL], items: [Item] }

    private let working: URL
    private var plan: Plan
    private var toList: [(path: String, folder: URL, depth: Int)] = []

    override var refusals: Set<String> { ["file_not_found", "permission_denied"] }

    init(id: UInt64, remote: String, local: String, origin: String?, session: Session, means: Means) {
        let mark = Data("\(session.account.address)\n\(remote)\nfolder".utf8).sha256().toHexString().prefix(12)
        let name = Self.name(of: remote, origin, session)
        working = URL(fileURLWithPath: local, isDirectory: true).appendingPathComponent(LocalFileName.usable(for: "\(name.prefix(100)).\(mark).wiredpart"), isDirectory: true)
        plan = Plan(folders: [working], items: [])
        super.init(id: id, remote: remote, local: local, name: Self.shown(remote, origin) ?? Clean.fileName(ofPath: remote), isUpload: false, origin: origin, session: session, means: means)
        snapshot.localPath = working.path
    }

    /// Of the server, for its first folder.
    private static func name(of remote: String, _ origin: String?, _ session: Session) -> String {
        LocalFiles.usable(shown(remote, origin) ?? remote.split(separator: "/").last.map(String.init) ?? session.account.host)
    }

    /// The folder that holds all a linked server shares has the name of that server, as on screen: the server
    /// calls it "Shared by The Workshop", unless it was given another name. Never hidden. Nil for any other folder.
    static func shown(_ remote: String, _ origin: String?) -> String? {
        let steps = remote.split(separator: "/")
        guard let origin, let folder = steps.first, steps.count == 1 else { return nil }
        let usual = "Shared by " + origin.replacingOccurrences(of: "/", with: "-")
        let end = folder.dropFirst(usual.count)
        guard folder.hasPrefix(usual), end.isEmpty || end.hasPrefix(" (") else { return nil }
        let name = (origin + end).drop { $0 == "." || $0 == " " }
        return name.isEmpty ? "_" : String(name)
    }

    // MARK: What there is

    override func begin() {
        var isFolder: ObjCBool = false
        guard FileManager.default.fileExists(atPath: local, isDirectory: &isFolder), isFolder.boolValue else { return stop("folder_missing") }
        snapshot.state = "connecting"
        tell(isNow: true)
        toList = [(remote, working, 0)]
        listNext()
    }

    private func listNext() {
        guard ending == nil else { return endIfDone() }
        guard let (path, folder, depth) = toList.popLast() else { return prepare() }
        var names: Set<String> = []
        session.ask("wired.file.list_directory", ["wired.file.path": path], onMessage: { [weak self] message in
            guard message.name == "wired.file.file_list" else { return message.name == "wired.file.file_list.done" ? .finished : .notMine }
            if let self, let entry = self.session.entry(from: message) { self.add(entry, from: path, to: folder, depth, &names) }
            return .goingOn
        }, onEnd: { [weak self] failure in
            guard let self else { return }
            if let failure {
                // The first one is what was asked for. Another one may have been closed to this account.
                guard depth > 0, self.refusals.contains(failure.code) else { return self.stop(failure.code) }
                self.skipped += 1
            }
            self.listNext()
        })
    }

    private func add(_ entry: WireFileEntry, from path: String, to folder: URL, _ depth: Int, _ names: inout Set<String>) {
        guard ending == nil else { return }
        // A server that puts other folders in this one would lead anywhere.
        let start = path.hasSuffix("/") ? path : path + "/"
        guard entry.path.hasPrefix(start), !entry.path.dropFirst(start.count).contains("/"), entry.path.count > start.count else { return }
        guard plan.items.count + plan.folders.count < Bounds.files else { return stop("folder_too_large") }
        // Two names of the server can be one here: "Notes" and "notes", "a:b" and "a_b".
        let wanted = LocalFiles.usable(String(entry.path.dropFirst(start.count)))
        var name = wanted, number = 1
        while !names.insert(name.precomposedStringWithCanonicalMapping.lowercased()).inserted {
            number += 1
            name = LocalFiles.numbered(wanted, number)
        }
        if entry.kind == "file" {
            plan.items.append(.init(remote: entry.path, folder: folder, name: name, size: entry.size))
            snapshot.total = snapshot.total.addingReportingOverflow(entry.size).partialValue
        } else if ["folder", "uploads", "dropbox", "sync"].contains(entry.kind) {
            guard entry.readable, depth < Self.deepest else { return skipped += 1 }
            let inside = folder.appendingPathComponent(name, isDirectory: true)
            plan.folders.append(inside)
            toList.append((entry.path, inside, depth + 1))
        }
    }

    // MARK: The disk

    private func prepare() {
        let plan = plan
        Self.disk.async { [weak self, engine = session.engine, working] in
            var problem: String?, missing: [Item] = [], there: UInt64 = 0
            do {
                // Each comes after the one that holds it.
                for folder in plan.folders { try LocalFiles.makeFolder(folder) }
                for item in plan.items {
                    let path = item.folder.appendingPathComponent(item.name).path
                    if let size = File.sizeOfRegularFile(path) {
                        if size == item.size { there += size; continue }
                        // Received some other day, and changed on the server since.
                        try FileManager.default.removeItem(atPath: path)
                    }
                    missing.append(item)
                }
                let needed = missing.reduce(UInt64(0)) { $0.addingReportingOverflow($1.size).partialValue }
                if !LocalFiles.hasRoom(for: needed, in: working) { problem = "disk_full" }
            } catch { problem = "cannot_write" }
            engine.queue.async {
                guard let self else { return }
                self.plan.items = []
                if let problem { return self.stop(problem) }
                self.go(missing.map { .init(direction: .download, remote: $0.remote, local: $0.folder.path, size: $0.size, name: $0.name, origin: self.snapshot.origin) },
                        there: (plan.items.count - missing.count, there))
            }
        }
    }

    override func clean() { Self.disk.async { [working] in try? FileManager.default.removeItem(at: working) } }

    override func complete() -> String? {
        guard let placed = LocalFiles.place(working, as: Self.name(of: remote, snapshot.origin, session), in: URL(fileURLWithPath: local, isDirectory: true)) else { return "cannot_write" }
        snapshot.localPath = placed.path
        snapshot.name = placed.lastPathComponent
        return nil
    }
}

/// The folders are made on the server, then the files follow. One that is already there is completed:
/// what it has of the same size is left, what differs is never written over.
final class FolderUpload: FolderTransfer {
    private struct Item { let local: String, folder: String, name: String, size: UInt64 }

    private var folders: ArraySlice<String> = []
    private var items: [Item] = []
    /// What the server has already, by path.
    private var there: [String: UInt64] = [:]
    private var refused: Set<String> = []

    override var refusals: Set<String> { ["file_exists", "file_not_found", "permission_denied", "cannot_read"] }

    init(id: UInt64, folder: String, local: String, session: Session, means: Means) {
        let name = URL(fileURLWithPath: local).lastPathComponent
        super.init(id: id, remote: folder.hasSuffix("/") ? folder + name : "\(folder)/\(name)", local: local, name: name, isUpload: true, session: session, means: means)
    }

    override func begin() {
        snapshot.state = "connecting"
        tell(isNow: true)
        Self.disk.async { [weak self, engine = session.engine, remote, local] in
            let found = Self.look(in: local, as: remote)
            engine.queue.async {
                guard let self else { return }
                switch found {
                case .failure(let failure): self.stop(failure.code)
                case .success(let found):
                    self.items = found.items
                    self.skipped = found.skipped
                    self.snapshot.total = found.items.reduce(0) { $0.addingReportingOverflow($1.size).partialValue }
                    self.folders = found.folders[...]
                    self.makeNext()
                }
            }
        }
    }

    /// Not what the system hides, nor what a link leads to: it may be anywhere on the disk.
    private static func look(in local: String, as remote: String) -> Result<(folders: [String], items: [Item], skipped: UInt32), Session.Failure> {
        let manager = FileManager.default
        guard (try? manager.attributesOfItem(atPath: local))?[.type] as? FileAttributeType == .typeDirectory else { return .failure(.init(code: "cannot_read")) }
        var folders: [String] = [], items: [Item] = [], skipped: UInt32 = 0
        var toRead = [(local, remote, 0)]
        while let (path, target, depth) = toRead.popLast() {
            guard let names = try? manager.contentsOfDirectory(atPath: path) else {
                if depth == 0 { return .failure(.init(code: "cannot_read")) }
                skipped += 1
                continue
            }
            folders.append(target)
            for name in names.sorted() where !name.hasPrefix(".") && !name.hasSuffix(".wiredpart") && !["desktop.ini", "thumbs.db"].contains(name.lowercased()) {
                let inside = URL(fileURLWithPath: path, isDirectory: true).appendingPathComponent(name).path
                let attributes = try? manager.attributesOfItem(atPath: inside)
                switch attributes?[.type] as? FileAttributeType {
                case .typeDirectory? where depth < deepest: toRead.append((inside, "\(target)/\(name)", depth + 1))
                case .typeRegular?: items.append(.init(local: inside, folder: target, name: name, size: (attributes?[.size] as? NSNumber)?.uint64Value ?? 0))
                default: skipped += 1
                }
                guard items.count + folders.count + toRead.count < Bounds.files else { return .failure(.init(code: "folder_too_large")) }
            }
        }
        return .success((folders, items, skipped))
    }

    private func makeNext() {
        guard ending == nil else { return endIfDone() }
        guard let folder = folders.popFirst() else { return send() }
        // In one that was refused, nothing can be made.
        guard !refused.contains(where: { folder.hasPrefix($0 + "/") }) else { refused.insert(folder); return makeNext() }
        session.ask("wired.file.create_directory", ["wired.file.path": folder], onEnd: { [weak self] failure in
            guard let self else { return }
            guard let failure else { return self.makeNext() }
            if failure.code == "file_exists" { return self.look(at: folder) }
            guard folder != self.remote, self.refusals.contains(failure.code) else { return self.stop(failure.code) }
            self.refused.insert(folder)
            self.makeNext()
        })
    }

    private func look(at folder: String) {
        session.ask("wired.file.list_directory", ["wired.file.path": folder], onMessage: { [weak self] message in
            guard message.name == "wired.file.file_list" else { return message.name == "wired.file.file_list.done" ? .finished : .notMine }
            if let self, self.there.count < Bounds.files, let entry = self.session.entry(from: message) { self.there[entry.path] = entry.size }
            return .goingOn
        }, onEnd: { [weak self] failure in
            guard let self else { return }
            // A drop box takes files without showing those it has.
            if let failure, failure.code != "permission_denied" { return self.stop(failure.code) }
            self.makeNext()
        })
    }

    private func send() {
        var orders: [Transfer.Order] = [], count = 0, size: UInt64 = 0
        for item in items {
            let path = "\(item.folder)/\(item.name)"
            if refused.contains(item.folder) { skipped += 1 } else if let known = there[path] {
                if known == item.size { count += 1; size = size.addingReportingOverflow(known).partialValue } else { skipped += 1 }
            } else { orders.append(.init(direction: .upload, remote: path, local: item.local, size: item.size)) }
        }
        items = []
        go(orders, there: (count, size))
    }
}
