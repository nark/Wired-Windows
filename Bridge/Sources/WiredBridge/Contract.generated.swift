// Generated from Contract/contract.json by Contract/generate.py. Do not edit.

import Foundation

struct WireSessionConfiguration: Codable, Equatable {
    var host: String
    var port: UInt32
    var login: String
    var nick: String
    var status: String
    var reconnect: Bool
    var tuning: WireTuning?
    var picture: Data?
    var forgets: Bool?
}

struct WireTuning: Codable, Equatable {
    var connectTimeout: Double?
    var pingAfter: Double?
    var silenceTimeout: Double?
    var firstRetry: Double?
    var lastRetry: Double?
}

struct WireAttachment: Codable, Equatable {
    var id: String
    var name: String
    var mediaType: String
    var size: UInt64
    var sha256: String
    var preview: Bool
    var width: UInt32?
    var height: UInt32?
}

struct WirePerson: Codable, Equatable {
    var id: UInt32
    var nick: String
    var status: String
    var idle: Bool
    var color: UInt32
    var icon: String?
    var author: String?
}

struct WireChat: Codable, Equatable {
    var id: UInt32
    var name: String
    var joined: Bool
    var joining: Bool
    var gone: Bool
    var problem: String?
    var privateChat: Bool?
    var origin: String?
    var available: Bool?
    var writable: Bool?
    var sharedWith: [String]?
}

struct WireReaction: Codable, Equatable {
    var emoji: String
    var count: UInt32
    var own: Bool
    var nicks: [String]
}

struct WireBoard: Codable, Equatable {
    var path: String
    var readable: Bool
    var writable: Bool
    var origin: String?
    var available: Bool?
    var sharedWith: [String]?
}

struct WireThreadSummary: Codable, Equatable {
    var id: String
    var board: String
    var subject: String
    var nick: String
    var own: Bool
    var replies: UInt32
    var time: Int64
    var lastReplyTime: Int64?
    var lastReply: String?
    var emojis: [String]?
    var author: String?
}

struct WirePost: Codable, Equatable {
    var id: String
    var nick: String
    var text: String
    var own: Bool
    var time: Int64
    var editTime: Int64?
    var icon: String?
    var attachments: [WireAttachment]
    var mention: Bool?
    var author: String?
}

struct WireAbsent: Codable, Equatable {
    var login: String
    var nick: String
}

struct WireRights: Codable, Equatable {
    var owner: String
    var ownerRead: Bool
    var ownerWrite: Bool
    var group: String
    var groupRead: Bool
    var groupWrite: Bool
    var everyoneRead: Bool
    var everyoneWrite: Bool
}

struct WireAccount: Codable, Equatable {
    var name: String
    var isGroup: Bool
    var fullName: String
    var comment: String
    var mainGroup: String
    var groups: [String]
    var color: UInt32
    var created: Int64
    var changed: Int64
    var lastLogin: Int64
    var editedBy: String
    var downloads: UInt32
    var uploads: UInt32
    var downloaded: UInt64
    var uploaded: UInt64
    var privileges: [String]
    var known: [String]
    var limits: [WireLimit]?
}

struct WireLimit: Codable, Equatable {
    var name: String
    var value: UInt32
}

struct WireBan: Codable, Equatable {
    var address: String
    var until: Int64?
}

struct WireLogLine: Codable, Equatable {
    var time: Int64
    var level: UInt32
    var text: String
}

struct WireServerAct: Codable, Equatable {
    var time: Int64
    var kind: String
    var nick: String
    var login: String
    var address: String
    var parameters: [String]
}

struct WireTrackedServer: Codable, Equatable {
    var category: String
    var url: String
    var name: String
    var description: String
    var users: UInt32
    var filesCount: UInt64
    var filesSize: UInt64
    var tracker: Bool
}

struct WireActive: Codable, Equatable {
    var person: WirePerson
    var since: Int64
    var transfer: String?
    var path: String?
    var done: UInt64?
    var total: UInt64?
    var speed: UInt32?
    var position: UInt32?
}

struct WireBoardHit: Codable, Equatable {
    var board: String
    var thread: String
    var post: String?
    var subject: String
    var nick: String
    var time: Int64
    var snippet: String
    var author: String?
}

struct WireFileEntry: Codable, Equatable {
    var path: String
    var name: String
    var kind: String
    var size: UInt64
    var items: UInt32
    var time: Int64?
    var readable: Bool
    var writable: Bool
    var label: UInt32?
    var origin: String?
    var available: Bool?
    var sharedWith: [String]?
}

struct WireTextPlace: Codable, Equatable {
    var start: UInt32
    var length: UInt32
}

struct WireMentionsQuestion: Codable, Equatable {
    var text: String
    var nick: String
    var others: [String]?
}

struct WireMentionsAnswer: Codable, Equatable {
    var places: [WireTextPlace]
}

struct WireCompletionQuestion: Codable, Equatable {
    var text: String
    var cursor: UInt32
    var nicks: [String]
    var asked: Bool
    var chosen: String?
}

struct WireCompletionAnswer: Codable, Equatable {
    var nicks: [String]
    var start: UInt32
    var length: UInt32
    var text: String?
    var cursor: UInt32?
}

