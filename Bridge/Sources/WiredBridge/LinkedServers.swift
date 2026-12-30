import Foundation
import WiredSwift

// The servers this one is linked with, for its administrators. A code of invitation is a secret until it
// is used: it goes to the program and nowhere else.

extension Session {
    /// The links, and the invitations that wait: they change together.
    func listLinks(request: UInt64) {
        var links: [WireLinkedServer] = [], invitations: [WireServerInvitation] = []
        ask("wired.federation.list_links", onMessage: { message in
            guard message.name == "wired.federation.link_list" else { return .notMine }
            if links.count < Bounds.linkedServers, let link = Self.linkedServer(message) { links.append(link) }
            return .goingOn
        }, onEnd: { [weak self] failure in
            guard let self else { return }
            if let failure { return self.finish(request, failure) }
            self.ask("wired.federation.list_invitations", request: request, onMessage: { message in
                guard message.name == "wired.federation.invitation_list" else { return .notMine }
                if invitations.count < Bounds.linkedServers, let invitation = Self.invitation(message) { invitations.append(invitation) }
                return .goingOn
            }, onEnd: { [weak self] in if $0 == nil { self?.emit(LinksEvent(links: links, invitations: invitations)) } })
        })
    }

    func inviteServer(_ address: String, request: UInt64) {
        guard let address = ServerAddress(address) else { return finish(request, .init(code: "invalid_address")) }
        ask("wired.federation.create_invitation", ["wired.federation.address": address.description], request: request, onMessage: { [weak self] message in
            guard message.name == "wired.federation.invitation" else { return .notMine }
            if let invitation = Self.invitation(message), let code = message.string(forField: "wired.federation.code"), let url = message.string(forField: "wired.federation.url") {
                self?.emit(LinksInvitedEvent(invitation: invitation, code: Clean.line(code, Bounds.invitation), url: Clean.line(url, Bounds.invitation)))
            }
            return .finished
        })
    }

    /// The server answers once it has tried the other one: that can take minutes.
    func acceptInvitation(_ command: LinksAcceptCommand, request: UInt64) {
        guard ServerInvitation(command.code) != nil else { return finish(request, .init(code: "invitation_invalid")) }
        guard let address = ServerAddress(command.address) else { return finish(request, .init(code: "invalid_address")) }
        ask("wired.federation.accept_invitation", ["wired.federation.code": command.code, "wired.federation.address": address.description], request: request)
    }

    func changeLink(_ message: String, _ field: String, _ id: String, unknown: String, request: UInt64) {
        guard UUID(uuidString: id) != nil else { return finish(request, .init(code: unknown)) }
        ask(message, [field: id], request: request)
    }

    /// All that server shares goes from the sight of the users: boards, chats and folders.
    func hideLink(_ id: String, request: UInt64) {
        guard UUID(uuidString: id) != nil else { return finish(request, .init(code: "link_not_found")) }
        // One that does not know the field would show it instead.
        guard serverKnows(field: "wired.federation.shared_chats") else { return finish(request, .init(code: "unrecognized_message")) }
        ask("wired.federation.show_link", ["wired.federation.link": id, "wired.federation.shown": false], request: request)
    }

    func readShares(ofChat id: UInt32, request: UInt64) {
        guard serverKnows("wired.federation.chat_shares") else { return finish(request, .init(code: "unrecognized_message")) }
        ask("wired.federation.get_shares", ["wired.chat.id": id], request: request, onMessage: { [weak self] message in
            guard message.name == "wired.federation.chat_shares" else { return .notMine }
            self?.emit(ChatSharesEvent(chat: id, links: Self.lines(message, "wired.federation.links") ?? [], writable: message.bool(forField: "wired.federation.writable")))
            return .finished
        })
    }

    func shareChat(_ command: ChatShareCommand, request: UInt64) {
        guard serverKnows("wired.federation.chat_shares") else { return finish(request, .init(code: "unrecognized_message")) }
        var fields: [String: Any] = ["wired.chat.id": command.chat, "wired.federation.links": command.links]
        fields["wired.federation.writable"] = command.writable
        ask("wired.federation.set_shares", fields, request: request)
    }

    /// A folder is shared to be read, with these and no other.
    func shareFolder(_ command: FolderShareCommand, request: UInt64) {
        guard let path = Clean.path(command.path) else { return finish(request, .init(code: "file_not_found")) }
        guard serverKnows("wired.federation.folder_shares") else { return finish(request, .init(code: "unrecognized_message")) }
        ask("wired.federation.set_shares", ["wired.file.path": path, "wired.federation.links": command.links], request: request)
    }

