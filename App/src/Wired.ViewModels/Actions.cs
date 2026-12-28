using System.Text;
using System.Text.Json;

namespace Wired.ViewModels;

/// <summary>The modifiers of a shortcut, as the catalogue writes them. The same numbers as those of Windows: Control, Menu (Alt), Shift, Windows.</summary>
[Flags]
public enum KeyModifiers { None = 0, Ctrl = 1, Alt = 2, Shift = 4, Cmd = 8 }

/// <summary>A key and its modifiers, in the notation of the catalogue: "ctrl+shift+D", "alt+Left", "F2", "ctrl+,".</summary>
public readonly record struct Shortcut(KeyModifiers Modifiers, string Key)
{
    private static readonly string[] Named = ["Up", "Down", "Left", "Right", "Return", "Enter", "Space", "Tab", "Escape", "Delete", "Backspace", .. Enumerable.Range(1, 12).Select(number => $"F{number}")];
    private static readonly (KeyModifiers Modifier, string Name)[] ModifierNames = [(KeyModifiers.Ctrl, "ctrl"), (KeyModifiers.Alt, "alt"), (KeyModifiers.Shift, "shift"), (KeyModifiers.Cmd, "cmd")];

    /// <summary>Null when it is not a shortcut the catalogue can write.</summary>
    public static Shortcut? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        // The key itself may be "+".
        var cut = text.EndsWith("++", StringComparison.Ordinal) ? text.Length - 2 : text.LastIndexOf('+');
        var key = cut < 0 ? text : text[(cut + 1)..];
        var modifiers = KeyModifiers.None;
        if (cut > 0)
            foreach (var part in text[..cut].Split('+'))
            {
                var found = Array.Find(ModifierNames, one => one.Name == part);
                if (found.Name is null || modifiers.HasFlag(found.Modifier)) return null;
                modifiers |= found.Modifier;
            }
        else if (cut == 0) return null;
        return Of(modifiers, key);
    }

    /// <summary>The key alone checked and written as the catalogue does: a named key, or one character, a letter in capitals.</summary>
    public static Shortcut? Of(KeyModifiers modifiers, string key)
    {
        if (Array.Find(Named, name => string.Equals(name, key, StringComparison.OrdinalIgnoreCase)) is { } named) return new(modifiers, named);
        if (key.Length != 1 || char.IsWhiteSpace(key[0]) || char.IsControl(key[0])) return null;
        return new(modifiers, key.ToUpperInvariant());
    }

    public bool Has(KeyModifiers modifier) => (Modifiers & modifier) == modifier;

    /// <summary>Return and Enter are the same key on Windows.</summary>
    public bool IsSameAs(Shortcut other) => Modifiers == other.Modifiers && (Key == other.Key || Key is "Return" or "Enter" && other.Key is "Return" or "Enter");

    public override string ToString()
    {
        var (modifiers, key) = (Modifiers, Key);
        return string.Join('+', [.. ModifierNames.Where(one => (modifiers & one.Modifier) != 0).Select(one => one.Name), key]);
    }

    /// <summary>As Windows writes it in its menus: "Ctrl+Shift+D", "Alt+←", "Del".</summary>
    public string Display(ITexts texts)
    {
        List<string> parts = [];
        if (Has(KeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (Has(KeyModifiers.Alt)) parts.Add("Alt");
        if (Has(KeyModifiers.Shift)) parts.Add(texts["Keys_Shift"]);
        if (Has(KeyModifiers.Cmd)) parts.Add("Win");
        parts.Add(Key switch
        {
            "Up" => "↑", "Down" => "↓", "Left" => "←", "Right" => "→",
            "Return" or "Enter" => texts["Keys_Enter"], "Space" => texts["Keys_Space"], "Tab" => texts["Keys_Tab"], "Escape" => texts["Keys_Escape"],
            "Delete" => texts["Keys_Delete"], "Backspace" => texts["Keys_Backspace"],
            _ => Key,
        });
        return string.Join('+', parts);
    }

    // The numbers of the keys of Windows: those of the keys of letters and digits are their characters; the others, those of an American keyboard.

    private static readonly (int Code, string Key)[] Codes =
    [
        (0x26, "Up"), (0x28, "Down"), (0x25, "Left"), (0x27, "Right"), (0x0D, "Enter"), (0x20, "Space"), (0x09, "Tab"), (0x1B, "Escape"), (0x2E, "Delete"), (0x08, "Backspace"),
        (186, ";"), (187, "="), (188, ","), (189, "-"), (190, "."), (191, "/"), (192, "`"), (219, "["), (220, "\\"), (221, "]"), (222, "'"),
        .. Enumerable.Range(1, 12).Select(number => (0x70 + number - 1, $"F{number}")),
    ];

    /// <summary>The key of Windows for this one. Null for a key Windows cannot be asked for.</summary>
    public int? Code => CodeOf(Key);

    private static int? CodeOf(string key) => key switch
    {
        [var letter] when letter is >= 'A' and <= 'Z' or >= '0' and <= '9' => (int)letter,
        "Return" => 0x0D,
        _ => Array.Find(Codes, one => one.Key == key) is { Key: not null } found ? found.Code : null,
    };

    /// <summary>What a key of Windows is called in the catalogue. Null for the modifiers, and for those it does not name.</summary>
    public static string? KeyOf(int code) => code switch
    {
        >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)code).ToString(),
        _ => Array.Find(Codes, one => one.Code == code).Key,
    };
}

