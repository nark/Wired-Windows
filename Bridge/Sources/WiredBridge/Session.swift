import Foundation
import WiredSwift

/// One server, connected or on its way to be again: what the user has open there, whatever happens
/// to the network. Everything here runs on the queue of the engine, except what says otherwise.
final class Session: @unchecked Sendable {
    enum State {
        case idle, connecting, online
        /// The connection was lost; another try is coming.
        case waiting
        /// The identity of the server changed: the user decides.
        case asking
        /// Not tried again by itself.
        case stopped
    }

    /// What to do with the messages that carry the number of a request.
    enum Handled { case notMine, goingOn, finished }

    struct Pending {
        /// The number the program knows; nil when the bridge asks by itself.
        let request: UInt64?
        let onMessage: ((P7Message) -> Handled)?
        /// Called once, with the reason of the failure, or nil.
        let onEnd: ((Failure?) -> Void)?
    }

    struct Failure: Error, Equatable {
        let code: String
        var detail = ""
        static let notConnected = Failure(code: "not_connected")
    }

    /// Read from any thread.
    let isClosed = Flag()

    let engine: Engine
    let id: UInt64
    var account: Account
    /// The nickname the server gives this user, once connected.
    var toldNick: String?
    private(set) var state = State.idle

    // Connection
    private(set) var link: Link?
    private let connectTimeout: Double, pingAfter: Double, silenceTimeout: Double
    private var retry: Retry
    private var retryTimer: DispatchSourceTimer?
    private var watch: DispatchSourceTimer?
    private var isPinging = false
    /// How many times in a row the server closed while the password was checked.
    private var suspectedRefusals = 0
    private var hasEverConnected = false
    /// The server said that it was ending this session itself: coming back at once would be rude.
    var endReason: String?

    // Trust
    /// What the current session was accepted with: the transfers must meet the same.
    private(set) var acceptedIdentity: ShownIdentity?
    private var question: (id: String, shown: ShownIdentity, canAccept: Bool)?
    private var approved: ShownIdentity?
    private var refusal: (shown: ShownIdentity, isStrict: Bool, events: [KnownServerIdentities.Event])?

    // Requests
    private var nextTransaction: UInt32 = 1_000_000
    private var pending: [UInt32: Pending] = [:]
    private let numbersLock = NSLock()
    private var waitingRequests = 0
    private static let numbers = Numbers()

    // What the server told
    var userID: UInt32 = 0
    var privileges: Set<String> = []
    var knownIcons: Set<String> = []
    let chats = Chats()
    let conversations = Conversations()
    var isLogOpen = false
    /// What an account of this server can be given: learnt from the server, which knows no other.
    var knownPrivileges: [String] = []
    /// Who was where in the last list of the connections: see `readActivity`.
    var lastActivity: [UInt32: String] = [:]
    /// The folder on screen, whose changes the server tells.
    var watchedFolders: Set<String> = []
    /// Of the last search in the files.
    var searchNumber = 0
    lazy var transfers = Transfers(session: self)

    init(engine: Engine, id: UInt64, account: Account, tuning: WireTuning?) {
        self.engine = engine
        self.id = id
        self.account = account
        func within(_ value: Double?, _ range: ClosedRange<Double>, _ usual: Double) -> Double {
            guard let value, value.isFinite else { return usual }
            return min(max(value, range.lowerBound), range.upperBound)
        }
        connectTimeout = within(tuning?.connectTimeout, 0.2...300, 45)
        pingAfter = within(tuning?.pingAfter, 0.1...600, 25)
        silenceTimeout = within(tuning?.silenceTimeout, 0.2...1_200, 65)
        retry = Retry(first: within(tuning?.firstRetry, 0.05...600, 2), last: within(tuning?.lastRetry, 0.05...3_600, 60))
    }

    func emit<Event: BridgeEvent>(_ event: Event) {
        guard !isClosed.isSet else { return }
        engine.emit(event, session: id)
    }

    // MARK: - Life

    /// `forgetting`: the user asked to forget the identity of the server. The one it shows now is recorded as at the first visit.
    func start(forgetting: Bool = false) {
        guard !isClosed.isSet, state == .idle else { return }
        if forgetting { _ = engine.identities.forget(host: account.host, port: account.port) }
        connect()
    }

