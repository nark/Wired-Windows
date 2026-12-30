import Foundation
import WiredSwift

/// Gives a long list to the program by pieces, as it arrives: the first lines show at once, and
/// nothing is kept here.
struct Batches<Element> {
    private var waiting: [Element] = []
    private var count = 0
    private var isFirst = true
    private(set) var isTruncated = false
    let limit: Int
    let tell: (_ elements: [Element], _ first: Bool, _ last: Bool, _ truncated: Bool) -> Void

    init(limit: Int, tell: @escaping (_ elements: [Element], _ first: Bool, _ last: Bool, _ truncated: Bool) -> Void) {
        self.limit = limit
        self.tell = tell
    }

    mutating func add(_ element: Element) {
        guard count < limit else {
            isTruncated = true
            return
        }
        count += 1
        waiting.append(element)
        if waiting.count >= Bounds.batch { give(last: false) }
    }

    mutating func give(last: Bool) {
        tell(waiting, isFirst, last, isTruncated)
        waiting = []
        isFirst = false
    }
}

// MARK: - Boards

extension Session {
    /// Not at login: on a slow link, who comes to chat does not wait for the boards. Once opened,
    /// they are opened again with each new connection.
    func openBoards(request: UInt64?) {
        // Refused to those who may only read: the boards still open.
        ask("wired.board.subscribe_boards")
        var boards: [WireBoard] = []
        ask("wired.board.get_boards", request: request, onMessage: { message in
            guard message.name == "wired.board.board_list" else { return .notMine }
            if boards.count < Bounds.boards, let path = Clean.path(message.string(forField: "wired.board.board")) {
                boards.append(.init(path: path, readable: message.bool(forField: "wired.board.readable") ?? true,
                                    writable: message.bool(forField: "wired.board.writable") ?? false,
                                    origin: Self.server(message, "wired.federation.origin"), available: message.bool(forField: "wired.federation.available"),
                                    sharedWith: Self.readers(message)))
            }
            return .goingOn
        }, onEnd: { [weak self] failure in
            if failure == nil { self?.emit(BoardsEvent(boards: boards)) }
        })
    }

    private func thread(from message: P7Message) -> WireThreadSummary? {
        guard let id = message.uuid(forField: "wired.board.thread"), id.utf8.count <= 64 else { return nil }
        return WireThreadSummary(
            id: Clean.line(id), board: Clean.path(message.string(forField: "wired.board.board")) ?? "",
            subject: Clean.line(message.string(forField: "wired.board.subject"), Bounds.status),
            nick: Clean.line(message.string(forField: "wired.user.nick")), own: message.bool(forField: "wired.board.own_thread") ?? false,
            replies: message.uint32(forField: "wired.board.replies") ?? 0,
            time: (message.date(forField: "wired.board.post_date") ?? Date(timeIntervalSince1970: 0)).milliseconds,
            lastReplyTime: message.date(forField: "wired.board.latest_reply_date")?.milliseconds,
            lastReply: message.uuid(forField: "wired.board.latest_reply").map { Clean.line($0, 64) },
            emojis: message.string(forField: "wired.board.reaction.emojis").map { $0.split(separator: "|").prefix(Bounds.reactions).compactMap { Self.emoji(String($0)) } },
            author: Self.server(message, "wired.federation.author"))
    }

    /// The linked servers whose users read a board of this one; nil when there is none.
    private static func readers(_ message: P7Message) -> [String]? {
        guard let names = message.stringList(forField: "wired.federation.shared_with") else { return nil }
        let clean = names.prefix(Bounds.linkedServers).map { Clean.line($0) }.filter { !$0.isEmpty }
        return clean.isEmpty ? nil : clean
    }

    /// The name of the linked server something comes from; nil for what is of this one.
    static func server(_ message: P7Message, _ field: String) -> String? {
        message.string(forField: field).map { Clean.line($0) }.flatMap { $0.isEmpty ? nil : $0 }
    }

