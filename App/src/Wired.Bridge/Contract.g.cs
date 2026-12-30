// Generated from Contract/contract.json by Contract/generate.py. Do not edit.
#nullable enable

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wired.Bridge;

public sealed record SessionConfiguration(string Host, uint Port, string Login, string Nick, string Status, bool Reconnect, Tuning? Tuning = null, byte[]? Picture = null, bool? Forgets = null);

public sealed record Tuning(double? ConnectTimeout = null, double? PingAfter = null, double? SilenceTimeout = null, double? FirstRetry = null, double? LastRetry = null);

public sealed record Attachment(string Id, string Name, string MediaType, ulong Size, string Sha256, bool Preview, uint? Width = null, uint? Height = null);

public sealed record Person(uint Id, string Nick, string Status, bool Idle, uint Color, string? Icon = null, string? Author = null);

public sealed record Chat(uint Id, string Name, bool Joined, bool Joining, bool Gone, string? Problem = null, bool? PrivateChat = null, string? Origin = null, bool? Available = null, bool? Writable = null, IReadOnlyList<string>? SharedWith = null);

public sealed record Reaction(string Emoji, uint Count, bool Own, IReadOnlyList<string> Nicks);

public sealed record Board(string Path, bool Readable, bool Writable, string? Origin = null, bool? Available = null, IReadOnlyList<string>? SharedWith = null);

public sealed record ThreadSummary(string Id, string Board, string Subject, string Nick, bool Own, uint Replies, long Time, long? LastReplyTime = null, string? LastReply = null, IReadOnlyList<string>? Emojis = null, string? Author = null);

public sealed record Post(string Id, string Nick, string Text, bool Own, long Time, IReadOnlyList<Attachment> Attachments, long? EditTime = null, string? Icon = null, bool? Mention = null, string? Author = null);

public sealed record Absent(string Login, string Nick);

public sealed record Rights(string Owner, bool OwnerRead, bool OwnerWrite, string Group, bool GroupRead, bool GroupWrite, bool EveryoneRead, bool EveryoneWrite);

public sealed record Account(string Name, bool IsGroup, string FullName, string Comment, string MainGroup, IReadOnlyList<string> Groups, uint Color, long Created, long Changed, long LastLogin, string EditedBy, uint Downloads, uint Uploads, ulong Downloaded, ulong Uploaded, IReadOnlyList<string> Privileges, IReadOnlyList<string> Known, IReadOnlyList<Limit>? Limits = null);

public sealed record Limit(string Name, uint Value);

public sealed record Ban(string Address, long? Until = null);

public sealed record LogLine(long Time, uint Level, string Text);

public sealed record ServerAct(long Time, string Kind, string Nick, string Login, string Address, IReadOnlyList<string> Parameters);

public sealed record TrackedServer(string Category, string Url, string Name, string Description, uint Users, ulong FilesCount, ulong FilesSize, bool Tracker);

public sealed record Active(Person Person, long Since, string? Transfer = null, string? Path = null, ulong? Done = null, ulong? Total = null, uint? Speed = null, uint? Position = null);

public sealed record BoardHit(string Board, string Thread, string Subject, string Nick, long Time, string Snippet, string? Post = null, string? Author = null);

public sealed record FileEntry(string Path, string Name, string Kind, ulong Size, uint Items, bool Readable, bool Writable, long? Time = null, uint? Label = null, string? Origin = null, bool? Available = null, IReadOnlyList<string>? SharedWith = null);

public sealed record TextPlace(uint Start, uint Length);

public sealed record MentionsQuestion(string Text, string Nick, IReadOnlyList<string>? Others = null);

public sealed record MentionsAnswer(IReadOnlyList<TextPlace> Places);

public sealed record CompletionQuestion(string Text, uint Cursor, IReadOnlyList<string> Nicks, bool Asked, string? Chosen = null);

public sealed record CompletionAnswer(IReadOnlyList<string> Nicks, uint Start, uint Length, string? Text = null, uint? Cursor = null);

public sealed record LinkedServer(string Id, string Name, string Address, string Fingerprint, string PostQuantumFingerprint, string State, bool Shown, uint Offered, long Created, IReadOnlyList<string>? SharedBoards = null, IReadOnlyList<string>? OfferedBoards = null, IReadOnlyList<string>? SharedChats = null, IReadOnlyList<string>? OfferedChats = null, IReadOnlyList<string>? SharedFolders = null, IReadOnlyList<string>? OfferedFolders = null, uint? OfferedFolderCount = null, string? Branch = null);

public sealed record ServerInvitation(string Id, string Address, long Created, long Expires);

public sealed record InvitationQuestion(string Text);

public sealed record InvitationAnswer(string? Name = null, string? Address = null, string? Fingerprint = null, string? PostQuantumFingerprint = null);

/// <summary>Something the bridge tells. Session is 0 for what concerns none.</summary>
public abstract record BridgeEvent { [JsonIgnore] public ulong Session { get; init; } }

public sealed record ConnectionEvent(string State, string Address, uint Attempt, double Delay, string? Reason = null, string? Detail = null) : BridgeEvent;

public sealed record TrustQuestionEvent(string Question, string Address, bool CanAccept, string Reason, string Recorded, string Shown, string RecordedPostQuantum, string ShownPostQuantum) : BridgeEvent;

public sealed record TrustRecordedEvent(string Address, string Fingerprint, string PostQuantumFingerprint, bool Saved) : BridgeEvent;

public sealed record ServerEvent(string Name, string Description, string Version, string System, ulong FilesCount, ulong FilesSize, long StartTime, string Cipher, bool PostQuantum, uint User, bool PasswordMustChange, byte[]? Banner = null, string? ProtocolVersion = null, string? OwnVersion = null, bool? OlderKeys = null, string? Fingerprint = null, string? PostQuantumFingerprint = null, bool? Reports = null) : BridgeEvent;

public sealed record PrivilegesEvent(IReadOnlyList<string> Names) : BridgeEvent;

public sealed record IconEvent(string Id, byte[] Data) : BridgeEvent;

public sealed record ChatsEvent(IReadOnlyList<Chat> Chats) : BridgeEvent;

public sealed record ChatPeopleEvent(uint Chat, IReadOnlyList<Person> People) : BridgeEvent;

public sealed record ChatPersonEvent(uint Chat, string Change, Person Person, bool FormerSelf, string? By = null, string? Reason = null) : BridgeEvent;