    /// The end: nothing of the session remains.
    func shutDown() {
        isClosed.set()
        state = .stopped
        dropLink()
        transfers.cancelAll()
        for entry in takePending() { entry.onEnd?(.notConnected) }
    }

    private func dropLink() {
        retryTimer?.cancel()
        retryTimer = nil
        watch?.cancel()
        watch = nil
        link?.close()
        link = nil
    }

    private func tell(_ state: String, reason: String? = nil, detail: String? = nil, delay: Double = 0) {
        emit(ConnectionEvent(state: state, address: account.address, reason: reason, detail: detail.flatMap { $0.isEmpty ? nil : $0 },
                             attempt: UInt32(clamping: retry.attempt), delay: delay))
    }

    private func connect() {
        guard !isClosed.isSet else { return }
        dropLink()
        state = .connecting
        endReason = nil
        refusal = nil
        tell("connecting")

        let link = Link(engine: engine, account: account, connectTimeout: connectTimeout)
        self.link = link
        // Asked on the thread that connects: only what is safe there is used.
        let identities = engine.identities, account = account, approved = approved, queue = engine.queue
        link.judge = { [weak self, weak link] shown, isStrict in
            // Going without an identity is never accepted by a click: see trust.forget.
            let matches = approved == shown
            let outcome = identities.decide(shown, host: account.host, port: account.port, approved: matches ? shown : nil)
            queue.async {
                guard let self, let link, self.link === link else { return }
                self.judged(shown, isStrict: isStrict, outcome: outcome)
            }
            return outcome.isAccepted ? .accept : .refuse
        }
        link.onOpen = { [weak self] in self?.opened($0) }
        link.onFailure = { [weak self] in self?.failed($0) }
        link.onLost = { [weak self] in self?.lost("lost") }
        link.onMessage = { [weak self] in self?.receive($0) }
        link.start()
    }

    // MARK: Trust

    private func judged(_ shown: ShownIdentity, isStrict: Bool, outcome: KnownServerIdentities.Outcome) {
        guard outcome.isAccepted else {
            refusal = (shown, isStrict, outcome.events)
            return
        }
        approved = nil
        let isNew = outcome.events.contains {
            switch $0 {
            case .recorded, .updated, .withoutIdentity, .notSaved: return true
            default: return false
            }
        }
        let isSaved = !outcome.events.contains { if case .notSaved = $0 { return true } else { return false } }
        if isNew {
            emit(TrustRecordedEvent(address: account.address, fingerprint: shown.classical,
                                    postQuantumFingerprint: shown.postQuantum, saved: isSaved && !shown.classical.isEmpty))
        }
    }

    private func identityRefused() {
        state = .asking
        guard let refusal else {
            state = .stopped
            tell("stopped", reason: "identity_changed")
            return
        }
        if refusal.events.contains(.unreadable) {
            state = .stopped
            tell("stopped", reason: "identities_unreadable")
            return
        }
        var recorded = ShownIdentity(classical: refusal.shown.classical, postQuantum: refusal.shown.postQuantum)
        for case .refused(let kind, _, let before) in refusal.events {
            if kind == .classical { recorded.classical = before } else { recorded.postQuantum = before }
        }
        let isMissing = (refusal.shown.classical.isEmpty && !recorded.classical.isEmpty)
            || (refusal.shown.postQuantum.isEmpty && !recorded.postQuantum.isEmpty)
        // A server in strict mode asks its clients to refuse a changed identity: the user is told,
        // not asked. And one that stops proving who it is may be anybody.
        let reason = isMissing ? "identity_missing" : refusal.isStrict ? "identity_strict" : "identity_changed"
        let canAccept = reason == "identity_changed"
        let id = UUID().uuidString
        question = (id, refusal.shown, canAccept)
        tell("asking", reason: reason)
        emit(TrustQuestionEvent(question: id, address: account.address, canAccept: canAccept, reason: reason,
                                recorded: recorded.classical, shown: refusal.shown.classical,
                                recordedPostQuantum: recorded.postQuantum, shownPostQuantum: refusal.shown.postQuantum))
    }

    // MARK: Opened, failed, lost

    /// What the account may do. The same message also carries its name, its colour and its limits.
    private func granted(_ names: [String]) -> Set<String> {
        Set(names.filter { engine.spec.fieldsByName[$0]?.type == .bool }.prefix(Bounds.privileges))
    }

