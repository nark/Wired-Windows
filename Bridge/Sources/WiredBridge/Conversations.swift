import Foundation
import WiredSwift

/// Private messages with one person, whatever the session.
struct Conversation {
    let id: String
    var nick: String
    /// The account of the person, when it tells who they are.
    var login: String?
    /// Their number in this session.
    var userID: UInt32?
    /// What was last told to the program.
    var told: ConversationEvent?

    /// "guest" is shared by everyone who has no account: it identifies nobody, and is never kept.
    static func identifying(_ login: String?) -> String? {
        guard let login, !login.isEmpty, login.caseInsensitiveCompare("guest") != .orderedSame else { return nil }
        return login
    }
}

final class Conversations {
    var byID: [String: Conversation] = [:]
    /// The accounts the server told in this session. Empty: asked, and it identifies nobody.
    var logins: [UInt32: String] = [:]
    /// What waits for the account of someone, so that nobody is asked about twice.
    var questions: [UInt32: [() -> Void]] = [:]
    /// The messages left while the user was away, received in this run and not confirmed yet, and
    /// whether each could be read. The
    /// server sends them again at each login until then.
    var unconfirmed: [String: Bool] = [:]
    /// The files just sent, until the message that carries them is: the server says nothing of one's own.
    var sent: [String: WireAttachment] = [:]
    /// The accounts of those who are away, as the server lists them after the login, then one by one.
    var absent: [String: String] = [:]
    var isAbsentToldSoon = false
    /// Those shown already, confirmed or not.
    var received: Set<String> = []
}

private func same(_ first: String, _ second: String) -> Bool { first.caseInsensitiveCompare(second) == .orderedSame }

extension Session {
    // MARK: Who is who

    /// The people connected who could be the one a conversation is with. A nick proves nothing:
    /// those known to have another account are left out.
    private func candidates(for conversation: Conversation) -> [WirePerson] {
        chats.everyone.values.filter { person in
            guard person.id != userID, person.author == nil, person.nick == conversation.nick else { return false }
            guard let login = conversation.login, let known = conversations.logins[person.id] else { return true }
            return same(known, login)
        }.sorted { $0.id < $1.id }
    }

    /// The number, in this session, of the person a conversation is with.
    private func connectedUser(of conversation: Conversation) -> UInt32? {
        if let id = conversation.userID, id != userID, let person = chats.person(id), person.author == nil { return id }
        let candidates = candidates(for: conversation)
        // A conversation linked to an account must not go to someone who took the same nick: only
        // the account counts, once the server told it.
        if let login = conversation.login {
            return candidates.first { person in conversations.logins[person.id].map { same($0, login) } == true }?.id
        }
        // Several people share the nick: nothing is guessed.
        return candidates.count == 1 ? candidates[0].id : nil
    }

    /// Asks the server for the account of someone, once per session, then goes on.
    private func learnAccount(of user: UInt32, then: @escaping () -> Void) {
        guard conversations.logins[user] == nil, privileges.contains("wired.account.user.get_info") else { return then() }
        if conversations.questions[user] != nil {
            conversations.questions[user]?.append(then)
            return
        }
        conversations.questions[user] = [then]
        ask("wired.user.get_info", ["wired.user.id": user], onMessage: { [weak self] message in
            guard message.name == "wired.user.info" else { return .notMine }
            let login = Clean.line(message.string(forField: "wired.user.login"))
            self?.conversations.logins[user] = Conversation.identifying(login) ?? ""
            return .finished
        }, onEnd: { [weak self] failure in
            guard let self else { return }
            if failure != nil, self.state == .online { self.conversations.logins[user] = "" }
            let waiting = self.conversations.questions.removeValue(forKey: user) ?? []
            waiting.forEach { $0() }
        })
    }

    /// Finds again, in this session, the person a conversation linked to an account is with. The
    /// server gives everyone another number each time, so it is asked for the account of those who
    /// have the nick. Only for a conversation that is written to.
    private func findCorrespondent(of id: String, then: @escaping (UInt32?) -> Void) {
        guard let conversation = conversations.byID[id] else { return then(nil) }
        if let found = connectedUser(of: conversation) {
            conversations.byID[id]?.userID = found
            return then(found)
        }
        guard conversation.login != nil, privileges.contains("wired.account.user.get_info"),
              let next = candidates(for: conversation).prefix(5).first(where: { conversations.logins[$0.id] == nil }) else { return then(nil) }
        learnAccount(of: next.id) { [weak self] in
            guard let self, self.state == .online else { return then(nil) }
            self.findCorrespondent(of: id, then: then)
        }
    }

    // MARK: Conversations

