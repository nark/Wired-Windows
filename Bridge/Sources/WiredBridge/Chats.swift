import Foundation
import WiredSwift

/// The public chats of a server and the people in them.
final class Chats {
    struct Chat {
        var name: String
        var isJoined = false
        var isJoining = false
        /// The server has it no more: only its messages are left, in the program.
        var isGone = false
        /// Only those who were invited are in it, and it ends with their connection.
        var isPrivate = false
        var problem: String?
        /// The linked server it comes from.
        var origin: String?
        var isAvailable = true
        var isWritable = true
        /// The linked servers it can be read on too.
        var sharedWith: [String]?
        var people: [UInt32: WirePerson] = [:]
    }

    static let main: UInt32 = 1

    var byID: [UInt32: Chat] = [:]
    var order: [UInt32] = []
    /// Those the user was in when the connection went, and is not back in yet.
    var toJoinAgain: Set<UInt32> = []
    var listed: Set<UInt32> = []
    /// Invitations to a private chat, not answered yet: the chat and who invites.
    var invitations: [UInt32: UInt32] = [:]
    /// Being joined, one after the other.
    var joinQueue: [UInt32] = []
    /// The numbers the user had before: after a cut, the server may speak of them for a while.
    var formerSelves: Set<UInt32> = []

    /// Everyone seen, once each, whatever the chat.
    var everyone: [UInt32: WirePerson] {
        byID.values.reduce(into: [:]) { all, chat in all.merge(chat.people) { first, _ in first } }
    }

    func person(_ id: UInt32) -> WirePerson? {
        for chat in byID.values { if let person = chat.people[id] { return person } }
        return nil
    }

    func forgetReturn() {
        toJoinAgain = []
        joinQueue = []
    }

    var wire: [WireChat] {
        order.compactMap { id in
            byID[id].map { WireChat(id: id, name: $0.name, joined: $0.isJoined, joining: $0.isJoining, gone: $0.isGone, problem: $0.problem, privateChat: $0.isPrivate ? true : nil,
                                         origin: $0.origin, available: $0.origin == nil ? nil : $0.isAvailable, writable: $0.origin == nil ? nil : $0.isWritable, sharedWith: $0.sharedWith) }
        }
    }
}

extension Session {
    private func tellChats() { emit(ChatsEvent(chats: chats.wire)) }

    // MARK: Coming and going

    /// Asks for the list; the chats are joined once all are known.
    func resumeChats() {
        chats.listed = []
        ask("wired.chat.get_chats", onMessage: { [weak self] message in
            guard let self, message.name == "wired.chat.chat_list" else { return .notMine }
            self.addChat(message)
            return .goingOn
        }, onEnd: { [weak self] failure in
            guard let self, self.state == .online, failure?.code != Failure.notConnected.code else { return }
            // A server that will not list its chats still has the main one.
            if failure != nil, self.chats.byID[Chats.main] == nil {
                self.chats.byID[Chats.main] = .init(name: "")
                self.chats.order.append(Chats.main)
                self.chats.listed.insert(Chats.main)
            }
            self.joinListedChats()
        })
    }

    private func addChat(_ message: P7Message) {
        guard let id = message.uint32(forField: "wired.chat.id") else { return }
        let name = Clean.line(message.string(forField: "wired.chat.name"))
        if chats.byID[id] == nil {
            guard chats.order.count < Bounds.chats else { return }
            chats.byID[id] = .init(name: name)
            chats.order.append(id)
        }
        chats.byID[id]?.name = name
        chats.byID[id]?.isGone = false
        // The number of a private chat that is over: a server that starts again counts from the beginning.
        chats.byID[id]?.isPrivate = false
        let origin = Self.server(message, "wired.federation.origin")
        chats.byID[id]?.origin = origin
        chats.byID[id]?.isAvailable = origin == nil || message.bool(forField: "wired.federation.available") ?? true
        chats.byID[id]?.isWritable = origin == nil || message.bool(forField: "wired.chat.writable") ?? false
        chats.byID[id]?.sharedWith = message.stringList(forField: "wired.federation.shared_with").map { $0.prefix(100).map { Clean.line($0) } }.flatMap { $0.isEmpty ? nil : $0 }
        chats.listed.insert(id)
    }