public sealed record ChatTopicChangedEvent(uint Chat, string Nick, string Text, long Time, string? Author = null) : BridgeEvent;

public sealed record ChatMessageEvent(uint Chat, bool Action, Person Person, string Text, bool Own, long Time, IReadOnlyList<Attachment> Attachments, string? Message = null, bool? Mention = null) : BridgeEvent;

public sealed record ChatTypingChangedEvent(uint Chat, uint User, string Nick, bool Typing) : BridgeEvent;

public sealed record ChatInvitationEvent(uint Chat, uint User, string Nick) : BridgeEvent;

public sealed record ChatDeclinedEvent(uint Chat, string Nick) : BridgeEvent;

public sealed record ChatReactionsEvent(uint Chat, string Message, IReadOnlyList<Reaction> Reactions) : BridgeEvent;

public sealed record ChatReactionChangedEvent(uint Chat, string Message, string Emoji, uint Count, bool Added, string Nick) : BridgeEvent;

public sealed record AbsentEvent(IReadOnlyList<Absent> People) : BridgeEvent;

public sealed record BroadcastEvent(Person Person, string Text, long Time) : BridgeEvent;

public sealed record PersonDetailsEvent(uint User, string Nick, string Status, string Login, string Address, string Host, string Application, string System, string Cipher, long? LoginTime = null, long? IdleTime = null, string? Author = null) : BridgeEvent;

public sealed record ConversationEvent(string Id, string Nick, string Presence, string? Login = null, uint? User = null) : BridgeEvent;

public sealed record ConversationMessageEvent(string Conversation, string Message, string Nick, string Text, bool Own, long Time, bool Offline, bool Encrypted, bool Readable, IReadOnlyList<Attachment> Attachments) : BridgeEvent;

public sealed record BoardsEvent(IReadOnlyList<Board> Boards) : BridgeEvent;

public sealed record BoardChangedEvent(string? Branch = null) : BridgeEvent;

public sealed record ThreadsEvent(string Board, IReadOnlyList<ThreadSummary> Threads, bool First, bool Last, bool Truncated) : BridgeEvent;

public sealed record ThreadChangedEvent(string Change, string Thread, string? Board = null, string? Subject = null, string? Nick = null, uint? Replies = null, string? LastReply = null, long? LastReplyTime = null, bool? Own = null, ThreadSummary? Summary = null, string? Post = null, string? Text = null, bool? Mention = null, string? Author = null) : BridgeEvent;

public sealed record ThreadPostsEvent(string Thread, IReadOnlyList<Post> Posts, bool First, bool Last, bool Truncated) : BridgeEvent;

public sealed record ThreadReactionsEvent(string Thread, IReadOnlyList<Reaction> Reactions, string? Post = null) : BridgeEvent;

public sealed record ThreadReactionChangedEvent(string Thread, string Emoji, uint Count, bool Added, string Nick, string? Post = null) : BridgeEvent;

public sealed record FilesEvent(string Path, IReadOnlyList<FileEntry> Entries, bool First, bool Last, bool Truncated, ulong? Available = null) : BridgeEvent;

public sealed record BoardsFoundEvent(string Text, IReadOnlyList<BoardHit> Hits) : BridgeEvent;

public sealed record FilesFoundEvent(string Text, IReadOnlyList<FileEntry> Entries, bool First, bool Last, bool Truncated, string? Folder = null, string? Limit = null) : BridgeEvent;

public sealed record FilesPreviewedEvent(string Path, byte[] Data) : BridgeEvent;

public sealed record FilesChangedEvent(string Path, bool? Deleted = null) : BridgeEvent;

public sealed record AttachmentShownEvent(string Attachment, byte[] Data) : BridgeEvent;

public sealed record AttachmentSavedEvent(string Attachment, string Path) : BridgeEvent;

public sealed record FilesInfoEvent(FileEntry Entry, string Comment, string Owner, string Group, long? Created = null, uint? Label = null, Rights? Rights = null) : BridgeEvent;

public sealed record BoardRightsEvent(string Path, Rights Rights) : BridgeEvent;

public sealed record ActivityEvent(IReadOnlyList<Active> People) : BridgeEvent;

public sealed record TrackerServersEvent(IReadOnlyList<string> Categories, IReadOnlyList<TrackedServer> Servers) : BridgeEvent;

public sealed record AccountsEvent(IReadOnlyList<Account> Users, IReadOnlyList<Account> Groups) : BridgeEvent;

public sealed record AccountsChangedEvent() : BridgeEvent;

public sealed record AccountEvent(Account Account) : BridgeEvent;

public sealed record BansEvent(IReadOnlyList<Ban> Bans) : BridgeEvent;

public sealed record LogEvent(IReadOnlyList<LogLine> Lines, bool First) : BridgeEvent;

public sealed record ActsEvent(IReadOnlyList<ServerAct> Acts, long? From = null, bool? More = null, bool? Truncated = null) : BridgeEvent;

public sealed record ActsFirstEvent(long? Time = null) : BridgeEvent;

public sealed record ActEvent(ServerAct Act) : BridgeEvent;

public sealed record SettingsEvent(string Name, string Description, uint Downloads, uint Uploads, uint DownloadSpeed, uint UploadSpeed, bool Registers, IReadOnlyList<string> Trackers, bool IsTracker, IReadOnlyList<string> Categories, byte[]? Banner = null) : BridgeEvent;

public sealed record LinksEvent(IReadOnlyList<LinkedServer> Links, IReadOnlyList<ServerInvitation> Invitations) : BridgeEvent;

public sealed record LinksChangedEvent() : BridgeEvent;

public sealed record LinksInvitedEvent(ServerInvitation Invitation, string Code, string Url) : BridgeEvent;

public sealed record BoardSharesEvent(string Path, IReadOnlyList<string> Links, bool? Writable = null) : BridgeEvent;

public sealed record ChatSharesEvent(uint Chat, IReadOnlyList<string> Links, bool? Writable = null) : BridgeEvent;

public sealed record FolderSharesEvent(string Path, IReadOnlyList<string> Links) : BridgeEvent;

public sealed record TransferEvent(ulong Transfer, bool Upload, string Name, string State, uint Position, ulong Done, ulong Total, double Speed, string LocalPath, string RemotePath, string? Reason = null, uint? Files = null, uint? FilesDone = null, uint? Skipped = null, string? Origin = null) : BridgeEvent;

