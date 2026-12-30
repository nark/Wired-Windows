using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>Why a right deserves a second look before it is given.</summary>
public enum Risk { None, Power, Others, Private }

/// <summary>One thing an account may do or not, in words.</summary>
public sealed class PrivilegeChoice : Observable
{
    private readonly ITexts texts;
    private bool isOn;
    private IReadOnlyList<string> givers = [];

    internal PrivilegeChoice(ITexts texts, string name, string text, bool isOn, bool canGive) => (this.texts, Name, Text, this.isOn, WasOn, CanGive, Risk) = (texts, name, text, isOn, isOn, canGive, RiskOf(name));

    public string Name { get; }
    public string Text { get; }
    /// <summary>What it allows, in a sentence. Empty for one that a later server knows and this program does not.</summary>
    public string Help => texts.Has(HelpKey(Name)) ? texts[HelpKey(Name)] : "";
    public bool HasHelp => Help.Length > 0;
    internal static string HelpKey(string name) => "PrivilegeHelp_" + (name.StartsWith("wired.account.", StringComparison.Ordinal) ? name["wired.account.".Length..] : name).Replace('.', '_');
    /// <summary>What the server holds now.</summary>
    public bool WasOn { get; }
    public bool IsOn { get => isOn; set { if (Set(ref isOn, value)) { Changed(nameof(IsChanged)); Changed(nameof(AccessibleName)); } } }
    public bool IsChanged => isOn != WasOn;
    /// <summary>The server refuses that someone gives what they do not have.</summary>
    public bool CanGive { get; }
    public Risk Risk { get; }
    public bool IsRisky => Risk != Risk.None;
    public string RiskText => IsRisky ? texts[$"Risk_{Risk}"] : "";

    /// <summary>The groups that give it. On the servers it is enough that one does: taken away here, it is still there.</summary>
    internal IReadOnlyList<string> Givers { set { givers = value; Changed(nameof(IsInherited)); Changed(nameof(InheritedText)); Changed(nameof(AccessibleName)); } }
    public bool IsInherited => givers.Count > 0;
    public string InheritedText => IsInherited ? texts.Format("Account_Inherited", string.Join(", ", givers)) : "";
    public string AccessibleName => string.Join(", ", new[] { Text, Help, InheritedText, RiskText, IsChanged ? texts["Account_ChangedWord"] : "" }.Where(part => part.Length > 0));
    public override string ToString() => AccessibleName;

    internal static Risk RiskOf(string name) => name.StartsWith("wired.account.", StringComparison.Ordinal) ? name["wired.account.".Length..] switch
    {
        "account.create_users" or "account.edit_users" or "account.delete_users" or "account.create_groups" or "account.edit_groups" or "account.delete_groups" or "account.raise_account_privileges"
            or "settings.set_settings" or "user.ban_users" or "user.cannot_be_disconnected" or "banlist.delete_bans" => Risk.Power,
        "file.delete_files" or "file.set_permissions" or "board.delete_boards" or "board.set_board_info" or "board.delete_all_threads_and_posts" or "board.edit_all_threads_and_posts" or "chat.delete_public_chats" => Risk.Others,
        "file.access_all_dropboxes" or "log.view_log" or "user.get_users" => Risk.Private,
        _ => Risk.None,
    } : Risk.None;
}

/// <summary>The rights that go together, as on the Mac.</summary>
public sealed class PrivilegeGroup : Observable
{
    internal PrivilegeGroup(string key, string title, IReadOnlyList<PrivilegeChoice> choices)
    {
        (Key, Title, Choices) = (key, title, choices);
        foreach (var choice in choices) choice.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(PrivilegeChoice.IsOn) or nameof(PrivilegeChoice.IsInherited)) { Changed(nameof(Count)); Changed(nameof(HasChanges)); Changed(nameof(AccessibleName)); } };
    }

    public string Key { get; }
    public string Title { get; }
    public IReadOnlyList<PrivilegeChoice> Choices { get; }
    /// <summary>What is really allowed, by the account or by its groups.</summary>
    public string Count => $"{Choices.Count(choice => choice.IsOn || choice.IsInherited)}/{Choices.Count}";
    public bool HasChanges => Choices.Any(choice => choice.IsChanged);
    public string AccessibleName => $"{Title}, {Count}";
    public override string ToString() => AccessibleName;

    private static readonly string[] Order = ["basic", "chat", "files", "messages", "transfers", "boards", "users", "accounts", "administration", "tracker", "limits", "other"];
    internal static int Rank(string key) => Array.IndexOf(Order, key);

    /// <summary>The categories of the Mac client.</summary>
    internal static string KeyOf(string name)
    {
        var rest = name.StartsWith("wired.account.", StringComparison.Ordinal) ? name["wired.account.".Length..] : name;
        var part = rest.Split('.')[0];
        return rest switch
        {
            "user.cannot_set_nick" or "user.get_info" => "basic",
            "chat.kick_users" => "users",
            "user.list_offline_users" => "messages",
            _ when rest.EndsWith("_limit", StringComparison.Ordinal) => "limits",
            _ => part switch
            {
                "chat" => "chat", "message" => "messages", "transfer" => "transfers", "file" or "files" => "files", "board" => "boards", "tracker" => "tracker", "user" => "users", "account" => "accounts",
                "log" or "events" or "settings" or "banlist" => "administration", _ => "other",
            },
        };
    }
}