    /// Those of every board at once: what is not read is known without opening any. Given board by board.
    /// A server that does not know this form refuses it, and the program asks for each.
    func listAllThreads(request: UInt64) {
        var threads: [String: [WireThreadSummary]] = [:], order: [String] = [], count = 0
        ask("wired.board.get_threads", request: request, onMessage: { [weak self] message in
            guard let self, message.name == "wired.board.thread_list" else { return .notMine }
            guard count < Bounds.threads * 5, let thread = self.thread(from: message), !thread.board.isEmpty else { return .goingOn }
            if threads[thread.board] == nil { order.append(thread.board) }
            guard threads[thread.board, default: []].count < Bounds.threads else { return .goingOn }
            threads[thread.board, default: []].append(thread)
            count += 1
            return .goingOn
        }, onEnd: { [weak self] in
            guard $0 == nil else { return }
            for board in order {
                var batches = Batches<WireThreadSummary>(limit: Bounds.threads) { self?.emit(ThreadsEvent(board: board, threads: $0, first: $1, last: $2, truncated: $3)) }
                threads[board]?.forEach { batches.add($0) }
                batches.give(last: true)
            }
        })
    }

    func listThreads(of board: String, request: UInt64) {
        guard let board = Clean.path(board) else { return finish(request, .init(code: "board_not_found")) }
        var threads = Batches<WireThreadSummary>(limit: Bounds.threads) { [weak self] in
            self?.emit(ThreadsEvent(board: board, threads: $0, first: $1, last: $2, truncated: $3))
        }
        ask("wired.board.get_threads", ["wired.board.board": board], request: request, onMessage: { [weak self] message in
            guard let self, message.name == "wired.board.thread_list" else { return .notMine }
            if let thread = self.thread(from: message) { threads.add(thread) }
            return .goingOn
        }, onEnd: { if $0 == nil { threads.give(last: true) } })
    }

    func openThread(_ id: String, request: UInt64) {
        guard UUID(uuidString: id) != nil else { return finish(request, .init(code: "thread_not_found")) }
        // Told once all are there: up to beta 28, a server that was restarted sends them in any order.
        var received: [WirePost] = [], isTruncated = false
        ask("wired.board.get_thread", ["wired.board.thread": id], request: request, onMessage: { [weak self] message in
            guard let self, message.name == "wired.board.thread" || message.name == "wired.board.post_list" else { return .notMine }
            // The first message is that of the thread itself: its author and date are in the list.
            let post = message.uuid(forField: "wired.board.post").map { Clean.line($0, 64) }
            let (nick, text, isOwn) = (Clean.line(message.string(forField: "wired.user.nick")), Clean.text(message.string(forField: "wired.board.text"), Bounds.post), message.bool(forField: "wired.board.own_post") ?? false)
            guard received.count < Bounds.posts else { isTruncated = true; return .goingOn }
            received.append(WirePost(
                id: post ?? "", nick: nick, text: text, own: isOwn,
                time: message.date(forField: "wired.board.post_date")?.milliseconds ?? 0,
                editTime: message.date(forField: "wired.board.edit_date")?.milliseconds,
                icon: self.iconName(message.data(forField: "wired.user.icon")), attachments: Self.attachments(message),
                mention: !isOwn && self.isNamedOnBoards(in: text, by: nick) ? true : nil, author: Self.server(message, "wired.federation.author")))
            return .goingOn
        }, onEnd: { [weak self] problem in
            guard let self, problem == nil else { return }
            var posts = Batches<WirePost>(limit: Bounds.posts) { posts, first, last, _ in
                self.emit(ThreadPostsEvent(thread: id, posts: posts, first: first, last: last, truncated: last && isTruncated))
            }
            for post in Self.inOrder(received) { posts.add(post) }
            posts.give(last: true)
        })
    }

    /// The text of the thread, then the replies by date. Two of the same date stay as they came.
    static func inOrder(_ posts: [WirePost]) -> [WirePost] {
        posts.enumerated().sorted { one, other in
            if one.element.id.isEmpty != other.element.id.isEmpty { return one.element.id.isEmpty }
            return (one.element.time, one.offset) < (other.element.time, other.offset)
        }.map(\.element)
    }

    func createThread(_ command: ThreadCreateCommand, request: UInt64) {
        guard let board = Clean.path(command.board) else { return finish(request, .init(code: "board_not_found")) }
        let files = command.files ?? []
        if let failure = Self.problem(with: command.subject, Bounds.status) ?? Self.problem(with: command.text, files) { return finish(request, failure) }
        sendFiles(files, to: ["wired.board.board": board], request: request) { [weak self] ids in
            guard let self else { return }
            self.ask("wired.board.add_thread", ["wired.board.board": board, "wired.board.subject": command.subject].merging(self.post(command.text, ids)) { $1 }, request: request)
        }
    }