struct WireLinkedServer: Codable, Equatable {
    var id: String
    var name: String
    var address: String
    var fingerprint: String
    var postQuantumFingerprint: String
    var state: String
    var shown: Bool
    var offered: UInt32
    var created: Int64
    var sharedBoards: [String]?
    var offeredBoards: [String]?
    var sharedChats: [String]?
    var offeredChats: [String]?
    var sharedFolders: [String]?
    var offeredFolders: [String]?
    var offeredFolderCount: UInt32?
    var branch: String?
}

struct WireServerInvitation: Codable, Equatable {
    var id: String
    var address: String
    var created: Int64
    var expires: Int64
}

struct WireInvitationQuestion: Codable, Equatable {
    var text: String
}

struct WireInvitationAnswer: Codable, Equatable {
    var name: String?
    var address: String?
    var fingerprint: String?
    var postQuantumFingerprint: String?
}

protocol BridgeEvent: Encodable { static var name: String { get } }

struct ConnectionEvent: BridgeEvent, Decodable, Equatable {
    static let name = "connection"
    var state: String
    var address: String
    var reason: String?
    var detail: String?
    var attempt: UInt32
    var delay: Double
}

struct TrustQuestionEvent: BridgeEvent, Decodable, Equatable {
    static let name = "trust.question"
    var question: String
    var address: String
    var canAccept: Bool
    var reason: String
    var recorded: String
    var shown: String
    var recordedPostQuantum: String
    var shownPostQuantum: String
}

struct TrustRecordedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "trust.recorded"
    var address: String
    var fingerprint: String
    var postQuantumFingerprint: String
    var saved: Bool
}

struct ServerEvent: BridgeEvent, Decodable, Equatable {
    static let name = "server"
    var name: String
    var description: String
    var version: String
    var system: String
    var filesCount: UInt64
    var filesSize: UInt64
    var startTime: Int64
    var cipher: String
    var postQuantum: Bool
    var user: UInt32
    var passwordMustChange: Bool
    var banner: Data?
    var protocolVersion: String?
    var ownVersion: String?
    var olderKeys: Bool?
    var fingerprint: String?
    var postQuantumFingerprint: String?
    var reports: Bool?
}

struct PrivilegesEvent: BridgeEvent, Decodable, Equatable {
    static let name = "privileges"
    var names: [String]
}

struct IconEvent: BridgeEvent, Decodable, Equatable {
    static let name = "icon"
    var id: String
    var data: Data
}

struct ChatsEvent: BridgeEvent, Decodable, Equatable {
    static let name = "chats"
    var chats: [WireChat]
}

struct ChatPeopleEvent: BridgeEvent, Decodable, Equatable {
    static let name = "chat.people"
    var chat: UInt32
    var people: [WirePerson]
}

struct ChatPersonEvent: BridgeEvent, Decodable, Equatable {
    static let name = "chat.person"
    var chat: UInt32
    var change: String
    var person: WirePerson
    var formerSelf: Bool
    var by: String?
    var reason: String?
}

struct ChatTopicChangedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "chat.topicChanged"
    var chat: UInt32
    var nick: String
    var text: String
    var time: Int64
    var author: String?
}

struct ChatMessageEvent: BridgeEvent, Decodable, Equatable {
    static let name = "chat.message"
    var chat: UInt32
    var message: String?
    var action: Bool
    var person: WirePerson
    var text: String
    var own: Bool
    var time: Int64
    var attachments: [WireAttachment]
    var mention: Bool?
}

struct ChatTypingChangedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "chat.typingChanged"
    var chat: UInt32
    var user: UInt32
    var nick: String
    var typing: Bool
}

struct ChatInvitationEvent: BridgeEvent, Decodable, Equatable {
    static let name = "chat.invitation"
    var chat: UInt32
    var user: UInt32
    var nick: String
}

struct ChatDeclinedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "chat.declined"
    var chat: UInt32
    var nick: String
}

struct ChatReactionsEvent: BridgeEvent, Decodable, Equatable {
    static let name = "chat.reactions"
    var chat: UInt32
    var message: String
    var reactions: [WireReaction]
}

struct ChatReactionChangedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "chat.reactionChanged"
    var chat: UInt32
    var message: String
    var emoji: String
    var count: UInt32
    var added: Bool
    var nick: String
}

struct AbsentEvent: BridgeEvent, Decodable, Equatable {
    static let name = "absent"
    var people: [WireAbsent]
}

struct BroadcastEvent: BridgeEvent, Decodable, Equatable {
    static let name = "broadcast"
    var person: WirePerson
    var text: String
    var time: Int64
}

struct PersonDetailsEvent: BridgeEvent, Decodable, Equatable {
    static let name = "person.details"
    var user: UInt32
    var nick: String
    var status: String
    var login: String
    var address: String
    var host: String
    var application: String
    var system: String
    var cipher: String
    var loginTime: Int64?
    var idleTime: Int64?
    var author: String?
}

struct ConversationEvent: BridgeEvent, Decodable, Equatable {
    static let name = "conversation"
    var id: String
    var nick: String
    var login: String?
    var user: UInt32?
    var presence: String
}

struct ConversationMessageEvent: BridgeEvent, Decodable, Equatable {
    static let name = "conversation.message"
    var conversation: String
    var message: String
    var nick: String
    var text: String
    var own: Bool
    var time: Int64
    var offline: Bool
    var encrypted: Bool
    var readable: Bool
    var attachments: [WireAttachment]
}

struct BoardsEvent: BridgeEvent, Decodable, Equatable {
    static let name = "boards"
    var boards: [WireBoard]
}

struct BoardChangedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "board.changed"
    var branch: String?
}