public sealed record RequestDoneEvent(ulong Request) : BridgeEvent;

public sealed record RequestFailedEvent(ulong Request, string Code, string Detail) : BridgeEvent;

/// <summary>Something asked of a session.</summary>
public abstract record BridgeCommand { [JsonIgnore] public abstract string CommandName { get; } }

public sealed record ConnectionRetryCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "connection.retry"; }

public sealed record ConnectionDisconnectCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "connection.disconnect"; }

public sealed record ConnectionSuspendCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "connection.suspend"; }

public sealed record ConnectionVerifyCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "connection.verify"; }

public sealed record ConnectionReconnectsCommand(bool On) : BridgeCommand { [JsonIgnore] public override string CommandName => "connection.reconnects"; }

public sealed record TrustAnswerCommand(string Question, bool Accept) : BridgeCommand { [JsonIgnore] public override string CommandName => "trust.answer"; }

public sealed record TrustForgetCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "trust.forget"; }

public sealed record IdentitySetCommand(string Nick, string Status) : BridgeCommand { [JsonIgnore] public override string CommandName => "identity.set"; }

public sealed record IdentityPictureCommand(byte[]? Data = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "identity.picture"; }

public sealed record PasswordChangeCommand(string Password) : BridgeCommand { [JsonIgnore] public override string CommandName => "password.change"; }

public sealed record ChatJoinCommand(uint Chat) : BridgeCommand { [JsonIgnore] public override string CommandName => "chat.join"; }

public sealed record ChatLeaveCommand(uint Chat) : BridgeCommand { [JsonIgnore] public override string CommandName => "chat.leave"; }

public sealed record ChatCreateCommand(string? Name = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "chat.create"; }

public sealed record ChatDeleteCommand(uint Chat) : BridgeCommand { [JsonIgnore] public override string CommandName => "chat.delete"; }

public sealed record ChatInviteCommand(uint Chat, uint User) : BridgeCommand { [JsonIgnore] public override string CommandName => "chat.invite"; }

public sealed record ChatAnswerCommand(uint Chat, uint User, bool Accept) : BridgeCommand { [JsonIgnore] public override string CommandName => "chat.answer"; }

public sealed record ChatReactionsCommand(uint Chat, string Message) : BridgeCommand { [JsonIgnore] public override string CommandName => "chat.reactions"; }

public sealed record ChatReactCommand(uint Chat, string Message, string Emoji, bool Add) : BridgeCommand { [JsonIgnore] public override string CommandName => "chat.react"; }

public sealed record ChatSayCommand(uint Chat, string Text, IReadOnlyList<string>? Files = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "chat.say"; }

public sealed record ChatMeCommand(uint Chat, string Text) : BridgeCommand { [JsonIgnore] public override string CommandName => "chat.me"; }

public sealed record ChatTopicCommand(uint Chat, string Text) : BridgeCommand { [JsonIgnore] public override string CommandName => "chat.topic"; }

public sealed record ChatTypingCommand(uint Chat, bool Typing) : BridgeCommand { [JsonIgnore] public override string CommandName => "chat.typing"; }

public sealed record BroadcastSendCommand(string Text) : BridgeCommand { [JsonIgnore] public override string CommandName => "broadcast.send"; }

public sealed record IdleSetCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "idle.set"; }

public sealed record PersonInfoCommand(uint User) : BridgeCommand { [JsonIgnore] public override string CommandName => "person.info"; }

public sealed record PersonKickCommand(uint Chat, uint User, string Nick, string Reason) : BridgeCommand { [JsonIgnore] public override string CommandName => "person.kick"; }

public sealed record PersonDisconnectCommand(uint User, string Nick, string Reason) : BridgeCommand { [JsonIgnore] public override string CommandName => "person.disconnect"; }

public sealed record PersonBanCommand(uint User, string Nick, string Reason, long? Until = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "person.ban"; }

public sealed record ReportSendCommand(string Reason, string Nick, uint? User = null, uint? Chat = null, string? Thread = null, string? Post = null, string? Quote = null, string? Comment = null, string? Author = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "report.send"; }

public sealed record ConversationOpenCommand(uint User) : BridgeCommand { [JsonIgnore] public override string CommandName => "conversation.open"; }

public sealed record ConversationOpenAccountCommand(string Login, string Nick) : BridgeCommand { [JsonIgnore] public override string CommandName => "conversation.openAccount"; }

public sealed record ConversationFindCommand(string Conversation) : BridgeCommand { [JsonIgnore] public override string CommandName => "conversation.find"; }

public sealed record ConversationRestoreCommand(string Id, string Nick, string? Login = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "conversation.restore"; }

public sealed record ConversationSendCommand(string Conversation, string Text, IReadOnlyList<string>? Files = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "conversation.send"; }

public sealed record AttachmentShowCommand(string Attachment, bool Whole) : BridgeCommand { [JsonIgnore] public override string CommandName => "attachment.show"; }

public sealed record AttachmentSaveCommand(string Attachment, string Name, string Folder, string Sha256) : BridgeCommand { [JsonIgnore] public override string CommandName => "attachment.save"; }

public sealed record MessageSavedCommand(string Message) : BridgeCommand { [JsonIgnore] public override string CommandName => "message.saved"; }

public sealed record BoardsOpenCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "boards.open"; }

public sealed record BoardThreadsCommand(string Board) : BridgeCommand { [JsonIgnore] public override string CommandName => "board.threads"; }

public sealed record ThreadsAllCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "threads.all"; }

public sealed record ThreadOpenCommand(string Thread) : BridgeCommand { [JsonIgnore] public override string CommandName => "thread.open"; }

public sealed record ThreadCreateCommand(string Board, string Subject, string Text, IReadOnlyList<string>? Files = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "thread.create"; }

public sealed record ThreadReplyCommand(string Thread, string Subject, string Text, IReadOnlyList<string>? Files = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "thread.reply"; }

public sealed record ThreadEditCommand(string Thread, string Subject, string Text, string? Post = null, IReadOnlyList<string>? Keep = null, IReadOnlyList<string>? Files = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "thread.edit"; }

public sealed record ThreadDeleteCommand(string Thread, string? Post = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "thread.delete"; }

public sealed record ThreadReactCommand(string Thread, string Emoji, string? Post = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "thread.react"; }

public sealed record ThreadReactionsCommand(string Thread, string? Post = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "thread.reactions"; }