    private func joinListedChats() {
        for id in chats.order where !chats.listed.contains(id) {
            chats.byID[id]?.isGone = true
            chats.toJoinAgain.remove(id)
        }
        chats.joinQueue = chats.order.filter { id in
            guard let chat = chats.byID[id], chats.listed.contains(id), !chat.isJoined, !chat.isJoining else { return false }
            // That of a server which is away waits for it.
            return id == Chats.main || chat.isAvailable && chats.toJoinAgain.contains(id)
        }
            .sorted { $0 == Chats.main && $1 != Chats.main }
        for id in chats.joinQueue { chats.byID[id]?.isJoining = true }
        tellChats()
        joinNext()
    }

    /// Back in it as soon as its server is, after a cut on this side too.
    private func joinIfBack(_ id: UInt32) {
        guard chats.toJoinAgain.contains(id), let chat = chats.byID[id], chat.origin != nil, chat.isAvailable, !chat.isJoined, !chat.isJoining else { return }
        chats.byID[id]?.isJoining = true
        join(id, request: nil)
    }

    /// One after the other: on a slow link, the first is there at once.
    private func joinNext() {
        guard !chats.joinQueue.isEmpty else { return }
        join(chats.joinQueue.removeFirst(), request: nil) { [weak self] in self?.joinNext() }
    }

    func joinChat(_ id: UInt32, request: UInt64) {
        guard let chat = chats.byID[id], !chat.isGone else { return finish(request, .init(code: "chat_not_found")) }
        guard !chat.isJoined else { return finish(request) }
        chats.byID[id]?.isJoining = true
        tellChats()
        join(id, request: request)
    }

    private func join(_ id: UInt32, request: UInt64?, then: @escaping () -> Void = {}) {
        var people: [UInt32: WirePerson] = [:]
        ask("wired.chat.join_chat", ["wired.chat.id": id], request: request, onMessage: { [weak self] message in
            guard let self, message.name == "wired.chat.user_list" else { return .notMine }
            if people.count < Bounds.peoplePerChat, let person = self.person(from: message) { people[person.id] = person }
            return .goingOn
        }, onEnd: { [weak self] failure in
            guard let self else { return }
            self.chats.byID[id]?.isJoining = false
            // Not asked for want of a connection: still to be joined, by the next one.
            guard failure?.code != Failure.notConnected.code else { return }
            // Its server went meanwhile: it is waited for.
            if failure?.code != "link_unreachable" { self.chats.toJoinAgain.remove(id) }
            if let failure {
                self.chats.byID[id]?.problem = failure.code
            } else {
                self.chats.byID[id]?.problem = nil
                self.chats.byID[id]?.isJoined = true
                self.chats.byID[id]?.people = people
                if let nick = people[self.userID]?.nick, !nick.isEmpty { self.toldNick = nick }
            }
            self.tellChats()
            if failure == nil {
                self.emit(ChatPeopleEvent(chat: id, people: people.values.sorted { $0.id < $1.id }))
                self.updatePresences()
            }
            then()
        })
    }

    func leaveChat(_ id: UInt32, request: UInt64) {
        guard chats.byID[id]?.isJoined == true else { return finish(request, .init(code: "not_on_chat")) }
        ask("wired.chat.leave_chat", ["wired.chat.id": id], request: request, onEnd: { [weak self] failure in
            if failure == nil { self?.outOfChat(id, isByChoice: true) }
        })
    }

    /// By choice or not: it must not come back by itself.
    private func outOfChat(_ id: UInt32, isByChoice: Bool) {
        guard chats.byID[id]?.isJoined == true else { return }
        chats.byID[id]?.isJoined = false
        chats.byID[id]?.people = [:]
        chats.toJoinAgain.remove(id)
        // Nobody comes back to a private chat without being invited again.
        if chats.byID[id]?.isPrivate == true { if isByChoice { forget(id) } else { chats.byID[id]?.isGone = true } }
        tellChats()
        updatePresences()
    }

    private func forget(_ id: UInt32) {
        chats.byID[id] = nil
        chats.order.removeAll { $0 == id }
        chats.listed.remove(id)
        chats.toJoinAgain.remove(id)
    }