struct ThreadsEvent: BridgeEvent, Decodable, Equatable {
    static let name = "threads"
    var board: String
    var threads: [WireThreadSummary]
    var first: Bool
    var last: Bool
    var truncated: Bool
}

struct ThreadChangedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "thread.changed"
    var change: String
    var thread: String
    var board: String?
    var subject: String?
    var nick: String?
    var replies: UInt32?
    var lastReply: String?
    var lastReplyTime: Int64?
    var own: Bool?
    var summary: WireThreadSummary?
    var post: String?
    var text: String?
    var mention: Bool?
    var author: String?
}

struct ThreadPostsEvent: BridgeEvent, Decodable, Equatable {
    static let name = "thread.posts"
    var thread: String
    var posts: [WirePost]
    var first: Bool
    var last: Bool
    var truncated: Bool
}

struct ThreadReactionsEvent: BridgeEvent, Decodable, Equatable {
    static let name = "thread.reactions"
    var thread: String
    var post: String?
    var reactions: [WireReaction]
}

struct ThreadReactionChangedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "thread.reactionChanged"
    var thread: String
    var post: String?
    var emoji: String
    var count: UInt32
    var added: Bool
    var nick: String
}

struct FilesEvent: BridgeEvent, Decodable, Equatable {
    static let name = "files"
    var path: String
    var entries: [WireFileEntry]
    var first: Bool
    var last: Bool
    var truncated: Bool
    var available: UInt64?
}

struct BoardsFoundEvent: BridgeEvent, Decodable, Equatable {
    static let name = "boards.found"
    var text: String
    var hits: [WireBoardHit]
}

struct FilesFoundEvent: BridgeEvent, Decodable, Equatable {
    static let name = "files.found"
    var text: String
    var entries: [WireFileEntry]
    var first: Bool
    var last: Bool
    var truncated: Bool
    var folder: String?
    var limit: String?
}

struct FilesPreviewedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "files.previewed"
    var path: String
    var data: Data
}

struct FilesChangedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "files.changed"
    var path: String
    var deleted: Bool?
}

struct AttachmentShownEvent: BridgeEvent, Decodable, Equatable {
    static let name = "attachment.shown"
    var attachment: String
    var data: Data
}

struct AttachmentSavedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "attachment.saved"
    var attachment: String
    var path: String
}

struct FilesInfoEvent: BridgeEvent, Decodable, Equatable {
    static let name = "files.info"
    var entry: WireFileEntry
    var comment: String
    var created: Int64?
    var owner: String
    var group: String
    var label: UInt32?
    var rights: WireRights?
}

struct BoardRightsEvent: BridgeEvent, Decodable, Equatable {
    static let name = "board.rights"
    var path: String
    var rights: WireRights
}

struct ActivityEvent: BridgeEvent, Decodable, Equatable {
    static let name = "activity"
    var people: [WireActive]
}

struct TrackerServersEvent: BridgeEvent, Decodable, Equatable {
    static let name = "tracker.servers"
    var categories: [String]
    var servers: [WireTrackedServer]
}

struct AccountsEvent: BridgeEvent, Decodable, Equatable {
    static let name = "accounts"
    var users: [WireAccount]
    var groups: [WireAccount]
}

struct AccountsChangedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "accounts.changed"
}

struct AccountEvent: BridgeEvent, Decodable, Equatable {
    static let name = "account"
    var account: WireAccount
}

struct BansEvent: BridgeEvent, Decodable, Equatable {
    static let name = "bans"
    var bans: [WireBan]
}

struct LogEvent: BridgeEvent, Decodable, Equatable {
    static let name = "log"
    var lines: [WireLogLine]
    var first: Bool
}

struct ActsEvent: BridgeEvent, Decodable, Equatable {
    static let name = "acts"
    var acts: [WireServerAct]
    var from: Int64?
    var more: Bool?
    var truncated: Bool?
}

struct ActsFirstEvent: BridgeEvent, Decodable, Equatable {
    static let name = "acts.first"
    var time: Int64?
}

struct ActEvent: BridgeEvent, Decodable, Equatable {
    static let name = "act"
    var act: WireServerAct
}

struct SettingsEvent: BridgeEvent, Decodable, Equatable {
    static let name = "settings"
    var name: String
    var description: String
    var banner: Data?
    var downloads: UInt32
    var uploads: UInt32
    var downloadSpeed: UInt32
    var uploadSpeed: UInt32
    var registers: Bool
    var trackers: [String]
    var isTracker: Bool
    var categories: [String]
}

struct LinksEvent: BridgeEvent, Decodable, Equatable {
    static let name = "links"
    var links: [WireLinkedServer]
    var invitations: [WireServerInvitation]
}

struct LinksChangedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "links.changed"
}

struct LinksInvitedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "links.invited"
    var invitation: WireServerInvitation
    var code: String
    var url: String
}

struct BoardSharesEvent: BridgeEvent, Decodable, Equatable {
    static let name = "board.shares"
    var path: String
    var links: [String]
    var writable: Bool?
}

struct ChatSharesEvent: BridgeEvent, Decodable, Equatable {
    static let name = "chat.shares"
    var chat: UInt32
    var links: [String]
    var writable: Bool?
}

struct FolderSharesEvent: BridgeEvent, Decodable, Equatable {
    static let name = "folder.shares"
    var path: String
    var links: [String]
}