/// <summary>A menu of the catalogue.</summary>
public sealed record CatalogMenu(string Id, IReadOnlyDictionary<string, string> Titles, IReadOnlyDictionary<string, string>? WindowsTitles, IReadOnlyList<string>? Platforms)
{
    public bool IsOn(string platform) => Platforms is null || Platforms.Contains(platform);
    public string Title(string language, string platform) => ActionCatalog.In(platform == ActionCatalog.Windows && WindowsTitles is { } windows ? windows : Titles, language);
}

/// <summary>An action of the catalogue: where it is in the menus, where it works, its shortcut on each system.</summary>
/// <param name="Scope">"global", or the section where it works: chats, messages, boards, files.</param>
/// <param name="Submenu">What a submenu lists ("favorites"): such an action is no command, and has no shortcut.</param>
public sealed record CatalogAction(string Id, string Menu, int Group, IReadOnlyDictionary<string, string> Titles, string Scope, string? Mac, string? Windows, IReadOnlyList<string>? Platforms, string? Submenu = null)
{
    public bool IsSubmenu => Submenu is not null;
    public const string Everywhere = "global";
    public bool IsGlobal => Scope == Everywhere;
    public bool IsOn(string platform) => Platforms is null || Platforms.Contains(platform);
    public string Title(string language) => ActionCatalog.In(Titles, language);
    public Shortcut? DefaultOn(string platform) => Shortcut.Parse(platform == ActionCatalog.Mac ? Mac : platform == ActionCatalog.Windows ? Windows : null);
}

/// <summary>
/// The actions of every Wired client, their menus and their shortcuts: one file for all (WiredSwift,
/// Tests/WiredSwiftTests/Fixtures/actions.json), of which actions.json here is a copy. The menus, the settings of the
/// keyboard and the shortcuts are made from it.
/// </summary>
public sealed class ActionCatalog
{
    public const string Windows = "windows", Mac = "mac";

    public int Version { get; }
    public IReadOnlyList<CatalogMenu> Menus { get; }
    public IReadOnlyList<CatalogAction> Actions { get; }
    private readonly IReadOnlyDictionary<string, IReadOnlyList<Shortcut>> reserved;

    private ActionCatalog(int version, IReadOnlyList<CatalogMenu> menus, IReadOnlyList<CatalogAction> actions, IReadOnlyDictionary<string, IReadOnlyList<Shortcut>> reserved) =>
        (Version, Menus, Actions, this.reserved) = (version, menus, actions, reserved);

    /// <summary>The copy that comes with the application.</summary>
    public static ActionCatalog Shared => field ??= Read(Embedded());