    private func tell(_ id: String) {
        guard let conversation = conversations.byID[id] else { return }
        let user = connectedUser(of: conversation)
        let presence: String
        if user != nil {
            presence = "connected"
        } else if state != .online || chats.byID[Chats.main]?.isJoined != true || !candidates(for: conversation).isEmpty {
            // The people are not known yet, or someone has that nick and it is not known who.
            presence = "unknown"
        } else {
            presence = "absent"
        }
        let event = ConversationEvent(id: id, nick: conversation.nick, login: conversation.login, user: user, presence: presence)
        guard conversation.told != event else { return }
        conversations.byID[id]?.told = event
        emit(event)
    }

    /// Someone came or went. `nick`: only the conversations with that name are concerned.
    func updatePresences(nick: String? = nil) {
        for (id, conversation) in conversations.byID where nick == nil || conversation.nick == nick { tell(id) }
    }

    func renamed(_ person: WirePerson, from former: String) {
        guard person.nick != former else { return }
        for (id, conversation) in conversations.byID where conversation.userID == person.id {
            conversations.byID[id]?.nick = person.nick
            tell(id)
        }
        updatePresences(nick: former)
        updatePresences(nick: person.nick)
    }

    func resumeConversations() {
        uploadOfflineKey()
        updatePresences()
    }

    func endConversations() {
        conversations.logins = [:]
        conversations.absent = [:]
        // The questions under way were just ended with the requests.
        conversations.questions = [:]
        for id in conversations.byID.keys { conversations.byID[id]?.userID = nil }
        updatePresences()
    }

    private func newConversation(id: String = UUID().uuidString, nick: String, login: String?, user: UInt32?) -> String? {
        guard conversations.byID.count < Bounds.conversations else { return nil }
        conversations.byID[id] = Conversation(id: id, nick: nick, login: Conversation.identifying(login), userID: user)
        return id
    }

    /// The conversation with someone: by account, by number in this session, then by name when
    /// neither is known.
    private func conversation(nick: String, user: UInt32?, login: String?) -> String? {
        let login = Conversation.identifying(login)
        if let login, let found = conversations.byID.values.first(where: { $0.login.map { same($0, login) } == true }) {
            conversations.byID[found.id]?.nick = nick
            if let user { conversations.byID[found.id]?.userID = user }
            return found.id
        }
        let found = conversations.byID.values.first { $0.login == nil && user != nil && $0.userID == user }
            ?? conversations.byID.values.first { $0.login == nil && $0.userID == nil && $0.nick == nick }
        guard let found else { return newConversation(nick: nick, login: login, user: user) }
        if let user { conversations.byID[found.id]?.userID = user }
        if let login { conversations.byID[found.id]?.login = login }
        conversations.byID[found.id]?.nick = nick
        return found.id
    }

    func openConversation(with user: UInt32, request: UInt64) {
        // Those of a linked server cannot be written to.
        guard user != userID, let person = chats.person(user), person.author == nil else { return finish(request, .init(code: "user_not_found")) }
        learnAccount(of: user) { [weak self] in
            guard let self else { return }
            guard self.state == .online else { return self.finish(request, .notConnected) }
            guard let id = self.conversation(nick: person.nick, user: user, login: self.conversations.logins[user]) else {
                return self.finish(request, .init(code: "too_many"))
            }
            self.conversations.byID[id]?.told = nil
            self.tell(id)
            self.finish(request)
        }
    }

    /// With someone who is away, known by their account.
    func openConversation(withAccount command: ConversationOpenAccountCommand, request: UInt64) {
        guard let login = Conversation.identifying(Clean.line(command.login)) else { return finish(request, .init(code: "correspondent_gone")) }
        guard let id = conversation(nick: Clean.line(command.nick), user: nil, login: login) else { return finish(request, .init(code: "too_many")) }
        conversations.byID[id]?.told = nil
        tell(id)
        finish(request)
    }

    /// The conversation is on screen: the person it is with is looked for, once each time someone comes.
    func findPerson(of id: String, request: UInt64) {
        findCorrespondent(of: id) { [weak self] _ in
            guard let self else { return }
            self.tell(id)
            self.finish(request, self.state == .online ? nil : .notConnected)
        }
    }

    /// They come one after the other, and their end is not always told: they are given together, a moment later.
    func receiveAbsent(_ message: P7Message) {
        guard let login = Conversation.identifying(Clean.line(message.string(forField: "wired.message.offline.recipient_login"))),
              !login.isEmpty, conversations.absent.count < Bounds.absent, !same(login, account.login) else { return }
        let nick = Clean.line(message.string(forField: "wired.user.nick"))
        conversations.absent[login] = nick.isEmpty ? login : nick
        guard !conversations.isAbsentToldSoon else { return }
        conversations.isAbsentToldSoon = true
        engine.queue.asyncAfter(deadline: .now() + 0.3) { [weak self] in
            guard let self else { return }
            self.conversations.isAbsentToldSoon = false
            guard self.state == .online else { return }
            self.emit(AbsentEvent(people: self.conversations.absent.map { WireAbsent(login: $0.key, nick: $0.value) }.sorted { $0.nick < $1.nick }))
        }
    }