    /// The connection is gone. The chats stay, with nobody in them, and are joined again.
    func endChats() {
        if userID != 0, chats.formerSelves.count < 100 { chats.formerSelves.insert(userID) }
        for id in chats.order {
            if chats.byID[id]?.isPrivate == true { chats.byID[id]?.isGone = true } else if chats.byID[id]?.isJoined == true, id != Chats.main { chats.toJoinAgain.insert(id) }
            chats.byID[id]?.isJoined = false
            chats.byID[id]?.isJoining = false
            chats.byID[id]?.people = [:]
        }
        chats.joinQueue = []
        chats.invitations = [:]
        tellChats()
    }

    // MARK: Private chats, and new public ones

    /// Without a name, a private chat, which one enters at once.
    func createChat(_ name: String?, request: UInt64) {
        guard chats.order.count < Bounds.chats else { return finish(request, .init(code: "too_many")) }
        if let name {
            let name = Clean.line(name)
            if let failure = Self.problem(with: name, Bounds.name) { return finish(request, failure) }
            // The server tells everyone, this session included.
            ask("wired.chat.create_public_chat", ["wired.chat.name": name], request: request)
            return
        }
        var made: UInt32?
        ask("wired.chat.create_chat", onMessage: { message in
            guard message.name == "wired.chat.chat_created" else { return .notMine }
            made = message.uint32(forField: "wired.chat.id")
            return .finished
        }, onEnd: { [weak self] failure in
            guard let self else { return }
            guard failure == nil, let made else { return self.finish(request, failure ?? .init(code: "invalid_answer")) }
            self.enterPrivate(made, request: request)
        })
    }

    private func enterPrivate(_ id: UInt32, request: UInt64) {
        guard chats.byID[id] == nil || chats.byID[id]?.isPrivate == true else { return finish(request, .init(code: "invalid_answer")) }
        chats.byID[id] = .init(name: "", isJoining: true, isPrivate: true)
        if !chats.order.contains(id) { chats.order.append(id) }
        tellChats()
        join(id, request: request) { [weak self] in
            guard let self, self.chats.byID[id]?.isJoined == false, self.chats.byID[id]?.isGone == false else { return }
            self.forget(id)
            self.tellChats()
        }
    }

    func deleteChat(_ id: UInt32, request: UInt64) {
        guard id != Chats.main, chats.byID[id]?.isPrivate == false else { return finish(request, .init(code: "chat_not_found")) }
        ask("wired.chat.delete_public_chat", ["wired.chat.id": id], request: request)
    }

    func answerInvitation(_ command: ChatAnswerCommand, request: UInt64) {
        guard chats.invitations[command.chat] == command.user else { return finish(request, .init(code: "chat_not_found")) }
        chats.invitations[command.chat] = nil
        if command.accept { return enterPrivate(command.chat, request: request) }
        ask("wired.chat.decline_invitation", ["wired.chat.id": command.chat, "wired.user.id": command.user], request: request)
    }

    // MARK: Reactions

    /// Then the server is asked for all of them: it alone knows which are the user's.
    func react(_ command: ChatReactCommand, request: UInt64) {
        guard let emoji = Self.emoji(command.emoji), !command.message.isEmpty else { return finish(request, .init(code: "empty")) }
        let target: [String: Any] = ["wired.chat.id": command.chat, "wired.chat.message.id": command.message]
        ask(command.add ? "wired.chat.add_reaction" : "wired.chat.remove_reaction", target.merging(["wired.chat.reaction.emoji": emoji]) { $1 }, request: request, onEnd: { [weak self] failure in
            if failure == nil { self?.readReactions(command.message, in: command.chat, request: nil) }
        })
    }

    func readReactions(_ id: String, in chat: UInt32, request: UInt64?) {
        var found: [WireReaction] = []
        ask("wired.chat.get_reactions", ["wired.chat.id": chat, "wired.chat.message.id": id], request: request, onMessage: { message in
            guard message.name == "wired.chat.reaction_list" else { return .notMine }
            if found.count < Bounds.reactions, let reaction = Self.reaction(message, "wired.chat.reaction") { found.append(reaction) }
            return .goingOn
        }, onEnd: { [weak self] in if $0 == nil { self?.emit(ChatReactionsEvent(chat: chat, message: id, reactions: found)) } })
    }