    private func opened(_ greeting: Link.Greeting) {
        guard let link else { return }
        state = .online
        hasEverConnected = true
        suspectedRefusals = 0
        retry.reset()
        acceptedIdentity = greeting.identity
        userID = greeting.login.uint32(forField: "wired.user.id") ?? 0
        privileges = granted(link.connection.privileges)

        tell("online")
        tellServer(passwordMustChange: greeting.login.bool(forField: "wired.user.password_must_change") ?? false)
        emit(PrivilegesEvent(names: privileges.sorted()))
        startWatch()

        greeting.early.forEach(receive)
        resumeChats()
        resumeConversations()
        if isLogOpen { openLog(request: nil) }
        for path in watchedFolders.sorted() { ask("wired.file.subscribe_directory", ["wired.file.path": path]) }
    }

    private func failed(_ failure: Link.Failure) {
        dropLink()
        switch failure {
        case .identity:
            identityRefused()
        case .login(let code, let detail):
            stop(code, detail: detail)
        case .credentials:
            // Trying a wrong password again and again would only get the address banned. A server
            // that is restarting closes in the same way: known to be right before, the password
            // is given two more chances.
            suspectedRefusals += 1
            if hasEverConnected, account.reconnects, suspectedRefusals <= 2 { scheduleRetry("closed") } else { stop("credentials_suspected") }
        case .network(let code, let detail):
            if account.reconnects { scheduleRetry(code, detail: detail) } else { stop(code, detail: detail) }
        }
    }

    private func lost(_ reason: String) {
        dropLink()
        sessionEnded()
        if let endReason { stop(endReason) } else if account.reconnects { scheduleRetry(reason) } else { stop(reason) }
    }

    private func stop(_ reason: String, detail: String = "") {
        state = .stopped
        tell("stopped", reason: reason, detail: detail)
    }

    /// The server gives other numbers to everyone at the next session: what holds some is let go.
    private func sessionEnded() {
        transfers.sessionEnded()
        lastActivity = [:]
        for entry in takePending() { end(entry, .notConnected) }
        acceptedIdentity = nil
        endChats()
        endConversations()
        userID = 0
        toldNick = nil
        privileges = []
    }

    private func scheduleRetry(_ reason: String, detail: String = "") {
        state = .waiting
        let delay = retry.next()
        tell("waiting", reason: reason, detail: detail, delay: delay)
        let timer = DispatchSource.makeTimerSource(queue: engine.queue)
        timer.schedule(deadline: .now() + delay)
        timer.setEventHandler { [weak self] in
            guard let self, self.state == .waiting else { return }
            self.connect()
        }
        retryTimer = timer
        timer.resume()
    }

    /// Speaks to a server that has been silent, and gives up one that does not answer.
    private func startWatch() {
        let timer = DispatchSource.makeTimerSource(queue: engine.queue)
        let step = min(5, pingAfter / 2, silenceTimeout / 4)
        timer.schedule(deadline: .now() + step, repeating: step, leeway: .milliseconds(Int(step * 100)))
        timer.setEventHandler { [weak self] in
            guard let self, self.state == .online, let link = self.link else { return }
            let silence = link.silence
            if silence > self.silenceTimeout {
                self.lost("silent")
            } else if silence > self.pingAfter {
                self.ping()
            }
        }
        watch = timer
        timer.resume()
    }

    private func ping() {
        guard !isPinging else { return }
        isPinging = ask("wired.send_ping", onMessage: { $0.name == "wired.ping" ? .finished : .notMine },
                        onEnd: { [weak self] _ in self?.isPinging = false })
    }

    /// The program is back from sleep, or on another network: is the server still there?
    private func verify(_ request: UInt64) {
        guard state == .online, let verified = link else {
            finish(request, .notConnected)
            return
        }
        var isAnswered = false
        ask("wired.send_ping", onMessage: { $0.name == "wired.ping" ? .finished : .notMine }, onEnd: { [weak self] failure in
            isAnswered = true
            self?.finish(request, failure)
        })
        engine.queue.asyncAfter(deadline: .now() + min(8, silenceTimeout)) { [weak self] in
            guard let self, !isAnswered, self.link === verified, self.state == .online else { return }
            self.lost("silent")
        }
    }