    private static func problem(with text: String, _ files: [String]) -> Failure? {
        let failure = problem(with: text, Bounds.post)
        return failure?.code == "empty" && !files.isEmpty ? nil : failure
    }

    /// The other clients show a file where the text names it, and the older ones only those.
    private func post(_ text: String, _ ids: [String]) -> [String: Any] {
        guard !ids.isEmpty else { return ["wired.board.text": text] }
        let names = sentFiles(ids).map { file in
            "[\(String(file.name.map { "[]()\n".contains($0) ? "_" : $0 }))](attachment://\(file.id.lowercased()))"
        }
        return ["wired.board.text": ([text] + names).filter { !$0.isEmpty }.joined(separator: "\n\n"), "wired.attachment.ids": ids]
    }

    func reply(_ command: ThreadReplyCommand, request: UInt64) {
        guard UUID(uuidString: command.thread) != nil else { return finish(request, .init(code: "thread_not_found")) }
        let files = command.files ?? []
        if let failure = Self.problem(with: command.text, files) { return finish(request, failure) }
        sendFiles(files, to: ["wired.board.thread": command.thread], request: request) { [weak self] ids in
            guard let self else { return }
            self.ask("wired.board.add_post", ["wired.board.thread": command.thread, "wired.board.subject": command.subject].merging(self.post(command.text, ids)) { $1 }, request: request)
        }
    }

    func searchBoards(_ text: String, request: UInt64) {
        if let failure = Self.problem(with: text, Bounds.status) { return finish(request, failure) }
        var hits: [WireBoardHit] = []
        ask("wired.board.search", ["wired.board.query": text], request: request, onMessage: { message in
            guard message.name == "wired.board.search_list" else { return .notMine }
            if hits.count < Bounds.hits, let board = Clean.path(message.string(forField: "wired.board.board")), let thread = message.uuid(forField: "wired.board.thread") {
                hits.append(.init(board: board, thread: Clean.line(thread, 64), post: message.uuid(forField: "wired.board.post").map { Clean.line($0, 64) },
                                  subject: Clean.line(message.string(forField: "wired.board.subject"), Bounds.status), nick: Clean.line(message.string(forField: "wired.user.nick")),
                                  time: message.date(forField: "wired.board.post_date")?.milliseconds ?? 0, snippet: Clean.line(message.string(forField: "wired.board.snippet"), Bounds.status), author: Self.server(message, "wired.federation.author")))
            }
            return .goingOn
        }, onEnd: { [weak self] in if $0 == nil { self?.emit(BoardsFoundEvent(text: text, hits: hits)) } })
    }

    // Without a post, the thread itself: its text is the first post.

    private static func target(_ thread: String, _ post: String?) -> [String: Any]? {
        guard UUID(uuidString: thread) != nil, post.map({ UUID(uuidString: $0) != nil }) ?? true else { return nil }
        return ["wired.board.thread": thread].merging(post.map { ["wired.board.post": $0] } ?? [:]) { $1 }
    }

    /// Without `keep` nor `files`, the files that go with it stay. An empty list takes them all away: the servers before beta 28 do not hear it.
    func editThread(_ command: ThreadEditCommand, request: UInt64) {
        guard Self.target(command.thread, command.post) != nil else { return finish(request, .init(code: "thread_not_found")) }
        if let failure = Self.problem(with: command.subject, Bounds.status) ?? Self.problem(with: command.text, (command.keep ?? []) + (command.files ?? [])) { return finish(request, failure) }
        let (kept, files) = (command.keep, command.files ?? [])
        guard kept?.allSatisfy({ UUID(uuidString: $0) != nil }) ?? true, (kept?.count ?? 0) + files.count <= Bounds.attachments else { return finish(request, .init(code: "too_many_files")) }
        let place = command.post.map { ["wired.board.thread": command.thread, "wired.board.post": $0] } ?? ["wired.board.thread": command.thread]
        sendFiles(files, to: place, request: request) { [weak self] ids in
            guard let self else { return }
            var fields = self.post(command.text, ids)
            fields["wired.board.subject"] = command.subject
            if kept != nil || !ids.isEmpty { fields["wired.attachment.ids"] = (kept ?? []) + ids }
            let (name, target) = command.post.map { ("wired.board.edit_post", self.place(ofPost: $0, in: command.thread)) } ?? ("wired.board.edit_thread", ["wired.board.thread": command.thread])
            // The servers before 3.0 beta 28 do not find again the files of a post: they change the text, then fail.
            self.ask(name, fields.merging(target) { $1 }, onEnd: { [weak self] failure in
                self?.finish(request, failure?.code == "internal_error" && fields["wired.attachment.ids"] != nil ? .init(code: "files_not_changed") : failure)
            })
        }
    }