    public static byte[] Embedded()
    {
        using var stream = typeof(ActionCatalog).Assembly.GetManifestResourceStream("actions.json") ?? throw new InvalidOperationException("actions.json is not in the application");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    public static ActionCatalog Read(byte[] json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        static IReadOnlyDictionary<string, string> Words(JsonElement element) => element.EnumerateObject().ToDictionary(word => word.Name, word => word.Value.GetString() ?? "");
        static string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        static IReadOnlyList<string>? List(JsonElement element, string name) => element.TryGetProperty(name, out var value) ? [.. value.EnumerateArray().Select(item => item.GetString() ?? "")] : null;
        var menus = root.GetProperty("menus").EnumerateArray().Select(menu => new CatalogMenu(Text(menu, "id")!, Words(menu.GetProperty("title")), menu.TryGetProperty("windowsTitle", out var windows) ? Words(windows) : null, List(menu, "platforms"))).ToList();
        var actions = root.GetProperty("actions").EnumerateArray().Select(action => new CatalogAction(Text(action, "id")!, Text(action, "menu")!, action.GetProperty("group").GetInt32(), Words(action.GetProperty("title")),
            Text(action, "scope") ?? CatalogAction.Everywhere, Text(action, "mac"), Text(action, "windows"), List(action, "platforms"), Text(action, "submenu"))).ToList();
        var reserved = root.GetProperty("reserved").EnumerateObject().ToDictionary(system => system.Name, system => (IReadOnlyList<Shortcut>)[.. system.Value.EnumerateArray().Select(key => Shortcut.Parse(key.GetString())).OfType<Shortcut>()]);
        return new(root.GetProperty("version").GetInt32(), menus, actions, reserved);
    }

    internal static string In(IReadOnlyDictionary<string, string> titles, string language) => titles.TryGetValue(language, out var title) && title.Length > 0 ? title : titles.GetValueOrDefault("en", "");

    public IReadOnlyList<Shortcut> ReservedOn(string platform) => reserved.GetValueOrDefault(platform) ?? [];
    public bool IsReserved(Shortcut shortcut, string platform) => ReservedOn(platform).Any(shortcut.IsSameAs);
    public CatalogMenu? MenuOf(CatalogAction action) => Menus.FirstOrDefault(menu => menu.Id == action.Menu);

    /// <summary>In the order of the menus, then in their own.</summary>
    public IEnumerable<CatalogAction> ActionsOn(string platform)
    {
        var menus = Menus.Where(menu => menu.IsOn(platform)).Select(menu => menu.Id).ToList();
        return Actions.Where(action => action.IsOn(platform) && menus.Contains(action.Menu)).OrderBy(action => menus.IndexOf(action.Menu)).ThenBy(action => action.Group);
    }

    /// <summary>The rule of every client: two actions may share a shortcut only when each works in a section of its own, and not the same one.</summary>
    public static bool MayShare(CatalogAction one, CatalogAction other) => !one.IsGlobal && !other.IsGlobal && one.Scope != other.Scope;
}

/// <summary>What a shortcut would do to the others.</summary>
public enum KeyVerdict { Free, Reserved, Taken, Fixed }

/// <summary>
/// The shortcut of each action: the one the user chose, or the one of the catalogue. Kept in the settings by the
/// number of the action, "" for none. What is changed counts at once, in every window.
/// </summary>
public sealed class ShortcutTable
{
    private readonly ActionCatalog catalog;
    private readonly string platform;
    private readonly Action<IReadOnlyDictionary<string, string>> keep;
    private Dictionary<string, string> chosen;

    /// <param name="leftOut">Actions of the catalogue this client does not have: neither in its menus nor in its settings.</param>
    /// <param name="keep">Where what was chosen is written.</param>
    public ShortcutTable(ActionCatalog catalog, string platform, IEnumerable<string> leftOut, IReadOnlyDictionary<string, string> chosen, Action<IReadOnlyDictionary<string, string>> keep)
    {
        (this.catalog, this.platform, this.keep, this.chosen) = (catalog, platform, keep, new(chosen));
        var outside = leftOut.ToHashSet();
        Actions = [.. catalog.ActionsOn(platform).Where(action => !outside.Contains(action.Id) && !action.IsSubmenu)];
    }

    public ActionCatalog Catalog => catalog;
    public string Platform => platform;
    /// <summary>Those of this client, in the order of the menus; a submenu is no action of its own, and has no key.</summary>
    public IReadOnlyList<CatalogAction> Actions { get; }
    public event Action? Changed;

    public CatalogAction? Find(string id) => Actions.FirstOrDefault(action => action.Id == id);
    public Shortcut? DefaultOf(string id) => Find(id)?.DefaultOn(platform);

    /// <summary>Windows or the editing of text keeps it: the user cannot change it.</summary>
    public bool IsFixed(string id) => DefaultOf(id) is { } usual && catalog.IsReserved(usual, platform);

    /// <summary>What it is now. A choice that cannot be read, or that is reserved (written by hand), counts for nothing.</summary>
    public Shortcut? Of(string id)
    {
        if (IsFixed(id) || !chosen.TryGetValue(id, out var written)) return DefaultOf(id);
        if (written.Length == 0) return null;
        return Shortcut.Parse(written) is { } mine && !catalog.IsReserved(mine, platform) ? mine : DefaultOf(id);
    }