    private func tellServer(passwordMustChange: Bool) {
        guard let link, let info = link.connection.serverInfo else { return }
        emit(ServerEvent(
            name: Clean.line(info.serverName), description: Clean.text(info.serverDescription, Bounds.path),
            version: Clean.line("\(info.applicationName) \(info.applicationVersion) (\(info.applicationBuild))"),
            system: Clean.line("\(info.osName) \(info.osVersion) (\(info.arch))"),
            filesCount: info.filesCount, filesSize: info.filesSize, startTime: info.startTime.milliseconds,
            cipher: link.connection.socket?.cipherType.description ?? "", postQuantum: link.connection.usesPostQuantumKeyExchange,
            user: userID, passwordMustChange: passwordMustChange,
            banner: info.serverBanner.isEmpty || info.serverBanner.count > Bounds.banner ? nil : info.serverBanner,
            protocolVersion: link.connection.socket?.remoteVersion.map { Clean.line($0) }, ownVersion: engine.spec.protocolVersion,
            olderKeys: link.connection.socket.map { $0.encryptionEnabled && !$0.usesDirectionalKeys },
            fingerprint: acceptedIdentity.flatMap { $0.classical.isEmpty ? nil : $0.classical }, postQuantumFingerprint: acceptedIdentity.flatMap { $0.postQuantum.isEmpty ? nil : $0.postQuantum },
            reports: serverKnows("wired.report.send")))
    }

    // MARK: - Requests of the program

    /// From any thread. nil when too many requests wait.
    func reserveRequest() -> UInt64? {
        numbersLock.lock(); defer { numbersLock.unlock() }
        guard waitingRequests < Bounds.requests else { return nil }
        waitingRequests += 1
        return Self.numbers.next()
    }

    /// Tells the outcome of a request, once.
    func finish(_ request: UInt64?, _ failure: Failure? = nil) {
        guard let request else { return }
        numbersLock.lock()
        waitingRequests -= 1
        numbersLock.unlock()
        if let failure {
            emit(RequestFailedEvent(request: request, code: failure.code, detail: failure.detail))
        } else {
            emit(RequestDoneEvent(request: request))
        }
    }

    func perform(_ command: BridgeCommand, request: UInt64) {
        guard !isClosed.isSet else { return finish(request, .notConnected) }
        switch command {
        case .connectionRetry:
            retry.reset()
            suspectedRefusals = 0
            question = nil
            if state != .online, state != .connecting { connect() }
            finish(request)
        case .connectionDisconnect:
            disconnect()
            finish(request)
        case .connectionSuspend:
            suspend()
            finish(request)
        case .connectionVerify:
            verify(request)
        case .connectionReconnects(let c):
            // The settings of the server, changed while it is used: the connection is left alone.
            account.reconnects = c.on
            finish(request)
        case .trustAnswer(let answer):
            guard let question, question.id == answer.question else { return finish(request, .init(code: "no_such_question")) }
            guard !answer.accept || question.canAccept else { return finish(request, .init(code: "not_acceptable")) }
            self.question = nil
            finish(request)
            if answer.accept {
                // Exactly the identity the user saw. Another one asks again.
                approved = question.shown
                connect()
            } else {
                stop("identity_refused")
            }
        case .trustForget:
            question = nil
            approved = nil
            finish(request, engine.identities.forget(host: account.host, port: account.port) ? nil : .init(code: "not_saved"))
        case .identitySet(let identity):
            setIdentity(identity, request: request)
        case .identityPicture(let c):
            setPicture(c.data, request: request)
        case .conversationRestore(let c):
            restoreConversation(c, request: request)
        case .transferCancel(let c):
            transfers.cancel(c.transfer, discard: c.discard == true, request: request)
        default:
            // Without a connection nothing is dropped in silence: the program is told.
            guard state == .online else { return finish(request, .notConnected) }
            performOnline(command, request: request)
        }
    }