public sealed record BoardsSearchCommand(string Text) : BridgeCommand { [JsonIgnore] public override string CommandName => "boards.search"; }

public sealed record FilesSearchCommand(string Text, string? Folder = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "files.search"; }

public sealed record FilesPreviewCommand(string Path) : BridgeCommand { [JsonIgnore] public override string CommandName => "files.preview"; }

public sealed record FilesListCommand(string Path) : BridgeCommand { [JsonIgnore] public override string CommandName => "files.list"; }

public sealed record FilesWatchCommand(string Path) : BridgeCommand { [JsonIgnore] public override string CommandName => "files.watch"; }

public sealed record FilesWatchAllCommand(IReadOnlyList<string> Paths) : BridgeCommand { [JsonIgnore] public override string CommandName => "files.watchAll"; }

public sealed record FilesLinkCommand(string Path, string To) : BridgeCommand { [JsonIgnore] public override string CommandName => "files.link"; }

public sealed record FilesDetailsCommand(string Path) : BridgeCommand { [JsonIgnore] public override string CommandName => "files.details"; }

public sealed record FilesCreateFolderCommand(string Path, string? Kind = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "files.createFolder"; }

public sealed record FilesCommentCommand(string Path, string Text) : BridgeCommand { [JsonIgnore] public override string CommandName => "files.comment"; }

public sealed record FilesLabelCommand(string Path, uint Label) : BridgeCommand { [JsonIgnore] public override string CommandName => "files.label"; }

public sealed record FilesKindCommand(string Path, string Kind) : BridgeCommand { [JsonIgnore] public override string CommandName => "files.kind"; }

public sealed record FilesSetRightsCommand(string Path, Rights Rights) : BridgeCommand { [JsonIgnore] public override string CommandName => "files.setRights"; }

public sealed record BoardCreateCommand(string Path, Rights Rights) : BridgeCommand { [JsonIgnore] public override string CommandName => "board.create"; }

public sealed record BoardRenameCommand(string Path, string To) : BridgeCommand { [JsonIgnore] public override string CommandName => "board.rename"; }

public sealed record BoardMoveCommand(string Path, string To) : BridgeCommand { [JsonIgnore] public override string CommandName => "board.move"; }

public sealed record BoardDeleteCommand(string Path) : BridgeCommand { [JsonIgnore] public override string CommandName => "board.delete"; }

public sealed record BoardRightsCommand(string Path) : BridgeCommand { [JsonIgnore] public override string CommandName => "board.rights"; }

public sealed record BoardSetRightsCommand(string Path, Rights Rights) : BridgeCommand { [JsonIgnore] public override string CommandName => "board.setRights"; }

public sealed record ThreadMoveCommand(string Thread, string Board) : BridgeCommand { [JsonIgnore] public override string CommandName => "thread.move"; }

public sealed record TrackerListCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "tracker.list"; }

public sealed record ActivityReadCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "activity.read"; }

public sealed record AccountsListCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "accounts.list"; }

public sealed record AccountsWatchCommand(bool On) : BridgeCommand { [JsonIgnore] public override string CommandName => "accounts.watch"; }

public sealed record AccountReadCommand(string Name, bool IsGroup) : BridgeCommand { [JsonIgnore] public override string CommandName => "account.read"; }

public sealed record AccountSaveCommand(Account Account, string? Former = null, string? Password = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "account.save"; }

public sealed record AccountDeleteCommand(string Name, bool IsGroup) : BridgeCommand { [JsonIgnore] public override string CommandName => "account.delete"; }

public sealed record BansListCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "bans.list"; }

public sealed record BanAddCommand(string Address, long? Until = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "ban.add"; }

public sealed record BanRemoveCommand(string Address, long? Until = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "ban.remove"; }

public sealed record LogOpenCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "log.open"; }

public sealed record LogCloseCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "log.close"; }

public sealed record ActsListCommand(uint Count, long? From = null, uint? Days = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "acts.list"; }

public sealed record ActsFirstCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "acts.first"; }

public sealed record ActsWatchCommand(bool On) : BridgeCommand { [JsonIgnore] public override string CommandName => "acts.watch"; }

public sealed record SettingsReadCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "settings.read"; }

public sealed record SettingsSaveCommand(string? Name = null, string? Description = null, byte[]? Banner = null, uint? Downloads = null, uint? Uploads = null, uint? DownloadSpeed = null, uint? UploadSpeed = null, bool? Registers = null, IReadOnlyList<string>? Trackers = null, bool? IsTracker = null, IReadOnlyList<string>? Categories = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "settings.save"; }

public sealed record LinksListCommand() : BridgeCommand { [JsonIgnore] public override string CommandName => "links.list"; }

public sealed record LinksInviteCommand(string Address) : BridgeCommand { [JsonIgnore] public override string CommandName => "links.invite"; }

public sealed record LinksCancelCommand(string Invitation) : BridgeCommand { [JsonIgnore] public override string CommandName => "links.cancel"; }

public sealed record LinksAcceptCommand(string Code, string Address) : BridgeCommand { [JsonIgnore] public override string CommandName => "links.accept"; }

public sealed record LinksShowCommand(string Link) : BridgeCommand { [JsonIgnore] public override string CommandName => "links.show"; }

public sealed record LinksHideCommand(string Link) : BridgeCommand { [JsonIgnore] public override string CommandName => "links.hide"; }

public sealed record LinksUnlinkCommand(string Link) : BridgeCommand { [JsonIgnore] public override string CommandName => "links.unlink"; }

public sealed record BoardSharesCommand(string Path) : BridgeCommand { [JsonIgnore] public override string CommandName => "board.shares"; }

public sealed record BoardShareCommand(string Path, IReadOnlyList<string> Links, bool? Writable = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "board.share"; }

public sealed record FolderSharesCommand(string Path) : BridgeCommand { [JsonIgnore] public override string CommandName => "folder.shares"; }

public sealed record FolderShareCommand(string Path, IReadOnlyList<string> Links) : BridgeCommand { [JsonIgnore] public override string CommandName => "folder.share"; }

public sealed record ChatSharesCommand(uint Chat) : BridgeCommand { [JsonIgnore] public override string CommandName => "chat.shares"; }

public sealed record ChatShareCommand(uint Chat, IReadOnlyList<string> Links, bool? Writable = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "chat.share"; }

public sealed record FilesMoveCommand(string Path, string To) : BridgeCommand { [JsonIgnore] public override string CommandName => "files.move"; }