    /// A post of a linked server is found by its thread. The servers of before do not expect to be told of it.
    private func place(ofPost post: String, in thread: String) -> [String: Any] {
        serverKnows(field: "wired.federation.writable") ? ["wired.board.post": post, "wired.board.thread": thread] : ["wired.board.post": post]
    }

    func deleteThread(_ command: ThreadDeleteCommand, request: UInt64) {
        guard Self.target(command.thread, command.post) != nil else { return finish(request, .init(code: "thread_not_found")) }
        if let post = command.post { ask("wired.board.delete_post", place(ofPost: post, in: command.thread), request: request) }
        else { ask("wired.board.delete_thread", ["wired.board.thread": command.thread], request: request) }
    }

    func react(_ command: ThreadReactCommand, request: UInt64) {
        guard let target = Self.target(command.thread, command.post), let emoji = Self.emoji(command.emoji) else { return finish(request, .init(code: "thread_not_found")) }
        ask("wired.board.add_reaction", target.merging(["wired.board.reaction.emoji": emoji]) { $1 }, request: request, onEnd: { [weak self] failure in
            if failure == nil { self?.loadReactions(thread: command.thread, post: command.post, request: nil) }
        })
    }

    func loadReactions(thread: String, post: String?, request: UInt64?) {
        guard let target = Self.target(thread, post) else { return finish(request, .init(code: "thread_not_found")) }
        var found: [WireReaction] = []
        ask("wired.board.get_reactions", target, request: request, onMessage: { message in
            guard message.name == "wired.board.reaction_list" else { return .notMine }
            if found.count < Bounds.reactions, let reaction = Self.reaction(message, "wired.board.reaction") { found.append(reaction) }
            return .goingOn
        }, onEnd: { [weak self] in if $0 == nil { self?.emit(ThreadReactionsEvent(thread: thread, post: post, reactions: found)) } })
    }

    func receiveBoard(_ name: String, _ message: P7Message) {
        switch name {
        case "wired.board.board_added", "wired.board.board_renamed", "wired.board.board_moved", "wired.board.board_deleted",
             "wired.board.board_info_changed":
            // Said of the top of what a linked server shares, it is about all that is under it, the threads too.
            let isBranch = name == "wired.board.board_info_changed" && Self.server(message, "wired.federation.origin") != nil
            emit(BoardChangedEvent(branch: isBranch ? Clean.path(message.string(forField: "wired.board.board")) : nil))
        case "wired.board.reaction_added", "wired.board.reaction_removed":
            guard let thread = message.uuid(forField: "wired.board.thread"), let emoji = Self.emoji(message.string(forField: "wired.board.reaction.emoji")) else { return }
            emit(ThreadReactionChangedEvent(thread: Clean.line(thread, 64), post: message.uuid(forField: "wired.board.post").map { Clean.line($0, 64) }, emoji: emoji,
                                            count: message.uint32(forField: "wired.board.reaction.count") ?? 0, added: name.hasSuffix("added"),
                                            nick: Clean.line(message.string(forField: "wired.board.reaction.nick"))))
        case "wired.board.thread_added", "wired.board.thread_changed", "wired.board.thread_moved", "wired.board.thread_deleted":
            guard let id = message.uuid(forField: "wired.board.thread"), id.utf8.count <= 64 else { return }
            // Only a change that carries a post is a new reply.
            let isReply = message.uuid(forField: "wired.board.post") != nil
            let change = name == "wired.board.thread_changed" && isReply ? "replied" : String(name.dropFirst("wired.board.thread_".count))
            let isNews = isReply || change == "added", isOwn = message.bool(forField: "wired.board.own_post") ?? message.bool(forField: "wired.board.own_thread")
            let nick = Clean.line(message.string(forField: "wired.user.nick"))
            // Said for a new thread since 3.5. Its subject may name somebody all the same.
            let text = isNews ? Clean.text(message.string(forField: "wired.board.text"), Bounds.post) : ""
            let subject = change == "added" ? Clean.line(message.string(forField: "wired.board.subject"), Bounds.status) + "\n" : ""
            emit(ThreadChangedEvent(
                change: change, thread: Clean.line(id),
                board: Clean.path(message.string(forField: "wired.board.new_board") ?? message.string(forField: "wired.board.board")),
                subject: message.string(forField: "wired.board.subject").map { Clean.line($0, Bounds.status) },
                nick: isNews ? nick : nil,
                replies: message.uint32(forField: "wired.board.replies"), lastReply: message.uuid(forField: "wired.board.latest_reply").map { Clean.line($0, 64) },
                lastReplyTime: message.date(forField: "wired.board.latest_reply_date")?.milliseconds,
                own: isOwn, summary: change == "added" ? thread(from: message) : nil,
                post: isReply ? message.uuid(forField: "wired.board.post").map { Clean.line($0, 64) } : nil,
                // For a notification: its beginning, without what it quotes.
                text: text.isEmpty ? nil : Clean.text(Self.withoutQuotes(text).trimmingCharacters(in: .whitespacesAndNewlines), Bounds.status),
                mention: isNews && isOwn != true && isNamedOnBoards(in: subject + text, by: nick) ? true : nil,
                author: isNews ? Self.server(message, "wired.federation.author") : nil))
        default:
            break
        }
    }
}