    func readShares(ofFolder path: String, request: UInt64) {
        guard let path = Clean.path(path) else { return finish(request, .init(code: "file_not_found")) }
        guard serverKnows("wired.federation.folder_shares") else { return finish(request, .init(code: "unrecognized_message")) }
        ask("wired.federation.get_shares", ["wired.file.path": path], request: request, onMessage: { [weak self] message in
            guard message.name == "wired.federation.folder_shares" else { return .notMine }
            self?.emit(FolderSharesEvent(path: path, links: Self.lines(message, "wired.federation.links") ?? []))
            return .finished
        })
    }

    func readShares(ofBoard path: String, request: UInt64) {
        guard let path = Clean.path(path) else { return finish(request, .init(code: "board_not_found")) }
        ask("wired.federation.get_shares", ["wired.board.board": path], request: request, onMessage: { [weak self] message in
            guard message.name == "wired.federation.board_shares" else { return .notMine }
            self?.emit(BoardSharesEvent(path: path, links: Self.lines(message, "wired.federation.links") ?? [], writable: message.bool(forField: "wired.federation.writable")))
            return .finished
        })
    }

    /// With these and no other. Without a word on writing, it stays as it is.
    func shareBoard(_ command: BoardShareCommand, request: UInt64) {
        var fields: [String: Any] = ["wired.federation.links": command.links]
        if let writable = command.writable, serverKnows(field: "wired.federation.writable") { fields["wired.federation.writable"] = writable }
        changeBoard("wired.federation.set_shares", command.path, fields, request: request)
    }

    private static func linkedServer(_ message: P7Message) -> WireLinkedServer? {
        guard let id = message.uuid(forField: "wired.federation.link"), id.utf8.count <= 64 else { return nil }
        let states = ["connected", "unreachable", "refused", "identity_changed"]
        let state = message.enumeration(forField: "wired.federation.state").flatMap { Int($0) < states.count ? states[Int($0)] : nil }
        return WireLinkedServer(
            id: Clean.line(id), name: Clean.line(message.string(forField: "wired.federation.name")), address: Clean.line(message.string(forField: "wired.federation.address")),
            fingerprint: Clean.line(message.string(forField: "wired.federation.fingerprint")), postQuantumFingerprint: Clean.line(message.string(forField: "wired.federation.fingerprint_pq")),
            state: state ?? "unreachable", shown: message.bool(forField: "wired.federation.shown") ?? false, offered: message.uint32(forField: "wired.federation.offered") ?? 0,
            created: message.date(forField: "wired.federation.created")?.milliseconds ?? 0,
            sharedBoards: lines(message, "wired.federation.shared_boards"), offeredBoards: lines(message, "wired.federation.offered_boards"),
            sharedChats: lines(message, "wired.federation.shared_chats"), offeredChats: lines(message, "wired.federation.offered_chats"),
            sharedFolders: lines(message, "wired.federation.shared_folders"), offeredFolders: lines(message, "wired.federation.offered_folders"),
            offeredFolderCount: message.uint32(forField: "wired.federation.offered_folder_count"), branch: message.string(forField: "wired.federation.branch").map { Clean.line($0, Bounds.path) })
    }

    private static func invitation(_ message: P7Message) -> WireServerInvitation? {
        guard let id = message.uuid(forField: "wired.federation.invitation"), id.utf8.count <= 64 else { return nil }
        return WireServerInvitation(id: Clean.line(id), address: Clean.line(message.string(forField: "wired.federation.address")),
                                    // Not said of the one just created: now.
                                    created: (message.date(forField: "wired.federation.created") ?? Date()).milliseconds,
                                    expires: message.date(forField: "wired.federation.expires")?.milliseconds ?? 0)
    }

    private static func lines(_ message: P7Message, _ field: String) -> [String]? {
        message.stringList(forField: field)?.prefix(1_000).map { Clean.line($0, Bounds.path) }
    }
}

extension WireInvitationAnswer {
    /// Without anything when the text is neither a code nor a link of invitation.
    init(_ text: String) {
        let found = ServerInvitation(text)
        self.init(name: found.map { Clean.line($0.name) }, address: found?.address.description, fingerprint: found?.fingerprints.identity, postQuantumFingerprint: found?.fingerprints.postQuantum)
    }
}
