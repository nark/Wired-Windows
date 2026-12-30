import Foundation
import WiredSwift

// MARK: - Rights, of the boards and of the folders that have their own

extension Session {
    static func fields(_ rights: WireRights, _ prefix: String) -> [String: Any] {
        ["\(prefix).owner": Clean.line(rights.owner), "\(prefix).owner.read": rights.ownerRead, "\(prefix).owner.write": rights.ownerWrite,
         "\(prefix).group": Clean.line(rights.group), "\(prefix).group.read": rights.groupRead, "\(prefix).group.write": rights.groupWrite,
         "\(prefix).everyone.read": rights.everyoneRead, "\(prefix).everyone.write": rights.everyoneWrite]
    }

    /// nil when the server does not say: an ordinary folder.
    static func rights(_ message: P7Message, _ prefix: String) -> WireRights? {
        guard let everyoneRead = message.bool(forField: "\(prefix).everyone.read") else { return nil }
        func may(_ who: String) -> Bool { message.bool(forField: "\(prefix).\(who)") ?? false }
        return WireRights(owner: Clean.line(message.string(forField: "\(prefix).owner")), ownerRead: may("owner.read"), ownerWrite: may("owner.write"),
                          group: Clean.line(message.string(forField: "\(prefix).group")), groupRead: may("group.read"), groupWrite: may("group.write"),
                          everyoneRead: everyoneRead, everyoneWrite: may("everyone.write"))
    }

    static let folderKinds: [String: UInt32] = ["folder": 1, "uploads": 2, "dropbox": 3, "sync": 4]

    func setKind(_ command: FilesKindCommand, request: UInt64) {
        guard let kind = Self.folderKinds[command.kind] else { return finish(request, .init(code: "not_supported")) }
        changeFile("wired.file.set_type", ["wired.file.path": command.path], and: ["wired.file.type": kind], request: request)
    }

    // MARK: Boards

    func changeBoard(_ message: String, _ path: String, _ others: [String: Any] = [:], request: UInt64) {
        guard let path = Clean.path(path), (others["wired.board.new_board"] as? String).map({ Clean.path($0) != nil }) ?? true else {
            return finish(request, .init(code: "board_not_found"))
        }
        ask(message, others.merging(["wired.board.board": path]) { $1 }, request: request)
    }

    func readRights(ofBoard path: String, request: UInt64) {
        guard let path = Clean.path(path) else { return finish(request, .init(code: "board_not_found")) }
        ask("wired.board.get_board_info", ["wired.board.board": path], request: request, onMessage: { [weak self] message in
            guard message.name == "wired.board.board_info" else { return .notMine }
            if let rights = Self.rights(message, "wired.board") { self?.emit(BoardRightsEvent(path: path, rights: rights)) }
            return .finished
        })
    }

    func moveThread(_ command: ThreadMoveCommand, request: UInt64) {
        guard UUID(uuidString: command.thread) != nil else { return finish(request, .init(code: "thread_not_found")) }
        guard let board = Clean.path(command.board) else { return finish(request, .init(code: "board_not_found")) }
        ask("wired.board.move_thread", ["wired.board.thread": command.thread, "wired.board.new_board": board], request: request)
    }

    // MARK: Trackers

    /// This server may know others: those that registered with it.
    func listTrackedServers(request: UInt64) {
        var categories: [String] = [], servers: [WireTrackedServer] = []
        ask("wired.tracker.get_categories", onMessage: { message in
            guard message.name == "wired.tracker.categories" else { return .notMine }
            categories = (message.stringList(forField: "wired.tracker.categories") ?? []).prefix(Bounds.trackedServers).map { Clean.line($0) }.filter { !$0.isEmpty }
            return .finished
        }, onEnd: { [weak self] failure in
            guard let self else { return }
            // A server without categories can still have servers; one that is no tracker says so for both.
            if let failure, failure == .notConnected { return self.finish(request, failure) }
            self.ask("wired.tracker.get_servers", request: request, onMessage: { message in
                guard message.name == "wired.tracker.server_list" else { return .notMine }
                if servers.count < Bounds.trackedServers {
                    servers.append(.init(category: Clean.line(message.string(forField: "wired.tracker.category")), url: Clean.line(message.string(forField: "wired.tracker.url"), Bounds.status),
                                         name: Clean.line(message.string(forField: "wired.info.name")), description: Clean.line(message.string(forField: "wired.info.description"), Bounds.status),
                                         users: message.uint32(forField: "wired.tracker.users") ?? 0, filesCount: message.uint64(forField: "wired.info.files.count") ?? 0,
                                         filesSize: message.uint64(forField: "wired.info.files.size") ?? 0, tracker: message.bool(forField: "wired.tracker.tracker") ?? false))
                }
                return .goingOn
            }, onEnd: { [weak self] in if $0 == nil { self?.emit(TrackerServersEvent(categories: categories, servers: servers)) } })
        })
    }
}