struct TransferEvent: BridgeEvent, Decodable, Equatable {
    static let name = "transfer"
    var transfer: UInt64
    var upload: Bool
    var name: String
    var state: String
    var position: UInt32
    var done: UInt64
    var total: UInt64
    var speed: Double
    var localPath: String
    var remotePath: String
    var reason: String?
    var files: UInt32?
    var filesDone: UInt32?
    var skipped: UInt32?
    var origin: String?
}

struct RequestDoneEvent: BridgeEvent, Decodable, Equatable {
    static let name = "request.done"
    var request: UInt64
}

struct RequestFailedEvent: BridgeEvent, Decodable, Equatable {
    static let name = "request.failed"
    var request: UInt64
    var code: String
    var detail: String
}

struct ConnectionRetryCommand: Codable, Equatable {
}

struct ConnectionDisconnectCommand: Codable, Equatable {
}

struct ConnectionSuspendCommand: Codable, Equatable {
}

struct ConnectionVerifyCommand: Codable, Equatable {
}

struct ConnectionReconnectsCommand: Codable, Equatable {
    var on: Bool
}

struct TrustAnswerCommand: Codable, Equatable {
    var question: String
    var accept: Bool
}

struct TrustForgetCommand: Codable, Equatable {
}

struct IdentitySetCommand: Codable, Equatable {
    var nick: String
    var status: String
}

struct IdentityPictureCommand: Codable, Equatable {
    var data: Data?
}

struct PasswordChangeCommand: Codable, Equatable {
    var password: String
}

struct ChatJoinCommand: Codable, Equatable {
    var chat: UInt32
}

struct ChatLeaveCommand: Codable, Equatable {
    var chat: UInt32
}

struct ChatCreateCommand: Codable, Equatable {
    var name: String?
}

struct ChatDeleteCommand: Codable, Equatable {
    var chat: UInt32
}

struct ChatInviteCommand: Codable, Equatable {
    var chat: UInt32
    var user: UInt32
}

struct ChatAnswerCommand: Codable, Equatable {
    var chat: UInt32
    var user: UInt32
    var accept: Bool
}

struct ChatReactionsCommand: Codable, Equatable {
    var chat: UInt32
    var message: String
}

struct ChatReactCommand: Codable, Equatable {
    var chat: UInt32
    var message: String
    var emoji: String
    var add: Bool
}

struct ChatSayCommand: Codable, Equatable {
    var chat: UInt32
    var text: String
    var files: [String]?
}

struct ChatMeCommand: Codable, Equatable {
    var chat: UInt32
    var text: String
}

struct ChatTopicCommand: Codable, Equatable {
    var chat: UInt32
    var text: String
}

struct ChatTypingCommand: Codable, Equatable {
    var chat: UInt32
    var typing: Bool
}

struct BroadcastSendCommand: Codable, Equatable {
    var text: String
}

struct IdleSetCommand: Codable, Equatable {
}

struct PersonInfoCommand: Codable, Equatable {
    var user: UInt32
}

struct PersonKickCommand: Codable, Equatable {
    var chat: UInt32
    var user: UInt32
    var nick: String
    var reason: String
}

struct PersonDisconnectCommand: Codable, Equatable {
    var user: UInt32
    var nick: String
    var reason: String
}

struct PersonBanCommand: Codable, Equatable {
    var user: UInt32
    var nick: String
    var reason: String
    var until: Int64?
}

struct ReportSendCommand: Codable, Equatable {
    var reason: String
    var nick: String
    var user: UInt32?
    var chat: UInt32?
    var thread: String?
    var post: String?
    var quote: String?
    var comment: String?
    var author: String?
}

struct ConversationOpenCommand: Codable, Equatable {
    var user: UInt32
}

struct ConversationOpenAccountCommand: Codable, Equatable {
    var login: String
    var nick: String
}

struct ConversationFindCommand: Codable, Equatable {
    var conversation: String
}

struct ConversationRestoreCommand: Codable, Equatable {
    var id: String
    var nick: String
    var login: String?
}

struct ConversationSendCommand: Codable, Equatable {
    var conversation: String
    var text: String
    var files: [String]?
}

struct AttachmentShowCommand: Codable, Equatable {
    var attachment: String
    var whole: Bool
}

struct AttachmentSaveCommand: Codable, Equatable {
    var attachment: String
    var name: String
    var folder: String
    var sha256: String
}

struct MessageSavedCommand: Codable, Equatable {
    var message: String
}

struct BoardsOpenCommand: Codable, Equatable {
}

struct BoardThreadsCommand: Codable, Equatable {
    var board: String
}

struct ThreadsAllCommand: Codable, Equatable {
}

struct ThreadOpenCommand: Codable, Equatable {
    var thread: String
}

struct ThreadCreateCommand: Codable, Equatable {
    var board: String
    var subject: String
    var text: String
    var files: [String]?
}

struct ThreadReplyCommand: Codable, Equatable {
    var thread: String
    var subject: String
    var text: String
    var files: [String]?
}

struct ThreadEditCommand: Codable, Equatable {
    var thread: String
    var post: String?
    var subject: String
    var text: String
    var keep: [String]?
    var files: [String]?
}

struct ThreadDeleteCommand: Codable, Equatable {
    var thread: String
    var post: String?
}

struct ThreadReactCommand: Codable, Equatable {
    var thread: String
    var post: String?
    var emoji: String
}

struct ThreadReactionsCommand: Codable, Equatable {
    var thread: String
    var post: String?
}

struct BoardsSearchCommand: Codable, Equatable {
    var text: String
}

