import Foundation
import WiredSwift

/// The pictures and files that go with a message. They travel on the connection of the session, by
/// small pieces: the server takes 16 MB for one, and the chat goes on meanwhile.
extension Session {
    private struct FileToSend {
        let name: String, mediaType: String, content: Data, sha256: String
    }

    private static let reading = DispatchQueue(label: "fr.read-write.wired.bridge.attachments")

    // MARK: Sending

    /// Leaves the files on the server one after the other, then gives their numbers. When one does not
    /// go, `request` is told, and nothing is said.
    func sendFiles(_ paths: [String], to target: [String: Any], request: UInt64, then: @escaping ([String]) -> Void) {
        guard !paths.isEmpty else { return then([]) }
        guard paths.count <= Bounds.attachmentsSent else { return finish(request, .init(code: "too_many_files")) }
        guard serverKnows("wired.attachment.create") else { return finish(request, .init(code: "not_supported")) }
        // The disk may be slow, or a network one: not on the queue that serves everyone.
        Self.reading.async { [self] in
            let read = Self.read(paths)
            engine.queue.async { [self] in
                guard state == .online else { return finish(request, .notConnected) }
                switch read {
                case .failure(let failure): finish(request, failure)
                case .success(let files): send(files, ids: [], to: target, request: request, then: then)
                }
            }
        }
    }

    private static func read(_ paths: [String]) -> Result<[FileToSend], Failure> {
        var files: [FileToSend] = [], total = 0
        for path in paths {
            guard let attributes = try? FileManager.default.attributesOfItem(atPath: path), attributes[.type] as? FileAttributeType == .typeRegular,
                  let size = (attributes[.size] as? NSNumber)?.intValue else { return .failure(.init(code: "cannot_read", detail: Clean.fileName(ofPath: path))) }
            total += size
            guard size > 0 else { return .failure(.init(code: "empty_file")) }
            guard size <= Bounds.attachment, total <= Bounds.attachmentsSentTogether else { return .failure(.init(code: "file_too_large")) }
            guard let content = FileManager.default.contents(atPath: path), content.count == size else { return .failure(.init(code: "cannot_read")) }
            let name = URL(fileURLWithPath: path).lastPathComponent
            files.append(.init(name: name, mediaType: mediaType(of: name), content: content, sha256: content.sha256().toHexString()))
        }
        return .success(files)
    }

    static func mediaType(of name: String) -> String {
        switch (name as NSString).pathExtension.lowercased() {
        case "png": return "image/png"
        case "jpg", "jpeg": return "image/jpeg"
        case "gif": return "image/gif"
        case "webp": return "image/webp"
        case "heic": return "image/heic"
        case "bmp": return "image/bmp"
        case "tif", "tiff": return "image/tiff"
        case "pdf": return "application/pdf"
        case "txt", "md", "log": return "text/plain"
        case "zip": return "application/zip"
        case "mp3": return "audio/mpeg"
        case "mp4": return "video/mp4"
        default: return "application/octet-stream"
        }
    }

    private func send(_ files: [FileToSend], ids: [String], to target: [String: Any], request: UInt64, then: @escaping ([String]) -> Void) {
        guard let file = files.first else { return then(ids) }
        var fields = target
        fields["wired.attachment.name"] = file.name
        fields["wired.attachment.media_type"] = file.mediaType
        fields["wired.attachment.size"] = UInt64(file.content.count)
        fields["wired.attachment.sha256"] = file.sha256
        var id: String?
        ask("wired.attachment.create", fields, onMessage: { message in
            guard message.name == "wired.attachment.created" else { return .notMine }
            id = message.uuid(forField: "wired.attachment.id")
            return .finished
        }, onEnd: { [weak self] failure in
            guard let self else { return }
            guard failure == nil, let id, UUID(uuidString: id) != nil else { return self.finish(request, failure ?? .init(code: "invalid_answer")) }
            self.sendPiece(of: file, id: id, from: 0, request: request) {
                self.conversations.sent[id.uppercased()] = WireAttachment(id: id, name: Clean.line(file.name), mediaType: file.mediaType, size: UInt64(file.content.count),
                                                                          sha256: file.sha256, preview: file.mediaType.hasPrefix("image/") && file.content.count <= 1024 * 1024)
                self.send(Array(files.dropFirst()), ids: ids + [id], to: target, request: request, then: then)
            }
        })
    }