    /// A conversation the program kept from another day.
    func restoreConversation(_ command: ConversationRestoreCommand, request: UInt64) {
        guard !command.id.isEmpty, command.id.utf8.count <= 64, conversations.byID[command.id] == nil,
              newConversation(id: command.id, nick: Clean.line(command.nick), login: command.login, user: nil) != nil else {
            return finish(request, .init(code: "already_open"))
        }
        tell(command.id)
        finish(request)
    }

    // MARK: Sending

    func send(_ text: String, files: [String] = [], to id: String, request: UInt64) {
        guard conversations.byID[id] != nil else { return finish(request, .init(code: "conversation_not_found")) }
        if let failure = Self.problem(with: text, Bounds.text), files.isEmpty || failure.code != "empty" { return finish(request, failure) }
        // Someone who seems to be here is looked for before the message is left for later.
        findCorrespondent(of: id) { [weak self] user in
            guard let self else { return }
            guard self.state == .online else { return self.finish(request, .notConnected) }
            if let user {
                self.sendFiles(files, to: ["wired.user.id": user], request: request) { ids in
                    var fields: [String: Any] = ["wired.user.id": user, "wired.message.message": text]
                    if !ids.isEmpty { fields["wired.attachment.ids"] = ids }
                    self.ask("wired.message.send_message", fields, request: request, onEnd: { failure in
                        if failure == nil { self.tellSent(text, to: id, offline: false, attachments: self.sentFiles(ids)) }
                    })
                }
            } else if !files.isEmpty {
                // Only text is encrypted for someone who is away.
                self.finish(request, .init(code: "no_files_offline"))
            } else if let conversation = self.conversations.byID[id], let login = conversation.login,
                      self.privileges.contains("wired.account.message.send_offline_messages") {
                self.leave(text, for: login, nick: conversation.nick, conversation: id, request: request)
            } else {
                self.finish(request, .init(code: "correspondent_gone"))
            }
        }
    }

    private func tellSent(_ text: String, to id: String, offline: Bool, attachments: [WireAttachment] = []) {
        emit(ConversationMessageEvent(conversation: id, message: UUID().uuidString, nick: account.nick, text: text, own: true,
                                      time: Date().milliseconds, offline: offline, encrypted: offline, readable: true, attachments: attachments))
    }

    /// Encrypts a message for each device of someone who is away, and leaves it on the server.
    private func leave(_ text: String, for login: String, nick: String, conversation id: String, request: UInt64) {
        let takesCopies = serverKnows("wired.message.send_offline_copies")
        // An older server would show the encrypted text to someone connected.
        if !takesCopies, chats.everyone.values.contains(where: { $0.nick == nick && $0.author == nil && $0.id != userID }) {
            return finish(request, .init(code: "seems_connected"))
        }
        var devices: [OfflineCrypto.Device] = []
        ask("wired.user.get_public_key", ["wired.message.offline.recipient_login": login], onMessage: { message in
            guard message.name == "wired.user.public_key" else { return .notMine }
            if takesCopies {
                let keys = message.stringList(forField: "wired.user.public_keys") ?? []
                // Post-quantum keys come in the same order; an empty one is a device without.
                let kemKeys = message.stringList(forField: "wired.user.kem_public_keys") ?? []
                devices = keys.prefix(OfflineCrypto.maximumDevices).enumerated().compactMap { index, value in
                    guard let key = Data(base64Encoded: value) else { return nil }
                    guard kemKeys.count == keys.count, !kemKeys[index].isEmpty else { return .init(key: key, kemKey: nil) }
                    // Damaged: this device is left out, rather than given a weaker message in silence.
                    return Data(base64Encoded: kemKeys[index]).map { .init(key: key, kemKey: $0) }
                }
            } else if let key = message.data(forField: "wired.user.public_key"), !key.isEmpty {
                devices = [.init(key: key, kemKey: nil)]
            }
            return .finished
        }, onEnd: { [weak self] failure in
            guard let self else { return }
            if let failure { return self.finish(request, failure) }
            guard !devices.isEmpty else { return self.finish(request, .init(code: "no_offline_key")) }
            let copies: [OfflineCrypto.Copy]
            do {
                copies = try OfflineCrypto.copies(of: text, for: devices)
            } catch OfflineCrypto.Failure.messageTooLong {
                return self.finish(request, .init(code: "too_long"))
            } catch {
                return self.finish(request, .init(code: "not_encrypted"))
            }
            let told: (Failure?) -> Void = { if $0 == nil { self.tellSent(text, to: id, offline: true) } }
            if takesCopies {
                self.ask("wired.message.send_offline_copies", [
                    "wired.message.offline.recipient_login": login,
                    "wired.message.offline.recipient_keys": copies.map { $0.key.base64EncodedString() },
                    "wired.message.offline.bodies": copies.map(\.body)
                ], request: request, onEnd: told)
            } else {
                self.ask("wired.message.send_offline_message", [
                    "wired.message.offline.recipient_login": login, "wired.message.message": copies[0].body,
                    "wired.message.offline.encrypted": true
                ], request: request, onEnd: told)
            }
        })
    }