struct FilesSearchCommand: Codable, Equatable {
    var text: String
    var folder: String?
}

struct FilesPreviewCommand: Codable, Equatable {
    var path: String
}

struct FilesListCommand: Codable, Equatable {
    var path: String
}

struct FilesWatchCommand: Codable, Equatable {
    var path: String
}

struct FilesWatchAllCommand: Codable, Equatable {
    var paths: [String]
}

struct FilesLinkCommand: Codable, Equatable {
    var path: String
    var to: String
}

struct FilesDetailsCommand: Codable, Equatable {
    var path: String
}

struct FilesCreateFolderCommand: Codable, Equatable {
    var path: String
    var kind: String?
}

struct FilesCommentCommand: Codable, Equatable {
    var path: String
    var text: String
}

struct FilesLabelCommand: Codable, Equatable {
    var path: String
    var label: UInt32
}

struct FilesKindCommand: Codable, Equatable {
    var path: String
    var kind: String
}

struct FilesSetRightsCommand: Codable, Equatable {
    var path: String
    var rights: WireRights
}

struct BoardCreateCommand: Codable, Equatable {
    var path: String
    var rights: WireRights
}

struct BoardRenameCommand: Codable, Equatable {
    var path: String
    var to: String
}

struct BoardMoveCommand: Codable, Equatable {
    var path: String
    var to: String
}

struct BoardDeleteCommand: Codable, Equatable {
    var path: String
}

struct BoardRightsCommand: Codable, Equatable {
    var path: String
}

struct BoardSetRightsCommand: Codable, Equatable {
    var path: String
    var rights: WireRights
}

struct ThreadMoveCommand: Codable, Equatable {
    var thread: String
    var board: String
}

struct TrackerListCommand: Codable, Equatable {
}

struct ActivityReadCommand: Codable, Equatable {
}

struct AccountsListCommand: Codable, Equatable {
}

struct AccountsWatchCommand: Codable, Equatable {
    var on: Bool
}

struct AccountReadCommand: Codable, Equatable {
    var name: String
    var isGroup: Bool
}

struct AccountSaveCommand: Codable, Equatable {
    var account: WireAccount
    var former: String?
    var password: String?
}

struct AccountDeleteCommand: Codable, Equatable {
    var name: String
    var isGroup: Bool
}

struct BansListCommand: Codable, Equatable {
}

struct BanAddCommand: Codable, Equatable {
    var address: String
    var until: Int64?
}

struct BanRemoveCommand: Codable, Equatable {
    var address: String
    var until: Int64?
}

struct LogOpenCommand: Codable, Equatable {
}

struct LogCloseCommand: Codable, Equatable {
}

struct ActsListCommand: Codable, Equatable {
    var count: UInt32
    var from: Int64?
    var days: UInt32?
}

struct ActsFirstCommand: Codable, Equatable {
}

struct ActsWatchCommand: Codable, Equatable {
    var on: Bool
}

struct SettingsReadCommand: Codable, Equatable {
}

struct SettingsSaveCommand: Codable, Equatable {
    var name: String?
    var description: String?
    var banner: Data?
    var downloads: UInt32?
    var uploads: UInt32?
    var downloadSpeed: UInt32?
    var uploadSpeed: UInt32?
    var registers: Bool?
    var trackers: [String]?
    var isTracker: Bool?
    var categories: [String]?
}

struct LinksListCommand: Codable, Equatable {
}

struct LinksInviteCommand: Codable, Equatable {
    var address: String
}

struct LinksCancelCommand: Codable, Equatable {
    var invitation: String
}

struct LinksAcceptCommand: Codable, Equatable {
    var code: String
    var address: String
}

struct LinksShowCommand: Codable, Equatable {
    var link: String
}

struct LinksHideCommand: Codable, Equatable {
    var link: String
}

struct LinksUnlinkCommand: Codable, Equatable {
    var link: String
}

struct BoardSharesCommand: Codable, Equatable {
    var path: String
}

struct BoardShareCommand: Codable, Equatable {
    var path: String
    var links: [String]
    var writable: Bool?
}

struct FolderSharesCommand: Codable, Equatable {
    var path: String
}

struct FolderShareCommand: Codable, Equatable {
    var path: String
    var links: [String]
}

struct ChatSharesCommand: Codable, Equatable {
    var chat: UInt32
}

struct ChatShareCommand: Codable, Equatable {
    var chat: UInt32
    var links: [String]
    var writable: Bool?
}

struct FilesMoveCommand: Codable, Equatable {
    var path: String
    var to: String
}

struct FilesDeleteCommand: Codable, Equatable {
    var path: String
}

struct TransferDownloadCommand: Codable, Equatable {
    var path: String
    var folder: String
    var size: UInt64?
    var whole: Bool?
    var origin: String?
}

struct TransferUploadCommand: Codable, Equatable {
    var file: String
    var folder: String
    var whole: Bool?
}

struct TransferCancelCommand: Codable, Equatable {
    var transfer: UInt64
    var discard: Bool?
}