    private func performOnline(_ command: BridgeCommand, request: UInt64) {
        switch command {
        case .chatJoin(let c): joinChat(c.chat, request: request)
        case .chatLeave(let c): leaveChat(c.chat, request: request)
        case .filesComment(let c): changeFile("wired.file.set_comment", ["wired.file.path": c.path], and: ["wired.file.comment": Clean.text(c.text, Bounds.path)], request: request)
        case .filesLabel(let c): changeFile("wired.file.set_label", ["wired.file.path": c.path], and: ["wired.file.label": c.label], request: request)
        case .filesKind(let c): setKind(c, request: request)
        case .filesSetRights(let c): changeFile("wired.file.set_permissions", ["wired.file.path": c.path], and: Self.fields(c.rights, "wired.file"), request: request)
        case .threadsAll: listAllThreads(request: request)
        case .boardCreate(let c): changeBoard("wired.board.add_board", c.path, Self.fields(c.rights, "wired.board"), request: request)
        case .boardRename(let c): changeBoard("wired.board.rename_board", c.path, ["wired.board.new_board": c.to], request: request)
        case .boardMove(let c): changeBoard("wired.board.move_board", c.path, ["wired.board.new_board": c.to], request: request)
        case .boardDelete(let c): changeBoard("wired.board.delete_board", c.path, request: request)
        case .boardRights(let c): readRights(ofBoard: c.path, request: request)
        case .boardSetRights(let c): changeBoard("wired.board.set_board_info", c.path, Self.fields(c.rights, "wired.board"), request: request)
        case .threadMove(let c): moveThread(c, request: request)
        case .trackerList: listTrackedServers(request: request)
        case .activityRead: readActivity(request: request)
        case .accountsList: listAccounts(request: request)
        case .accountRead(let c): readAccount(c.name, isGroup: c.isGroup, request: request) { [weak self] in self?.emit(AccountEvent(account: $0)) }
        case .accountSave(let c): saveAccount(c, request: request)
        case .accountDelete(let c): deleteAccount(c, request: request)
        case .bansList: listBans(request: request)
        case .banAdd(let c): changeBan("wired.banlist.add_ban", c.address, c.until, request: request)
        case .banRemove(let c): changeBan("wired.banlist.delete_ban", c.address, c.until, request: request)
        case .logOpen: openLog(request: request)
        case .logClose:
            isLogOpen = false
            ask("wired.log.unsubscribe", request: request)
        case .actsList(let c): listActs(c, request: request)
        case .actsFirst: findFirstAct(request: request)
        case .actsWatch(let c): watch("wired.event.subscribe", "wired.event.unsubscribe", c.on, request: request)
        case .accountsWatch(let c): watch("wired.account.subscribe_accounts", "wired.account.unsubscribe_accounts", c.on, request: request)
        case .settingsRead: readSettings(request: request)
        case .settingsSave(let c): saveSettings(c, request: request)
        case .linksList: listLinks(request: request)
        case .linksInvite(let c): inviteServer(c.address, request: request)
        case .linksCancel(let c): changeLink("wired.federation.cancel_invitation", "wired.federation.invitation", c.invitation, unknown: "invitation_invalid", request: request)
        case .reportSend(let c): report(c, request: request)
        case .linksAccept(let c): acceptInvitation(c, request: request)
        case .linksHide(let c): hideLink(c.link, request: request)
        case .folderShares(let c): readShares(ofFolder: c.path, request: request)
        case .folderShare(let c): shareFolder(c, request: request)
        case .chatShares(let c): readShares(ofChat: c.chat, request: request)
        case .chatShare(let c): shareChat(c, request: request)
        case .linksShow(let c): changeLink("wired.federation.show_link", "wired.federation.link", c.link, unknown: "link_not_found", request: request)
        case .linksUnlink(let c): changeLink("wired.federation.unlink", "wired.federation.link", c.link, unknown: "link_not_found", request: request)
        case .boardShares(let c): readShares(ofBoard: c.path, request: request)
        case .boardShare(let c): shareBoard(c, request: request)
        case .chatCreate(let c): createChat(c.name, request: request)
        case .chatDelete(let c): deleteChat(c.chat, request: request)
        case .chatInvite(let c): ask("wired.chat.invite_user", ["wired.chat.id": c.chat, "wired.user.id": c.user], request: request)
        case .chatAnswer(let c): answerInvitation(c, request: request)
        case .chatReact(let c): react(c, request: request)
        case .chatReactions(let c): readReactions(c.message, in: c.chat, request: request)
        case .personKick(let c): act(on: c.user, c.nick, "wired.chat.kick_user", ["wired.chat.id": c.chat], c.reason, request: request)
        case .personDisconnect(let c): act(on: c.user, c.nick, "wired.user.disconnect_user", [:], c.reason, request: request)
        case .personBan(let c):
            let end = c.until.map { ["wired.banlist.expiration_date": Date(timeIntervalSince1970: Double($0) / 1000)] } ?? [:]
            act(on: c.user, c.nick, "wired.user.ban_user", end, c.reason, request: request)
        case .passwordChange(let c): changePassword(c.password, request: request)
        case .threadEdit(let c): editThread(c, request: request)
        case .threadDelete(let c): deleteThread(c, request: request)
        case .threadReact(let c): react(c, request: request)
        case .threadReactions(let c): loadReactions(thread: c.thread, post: c.post, request: request)
        case .chatSay(let c): say(c.text, files: c.files ?? [], in: c.chat, action: false, request: request)
        case .chatMe(let c): say(c.text, in: c.chat, action: true, request: request)
        case .chatTopic(let c): setTopic(c.text, of: c.chat, request: request)
        case .chatTyping(let c): tellTyping(c.typing, in: c.chat, request: request)
        case .broadcastSend(let c): broadcast(c.text, request: request)
        case .idleSet:
            // The server gives no answer to this one.
            post("wired.user.set_idle", ["wired.user.idle": true])
            finish(request)
        case .conversationOpenAccount(let c): openConversation(withAccount: c, request: request)
        case .conversationFind(let c): findPerson(of: c.conversation, request: request)
        case .personInfo(let c): askDetails(of: c.user, request: request)
        case .conversationOpen(let c): openConversation(with: c.user, request: request)
        case .conversationSend(let c): send(c.text, files: c.files ?? [], to: c.conversation, request: request)
        case .attachmentShow(let c): showAttachment(c, request: request)
        case .attachmentSave(let c): saveAttachment(c, request: request)
        case .filesWatch(let c): watchFolders([c.path], request: request)
        case .filesWatchAll(let c): watchFolders(c.paths, request: request)
        case .messageSaved(let c): confirmSaved(c.message, request: request)
        case .boardsOpen: openBoards(request: request)
        case .boardThreads(let c): listThreads(of: c.board, request: request)
        case .threadOpen(let c): openThread(c.thread, request: request)
        case .threadCreate(let c): createThread(c, request: request)
        case .threadReply(let c): reply(c, request: request)
        case .boardsSearch(let c): searchBoards(c.text, request: request)
        case .filesSearch(let c): searchFiles(c, request: request)
        case .filesPreview(let c): previewFile(c.path, request: request)
        case .filesList(let c): listFiles(c.path, request: request)
        case .filesDetails(let c): fileDetails(c.path, request: request)
        case .filesCreateFolder(let c): createFolder(c, request: request)
        case .filesLink(let c): changeFile("wired.file.link", ["wired.file.path": c.path, "wired.file.new_path": c.to], request: request)
        case .filesMove(let c): changeFile("wired.file.move", ["wired.file.path": c.path, "wired.file.new_path": c.to], request: request)
        case .filesDelete(let c): changeFile("wired.file.delete", ["wired.file.path": c.path], request: request)
        case .transferDownload(let c): c.whole == true ? transfers.downloadFolder(c, request: request) : transfers.download(c, request: request)
        case .transferUpload(let c): c.whole == true ? transfers.uploadFolder(c, request: request) : transfers.upload(c, request: request)
        case .transferCancel, .conversationRestore, .connectionRetry, .connectionDisconnect, .connectionSuspend, .connectionVerify, .connectionReconnects, .trustAnswer, .trustForget, .identitySet, .identityPicture:
            break // handled without a connection
        }
    }