public sealed record FilesDeleteCommand(string Path) : BridgeCommand { [JsonIgnore] public override string CommandName => "files.delete"; }

public sealed record TransferDownloadCommand(string Path, string Folder, ulong? Size = null, bool? Whole = null, string? Origin = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "transfer.download"; }

public sealed record TransferUploadCommand(string File, string Folder, bool? Whole = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "transfer.upload"; }

public sealed record TransferCancelCommand(ulong Transfer, bool? Discard = null) : BridgeCommand { [JsonIgnore] public override string CommandName => "transfer.cancel"; }

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(SessionConfiguration))]
[JsonSerializable(typeof(Tuning))]
[JsonSerializable(typeof(Attachment))]
[JsonSerializable(typeof(Person))]
[JsonSerializable(typeof(Chat))]
[JsonSerializable(typeof(Reaction))]
[JsonSerializable(typeof(Board))]
[JsonSerializable(typeof(ThreadSummary))]
[JsonSerializable(typeof(Post))]
[JsonSerializable(typeof(Absent))]
[JsonSerializable(typeof(Rights))]
[JsonSerializable(typeof(Account))]
[JsonSerializable(typeof(Limit))]
[JsonSerializable(typeof(Ban))]
[JsonSerializable(typeof(LogLine))]
[JsonSerializable(typeof(ServerAct))]
[JsonSerializable(typeof(TrackedServer))]
[JsonSerializable(typeof(Active))]
[JsonSerializable(typeof(BoardHit))]
[JsonSerializable(typeof(FileEntry))]
[JsonSerializable(typeof(TextPlace))]
[JsonSerializable(typeof(MentionsQuestion))]
[JsonSerializable(typeof(MentionsAnswer))]
[JsonSerializable(typeof(CompletionQuestion))]
[JsonSerializable(typeof(CompletionAnswer))]
[JsonSerializable(typeof(LinkedServer))]
[JsonSerializable(typeof(ServerInvitation))]
[JsonSerializable(typeof(InvitationQuestion))]
[JsonSerializable(typeof(InvitationAnswer))]
[JsonSerializable(typeof(ConnectionEvent))]
[JsonSerializable(typeof(TrustQuestionEvent))]
[JsonSerializable(typeof(TrustRecordedEvent))]
[JsonSerializable(typeof(ServerEvent))]
[JsonSerializable(typeof(PrivilegesEvent))]
[JsonSerializable(typeof(IconEvent))]
[JsonSerializable(typeof(ChatsEvent))]
[JsonSerializable(typeof(ChatPeopleEvent))]
[JsonSerializable(typeof(ChatPersonEvent))]
[JsonSerializable(typeof(ChatTopicChangedEvent))]
[JsonSerializable(typeof(ChatMessageEvent))]
[JsonSerializable(typeof(ChatTypingChangedEvent))]
[JsonSerializable(typeof(ChatInvitationEvent))]
[JsonSerializable(typeof(ChatDeclinedEvent))]
[JsonSerializable(typeof(ChatReactionsEvent))]
[JsonSerializable(typeof(ChatReactionChangedEvent))]
[JsonSerializable(typeof(AbsentEvent))]
[JsonSerializable(typeof(BroadcastEvent))]
[JsonSerializable(typeof(PersonDetailsEvent))]
[JsonSerializable(typeof(ConversationEvent))]
[JsonSerializable(typeof(ConversationMessageEvent))]
[JsonSerializable(typeof(BoardsEvent))]
[JsonSerializable(typeof(BoardChangedEvent))]
[JsonSerializable(typeof(ThreadsEvent))]
[JsonSerializable(typeof(ThreadChangedEvent))]
[JsonSerializable(typeof(ThreadPostsEvent))]
[JsonSerializable(typeof(ThreadReactionsEvent))]
[JsonSerializable(typeof(ThreadReactionChangedEvent))]
[JsonSerializable(typeof(FilesEvent))]
[JsonSerializable(typeof(BoardsFoundEvent))]
[JsonSerializable(typeof(FilesFoundEvent))]
[JsonSerializable(typeof(FilesPreviewedEvent))]
[JsonSerializable(typeof(FilesChangedEvent))]
[JsonSerializable(typeof(AttachmentShownEvent))]
[JsonSerializable(typeof(AttachmentSavedEvent))]
[JsonSerializable(typeof(FilesInfoEvent))]
[JsonSerializable(typeof(BoardRightsEvent))]
[JsonSerializable(typeof(ActivityEvent))]
[JsonSerializable(typeof(TrackerServersEvent))]
[JsonSerializable(typeof(AccountsEvent))]
[JsonSerializable(typeof(AccountsChangedEvent))]
[JsonSerializable(typeof(AccountEvent))]
[JsonSerializable(typeof(BansEvent))]
[JsonSerializable(typeof(LogEvent))]
[JsonSerializable(typeof(ActsEvent))]
[JsonSerializable(typeof(ActsFirstEvent))]
[JsonSerializable(typeof(ActEvent))]
[JsonSerializable(typeof(SettingsEvent))]
[JsonSerializable(typeof(LinksEvent))]
[JsonSerializable(typeof(LinksChangedEvent))]
[JsonSerializable(typeof(LinksInvitedEvent))]
[JsonSerializable(typeof(BoardSharesEvent))]
[JsonSerializable(typeof(ChatSharesEvent))]
[JsonSerializable(typeof(FolderSharesEvent))]
[JsonSerializable(typeof(TransferEvent))]
[JsonSerializable(typeof(RequestDoneEvent))]
[JsonSerializable(typeof(RequestFailedEvent))]
[JsonSerializable(typeof(ConnectionRetryCommand))]
[JsonSerializable(typeof(ConnectionDisconnectCommand))]
[JsonSerializable(typeof(ConnectionSuspendCommand))]
[JsonSerializable(typeof(ConnectionVerifyCommand))]
[JsonSerializable(typeof(ConnectionReconnectsCommand))]
[JsonSerializable(typeof(TrustAnswerCommand))]
[JsonSerializable(typeof(TrustForgetCommand))]
[JsonSerializable(typeof(IdentitySetCommand))]
[JsonSerializable(typeof(IdentityPictureCommand))]
[JsonSerializable(typeof(PasswordChangeCommand))]
[JsonSerializable(typeof(ChatJoinCommand))]
[JsonSerializable(typeof(ChatLeaveCommand))]
[JsonSerializable(typeof(ChatCreateCommand))]
[JsonSerializable(typeof(ChatDeleteCommand))]
[JsonSerializable(typeof(ChatInviteCommand))]
[JsonSerializable(typeof(ChatAnswerCommand))]
[JsonSerializable(typeof(ChatReactionsCommand))]
[JsonSerializable(typeof(ChatReactCommand))]
[JsonSerializable(typeof(ChatSayCommand))]
[JsonSerializable(typeof(ChatMeCommand))]
[JsonSerializable(typeof(ChatTopicCommand))]
[JsonSerializable(typeof(ChatTypingCommand))]
[JsonSerializable(typeof(BroadcastSendCommand))]
[JsonSerializable(typeof(IdleSetCommand))]
[JsonSerializable(typeof(PersonInfoCommand))]
[JsonSerializable(typeof(PersonKickCommand))]
[JsonSerializable(typeof(PersonDisconnectCommand))]
[JsonSerializable(typeof(PersonBanCommand))]
[JsonSerializable(typeof(ReportSendCommand))]
[JsonSerializable(typeof(ConversationOpenCommand))]
[JsonSerializable(typeof(ConversationOpenAccountCommand))]
[JsonSerializable(typeof(ConversationFindCommand))]
[JsonSerializable(typeof(ConversationRestoreCommand))]
[JsonSerializable(typeof(ConversationSendCommand))]
[JsonSerializable(typeof(AttachmentShowCommand))]
[JsonSerializable(typeof(AttachmentSaveCommand))]
[JsonSerializable(typeof(MessageSavedCommand))]
[JsonSerializable(typeof(BoardsOpenCommand))]
[JsonSerializable(typeof(BoardThreadsCommand))]
[JsonSerializable(typeof(ThreadsAllCommand))]
[JsonSerializable(typeof(ThreadOpenCommand))]
[JsonSerializable(typeof(ThreadCreateCommand))]
[JsonSerializable(typeof(ThreadReplyCommand))]
[JsonSerializable(typeof(ThreadEditCommand))]
[JsonSerializable(typeof(ThreadDeleteCommand))]
[JsonSerializable(typeof(ThreadReactCommand))]
[JsonSerializable(typeof(ThreadReactionsCommand))]
[JsonSerializable(typeof(BoardsSearchCommand))]
[JsonSerializable(typeof(FilesSearchCommand))]
[JsonSerializable(typeof(FilesPreviewCommand))]
[JsonSerializable(typeof(FilesListCommand))]
[JsonSerializable(typeof(FilesWatchCommand))]
[JsonSerializable(typeof(FilesWatchAllCommand))]
[JsonSerializable(typeof(FilesLinkCommand))]
[JsonSerializable(typeof(FilesDetailsCommand))]
[JsonSerializable(typeof(FilesCreateFolderCommand))]
[JsonSerializable(typeof(FilesCommentCommand))]
[JsonSerializable(typeof(FilesLabelCommand))]
[JsonSerializable(typeof(FilesKindCommand))]
[JsonSerializable(typeof(FilesSetRightsCommand))]
[JsonSerializable(typeof(BoardCreateCommand))]
[JsonSerializable(typeof(BoardRenameCommand))]
[JsonSerializable(typeof(BoardMoveCommand))]
[JsonSerializable(typeof(BoardDeleteCommand))]
[JsonSerializable(typeof(BoardRightsCommand))]
[JsonSerializable(typeof(BoardSetRightsCommand))]
[JsonSerializable(typeof(ThreadMoveCommand))]
[JsonSerializable(typeof(TrackerListCommand))]
[JsonSerializable(typeof(ActivityReadCommand))]
[JsonSerializable(typeof(AccountsListCommand))]
[JsonSerializable(typeof(AccountsWatchCommand))]
[JsonSerializable(typeof(AccountReadCommand))]
[JsonSerializable(typeof(AccountSaveCommand))]
[JsonSerializable(typeof(AccountDeleteCommand))]
[JsonSerializable(typeof(BansListCommand))]
[JsonSerializable(typeof(BanAddCommand))]
[JsonSerializable(typeof(BanRemoveCommand))]
[JsonSerializable(typeof(LogOpenCommand))]
[JsonSerializable(typeof(LogCloseCommand))]
[JsonSerializable(typeof(ActsListCommand))]
[JsonSerializable(typeof(ActsFirstCommand))]
[JsonSerializable(typeof(ActsWatchCommand))]
[JsonSerializable(typeof(SettingsReadCommand))]
[JsonSerializable(typeof(SettingsSaveCommand))]
[JsonSerializable(typeof(LinksListCommand))]
[JsonSerializable(typeof(LinksInviteCommand))]
[JsonSerializable(typeof(LinksCancelCommand))]
[JsonSerializable(typeof(LinksAcceptCommand))]
[JsonSerializable(typeof(LinksShowCommand))]
[JsonSerializable(typeof(LinksHideCommand))]
[JsonSerializable(typeof(LinksUnlinkCommand))]
[JsonSerializable(typeof(BoardSharesCommand))]
[JsonSerializable(typeof(BoardShareCommand))]
[JsonSerializable(typeof(FolderSharesCommand))]
[JsonSerializable(typeof(FolderShareCommand))]
[JsonSerializable(typeof(ChatSharesCommand))]
[JsonSerializable(typeof(ChatShareCommand))]
[JsonSerializable(typeof(FilesMoveCommand))]
[JsonSerializable(typeof(FilesDeleteCommand))]
[JsonSerializable(typeof(TransferDownloadCommand))]
[JsonSerializable(typeof(TransferUploadCommand))]
[JsonSerializable(typeof(TransferCancelCommand))]
internal sealed partial class ContractJson : JsonSerializerContext;