enum BridgeCommand: Equatable {
    case connectionRetry(ConnectionRetryCommand)
    case connectionDisconnect(ConnectionDisconnectCommand)
    case connectionSuspend(ConnectionSuspendCommand)
    case connectionVerify(ConnectionVerifyCommand)
    case connectionReconnects(ConnectionReconnectsCommand)
    case trustAnswer(TrustAnswerCommand)
    case trustForget(TrustForgetCommand)
    case identitySet(IdentitySetCommand)
    case identityPicture(IdentityPictureCommand)
    case passwordChange(PasswordChangeCommand)
    case chatJoin(ChatJoinCommand)
    case chatLeave(ChatLeaveCommand)
    case chatCreate(ChatCreateCommand)
    case chatDelete(ChatDeleteCommand)
    case chatInvite(ChatInviteCommand)
    case chatAnswer(ChatAnswerCommand)
    case chatReactions(ChatReactionsCommand)
    case chatReact(ChatReactCommand)
    case chatSay(ChatSayCommand)
    case chatMe(ChatMeCommand)
    case chatTopic(ChatTopicCommand)
    case chatTyping(ChatTypingCommand)
    case broadcastSend(BroadcastSendCommand)
    case idleSet(IdleSetCommand)
    case personInfo(PersonInfoCommand)
    case personKick(PersonKickCommand)
    case personDisconnect(PersonDisconnectCommand)
    case personBan(PersonBanCommand)
    case reportSend(ReportSendCommand)
    case conversationOpen(ConversationOpenCommand)
    case conversationOpenAccount(ConversationOpenAccountCommand)
    case conversationFind(ConversationFindCommand)
    case conversationRestore(ConversationRestoreCommand)
    case conversationSend(ConversationSendCommand)
    case attachmentShow(AttachmentShowCommand)
    case attachmentSave(AttachmentSaveCommand)
    case messageSaved(MessageSavedCommand)
    case boardsOpen(BoardsOpenCommand)
    case boardThreads(BoardThreadsCommand)
    case threadsAll(ThreadsAllCommand)
    case threadOpen(ThreadOpenCommand)
    case threadCreate(ThreadCreateCommand)
    case threadReply(ThreadReplyCommand)
    case threadEdit(ThreadEditCommand)
    case threadDelete(ThreadDeleteCommand)
    case threadReact(ThreadReactCommand)
    case threadReactions(ThreadReactionsCommand)
    case boardsSearch(BoardsSearchCommand)
    case filesSearch(FilesSearchCommand)
    case filesPreview(FilesPreviewCommand)
    case filesList(FilesListCommand)
    case filesWatch(FilesWatchCommand)
    case filesWatchAll(FilesWatchAllCommand)
    case filesLink(FilesLinkCommand)
    case filesDetails(FilesDetailsCommand)
    case filesCreateFolder(FilesCreateFolderCommand)
    case filesComment(FilesCommentCommand)
    case filesLabel(FilesLabelCommand)
    case filesKind(FilesKindCommand)
    case filesSetRights(FilesSetRightsCommand)
    case boardCreate(BoardCreateCommand)
    case boardRename(BoardRenameCommand)
    case boardMove(BoardMoveCommand)
    case boardDelete(BoardDeleteCommand)
    case boardRights(BoardRightsCommand)
    case boardSetRights(BoardSetRightsCommand)
    case threadMove(ThreadMoveCommand)
    case trackerList(TrackerListCommand)
    case activityRead(ActivityReadCommand)
    case accountsList(AccountsListCommand)
    case accountsWatch(AccountsWatchCommand)
    case accountRead(AccountReadCommand)
    case accountSave(AccountSaveCommand)
    case accountDelete(AccountDeleteCommand)
    case bansList(BansListCommand)
    case banAdd(BanAddCommand)
    case banRemove(BanRemoveCommand)
    case logOpen(LogOpenCommand)
    case logClose(LogCloseCommand)
    case actsList(ActsListCommand)
    case actsFirst(ActsFirstCommand)
    case actsWatch(ActsWatchCommand)
    case settingsRead(SettingsReadCommand)
    case settingsSave(SettingsSaveCommand)
    case linksList(LinksListCommand)
    case linksInvite(LinksInviteCommand)
    case linksCancel(LinksCancelCommand)
    case linksAccept(LinksAcceptCommand)
    case linksShow(LinksShowCommand)
    case linksHide(LinksHideCommand)
    case linksUnlink(LinksUnlinkCommand)
    case boardShares(BoardSharesCommand)
    case boardShare(BoardShareCommand)
    case folderShares(FolderSharesCommand)
    case folderShare(FolderShareCommand)
    case chatShares(ChatSharesCommand)
    case chatShare(ChatShareCommand)
    case filesMove(FilesMoveCommand)
    case filesDelete(FilesDeleteCommand)
    case transferDownload(TransferDownloadCommand)
    case transferUpload(TransferUploadCommand)
    case transferCancel(TransferCancelCommand)