    static func emoji(_ text: String?) -> String? {
        let emoji = Clean.line(text, 64)
        return emoji.isEmpty ? nil : emoji
    }

    static func reaction(_ message: P7Message, _ field: String) -> WireReaction? {
        guard let emoji = emoji(message.string(forField: field + ".emoji")), let count = message.uint32(forField: field + ".count"), count > 0 else { return nil }
        let nicks = (message.string(forField: field + ".nicks") ?? "").split(separator: "|").prefix(Bounds.reactions).map { Clean.line(String($0)) }
        return WireReaction(emoji: emoji, count: count, own: message.bool(forField: field + ".is_own") ?? false, nicks: nicks)
    }

    // MARK: Moderation

    /// The number is given to someone else once a person is gone: the one shown must still be there, in a chat
    /// or in the last list of what each one is doing.
    func act(on user: UInt32, _ nick: String, _ message: String, _ fields: [String: Any], _ reason: String, request: UInt64) {
        guard user != userID, chats.person(user)?.nick == nick || lastActivity[user] == nick else { return finish(request, .init(code: "user_not_found")) }
        ask(message, fields.merging(["wired.user.id": user, "wired.user.disconnect_message": Clean.text(reason, Bounds.status)]) { $1 }, request: request)
    }

    // MARK: Speaking

    func say(_ text: String, files: [String] = [], in chat: UInt32, action: Bool, request: UInt64) {
        guard chats.byID[chat]?.isJoined == true else { return finish(request, .init(code: "not_on_chat")) }
        if let failure = Self.problem(with: text, Bounds.text), files.isEmpty || failure.code != "empty" { return finish(request, failure) }
        sendFiles(files, to: ["wired.chat.id": chat], request: request) { [weak self] ids in
            var fields: [String: Any] = ["wired.chat.id": chat, action ? "wired.chat.me" : "wired.chat.say": text]
            if !ids.isEmpty { fields["wired.attachment.ids"] = ids }
            self?.ask(action ? "wired.chat.send_me" : "wired.chat.send_say", fields, request: request)
        }
    }

    func tellTyping(_ isTyping: Bool, in chat: UInt32, request: UInt64) {
        // Not a word when it cannot be told: nobody asked for it.
        if chats.byID[chat]?.isJoined == true {
            post("wired.chat.send_typing", ["wired.chat.id": chat, "wired.chat.typing": isTyping])
        }
        finish(request)
    }

    func broadcast(_ text: String, request: UInt64) {
        if let failure = Self.problem(with: text, Bounds.text) { return finish(request, failure) }
        ask("wired.message.send_broadcast", ["wired.message.broadcast": text], request: request)
    }

    func setTopic(_ text: String, of chat: UInt32, request: UInt64) {
        guard text.utf8.count <= Bounds.path else { return finish(request, .init(code: "too_long")) }
        ask("wired.chat.set_topic", ["wired.chat.id": chat, "wired.chat.topic.topic": text], request: request)
    }

    static func problem(with text: String, _ limit: Int) -> Failure? {
        if text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { return .init(code: "empty") }
        return text.utf8.count > limit ? .init(code: "too_long") : nil
    }

    // MARK: What the server tells

    func person(from message: P7Message) -> WirePerson? {
        guard let id = message.uint32(forField: "wired.user.id") else { return nil }
        return WirePerson(id: id, nick: Clean.line(message.string(forField: "wired.user.nick")),
                          status: Clean.line(message.string(forField: "wired.user.status"), Bounds.status),
                          idle: message.bool(forField: "wired.user.idle") ?? false,
                          color: message.enumeration(forField: "wired.account.color") ?? 0,
                          icon: iconName(message.data(forField: "wired.user.icon")), author: Self.server(message, "wired.federation.author"))
    }