    private func disconnect() {
        let wasOnline = state == .online
        dropLink()
        if wasOnline { sessionEnded() }
        transfers.cancelAll()
        chats.forgetReturn()
        question = nil
        retry.reset()
        stop("user")
    }

    /// The system is about to stop the program for a while, as phones do: the server is told goodbye now
    /// rather than left with someone who no longer answers. `connection.retry` takes everything up again,
    /// the chats joined by hand included. What waits for the user, or was stopped, stays as it is.
    private func suspend() {
        guard state == .online || state == .connecting || state == .waiting else { return }
        let wasOnline = state == .online
        dropLink()
        if wasOnline { sessionEnded() }
        retry.reset()
        stop("suspended")
    }

    private func setPicture(_ picture: Data?, request: UInt64) {
        guard (picture?.count ?? 0) <= Bounds.icon else { return finish(request, .init(code: "file_too_large")) }
        account.picture = picture?.isEmpty == false ? picture : nil
        guard state == .online else { return finish(request) }
        // That of Wired again, when the user takes theirs away.
        // The servers answer without saying what to: there is nothing to wait for.
        post("wired.user.set_icon", ["wired.user.icon": account.picture ?? Data(base64Encoded: Wired.defaultUserIcon, options: .ignoreUnknownCharacters) ?? Data()])
        finish(request)
    }