// MARK: - Accounts

extension Session {
    private func account(_ message: P7Message, isGroup: Bool) -> WireAccount? {
        guard let name = message.string(forField: "wired.account.name"), !name.isEmpty else { return nil }
        func text(_ field: String, _ limit: Int = Bounds.name) -> String { Clean.line(message.string(forField: "wired.account.\(field)"), limit) }
        func time(_ field: String) -> Int64 { max(0, message.date(forField: "wired.account.\(field)")?.milliseconds ?? 0) }
        let known = message.parameterKeys.filter { engine.spec.fieldsByName[$0]?.type == .bool && $0.hasPrefix("wired.account.") }.sorted()
        // The password never leaves the server, nor is it told here.
        return WireAccount(
            name: Clean.line(name), isGroup: isGroup, fullName: text("full_name"), comment: Clean.text(message.string(forField: "wired.account.comment"), Bounds.path),
            mainGroup: text("group"), groups: (message.stringList(forField: "wired.account.groups") ?? []).prefix(1_000).map { Clean.line($0) }.filter { !$0.isEmpty },
            color: message.enumeration(forField: "wired.account.color") ?? message.uint32(forField: "wired.account.color") ?? 0,
            created: time("creation_time"), changed: time("modification_time"), lastLogin: time("login_time"), editedBy: text("edited_by"),
            downloads: message.uint32(forField: "wired.account.downloads") ?? 0, uploads: message.uint32(forField: "wired.account.uploads") ?? 0,
            downloaded: message.uint64(forField: "wired.account.download_transferred") ?? 0, uploaded: message.uint64(forField: "wired.account.upload_transferred") ?? 0,
            privileges: known.filter { message.bool(forField: $0) == true }, known: known, limits: Self.limits.compactMap { name in message.uint32(forField: name).map { WireLimit(name: name, value: $0) } })
    }

    /// Of the transfers: how many at the same time, then how fast, in bytes per second. Zero for none.
    private static let limits = ["download_limit", "upload_limit", "download_speed_limit", "upload_speed_limit"].map { "wired.account.transfer." + $0 }

    private func collect(_ name: String, _ item: String, isGroup: Bool, then: @escaping (Failure?, [WireAccount]) -> Void) {
        var found: [WireAccount] = []
        ask(name, onMessage: { [weak self] message in
            guard message.name == item else { return .notMine }
            if found.count < Bounds.accounts, let account = self?.account(message, isGroup: isGroup) { found.append(account) }
            return .goingOn
        }, onEnd: { then($0, found) })
    }

    func listAccounts(request: UInt64) {
        collect("wired.account.list_users", "wired.account.user_list", isGroup: false) { [weak self] failure, users in
            if let failure { self?.finish(request, failure); return }
            self?.collect("wired.account.list_groups", "wired.account.group_list", isGroup: true) { [weak self] failure, groups in
                if failure == nil { self?.emit(AccountsEvent(users: users, groups: groups)) }
                self?.finish(request, failure)
            }
        }
    }

    func readAccount(_ name: String, isGroup: Bool, request: UInt64?, then: @escaping (WireAccount) -> Void) {
        ask(isGroup ? "wired.account.read_group" : "wired.account.read_user", ["wired.account.name": name], request: request, onMessage: { [weak self] message in
            guard message.name == (isGroup ? "wired.account.group" : "wired.account.user") else { return .notMine }
            if let account = self?.account(message, isGroup: isGroup) {
                self?.knownPrivileges = account.known
                then(account)
            }
            return .finished
        })
    }