    static func attachments(_ message: P7Message) -> [WireAttachment] {
        struct Descriptor: Decodable {
            let id: String, name: String
            let media_type: String?, size: UInt64?, sha256: String?, inline_preview: Bool?, width: UInt32?, height: UInt32?
        }
        return (message.stringList(forField: "wired.attachment.descriptors") ?? []).prefix(Bounds.attachments).compactMap {
            guard $0.utf8.count <= Bounds.path, let found = try? JSONDecoder().decode(Descriptor.self, from: Data($0.utf8)),
                  UUID(uuidString: found.id) != nil else { return nil }
            return WireAttachment(id: found.id, name: Clean.line(found.name), mediaType: Clean.line(found.media_type, 100), size: found.size ?? 0,
                                  sha256: Clean.line(found.sha256, 64), preview: found.inline_preview ?? false, width: found.width, height: found.height)
        }
    }

    func receiveChat(_ name: String, _ message: P7Message) {
        let id = message.uint32(forField: "wired.chat.id") ?? 0
        switch name {
        case "wired.chat.public_chat_created", "wired.chat.chat_list", "wired.chat.public_chat_changed":
            addChat(message)
            joinIfBack(id)
            tellChats()
        case "wired.chat.invitation":
            guard let user = message.uint32(forField: "wired.user.id"), user != userID, id != Chats.main, chats.byID[id].map({ $0.isPrivate && $0.isGone }) ?? true,
                  chats.invitations[id] == nil, chats.invitations.count < Bounds.invitations else { return }
            chats.invitations[id] = user
            emit(ChatInvitationEvent(chat: id, user: user, nick: chats.person(user)?.nick ?? ""))
        case "wired.chat.user_decline_invitation":
            guard chats.byID[id]?.isPrivate == true, let user = message.uint32(forField: "wired.user.id") else { return }
            emit(ChatDeclinedEvent(chat: id, nick: chats.person(user)?.nick ?? ""))
        case "wired.chat.reaction_added", "wired.chat.reaction_removed":
            guard chats.byID[id]?.isJoined == true, let emoji = Self.emoji(message.string(forField: "wired.chat.reaction.emoji")),
                  let target = message.string(forField: "wired.chat.message.id") else { return }
            emit(ChatReactionChangedEvent(chat: id, message: Clean.line(target), emoji: emoji, count: message.uint32(forField: "wired.chat.reaction.count") ?? 0,
                                          added: name.hasSuffix("added"), nick: Clean.line(message.string(forField: "wired.chat.reaction.nick"))))
        case "wired.chat.public_chat_deleted":
            guard chats.byID.removeValue(forKey: id) != nil else { return }
            chats.order.removeAll { $0 == id }
            chats.listed.remove(id)
            chats.toJoinAgain.remove(id)
            tellChats()
            updatePresences()
        case "wired.chat.say", "wired.chat.me":
            receiveSay(name, message, chat: id)
        case "wired.chat.typing":
            guard chats.byID[id]?.isJoined == true, let user = message.uint32(forField: "wired.user.id"), user != userID,
                  let person = chats.byID[id]?.people[user] else { return }
            emit(ChatTypingChangedEvent(chat: id, user: user, nick: person.nick, typing: message.bool(forField: "wired.chat.typing") ?? false))
        case "wired.chat.topic":
            emit(ChatTopicChangedEvent(chat: id, nick: Clean.line(message.string(forField: "wired.user.nick")),
                                       text: Clean.text(message.string(forField: "wired.chat.topic.topic"), Bounds.path),
                                       time: (message.date(forField: "wired.chat.topic.time") ?? Date()).milliseconds,
                                       author: Self.server(message, "wired.federation.author")))
        case "wired.chat.user_join":
            guard chats.byID[id]?.isJoined == true, chats.byID[id]!.people.count < Bounds.peoplePerChat,
                  let person = person(from: message) else { return }
            let isKnown = chats.byID[id]?.people.updateValue(person, forKey: person.id) != nil
            tellPerson(chat: id, isKnown ? "changed" : "joined", person)
            if !isKnown { updatePresences(nick: person.nick) }
        case "wired.chat.user_status":
            guard var person = person(from: message), let known = chats.byID[id]?.people[person.id] else { return }
            // The servers put the icon in this message when it has just changed, and only then.
            if message.data(forField: "wired.user.icon") == nil { person.icon = known.icon }
            guard person != known else { return }
            chats.byID[id]?.people[person.id] = person
            if person.id == userID, !person.nick.isEmpty { toldNick = person.nick }
            tellPerson(chat: id, "changed", person)
            renamed(person, from: known.nick)
        case "wired.chat.user_icon":
            guard let user = message.uint32(forField: "wired.user.id"), var person = chats.byID[id]?.people[user] else { return }
            person.icon = iconName(message.data(forField: "wired.user.icon"))
            chats.byID[id]?.people[user] = person
            tellPerson(chat: id, "changed", person)
        case "wired.chat.user_leave":
            if let user = message.uint32(forField: "wired.user.id") { gone(user, from: id, "left", message) }
        case "wired.chat.user_kick", "wired.chat.user_ban", "wired.chat.user_disconnect":
            guard let user = message.uint32(forField: "wired.user.disconnected_id") else { return }
            let how = name == "wired.chat.user_kick" ? "kicked" : name == "wired.chat.user_ban" ? "banned" : "disconnected"
            // Coming back by oneself after that would be ignoring the one who decided it.
            if user == userID, how != "kicked", chats.byID[id]?.origin == nil { endReason = how == "banned" ? "banned" : "disconnected_by_server" }
            gone(user, from: id, how, message)
        default:
            break
        }
    }