    /// nil for a name this version does not know.
    init?(name: String, json: Data) throws {
        let decoder = JSONDecoder()
        switch name {
        case "connection.retry": self = .connectionRetry(try decoder.decode(ConnectionRetryCommand.self, from: json))
        case "connection.disconnect": self = .connectionDisconnect(try decoder.decode(ConnectionDisconnectCommand.self, from: json))
        case "connection.suspend": self = .connectionSuspend(try decoder.decode(ConnectionSuspendCommand.self, from: json))
        case "connection.verify": self = .connectionVerify(try decoder.decode(ConnectionVerifyCommand.self, from: json))
        case "connection.reconnects": self = .connectionReconnects(try decoder.decode(ConnectionReconnectsCommand.self, from: json))
        case "trust.answer": self = .trustAnswer(try decoder.decode(TrustAnswerCommand.self, from: json))
        case "trust.forget": self = .trustForget(try decoder.decode(TrustForgetCommand.self, from: json))
        case "identity.set": self = .identitySet(try decoder.decode(IdentitySetCommand.self, from: json))
        case "identity.picture": self = .identityPicture(try decoder.decode(IdentityPictureCommand.self, from: json))
        case "password.change": self = .passwordChange(try decoder.decode(PasswordChangeCommand.self, from: json))
        case "chat.join": self = .chatJoin(try decoder.decode(ChatJoinCommand.self, from: json))
        case "chat.leave": self = .chatLeave(try decoder.decode(ChatLeaveCommand.self, from: json))
        case "chat.create": self = .chatCreate(try decoder.decode(ChatCreateCommand.self, from: json))
        case "chat.delete": self = .chatDelete(try decoder.decode(ChatDeleteCommand.self, from: json))
        case "chat.invite": self = .chatInvite(try decoder.decode(ChatInviteCommand.self, from: json))
        case "chat.answer": self = .chatAnswer(try decoder.decode(ChatAnswerCommand.self, from: json))
        case "chat.reactions": self = .chatReactions(try decoder.decode(ChatReactionsCommand.self, from: json))
        case "chat.react": self = .chatReact(try decoder.decode(ChatReactCommand.self, from: json))
        case "chat.say": self = .chatSay(try decoder.decode(ChatSayCommand.self, from: json))
        case "chat.me": self = .chatMe(try decoder.decode(ChatMeCommand.self, from: json))
        case "chat.topic": self = .chatTopic(try decoder.decode(ChatTopicCommand.self, from: json))
        case "chat.typing": self = .chatTyping(try decoder.decode(ChatTypingCommand.self, from: json))
        case "broadcast.send": self = .broadcastSend(try decoder.decode(BroadcastSendCommand.self, from: json))
        case "idle.set": self = .idleSet(try decoder.decode(IdleSetCommand.self, from: json))
        case "person.info": self = .personInfo(try decoder.decode(PersonInfoCommand.self, from: json))
        case "person.kick": self = .personKick(try decoder.decode(PersonKickCommand.self, from: json))
        case "person.disconnect": self = .personDisconnect(try decoder.decode(PersonDisconnectCommand.self, from: json))
        case "person.ban": self = .personBan(try decoder.decode(PersonBanCommand.self, from: json))
        case "report.send": self = .reportSend(try decoder.decode(ReportSendCommand.self, from: json))
        case "conversation.open": self = .conversationOpen(try decoder.decode(ConversationOpenCommand.self, from: json))
        case "conversation.openAccount": self = .conversationOpenAccount(try decoder.decode(ConversationOpenAccountCommand.self, from: json))
        case "conversation.find": self = .conversationFind(try decoder.decode(ConversationFindCommand.self, from: json))
        case "conversation.restore": self = .conversationRestore(try decoder.decode(ConversationRestoreCommand.self, from: json))
        case "conversation.send": self = .conversationSend(try decoder.decode(ConversationSendCommand.self, from: json))
        case "attachment.show": self = .attachmentShow(try decoder.decode(AttachmentShowCommand.self, from: json))
        case "attachment.save": self = .attachmentSave(try decoder.decode(AttachmentSaveCommand.self, from: json))
        case "message.saved": self = .messageSaved(try decoder.decode(MessageSavedCommand.self, from: json))
        case "boards.open": self = .boardsOpen(try decoder.decode(BoardsOpenCommand.self, from: json))
        case "board.threads": self = .boardThreads(try decoder.decode(BoardThreadsCommand.self, from: json))
        case "threads.all": self = .threadsAll(try decoder.decode(ThreadsAllCommand.self, from: json))
        case "thread.open": self = .threadOpen(try decoder.decode(ThreadOpenCommand.self, from: json))
        case "thread.create": self = .threadCreate(try decoder.decode(ThreadCreateCommand.self, from: json))
        case "thread.reply": self = .threadReply(try decoder.decode(ThreadReplyCommand.self, from: json))
        case "thread.edit": self = .threadEdit(try decoder.decode(ThreadEditCommand.self, from: json))
        case "thread.delete": self = .threadDelete(try decoder.decode(ThreadDeleteCommand.self, from: json))
        case "thread.react": self = .threadReact(try decoder.decode(ThreadReactCommand.self, from: json))
        case "thread.reactions": self = .threadReactions(try decoder.decode(ThreadReactionsCommand.self, from: json))
        case "boards.search": self = .boardsSearch(try decoder.decode(BoardsSearchCommand.self, from: json))
        case "files.search": self = .filesSearch(try decoder.decode(FilesSearchCommand.self, from: json))
        case "files.preview": self = .filesPreview(try decoder.decode(FilesPreviewCommand.self, from: json))
        case "files.list": self = .filesList(try decoder.decode(FilesListCommand.self, from: json))
        case "files.watch": self = .filesWatch(try decoder.decode(FilesWatchCommand.self, from: json))
        case "files.watchAll": self = .filesWatchAll(try decoder.decode(FilesWatchAllCommand.self, from: json))
        case "files.link": self = .filesLink(try decoder.decode(FilesLinkCommand.self, from: json))
        case "files.details": self = .filesDetails(try decoder.decode(FilesDetailsCommand.self, from: json))
        case "files.createFolder": self = .filesCreateFolder(try decoder.decode(FilesCreateFolderCommand.self, from: json))
        case "files.comment": self = .filesComment(try decoder.decode(FilesCommentCommand.self, from: json))
        case "files.label": self = .filesLabel(try decoder.decode(FilesLabelCommand.self, from: json))
        case "files.kind": self = .filesKind(try decoder.decode(FilesKindCommand.self, from: json))
        case "files.setRights": self = .filesSetRights(try decoder.decode(FilesSetRightsCommand.self, from: json))
        case "board.create": self = .boardCreate(try decoder.decode(BoardCreateCommand.self, from: json))
        case "board.rename": self = .boardRename(try decoder.decode(BoardRenameCommand.self, from: json))
        case "board.move": self = .boardMove(try decoder.decode(BoardMoveCommand.self, from: json))
        case "board.delete": self = .boardDelete(try decoder.decode(BoardDeleteCommand.self, from: json))
        case "board.rights": self = .boardRights(try decoder.decode(BoardRightsCommand.self, from: json))
        case "board.setRights": self = .boardSetRights(try decoder.decode(BoardSetRightsCommand.self, from: json))
        case "thread.move": self = .threadMove(try decoder.decode(ThreadMoveCommand.self, from: json))
        case "tracker.list": self = .trackerList(try decoder.decode(TrackerListCommand.self, from: json))
        case "activity.read": self = .activityRead(try decoder.decode(ActivityReadCommand.self, from: json))
        case "accounts.list": self = .accountsList(try decoder.decode(AccountsListCommand.self, from: json))
        case "accounts.watch": self = .accountsWatch(try decoder.decode(AccountsWatchCommand.self, from: json))
        case "account.read": self = .accountRead(try decoder.decode(AccountReadCommand.self, from: json))
        case "account.save": self = .accountSave(try decoder.decode(AccountSaveCommand.self, from: json))
        case "account.delete": self = .accountDelete(try decoder.decode(AccountDeleteCommand.self, from: json))
        case "bans.list": self = .bansList(try decoder.decode(BansListCommand.self, from: json))
        case "ban.add": self = .banAdd(try decoder.decode(BanAddCommand.self, from: json))
        case "ban.remove": self = .banRemove(try decoder.decode(BanRemoveCommand.self, from: json))
        case "log.open": self = .logOpen(try decoder.decode(LogOpenCommand.self, from: json))
        case "log.close": self = .logClose(try decoder.decode(LogCloseCommand.self, from: json))
        case "acts.list": self = .actsList(try decoder.decode(ActsListCommand.self, from: json))
        case "acts.first": self = .actsFirst(try decoder.decode(ActsFirstCommand.self, from: json))
        case "acts.watch": self = .actsWatch(try decoder.decode(ActsWatchCommand.self, from: json))
        case "settings.read": self = .settingsRead(try decoder.decode(SettingsReadCommand.self, from: json))
        case "settings.save": self = .settingsSave(try decoder.decode(SettingsSaveCommand.self, from: json))
        case "links.list": self = .linksList(try decoder.decode(LinksListCommand.self, from: json))
        case "links.invite": self = .linksInvite(try decoder.decode(LinksInviteCommand.self, from: json))
        case "links.cancel": self = .linksCancel(try decoder.decode(LinksCancelCommand.self, from: json))
        case "links.accept": self = .linksAccept(try decoder.decode(LinksAcceptCommand.self, from: json))
        case "links.show": self = .linksShow(try decoder.decode(LinksShowCommand.self, from: json))
        case "links.hide": self = .linksHide(try decoder.decode(LinksHideCommand.self, from: json))
        case "links.unlink": self = .linksUnlink(try decoder.decode(LinksUnlinkCommand.self, from: json))
        case "board.shares": self = .boardShares(try decoder.decode(BoardSharesCommand.self, from: json))
        case "board.share": self = .boardShare(try decoder.decode(BoardShareCommand.self, from: json))
        case "folder.shares": self = .folderShares(try decoder.decode(FolderSharesCommand.self, from: json))
        case "folder.share": self = .folderShare(try decoder.decode(FolderShareCommand.self, from: json))
        case "chat.shares": self = .chatShares(try decoder.decode(ChatSharesCommand.self, from: json))
        case "chat.share": self = .chatShare(try decoder.decode(ChatShareCommand.self, from: json))
        case "files.move": self = .filesMove(try decoder.decode(FilesMoveCommand.self, from: json))
        case "files.delete": self = .filesDelete(try decoder.decode(FilesDeleteCommand.self, from: json))
        case "transfer.download": self = .transferDownload(try decoder.decode(TransferDownloadCommand.self, from: json))
        case "transfer.upload": self = .transferUpload(try decoder.decode(TransferUploadCommand.self, from: json))
        case "transfer.cancel": self = .transferCancel(try decoder.decode(TransferCancelCommand.self, from: json))
        default: return nil
        }
    }
}

/// What is asked with wired_ask, and answered at once.
enum BridgeQuestion {
    case mentionsFind(WireMentionsQuestion)
    case mentionsComplete(WireCompletionQuestion)
    case invitationRead(WireInvitationQuestion)

    /// nil for a name this version does not know.
    init?(name: String, json: Data) throws {
        let decoder = JSONDecoder()
        switch name {
        case "mentions.find": self = .mentionsFind(try decoder.decode(WireMentionsQuestion.self, from: json))
        case "mentions.complete": self = .mentionsComplete(try decoder.decode(WireCompletionQuestion.self, from: json))
        case "invitation.read": self = .invitationRead(try decoder.decode(WireInvitationQuestion.self, from: json))
        default: return nil
        }
    }
}