    /// <summary>Not what the catalogue gives.</summary>
    public bool IsChanged(string id) => !IsFixed(id) && Same(Of(id), DefaultOf(id)) is false;

    /// <summary>It had one at first, and lost it.</summary>
    public bool IsLost(string id) => Of(id) is null && DefaultOf(id) is not null;

    private static bool Same(Shortcut? one, Shortcut? other) => one is { } a && other is { } b ? a.IsSameAs(b) : one is null && other is null;

    /// <summary>Those that hold it now, and would lose it to this action.</summary>
    public IReadOnlyList<CatalogAction> Holders(string id, Shortcut shortcut)
    {
        if (Find(id) is not { } action) return [];
        return [.. Actions.Where(other => other.Id != id && Of(other.Id) is { } theirs && theirs.IsSameAs(shortcut) && !ActionCatalog.MayShare(action, other))];
    }

    public KeyVerdict Weigh(string id, Shortcut shortcut) =>
        IsFixed(id) || Find(id) is null ? KeyVerdict.Fixed
        : catalog.IsReserved(shortcut, platform) ? KeyVerdict.Reserved
        : Holders(id, shortcut).Count > 0 ? KeyVerdict.Taken
        : KeyVerdict.Free;

    /// <summary>Given to this action; those that held it are left without one. Null: none.</summary>
    /// <returns>False when it cannot be: fixed, or reserved.</returns>
    public bool Set(string id, Shortcut? shortcut)
    {
        if (Find(id) is null || IsFixed(id) || shortcut is { } wanted && catalog.IsReserved(wanted, platform)) return false;
        if (shortcut is { } given) foreach (var holder in Holders(id, given)) chosen[holder.Id] = "";
        if (Same(shortcut, DefaultOf(id))) chosen.Remove(id); else chosen[id] = shortcut?.ToString() ?? "";
        Save();
        return true;
    }

    /// <summary>Back to the one of the catalogue, which those that held it lose.</summary>
    public void Reset(string id) => Set(id, DefaultOf(id));

    /// <summary>All as the catalogue gives them.</summary>
    public void ResetAll()
    {
        if (chosen.Count == 0) return;
        chosen.Clear();
        Save();
    }

    /// <summary>Those that share a shortcut against the rule: a former choice can meet a shortcut that the catalogue gave since.</summary>
    public IEnumerable<(CatalogAction One, CatalogAction Other)> Clashes() =>
        from one in Actions
        from other in Actions.SkipWhile(action => action != one).Skip(1)
        where Of(one.Id) is { } a && Of(other.Id) is { } b && a.IsSameAs(b) && !ActionCatalog.MayShare(one, other)
        select (one, other);

    private void Save()
    {
        keep(new Dictionary<string, string>(chosen));
        Changed?.Invoke();
    }
}

/// <summary>What this client does with the catalogue.</summary>
public static class ClientActions
{
    /// <summary>
    /// The actions of the catalogue for Windows that this client does not have yet, and why: left out of its menus and of its
    /// settings until they are made. Every other one is in the table of Wired.App/Menus.cs (a test looks).
    /// </summary>
    public static IReadOnlyDictionary<string, string> NotYet { get; } = new Dictionary<string, string>
    {
        ["messages.mark_all_read"] = "The messages can only be read conversation by conversation here: nothing marks them all read at once.",
        ["help.help"] = "This client has no help of its own yet: neither pages in the application nor a page of the site for Windows to open.",
        ["help.report_problem"] = "There is no way to report a problem from the application: only the folder of its log and the window of what went wrong.",
    };

    /// <summary>The shortcuts of this client, kept in its settings.</summary>
    public static ShortcutTable Table(IReadOnlyDictionary<string, string> chosen, Action<IReadOnlyDictionary<string, string>> keep) =>
        new(ActionCatalog.Shared, ActionCatalog.Windows, NotYet.Keys, chosen, keep);

    /// <summary>For a search: what is written, in small letters, without accents nor spaces.</summary>
    public static string Folded(string text)
    {
        var plain = new StringBuilder();
        foreach (var letter in text.Normalize(NormalizationForm.FormD))
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(letter) != System.Globalization.UnicodeCategory.NonSpacingMark && !char.IsWhiteSpace(letter)) plain.Append(char.ToLowerInvariant(letter));
        return plain.ToString();
    }
}