/// <summary>One thing that is not as on the server any more, and the way to put it back.</summary>
public sealed class AccountChange(string text, bool isRisky, Action undo)
{
    public string Text => text;
    public bool IsRisky => isRisky;
    public Command Undo { get; } = new(undo);
    public override string ToString() => text;
}

/// <summary>An account being made or changed. Nothing goes to the server before it is saved, and what will go can be read first.</summary>
public sealed class AccountDraft : Observable
{
    private readonly ServerModel server;
    private readonly string? former;
    private readonly Account source;
    private readonly Dictionary<string, IReadOnlySet<string>?> groupRights = new(StringComparer.Ordinal);
    private string name, fullName, comment, mainGroup, password = "";
    private uint color;
    private HashSet<string> otherGroups;

    internal AccountDraft(ServerModel server, Account source, bool isNew, IReadOnlyList<string> groups)
    {
        (this.server, this.source, former) = (server, source, isNew ? null : source.Name);
        (name, fullName, comment, mainGroup, color, otherGroups) = (source.Name, source.FullName, source.Comment, source.MainGroup, source.Color, [.. source.Groups]);
        // One that is not in the list any more is still in the account.
        Groups = [.. groups.Where(group => group.Length > 0).Concat(source.Groups).Append(source.MainGroup).Where(group => group.Length > 0).Distinct(StringComparer.Ordinal)];
        var mayRaise = server.May("wired.account.account.raise_account_privileges");
        Privileges =
        [
            .. source.Known.Where(known => known.Split('.').Length > 3).GroupBy(PrivilegeGroup.KeyOf).OrderBy(group => PrivilegeGroup.Rank(group.Key))
                .Select(group => new PrivilegeGroup(group.Key, server.Texts[$"PrivilegeGroup_{group.Key}"],
                    [.. group.Select(known => new PrivilegeChoice(server.Texts, known, Words(known), source.Privileges.Contains(known), mayRaise || server.May(known) || source.Privileges.Contains(known) || server.KnowsLinks && known == KeepsNick))])),
        ];
        // A new one has none: those of the visitors, which it is made from, would not be noticed.
        Limits = [.. LimitChoice.Known.Select(known => source.Limits?.FirstOrDefault(limit => limit.Name == known)).OfType<Limit>().Select(limit => new LimitChoice(server.Texts, limit, isNew ? 0 : limit.Value, ChangesTold))];
        foreach (var choice in Choices) choice.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PrivilegeChoice.IsOn)) ChangesTold(); };
        ReadGroups();
    }

    /// <summary>Not a power: since 3.6, who edits accounts gives it without having it.</summary>
    private const string KeepsNick = "wired.account.user.cannot_set_nick";

    /// <summary>One that a later server knows and this program does not is shown by its own name.</summary>
    private string Words(string known)
    {
        var parts = known.Split('.');
        return server.Texts.Has($"Privilege_{parts[2]}_{parts[3]}") ? server.Texts[$"Privilege_{parts[2]}_{parts[3]}"] : parts[3].Replace('_', ' ');
    }

    public bool IsNew => former is null;
    public bool IsGroup => source.IsGroup;
    public string Title => IsNew ? server.Texts[IsGroup ? "Account_NewGroup" : "Account_NewUser"] : server.Texts.Format("Account_Edit", source.Name);
    /// <summary>The same for the same account: it is not open twice.</summary>
    public string Place => $"{server.Saved.Id:N}/{(IsGroup ? "group" : "user")}/{former}";
    public string ServerName => server.Name;
    public string Name { get => name; set => Take(ref name, value); }
    public string FullName { get => fullName; set => Take(ref fullName, value); }
    public string Comment { get => comment; set => Take(ref comment, value); }
    /// <summary>Empty: none.</summary>
    public string MainGroup { get => mainGroup; set { Take(ref mainGroup, value); ReadGroups(); } }
    public uint Color { get => color; set => Take(ref color, value); }
    /// <summary>Empty: the one it has stays.</summary>
    public string Password { get => password; set => Take(ref password, value); }
    public IReadOnlyList<string> Groups { get; }
    public IReadOnlyList<PrivilegeGroup> Privileges { get; }
    /// <summary>Of its transfers. None on a server that does not tell them.</summary>
    public IReadOnlyList<LimitChoice> Limits { get; }
    public bool HasLimits => Limits.Count > 0;
    /// <summary>What they mean, and whether this server keeps to them.</summary>
    public string LimitsAbout => server.Texts[server.AppliesLimits ? IsGroup ? "Limits_AboutGroup" : "Limits_AboutUser" : "Limits_NotKept"];
    public IEnumerable<PrivilegeChoice> Choices => Privileges.SelectMany(group => group.Choices);
    /// <summary>The account one is connected with: taking its own rights away shuts the door from the inside.</summary>
    public bool IsOwn => !IsNew && !IsGroup && source.Name == server.UsedLogin;

    private void Take<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? property = null) { if (Set(ref field, value, property)) ChangesTold(); }

    public bool IsIn(string group) => otherGroups.Contains(group);
    public void SetIn(string group, bool isIn)
    {
        if (!(isIn ? otherGroups.Add(group) : otherGroups.Remove(group))) return;
        ChangesTold();
        Changed(nameof(IsIn));
        ReadGroups();
    }

    /// <summary>All those that fit, whatever their category.</summary>
    public IReadOnlyList<PrivilegeChoice> Find(string text) => [.. Privileges.SelectMany(group => group.Choices.Where(choice => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => choice.Text.Contains(word, StringComparison.CurrentCultureIgnoreCase) || choice.Help.Contains(word, StringComparison.CurrentCultureIgnoreCase) || group.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase))))];

    // What the groups give

    private IEnumerable<string> Joined => IsGroup ? [] : otherGroups.Prepend(mainGroup).Where(group => group.Length > 0).Distinct(StringComparer.Ordinal);
    /// <summary>The rights of a group could not be read: what it gives is not shown, and that is said.</summary>
    public string GroupsProblem { get; private set; } = "";

    private void ReadGroups()
    {
        foreach (var group in Joined.Where(group => !groupRights.ContainsKey(group)).ToList())
        {
            groupRights[group] = null;
            server.Administration.ReadGroup(group, found =>
            {
                if (found is null) unread.Add(group);
                else
                {
                    groupRights[group] = found.Privileges.ToHashSet();
                    groupLimits[group] = found.Limits ?? [];
                }
                ShowGivers();
            });
        }
        ShowGivers();
    }

    private readonly HashSet<string> unread = [];
    private readonly Dictionary<string, IReadOnlyList<Limit>> groupLimits = new(StringComparer.Ordinal);

    private void ShowGivers()
    {
        var joined = Joined.ToList();
        foreach (var choice in Choices)
        {
            string[] givers = [.. joined.Where(group => groupRights.GetValueOrDefault(group)?.Contains(choice.Name) == true)];
            if (givers.Length > 0 || choice.IsInherited) choice.Givers = givers;
        }
        // The servers keep to the strictest of the account and its groups: a group may hold one back.
        foreach (var limit in Limits)
        {
            var strictest = joined.Select(group => (Group: group, Value: groupLimits.GetValueOrDefault(group)?.FirstOrDefault(one => one.Name == limit.Name)?.Value ?? 0))
                .Where(one => one.Value > 0).OrderBy(one => one.Value).FirstOrDefault();
            limit.GroupNote = strictest.Group is null || IsGroup ? "" : server.Texts.Format("Limit_ByGroup", strictest.Group, limit.Text(server.Texts, strictest.Value));
        }
        GroupsProblem = joined.Where(unread.Contains).ToList() is { Count: > 0 } unknown ? server.Texts.Format("Account_GroupUnread", string.Join(", ", unknown)) : "";
        Changed(nameof(GroupsProblem));
    }

    // What will be saved

    private void ChangesTold() { foreach (var property in new[] { nameof(Changes), nameof(HasChanges), nameof(ChangesText), nameof(Problem), nameof(CanSave) }) Changed(property); }

    /// <summary>Those that deserve a second look first.</summary>
    public IReadOnlyList<AccountChange> Changes
    {
        get
        {
            var texts = server.Texts;
            var all = new List<AccountChange>();
            void Compare(string key, string before, string now, Action undo) { if (before != now) all.Add(new(texts.Format("Change_Text", texts[key], before.Length > 0 ? before : "—", now.Length > 0 ? now : "—"), false, undo)); }
            foreach (var choice in Choices.Where(choice => choice.IsChanged).OrderByDescending(choice => choice.IsOn && choice.IsRisky))
                all.Add(new(texts.Format(choice.IsOn ? "Change_Given" : "Change_Taken", choice.Text), choice.IsOn && choice.IsRisky, () => choice.IsOn = choice.WasOn));
            Compare("Change_Name", source.Name, Name.Trim(), () => Name = source.Name);
            if (Password.Length > 0) all.Add(new(texts["Change_Password"], false, () => Password = ""));
            Compare("Change_FullName", source.FullName, FullName.Trim(), () => FullName = source.FullName);
            Compare("Change_Comment", source.Comment, Comment.Trim(), () => Comment = source.Comment);
            Compare("Change_Group", source.MainGroup, MainGroup, () => MainGroup = source.MainGroup);
            foreach (var limit in Limits.Where(limit => limit.IsChanged)) all.Add(new(texts.Format("Change_Text", limit.Title, limit.Text(texts, limit.Before), limit.Text(texts, limit.Now)), false, limit.Undo));
            foreach (var group in otherGroups.Except(source.Groups)) all.Add(new(texts.Format("Change_Joins", group), false, () => SetIn(group, false)));
            foreach (var group in source.Groups.Except(otherGroups)) all.Add(new(texts.Format("Change_LeavesGroup", group), false, () => SetIn(group, true)));
            Compare("Change_Color", texts[$"AccountColor_{Math.Min(source.Color, 5)}"], texts[$"AccountColor_{Math.Min(Color, 5)}"], () => Color = source.Color);
            return all;
        }
    }

    public bool HasChanges => Changes.Count > 0;
    public string ChangesText => Changes.Count switch { 0 => server.Texts["Change_None"], 1 => server.Texts["Change_One"], var count => server.Texts.Format("Change_Many", count) };
    public string? Problem => Name.Trim().Length == 0 ? server.Texts["File_NameEmpty"] : IsNew && !IsGroup && Password.Length == 0 ? server.Texts["Account_NeedsPassword"] : Limits.FirstOrDefault(limit => limit.IsWrong) is { } wrong ? server.Texts.Format("Limit_Wrong", wrong.Title) : null;
    public bool CanSave => HasChanges && Problem is null;

    /// <summary>To put someone in a group is to give all its rights: a server refuses it to who does not have them.</summary>
    private string? SavingProblem(string? code)
    {
        if (code is null) return null;
        if (code != "permission_denied" || IsGroup || server.May("wired.account.account.raise_account_privileges")) return server.Reason(code);
        string[] former = IsNew ? [] : [.. source.Groups, source.MainGroup];
        string[] above = [.. Joined.Except(former).Where(group => groupRights.GetValueOrDefault(group) is { } gives && gives.Any(right => right != KeepsNick && !server.May(right)))];
        return above.Length == 0 ? server.Reason(code) : server.Texts.Format("Account_GroupAbove", string.Join(", ", above));
    }

    public void Save(Action<string?> then) => server.AskWithCode(new AccountSaveCommand(source with
    {
        Name = Name.Trim(), FullName = FullName.Trim(), Comment = Comment.Trim(), MainGroup = MainGroup, Color = Color, Groups = [.. otherGroups],
        Privileges = [.. Choices.Where(choice => choice.IsOn).Select(choice => choice.Name)],
        Limits = Limits.Count == 0 ? null : [.. Limits.Select(limit => new Limit(limit.Name, limit.Now))],
    }, former, Password.Length > 0 ? Password : null), code =>
    {
        if (code is null) server.Administration.AccountShelf.Load();
        then(SavingProblem(code));
    });
}