// MARK: - Files

extension Session {
    private static func kind(_ value: UInt32?) -> String {
        switch value ?? 0 {
        case 0: return "file"
        case 1: return "folder"
        case 2: return "uploads"
        case 3: return "dropbox"
        case 4: return "sync"
        default: return "other"
        }
    }

    func entry(from message: P7Message) -> WireFileEntry? {
        guard let path = Clean.path(message.string(forField: "wired.file.path")) else { return nil }
        let (size, isTooLarge) = (message.uint64(forField: "wired.file.data_size") ?? 0)
            .addingReportingOverflow(message.uint64(forField: "wired.file.rsrc_size") ?? 0)
        return WireFileEntry(
            path: path, name: Clean.fileName(ofPath: path), kind: Self.kind(message.enumeration(forField: "wired.file.type")),
            size: isTooLarge ? .max : size, items: message.uint32(forField: "wired.file.directory_count") ?? 0,
            time: message.date(forField: "wired.file.modification_time")?.milliseconds, readable: message.bool(forField: "wired.file.readable") ?? true, writable: message.bool(forField: "wired.file.writable") ?? true,
            label: message.enumeration(forField: "wired.file.label").flatMap { $0 > 0 ? $0 : nil },
            origin: Self.server(message, "wired.federation.origin"), available: message.bool(forField: "wired.federation.available"), sharedWith: Self.readers(message))
    }

    func listFiles(_ path: String, request: UInt64) {
        guard let path = Clean.path(path) else { return finish(request, .init(code: "file_not_found")) }
        var available: UInt64?
        var files = Batches<WireFileEntry>(limit: Bounds.files) { [weak self] in
            self?.emit(FilesEvent(path: path, entries: $0, first: $1, last: $2, truncated: $3, available: available))
        }
        ask("wired.file.list_directory", ["wired.file.path": path], request: request, onMessage: { [weak self] message in
            if message.name == "wired.file.file_list.done" {
                // The servers of today answer 1, whatever the room.
                available = message.uint64(forField: "wired.file.available").flatMap { $0 > 1 ? $0 : nil }
                return .finished
            }
            guard let self, message.name == "wired.file.file_list" else { return .notMine }
            if let entry = self.entry(from: message) { files.add(entry) }
            return .goingOn
        }, onEnd: { if $0 == nil { files.give(last: true) } })
    }