    // MARK: Receiving

    func receivePrivate(_ name: String, _ message: P7Message) {
        switch name {
        case "wired.message.message":
            guard let user = message.uint32(forField: "wired.user.id"), user != userID else { return }
            let text = Clean.text(message.string(forField: name)), files = Self.attachments(message), date = Date()
            // Who it is comes first: the name alone could be that of someone else.
            learnAccount(of: user) { [weak self] in
                guard let self else { return }
                let nick = self.chats.person(user)?.nick ?? ""
                self.deliver(text, nick: nick, user: user, login: self.conversations.logins[user], date: date, files: files)
            }
        case "wired.message.broadcast":
            guard let user = message.uint32(forField: "wired.user.id") else { return }
            let person = chats.person(user) ?? WirePerson(id: user, nick: "", status: "", idle: false, color: 0)
            emit(BroadcastEvent(person: person, text: Clean.text(message.string(forField: name)), time: Date().milliseconds))
        case "wired.message.offline_message":
            receiveOffline(message)
        default:
            break
        }
    }

    private func deliver(_ text: String, nick: String, user: UInt32?, login: String?, date: Date, files: [WireAttachment] = [],
                         message: String = UUID().uuidString, offline: Bool = false, encrypted: Bool = false, readable: Bool = true) {
        guard let id = conversation(nick: nick, user: user, login: login) else { return }
        tell(id)
        emit(ConversationMessageEvent(conversation: id, message: message, nick: nick, text: text, own: false, time: date.milliseconds,
                                      offline: offline, encrypted: encrypted, readable: readable, attachments: files))
    }

    private func receiveOffline(_ message: P7Message) {
        guard let sender = message.string(forField: "wired.message.offline.sender_login"),
              let body = message.string(forField: "wired.message.message") else { return }
        let identifier = (message.string(forField: "wired.message.offline.id") ?? message.uuid(forField: "wired.message.offline.id"))
            .map { Clean.line($0, 64) } ?? ""
        if !identifier.isEmpty {
            // Sent again at each login until it is confirmed.
            guard conversations.received.count < 100_000, conversations.received.insert(identifier).inserted else { return }
        }
        let isEncrypted = message.bool(forField: "wired.message.offline.encrypted") ?? false
        let opened = isEncrypted ? engine.offlineKeys?.open(body, account: offlineAccount) : body
        if !identifier.isEmpty { conversations.unconfirmed[identifier] = opened != nil }

        let login = Clean.line(sender)
        let nick = message.string(forField: "wired.message.offline.sender_nick").map { Clean.line($0) } ?? login
        deliver(Clean.text(opened), nick: nick, user: nil, login: login, date: message.date(forField: "wired.message.offline.date") ?? Date(),
                message: identifier.isEmpty ? UUID().uuidString : identifier, offline: true, encrypted: isEncrypted, readable: opened != nil)
    }

    /// The program has saved a message for good: the server can delete its copy. One that could
    /// not be read stays there: another device, or a key found again, may read it.
    func confirmSaved(_ identifier: String, request: UInt64) {
        guard let isReadable = conversations.unconfirmed[identifier] else { return finish(request, .init(code: "message_not_found")) }
        guard isReadable else { return finish(request, .init(code: "not_readable")) }
        ask("wired.message.offline_received", ["wired.message.offline.id": identifier], request: request, onEnd: { [weak self] failure in
            if failure == nil { self?.conversations.unconfirmed[identifier] = nil }
        })
    }

    // MARK: Keys

    private var offlineAccount: String { "\(account.address)|\(account.login.lowercased())" }

    /// Gives the server the public keys others encrypt for while the user is away.
    private func uploadOfflineKey() {
        // One key for everyone called "guest" would let each of them wait for messages of others.
        guard account.isIdentifying, let keys = engine.offlineKeys, serverKnows("wired.user.set_public_key"),
              // Without a saved key, messages would be encrypted for one lost at the next start.
              let pair = try? keys.loadOrCreate(account: offlineAccount) else { return }
        var fields: [String: Any] = ["wired.user.public_key": pair.key.publicKey.rawRepresentation]
        if serverKnows(field: "wired.user.kem_public_key") { fields["wired.user.kem_public_key"] = pair.kemKey.publicKey }
        ask("wired.user.set_public_key", fields)
    }
}