    /// Without a former name, a new one. The privileges are those the server knows: a field it has never
    /// heard of would make it refuse the whole message.
    func saveAccount(_ command: AccountSaveCommand, request: UInt64) {
        let wanted = command.account
        guard !Clean.line(wanted.name).isEmpty, wanted.name.utf8.count <= Bounds.name else { return finish(request, .init(code: "empty")) }
        if !wanted.isGroup, command.former == nil, command.password?.isEmpty != false { return finish(request, .init(code: "no_password")) }
        guard !knownPrivileges.isEmpty else {
            var isKnown = false
            ask("wired.account.read_user", ["wired.account.name": account.login], onMessage: { [weak self] message in
                guard message.name == "wired.account.user" else { return .notMine }
                if let own = self?.account(message, isGroup: false) { self?.knownPrivileges = own.known; isKnown = !own.known.isEmpty }
                return .finished
            }, onEnd: { [weak self] failure in
                if isKnown { self?.saveAccount(command, request: request) } else { self?.finish(request, failure ?? .init(code: "invalid_answer")) }
            })
            return
        }
        var fields: [String: Any] = ["wired.account.name": command.former ?? Clean.line(wanted.name), "wired.account.comment": Clean.text(wanted.comment, Bounds.path), "wired.account.color": wanted.color]
        if let former = command.former, former != wanted.name { fields["wired.account.new_name"] = Clean.line(wanted.name) }
        if !wanted.isGroup {
            fields["wired.account.full_name"] = Clean.line(wanted.fullName)
            fields["wired.account.group"] = Clean.line(wanted.mainGroup)
            fields["wired.account.groups"] = wanted.groups.map { Clean.line($0) }.filter { !$0.isEmpty }
            // Empty: the one it has stays.
            fields["wired.account.password"] = command.password.map { $0.isEmpty ? "" : $0.sha256() } ?? ""
        }
        for privilege in knownPrivileges { fields[privilege] = wanted.privileges.contains(privilege) }
        for limit in wanted.limits ?? [] where Self.limits.contains(limit.name) && serverKnows(field: limit.name) { fields[limit.name] = limit.value }
        let act = command.former == nil ? "create" : "edit"
        ask("wired.account.\(act)_\(wanted.isGroup ? "group" : "user")", fields, request: request)
    }

    func deleteAccount(_ command: AccountDeleteCommand, request: UInt64) {
        var fields: [String: Any] = ["wired.account.name": command.name]
        // Those who use it now would otherwise keep all its rights until they leave.
        if !command.isGroup { fields["wired.account.disconnect_users"] = true }
        ask(command.isGroup ? "wired.account.delete_group" : "wired.account.delete_user", fields, request: request)
    }

    // MARK: Bans

    func listBans(request: UInt64) {
        var bans: [WireBan] = []
        ask("wired.banlist.get_bans", request: request, onMessage: { message in
            guard message.name == "wired.banlist.list" else { return .notMine }
            if bans.count < Bounds.bans, let address = message.string(forField: "wired.banlist.ip") {
                bans.append(.init(address: Clean.line(address), until: message.date(forField: "wired.banlist.expiration_date")?.milliseconds))
            }
            return .goingOn
        }, onEnd: { [weak self] in if $0 == nil { self?.emit(BansEvent(bans: bans)) } })
    }

    func changeBan(_ message: String, _ address: String, _ until: Int64?, request: UInt64) {
        let address = Clean.line(address).trimmingCharacters(in: .whitespaces)
        guard !address.isEmpty else { return finish(request, .init(code: "empty")) }
        var fields: [String: Any] = ["wired.banlist.ip": address]
        // To the second, as the server keeps it: it finds a ban again by its end.
        if let until { fields["wired.banlist.expiration_date"] = Date(timeIntervalSince1970: (Double(until) / 1000).rounded(.down)) }
        ask(message, fields, request: request)
    }

    // MARK: What happens on the server

    static func logLine(_ message: P7Message) -> WireLogLine? {
        guard let text = message.string(forField: "wired.log.message") else { return nil }
        return .init(time: message.date(forField: "wired.log.time")?.milliseconds ?? 0, level: message.enumeration(forField: "wired.log.level") ?? 1, text: Clean.line(text, Bounds.path))
    }

    /// What there is, then what comes, as long as it is open.
    func openLog(request: UInt64?) {
        var lines: [WireLogLine] = []
        ask("wired.log.get_log", request: request, onMessage: { message in
            guard message.name == "wired.log.list" else { return .notMine }
            if let line = Self.logLine(message) { lines.append(line) }
            // The last ones are those that matter.
            if lines.count >= Bounds.logLines * 2 { lines.removeFirst(Bounds.logLines) }
            return .goingOn
        }, onEnd: { [weak self] failure in
            guard let self, failure == nil else { return }
            self.isLogOpen = true
            self.emit(LogEvent(lines: lines.suffix(Bounds.logLines), first: true))
            self.ask("wired.log.subscribe")
        })
    }

    private func act(_ message: P7Message) -> WireServerAct {
        let value = message.enumeration(forField: "wired.event.event") ?? .max
        return .init(time: message.date(forField: "wired.event.time")?.milliseconds ?? 0, kind: actName(value), nick: Clean.line(message.string(forField: "wired.user.nick")),
                     login: Clean.line(message.string(forField: "wired.user.login")), address: Clean.line(message.string(forField: "wired.user.ip")),
                     parameters: (message.stringList(forField: "wired.event.parameters") ?? []).prefix(10).map { Clean.line($0, Bounds.status) })
    }