    /// In a folder and all that is under it, or in the whole server. Only the last search asked for is told: a slow
    /// one never takes the place of the one that came after it.
    func searchFiles(_ command: FilesSearchCommand, request: UInt64) {
        let text = command.text
        if let failure = Self.problem(with: text, Bounds.status) { return finish(request, failure) }
        guard command.folder == nil || Clean.path(command.folder) != nil else { return finish(request, .init(code: "file_not_found")) }
        let folder = FileSearch.prefix(ofFolder: command.folder) == nil ? nil : command.folder
        searchNumber += 1
        let number = searchNumber
        var received = 0, kept = 0
        var files = Batches<WireFileEntry>(limit: Bounds.files) { [weak self] in
            // The server gives as many as it can: there are more, here or elsewhere.
            let limit = $2 && received >= FileSearch.maximumResults ? received == kept ? "reached" : "elsewhere" : nil
            self?.emit(FilesFoundEvent(text: text, entries: $0, first: $1, last: $2, truncated: $3, folder: command.folder, limit: limit))
        }
        // Known since 3.5. The earlier servers read the message without it, search everywhere, and what is elsewhere is left out here.
        let fields = ["wired.file.query": text].merging(folder.map { ["wired.file.path": $0] } ?? [:]) { $1 }
        ask("wired.file.search", fields, request: request, onMessage: { [weak self] message in
            guard let self, message.name == "wired.file.search_list" else { return .notMine }
            guard number == self.searchNumber else { return .goingOn }
            received += 1
            if let entry = self.entry(from: message), FileSearch.keeps(entry.path, query: text, in: folder) {
                kept += 1
                files.add(entry)
            }
            return .goingOn
        }, onEnd: { [weak self] in if $0 == nil, number == self?.searchNumber { files.give(last: true) } })
    }

    func previewFile(_ path: String, request: UInt64) {
        guard let path = Clean.path(path) else { return finish(request, .init(code: "file_not_found")) }
        ask("wired.file.preview_file", ["wired.file.path": path], request: request, onMessage: { [weak self] message in
            guard message.name == "wired.file.preview" else { return .notMine }
            if let data = message.data(forField: "wired.file.preview"), data.count <= Bounds.preview { self?.emit(FilesPreviewedEvent(path: path, data: data)) }
            return .finished
        })
    }

    /// The folders on screen, and no other.
    func watchFolders(_ paths: [String], request: UInt64) {
        let wanted = Set(paths.prefix(Bounds.watched).compactMap { Clean.path($0) })
        for path in watchedFolders.subtracting(wanted).sorted() { ask("wired.file.unsubscribe_directory", ["wired.file.path": path]) }
        // Refused, the folder is only read again by hand: nothing to tell.
        for path in wanted.subtracting(watchedFolders).sorted() { ask("wired.file.subscribe_directory", ["wired.file.path": path]) }
        watchedFolders = wanted
        finish(request)
    }

    func createFolder(_ command: FilesCreateFolderCommand, request: UInt64) {
        var others: [String: Any] = [:]
        if let kind = command.kind {
            guard let value = Self.folderKinds[kind] else { return finish(request, .init(code: "not_supported")) }
            others["wired.file.type"] = value
        }
        changeFile("wired.file.create_directory", ["wired.file.path": command.path], and: others, request: request)
    }

    func fileDetails(_ path: String, request: UInt64) {
        guard let path = Clean.path(path) else { return finish(request, .init(code: "file_not_found")) }
        ask("wired.file.get_info", ["wired.file.path": path], request: request, onMessage: { [weak self] message in
            guard let self, message.name == "wired.file.info" else { return .notMine }
            if let entry = self.entry(from: message) {
                self.emit(FilesInfoEvent(
                    entry: entry, comment: Clean.text(message.string(forField: "wired.file.comment"), Bounds.path),
                    created: message.date(forField: "wired.file.creation_time")?.milliseconds,
                    owner: Clean.line(message.string(forField: "wired.file.owner")), group: Clean.line(message.string(forField: "wired.file.group")),
                    label: message.enumeration(forField: "wired.file.label"), rights: Self.rights(message, "wired.file")))
            }
            return .finished
        })
    }

    func changeFile(_ message: String, _ fields: [String: String], and others: [String: Any] = [:], request: UInt64) {
        guard fields.values.allSatisfy({ Clean.path($0) != nil && $0 != "/" }) else { return finish(request, .init(code: "file_not_found")) }
        ask(message, others.merging(fields) { $1 }, request: request)
    }
}