    private func changePassword(_ password: String, request: UInt64) {
        guard !password.isEmpty, password.utf8.count <= Bounds.status, !password.contains("\0") else { return finish(request, .init(code: "empty")) }
        ask("wired.account.change_password", ["wired.account.password": password.sha256()], request: request, onEnd: { [weak self] failure in
            // The next connection, and those of the transfers, use the new one.
            if failure == nil { self?.account.password = password }
        })
    }

    private func setIdentity(_ identity: IdentitySetCommand, request: UInt64) {
        let nick = Clean.line(identity.nick), status = Clean.line(identity.status, Bounds.status)
        guard !nick.isEmpty else { return finish(request, .init(code: "empty")) }
        account.status = status
        guard state == .online else {
            account.nick = nick
            return finish(request)
        }
        ask("wired.user.set_status", ["wired.user.status": status])
        ask("wired.user.set_nick", ["wired.user.nick": nick], request: request, onEnd: { [weak self] failure in
            // Refused, the one before stays: it is the one to come back with.
            if let failure, ["permission_denied", "invalid_message"].contains(failure.code) { return }
            self?.account.nick = nick
            // Those in the chat are told a moment later.
            if failure == nil { self?.toldNick = nick }
        })
    }

    // MARK: - Exchanges with the server

    /// Sends a request. Its answers go to `onMessage`; its end, and that of `request`, are told once.
    @discardableResult
    func ask(_ name: String, _ fields: [String: Any] = [:], request: UInt64? = nil,
             onMessage: ((P7Message) -> Handled)? = nil, onEnd: ((Failure?) -> Void)? = nil) -> Bool {
        let entry = Pending(request: request, onMessage: onMessage, onEnd: onEnd)
        guard let link, state == .online else {
            end(entry, .notConnected)
            return false
        }
        guard serverKnows(name) else {
            end(entry, .init(code: "not_supported"))
            return false
        }
        let message = P7Message(withName: name, spec: engine.spec)
        for (field, value) in fields { message.addParameter(field: field, value: value) }
        nextTransaction = nextTransaction == .max ? 1_000_000 : nextTransaction + 1
        let transaction = nextTransaction
        message.addParameter(field: "wired.transaction", value: transaction)
        // Before it leaves: no answer can come first.
        pending[transaction] = entry
        guard pending.count <= Bounds.requests + 100, link.send(message) else {
            pending[transaction] = nil
            end(entry, .init(code: "busy"))
            return false
        }
        return true
    }

    /// For what the server does not answer: nothing waits for it.
    func post(_ name: String, _ fields: [String: Any]) {
        guard let link, state == .online, serverKnows(name) else { return }
        let message = P7Message(withName: name, spec: engine.spec)
        for (field, value) in fields { message.addParameter(field: field, value: value) }
        nextTransaction = nextTransaction == .max ? 1_000_000 : nextTransaction + 1
        message.addParameter(field: "wired.transaction", value: nextTransaction)
        _ = link.send(message)
    }

    func serverKnows(_ message: String) -> Bool {
        engine.spec.messagesByName[message] != nil && link?.connection.socket?.peerKnows(messageNamed: message) == true
    }

    func serverKnows(field: String) -> Bool {
        engine.spec.fieldsByName[field] != nil && link?.connection.socket?.peerKnows(fieldNamed: field) == true
    }

    private func end(_ entry: Pending, _ failure: Failure?) {
        entry.onEnd?(failure)
        finish(entry.request, failure)
    }