    /// The next piece leaves once the server has the former: a slow link is never filled with a file.
    private func sendPiece(of file: FileToSend, id: String, from offset: Int, request: UInt64, then: @escaping () -> Void) {
        guard offset < file.content.count else {
            ask("wired.attachment.complete", ["wired.attachment.id": id], onMessage: { $0.name == "wired.attachment.completed" ? .finished : .notMine }, onEnd: { [weak self] failure in
                if let failure { self?.finish(request, failure) } else { then() }
            })
            return
        }
        let end = min(offset + Bounds.attachmentChunk, file.content.count)
        let piece = file.content.subdata(in: offset..<end)
        ask("wired.attachment.upload", ["wired.attachment.id": id, "wired.attachment.offset": UInt64(offset), "wired.attachment.data": piece], onEnd: { [weak self] failure in
            if let failure { self?.finish(request, failure) } else { self?.sendPiece(of: file, id: id, from: end, request: request, then: then) }
        })
    }

    /// What was just sent, for the line the program shows.
    func sentFiles(_ ids: [String]) -> [WireAttachment] {
        defer { for id in ids { conversations.sent[id.uppercased()] = nil } }
        return ids.compactMap { conversations.sent[$0.uppercased()] }
    }

    // MARK: Receiving

    /// The preview the server makes, or the whole picture when it makes none and the program wants it.
    func showAttachment(_ command: AttachmentShowCommand, request: UInt64) {
        guard UUID(uuidString: command.attachment) != nil else { return finish(request, .init(code: "file_not_found")) }
        if command.whole {
            fetch(command.attachment, request: request) { [weak self] data in
                self?.emit(AttachmentShownEvent(attachment: command.attachment, data: data))
                self?.finish(request)
            }
            return
        }
        ask("wired.attachment.get_preview", ["wired.attachment.id": command.attachment], request: request, onMessage: { [weak self] message in
            guard message.name == "wired.attachment.preview" else { return .notMine }
            if let data = message.data(forField: "wired.attachment.data"), data.count <= Bounds.attachment {
                self?.emit(AttachmentShownEvent(attachment: command.attachment, data: data))
            }
            return .finished
        })
    }

    func saveAttachment(_ command: AttachmentSaveCommand, request: UInt64) {
        guard UUID(uuidString: command.attachment) != nil, !command.folder.isEmpty else { return finish(request, .init(code: "file_not_found")) }
        let host = account.host
        fetch(command.attachment, request: request) { [weak self] data in
            Self.reading.async {
                // What the message announced: a server cannot give another file in its place without it being seen.
                let isRight = command.sha256.isEmpty || data.sha256().toHexString().caseInsensitiveCompare(command.sha256) == .orderedSame
                let path = isRight ? Self.write(data, as: command.name, in: command.folder, host: host) : nil
                guard let self else { return }
                self.engine.queue.async {
                    if let path { self.emit(AttachmentSavedEvent(attachment: command.attachment, path: path)) }
                    self.finish(request, path != nil ? nil : .init(code: isRight ? "cannot_write" : "invalid_answer"))
                }
            }
        }
    }

    private static func write(_ data: Data, as name: String, in folder: String, host: String) -> String? {
        let folder = URL(fileURLWithPath: folder, isDirectory: true)
        let partial = folder.appendingPathComponent(UUID().uuidString + ".wiredpart")
        guard FileManager.default.createFile(atPath: partial.path, contents: nil) else { return nil }
        MarkOfTheWeb.set(on: partial.path, host: host)
        do {
            let handle = try LocalFiles.writing(partial)
            try handle.write(contentsOf: data)
            try handle.close()
        } catch {
            try? FileManager.default.removeItem(at: partial)
            return nil
        }
        guard let placed = LocalFiles.place(partial, as: LocalFiles.usable(name), in: folder) else {
            try? FileManager.default.removeItem(at: partial)
            return nil
        }
        return placed.path
    }

    /// The whole of an attachment, by pieces. `request` is told of a failure.
    private func fetch(_ id: String, _ collected: Data = Data(), request: UInt64, then: @escaping (Data) -> Void) {
        var piece: Data?, isComplete = false
        ask("wired.attachment.get_data", ["wired.attachment.id": id, "wired.attachment.offset": UInt64(collected.count), "wired.attachment.length": UInt32(Bounds.attachmentChunk)],
            onMessage: { message in
                guard message.name == "wired.attachment.data" else { return .notMine }
                piece = message.data(forField: "wired.attachment.data")
                isComplete = message.bool(forField: "wired.attachment.complete") ?? false
                return .finished
            }, onEnd: { [weak self] failure in
                guard let self else { return }
                if let failure { return self.finish(request, failure) }
                // A server that never says it is over must fill neither the memory nor the time.
                guard let piece, isComplete || !piece.isEmpty, collected.count + piece.count <= Bounds.attachment else { return self.finish(request, .init(code: "invalid_answer")) }
                if isComplete { then(collected + piece) } else { self.fetch(id, collected + piece, request: request, then: then) }
            })
    }
}