public static class Contract
{
    /// <summary>Null for an event this version does not know: a newer bridge may send some.</summary>
    /// <exception cref="JsonException">The content is not the one of the contract.</exception>
    public static BridgeEvent? Decode(string name, System.ReadOnlySpan<byte> json) => name switch
    {
        "connection" => JsonSerializer.Deserialize(json, ContractJson.Default.ConnectionEvent),
        "trust.question" => JsonSerializer.Deserialize(json, ContractJson.Default.TrustQuestionEvent),
        "trust.recorded" => JsonSerializer.Deserialize(json, ContractJson.Default.TrustRecordedEvent),
        "server" => JsonSerializer.Deserialize(json, ContractJson.Default.ServerEvent),
        "privileges" => JsonSerializer.Deserialize(json, ContractJson.Default.PrivilegesEvent),
        "icon" => JsonSerializer.Deserialize(json, ContractJson.Default.IconEvent),
        "chats" => JsonSerializer.Deserialize(json, ContractJson.Default.ChatsEvent),
        "chat.people" => JsonSerializer.Deserialize(json, ContractJson.Default.ChatPeopleEvent),
        "chat.person" => JsonSerializer.Deserialize(json, ContractJson.Default.ChatPersonEvent),
        "chat.topicChanged" => JsonSerializer.Deserialize(json, ContractJson.Default.ChatTopicChangedEvent),
        "chat.message" => JsonSerializer.Deserialize(json, ContractJson.Default.ChatMessageEvent),
        "chat.typingChanged" => JsonSerializer.Deserialize(json, ContractJson.Default.ChatTypingChangedEvent),
        "chat.invitation" => JsonSerializer.Deserialize(json, ContractJson.Default.ChatInvitationEvent),
        "chat.declined" => JsonSerializer.Deserialize(json, ContractJson.Default.ChatDeclinedEvent),
        "chat.reactions" => JsonSerializer.Deserialize(json, ContractJson.Default.ChatReactionsEvent),
        "chat.reactionChanged" => JsonSerializer.Deserialize(json, ContractJson.Default.ChatReactionChangedEvent),
        "absent" => JsonSerializer.Deserialize(json, ContractJson.Default.AbsentEvent),
        "broadcast" => JsonSerializer.Deserialize(json, ContractJson.Default.BroadcastEvent),
        "person.details" => JsonSerializer.Deserialize(json, ContractJson.Default.PersonDetailsEvent),
        "conversation" => JsonSerializer.Deserialize(json, ContractJson.Default.ConversationEvent),
        "conversation.message" => JsonSerializer.Deserialize(json, ContractJson.Default.ConversationMessageEvent),
        "boards" => JsonSerializer.Deserialize(json, ContractJson.Default.BoardsEvent),
        "board.changed" => JsonSerializer.Deserialize(json, ContractJson.Default.BoardChangedEvent),
        "threads" => JsonSerializer.Deserialize(json, ContractJson.Default.ThreadsEvent),
        "thread.changed" => JsonSerializer.Deserialize(json, ContractJson.Default.ThreadChangedEvent),
        "thread.posts" => JsonSerializer.Deserialize(json, ContractJson.Default.ThreadPostsEvent),
        "thread.reactions" => JsonSerializer.Deserialize(json, ContractJson.Default.ThreadReactionsEvent),
        "thread.reactionChanged" => JsonSerializer.Deserialize(json, ContractJson.Default.ThreadReactionChangedEvent),
        "files" => JsonSerializer.Deserialize(json, ContractJson.Default.FilesEvent),
        "boards.found" => JsonSerializer.Deserialize(json, ContractJson.Default.BoardsFoundEvent),
        "files.found" => JsonSerializer.Deserialize(json, ContractJson.Default.FilesFoundEvent),
        "files.previewed" => JsonSerializer.Deserialize(json, ContractJson.Default.FilesPreviewedEvent),
        "files.changed" => JsonSerializer.Deserialize(json, ContractJson.Default.FilesChangedEvent),
        "attachment.shown" => JsonSerializer.Deserialize(json, ContractJson.Default.AttachmentShownEvent),
        "attachment.saved" => JsonSerializer.Deserialize(json, ContractJson.Default.AttachmentSavedEvent),
        "files.info" => JsonSerializer.Deserialize(json, ContractJson.Default.FilesInfoEvent),
        "board.rights" => JsonSerializer.Deserialize(json, ContractJson.Default.BoardRightsEvent),
        "activity" => JsonSerializer.Deserialize(json, ContractJson.Default.ActivityEvent),
        "tracker.servers" => JsonSerializer.Deserialize(json, ContractJson.Default.TrackerServersEvent),
        "accounts" => JsonSerializer.Deserialize(json, ContractJson.Default.AccountsEvent),
        "accounts.changed" => JsonSerializer.Deserialize(json, ContractJson.Default.AccountsChangedEvent),
        "account" => JsonSerializer.Deserialize(json, ContractJson.Default.AccountEvent),
        "bans" => JsonSerializer.Deserialize(json, ContractJson.Default.BansEvent),
        "log" => JsonSerializer.Deserialize(json, ContractJson.Default.LogEvent),
        "acts" => JsonSerializer.Deserialize(json, ContractJson.Default.ActsEvent),
        "acts.first" => JsonSerializer.Deserialize(json, ContractJson.Default.ActsFirstEvent),
        "act" => JsonSerializer.Deserialize(json, ContractJson.Default.ActEvent),
        "settings" => JsonSerializer.Deserialize(json, ContractJson.Default.SettingsEvent),
        "links" => JsonSerializer.Deserialize(json, ContractJson.Default.LinksEvent),
        "links.changed" => JsonSerializer.Deserialize(json, ContractJson.Default.LinksChangedEvent),
        "links.invited" => JsonSerializer.Deserialize(json, ContractJson.Default.LinksInvitedEvent),
        "board.shares" => JsonSerializer.Deserialize(json, ContractJson.Default.BoardSharesEvent),
        "chat.shares" => JsonSerializer.Deserialize(json, ContractJson.Default.ChatSharesEvent),
        "folder.shares" => JsonSerializer.Deserialize(json, ContractJson.Default.FolderSharesEvent),
        "transfer" => JsonSerializer.Deserialize(json, ContractJson.Default.TransferEvent),
        "request.done" => JsonSerializer.Deserialize(json, ContractJson.Default.RequestDoneEvent),
        "request.failed" => JsonSerializer.Deserialize(json, ContractJson.Default.RequestFailedEvent),
        _ => null,
    };