    private func receiveSay(_ name: String, _ message: P7Message, chat: UInt32) {
        let user = message.uint32(forField: "wired.user.id") ?? 0
        // What is not from a chat the user is in has no place to go.
        guard let known = chats.byID[chat], known.isJoined || known.isJoining else { return }
        let person = known.people[user] ?? chats.person(user) ?? WirePerson(id: user, nick: "", status: "", idle: false, color: 0)
        let text = Clean.text(message.string(forField: name))
        emit(ChatMessageEvent(
            chat: chat, message: message.string(forField: "wired.chat.message.id").map { Clean.line($0) }, action: name == "wired.chat.me",
            person: person, text: text, own: user == userID, time: Date().milliseconds, attachments: Self.attachments(message),
            mention: user != userID && isNamed(in: text, by: person.nick, among: known.people) ? true : nil))
    }

    private func gone(_ user: UInt32, from chat: UInt32, _ change: String, _ message: P7Message) {
        guard let person = chats.byID[chat]?.people.removeValue(forKey: user) else { return }
        let by = change == "left" ? nil : message.uint32(forField: "wired.user.id").flatMap { chats.person($0) }.map { person in person.author.map { "\(person.nick) · \($0)" } ?? person.nick }
        tellPerson(chat: chat, change, person, by: by, reason: message.string(forField: "wired.user.disconnect_message").map { Clean.text($0, Bounds.status) })
        if user == userID { outOfChat(chat, isByChoice: false) } else { updatePresences(nick: person.nick) }
    }

    private func tellPerson(chat: UInt32, _ change: String, _ person: WirePerson, by: String? = nil, reason: String? = nil) {
        let isFormerSelf = person.id != userID && person.author == nil && person.nick == nickInUse && chats.formerSelves.contains(person.id)
        emit(ChatPersonEvent(chat: chat, change: change, person: person, formerSelf: isFormerSelf, by: by, reason: reason))
    }

    // MARK: Details

    func askDetails(of user: UInt32, request: UInt64) {
        ask("wired.user.get_info", ["wired.user.id": user], request: request, onMessage: { [weak self] message in
            guard message.name == "wired.user.info" else { return .notMine }
            func line(_ field: String) -> String { Clean.line(message.string(forField: field)) }
            func together(_ fields: String...) -> String { fields.map(line).filter { !$0.isEmpty }.joined(separator: " ") }
            let author = Self.server(message, "wired.federation.author")
            self?.conversations.logins[user] = author == nil ? Conversation.identifying(line("wired.user.login")) ?? "" : ""
            self?.emit(PersonDetailsEvent(
                user: user, nick: line("wired.user.nick"), status: line("wired.user.status"), login: line("wired.user.login"),
                address: line("wired.user.ip"), host: line("wired.user.host"),
                application: together("wired.info.application.name", "wired.info.application.version"),
                system: together("wired.info.os.name", "wired.info.os.version", "wired.info.arch"), cipher: line("wired.user.cipher.name"),
                loginTime: message.date(forField: "wired.user.login_time")?.milliseconds,
                idleTime: message.date(forField: "wired.user.idle_time")?.milliseconds, author: author))
            return .finished
        })
    }
}