    /// The last ones, or those of some days from a moment on.
    func listActs(_ command: ActsListCommand, request: UInt64) {
        var acts: [WireServerAct] = []
        var isTruncated = false
        var fields: [String: Any] = ["wired.event.last_event_count": min(max(command.count, 1), UInt32(Bounds.acts))]
        if let from = command.from { fields = ["wired.event.from_time": Date(timeIntervalSince1970: Double(from) / 1000), "wired.event.number_of_days": min(max(command.days ?? 7, 1), 31)] }
        let longest = command.from == nil ? Bounds.acts : Bounds.actsOfDays
        ask("wired.event.get_events", fields, request: request, onMessage: { [weak self] message in
            guard message.name == "wired.event.event_list" else { return .notMine }
            guard let self else { return .goingOn }
            acts.append(self.act(message))
            // The last ones of the server come last on top; those of a period, from its beginning. The latest matter.
            if command.from == nil, acts.count > longest { acts.removeLast(); isTruncated = true }
            if acts.count >= longest * 2 { acts.removeFirst(acts.count - longest); isTruncated = true }
            return .goingOn
        }, onEnd: { [weak self] in
            guard $0 == nil, let self else { return }
            if acts.count > longest { acts.removeFirst(acts.count - longest); isTruncated = true }
            // A few at a time: a busy week is thousands of them.
            var at = 0
            repeat {
                let next = min(at + Bounds.actsAtOnce, acts.count)
                self.emit(ActsEvent(acts: Array(acts[at..<next]), from: command.from, more: next < acts.count ? true : nil, truncated: isTruncated ? true : nil))
                at = next
            } while at < acts.count
        })
    }

    /// When the first thing the server remembers happened. Nothing when it remembers none.
    func findFirstAct(request: UInt64) {
        ask("wired.event.get_first_time", request: request, onMessage: { [weak self] message in
            guard message.name == "wired.event.first_time" else { return .notMine }
            let time = message.date(forField: "wired.event.first_time")?.milliseconds ?? 0
            self?.emit(ActsFirstEvent(time: time > 0 ? time : nil))
            return .finished
        })
    }

    /// Follows something, or stops. Doing it already is no failure: the program may ask twice.
    func watch(_ subscribe: String, _ unsubscribe: String, _ isOn: Bool, request: UInt64) {
        ask(isOn ? subscribe : unsubscribe, onEnd: { [weak self] failure in
            self?.finish(request, failure.flatMap { ["already_subscribed", "not_subscribed"].contains($0.code) ? nil : $0 })
        })
    }

    func receiveAct(_ message: P7Message) { emit(ActEvent(act: act(message))) }

    /// The end of the names the protocol gives them, or their number.
    private func actName(_ value: UInt32) -> String { Self.actNames[value] ?? "\(value)" }

    static let actNames: [UInt32: String] = [
        0: "user.logged_in", 1: "user.login_failed", 2: "user.logged_out", 3: "user.changed_nick", 4: "user.got_info", 5: "user.disconnected_user",
        6: "user.banned_user", 7: "user.got_users", 8: "file.listed_directory", 9: "file.got_info", 10: "file.moved", 11: "file.linked",
        12: "file.set_type", 13: "file.set_comment", 14: "file.set_executable", 15: "file.set_permissions", 16: "file.set_label", 17: "file.deleted",
        18: "file.created_directory", 19: "file.searched", 20: "file.previewed_file", 21: "account.changed_password", 22: "account.listed_users",
        23: "account.listed_groups", 24: "account.read_user", 25: "account.read_group", 26: "account.created_user", 27: "account.created_group",
        28: "account.edited_user", 29: "account.edited_group", 30: "account.deleted_user", 31: "account.deleted_group", 32: "message.sent",
        33: "message.broadcasted", 34: "board.got_boards", 35: "board.got_threads", 36: "board.got_thread", 37: "board.added_board",
        38: "board.renamed_board", 39: "board.moved_board", 40: "board.deleted_board", 41: "board.got_board_info", 42: "board.set_board_info",
        43: "board.added_thread", 44: "board.edited_thread", 45: "board.moved_thread", 46: "board.deleted_thread", 47: "board.added_post",
        48: "board.edited_post", 49: "board.deleted_post", 50: "transfer.started_file_download", 51: "transfer.stopped_file_download",
        52: "transfer.completed_file_download", 53: "transfer.started_file_upload", 54: "transfer.stopped_file_upload",
        55: "transfer.completed_file_upload", 56: "transfer.completed_directory_upload", 57: "log.got_log", 58: "events.got_events",
        59: "settings.got_settings", 60: "settings.set_settings", 61: "banlist.got_bans", 62: "banlist.added_ban", 63: "banlist.deleted_ban",
        64: "tracker.got_categories", 65: "tracker.got_servers", 66: "tracker.registered_server", 67: "board.searched",
        68: "federation.created_invitation", 69: "federation.cancelled_invitation", 70: "federation.linked_server", 71: "federation.suspended_link",
        72: "federation.unlinked_server", 73: "federation.opened_share", 74: "federation.closed_share"
    ]