    public static byte[] Encode(BridgeCommand command) => command switch
    {
        ConnectionRetryCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ConnectionRetryCommand),
        ConnectionDisconnectCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ConnectionDisconnectCommand),
        ConnectionSuspendCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ConnectionSuspendCommand),
        ConnectionVerifyCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ConnectionVerifyCommand),
        ConnectionReconnectsCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ConnectionReconnectsCommand),
        TrustAnswerCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.TrustAnswerCommand),
        TrustForgetCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.TrustForgetCommand),
        IdentitySetCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.IdentitySetCommand),
        IdentityPictureCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.IdentityPictureCommand),
        PasswordChangeCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.PasswordChangeCommand),
        ChatJoinCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ChatJoinCommand),
        ChatLeaveCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ChatLeaveCommand),
        ChatCreateCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ChatCreateCommand),
        ChatDeleteCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ChatDeleteCommand),
        ChatInviteCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ChatInviteCommand),
        ChatAnswerCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ChatAnswerCommand),
        ChatReactionsCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ChatReactionsCommand),
        ChatReactCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ChatReactCommand),
        ChatSayCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ChatSayCommand),
        ChatMeCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ChatMeCommand),
        ChatTopicCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ChatTopicCommand),
        ChatTypingCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ChatTypingCommand),
        BroadcastSendCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BroadcastSendCommand),
        IdleSetCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.IdleSetCommand),
        PersonInfoCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.PersonInfoCommand),
        PersonKickCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.PersonKickCommand),
        PersonDisconnectCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.PersonDisconnectCommand),
        PersonBanCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.PersonBanCommand),
        ReportSendCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ReportSendCommand),
        ConversationOpenCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ConversationOpenCommand),
        ConversationOpenAccountCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ConversationOpenAccountCommand),
        ConversationFindCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ConversationFindCommand),
        ConversationRestoreCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ConversationRestoreCommand),
        ConversationSendCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ConversationSendCommand),
        AttachmentShowCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.AttachmentShowCommand),
        AttachmentSaveCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.AttachmentSaveCommand),
        MessageSavedCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.MessageSavedCommand),
        BoardsOpenCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BoardsOpenCommand),
        BoardThreadsCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BoardThreadsCommand),
        ThreadsAllCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ThreadsAllCommand),
        ThreadOpenCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ThreadOpenCommand),
        ThreadCreateCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ThreadCreateCommand),
        ThreadReplyCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ThreadReplyCommand),
        ThreadEditCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ThreadEditCommand),
        ThreadDeleteCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ThreadDeleteCommand),
        ThreadReactCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ThreadReactCommand),
        ThreadReactionsCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ThreadReactionsCommand),
        BoardsSearchCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BoardsSearchCommand),
        FilesSearchCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FilesSearchCommand),
        FilesPreviewCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FilesPreviewCommand),
        FilesListCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FilesListCommand),
        FilesWatchCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FilesWatchCommand),
        FilesWatchAllCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FilesWatchAllCommand),
        FilesLinkCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FilesLinkCommand),
        FilesDetailsCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FilesDetailsCommand),
        FilesCreateFolderCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FilesCreateFolderCommand),
        FilesCommentCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FilesCommentCommand),
        FilesLabelCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FilesLabelCommand),
        FilesKindCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FilesKindCommand),
        FilesSetRightsCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FilesSetRightsCommand),
        BoardCreateCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BoardCreateCommand),
        BoardRenameCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BoardRenameCommand),
        BoardMoveCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BoardMoveCommand),
        BoardDeleteCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BoardDeleteCommand),
        BoardRightsCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BoardRightsCommand),
        BoardSetRightsCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BoardSetRightsCommand),
        ThreadMoveCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ThreadMoveCommand),
        TrackerListCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.TrackerListCommand),
        ActivityReadCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ActivityReadCommand),
        AccountsListCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.AccountsListCommand),
        AccountsWatchCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.AccountsWatchCommand),
        AccountReadCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.AccountReadCommand),
        AccountSaveCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.AccountSaveCommand),
        AccountDeleteCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.AccountDeleteCommand),
        BansListCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BansListCommand),
        BanAddCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BanAddCommand),
        BanRemoveCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BanRemoveCommand),
        LogOpenCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.LogOpenCommand),
        LogCloseCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.LogCloseCommand),
        ActsListCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ActsListCommand),
        ActsFirstCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ActsFirstCommand),
        ActsWatchCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ActsWatchCommand),
        SettingsReadCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.SettingsReadCommand),
        SettingsSaveCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.SettingsSaveCommand),
        LinksListCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.LinksListCommand),
        LinksInviteCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.LinksInviteCommand),
        LinksCancelCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.LinksCancelCommand),
        LinksAcceptCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.LinksAcceptCommand),
        LinksShowCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.LinksShowCommand),
        LinksHideCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.LinksHideCommand),
        LinksUnlinkCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.LinksUnlinkCommand),
        BoardSharesCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BoardSharesCommand),
        BoardShareCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.BoardShareCommand),
        FolderSharesCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FolderSharesCommand),
        FolderShareCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FolderShareCommand),
        ChatSharesCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ChatSharesCommand),
        ChatShareCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.ChatShareCommand),
        FilesMoveCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FilesMoveCommand),
        FilesDeleteCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.FilesDeleteCommand),
        TransferDownloadCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.TransferDownloadCommand),
        TransferUploadCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.TransferUploadCommand),
        TransferCancelCommand c => JsonSerializer.SerializeToUtf8Bytes(c, ContractJson.Default.TransferCancelCommand),
        _ => throw new System.ArgumentOutOfRangeException(nameof(command)),
    };

    public static byte[] Encode(SessionConfiguration configuration) =>
        JsonSerializer.SerializeToUtf8Bytes(configuration, ContractJson.Default.SessionConfiguration);

    public const string MentionsFind = "mentions.find";
    public static byte[] Encode(MentionsQuestion question) => JsonSerializer.SerializeToUtf8Bytes(question, ContractJson.Default.MentionsQuestion);
    public static MentionsAnswer? DecodeMentionsAnswer(System.ReadOnlySpan<byte> json) => JsonSerializer.Deserialize(json, ContractJson.Default.MentionsAnswer);

    public const string MentionsComplete = "mentions.complete";
    public static byte[] Encode(CompletionQuestion question) => JsonSerializer.SerializeToUtf8Bytes(question, ContractJson.Default.CompletionQuestion);
    public static CompletionAnswer? DecodeCompletionAnswer(System.ReadOnlySpan<byte> json) => JsonSerializer.Deserialize(json, ContractJson.Default.CompletionAnswer);

    public const string InvitationRead = "invitation.read";
    public static byte[] Encode(InvitationQuestion question) => JsonSerializer.SerializeToUtf8Bytes(question, ContractJson.Default.InvitationQuestion);
    public static InvitationAnswer? DecodeInvitationAnswer(System.ReadOnlySpan<byte> json) => JsonSerializer.Deserialize(json, ContractJson.Default.InvitationAnswer);
}