    private func takePending() -> [Pending] {
        defer { pending = [:] }
        return pending.sorted { $0.key < $1.key }.map(\.value)
    }

    private func receive(_ message: P7Message) {
        guard state == .online, let name = message.name else { return }
        if let transaction = message.uint32(forField: "wired.transaction"), let entry = pending[transaction] {
            if name == "wired.error" {
                pending[transaction] = nil
                let refusal = ServerRefusal(message, spec: engine.spec)
                end(entry, .init(code: refusal.code, detail: refusal.detail))
                return
            }
            let handled = entry.onMessage?(message) ?? .notMine
            // The handler may have ended the session.
            if handled == .finished || name == "wired.okay" || name.hasSuffix(".done") {
                if pending.removeValue(forKey: transaction) != nil { end(entry, nil) }
                return
            }
            if handled == .goingOn { return }
        }
        switch name {
        case "wired.banned":
            endReason = "banned"
        case "wired.account.privileges":
            privileges = granted(message.parameterKeys.filter { message.bool(forField: $0) == true })
            emit(PrivilegesEvent(names: privileges.sorted()))
        case "wired.user.offline_list":
            receiveAbsent(message)
        case "wired.server_info":
            // The library keeps the first one; this is the server telling that it changed.
            link?.connection.serverInfo = ServerInfo(message: message)
            tellServer(passwordMustChange: false)
        case "wired.log.message": if isLogOpen, let line = Self.logLine(message) { emit(LogEvent(lines: [line], first: false)) }
        case "wired.event.event": receiveAct(message)
        case "wired.account.accounts_changed": emit(AccountsChangedEvent())
        case "wired.federation.links_changed": emit(LinksChangedEvent())
        case _ where name.hasPrefix("wired.chat."): receiveChat(name, message)
        case _ where name.hasPrefix("wired.message."): receivePrivate(name, message)
        case _ where name.hasPrefix("wired.board."): receiveBoard(name, message)
        case "wired.file.directory_changed", "wired.file.directory_deleted":
            guard let path = Clean.path(message.string(forField: "wired.file.path")) else { return }
            let isDeleted = name.hasSuffix("deleted")
            // The server forgets the subscription with the folder: if it comes back, it is asked for again.
            if isDeleted { watchedFolders.remove(path) }
            emit(FilesChangedEvent(path: path, deleted: isDeleted ? true : nil))
        default: break
        }
    }

    // MARK: - Icons

    /// Gives an icon to the program once per session, and its name in the events afterwards.
    func iconName(_ data: Data?) -> String? {
        guard let data, !data.isEmpty, data.count <= Bounds.icon else { return nil }
        let name = String(data.sha256().toHexString().prefix(16))
        if !knownIcons.contains(name) {
            guard knownIcons.count < Bounds.icons else { return nil }
            knownIcons.insert(name)
            emit(IconEvent(id: name, data: data))
        }
        return name
    }
}

/// The numbers of the requests, never the same in one run.
final class Numbers: @unchecked Sendable {
    private let lock = NSLock()
    private var last: UInt64 = 0
    func next() -> UInt64 { lock.lock(); defer { lock.unlock() }; last += 1; return last }
}

/// Waits that double after each failure, up to a limit, and differ a little from one computer to
/// the next: after a cut, everyone would otherwise come back to the server at the same instant.
struct Retry {
    let first: Double
    let last: Double
    private(set) var attempt = 0

    init(first: Double, last: Double) {
        self.first = first
        self.last = max(first, last)
    }

    mutating func next(spread: Double = .random(in: 0.85...1.15)) -> Double {
        let delay = min(last, first * Double(1 << min(attempt, 20)))
        attempt += 1
        return delay * spread
    }

    mutating func reset() { attempt = 0 }
}

extension KnownServerIdentities {
    /// `approved`: the identity the user just accepted for this server, in place of the one recorded.
    func decide(_ shown: ShownIdentity, host: String, port: Int, approved: ShownIdentity?) -> Outcome {
        decide(fingerprint: shown.classical, postQuantum: shown.postQuantum.isEmpty ? nil : shown.postQuantum,
               host: host, port: port, accepted: approved.map {
                   AcceptedIdentities(classical: $0.classical, postQuantum: $0.postQuantum.isEmpty ? nil : $0.postQuantum)
               })
    }
}