    // MARK: What each one is doing

    /// All the connections of the server, those that carry a file included: each of them has a number of its own.
    func readActivity(request: UInt64) {
        var people: [WireActive] = []
        ask("wired.user.get_users", request: request, onMessage: { [weak self] message in
            if message.name == "wired.user.user_list.done" { return .finished }
            guard let self, message.name == "wired.user.user_list" else { return .notMine }
            guard people.count < Bounds.peoplePerChat, let person = self.person(from: message) else { return .goingOn }
            let kind: String? = switch message.enumeration(forField: "wired.transfer.type") { case 0?: "download"; case 1?: "upload"; default: nil }
            people.append(.init(
                person: person, since: message.date(forField: "wired.user.idle_time")?.milliseconds ?? 0, transfer: kind,
                path: kind == nil ? nil : Clean.path(message.string(forField: "wired.file.path")), done: kind == nil ? nil : message.uint64(forField: "wired.transfer.transferred"),
                total: kind == nil ? nil : message.uint64(forField: "wired.transfer.data_size"), speed: kind == nil ? nil : message.uint32(forField: "wired.transfer.speed"),
                position: kind == nil ? nil : message.uint32(forField: "wired.transfer.queue_position")))
            return .goingOn
        }, onEnd: { [weak self] in
            guard $0 == nil, let self else { return }
            self.lastActivity = Dictionary(people.map { ($0.person.id, $0.person.nick) }) { $1 }
            self.emit(ActivityEvent(people: people))
        })
    }

    // MARK: Settings

    func readSettings(request: UInt64) {
        ask("wired.settings.get_settings", request: request, onMessage: { [weak self] message in
            guard message.name == "wired.settings.settings" else { return .notMine }
            func number(_ field: String) -> UInt32 { message.uint32(forField: "wired.info.\(field)") ?? 0 }
            func list(_ field: String) -> [String] { (message.stringList(forField: field) ?? []).prefix(1_000).map { Clean.line($0, Bounds.status) } }
            let banner = message.data(forField: "wired.info.banner").flatMap { $0.isEmpty || $0.count > Bounds.banner ? nil : $0 }
            self?.emit(SettingsEvent(
                name: Clean.line(message.string(forField: "wired.info.name")), description: Clean.text(message.string(forField: "wired.info.description"), Bounds.path), banner: banner,
                downloads: number("downloads"), uploads: number("uploads"), downloadSpeed: number("download_speed"), uploadSpeed: number("upload_speed"),
                registers: message.bool(forField: "wired.settings.register_with_trackers") ?? false, trackers: list("wired.settings.trackers"),
                isTracker: message.bool(forField: "wired.tracker.tracker") ?? false, categories: list("wired.tracker.categories")))
            return .finished
        })
    }

    /// Only what changed: two people may have the settings open.
    func saveSettings(_ c: SettingsSaveCommand, request: UInt64) {
        guard c.name.map({ Self.problem(with: Clean.line($0), Bounds.name) == nil }) ?? true else { return finish(request, .init(code: "empty")) }
        guard (c.banner?.count ?? 0) <= Bounds.banner else { return finish(request, .init(code: "file_too_large")) }
        let fields: [String: Any?] = [
            "wired.info.name": c.name.map { Clean.line($0) }, "wired.info.description": c.description.map { Clean.text($0, Bounds.path) }, "wired.info.banner": c.banner,
            "wired.info.downloads": c.downloads, "wired.info.uploads": c.uploads, "wired.info.download_speed": c.downloadSpeed, "wired.info.upload_speed": c.uploadSpeed,
            "wired.settings.register_with_trackers": c.registers, "wired.settings.trackers": c.trackers, "wired.tracker.tracker": c.isTracker, "wired.tracker.categories": c.categories
        ]
        ask("wired.settings.set_settings", fields.compactMapValues { $0 }, request: request)
    }
}
