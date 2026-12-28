using System.Text.RegularExpressions;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>The catalogue of the actions, shared by every client: its copy, the shortcuts, the rule of the conflicts.</summary>
internal sealed partial class ActionTests
{
    private static ActionCatalog Catalog => ActionCatalog.Shared;

    private static ShortcutTable Table(Dictionary<string, string>? chosen = null, List<IReadOnlyDictionary<string, string>>? kept = null) =>
        new(Catalog, ActionCatalog.Windows, ClientActions.NotYet.Keys, chosen ?? [], written => kept?.Add(written));

    private static Shortcut Key(string text) => Shortcut.Parse(text) ?? throw new InvalidOperationException(text);

    /// <summary>The one of WiredSwift, when it is beside this repository (or where WIRED_SWIFT says): Scripts/actions.sh copies it.</summary>
    public void TheCopyIsThatOfWiredSwift()
    {
        var swift = Environment.GetEnvironmentVariable("WIRED_SWIFT") is { Length: > 0 } given ? given : Path.Combine(Repository.Root, "..", "WiredSwift");
        var fixture = Path.Combine(swift, "Tests", "WiredSwiftTests", "Fixtures", "actions.json");
        var copy = Path.Combine(Repository.Root, "App", "src", "Wired.ViewModels", "actions.json");
        if (File.Exists(copy)) Check.That(File.ReadAllBytes(copy).AsSpan().SequenceEqual(ActionCatalog.Embedded()), "the application holds another copy than actions.json");
        if (!File.Exists(fixture)) throw new SkippedException($"{fixture} is not here");
        Check.That(File.ReadAllBytes(fixture).AsSpan().SequenceEqual(ActionCatalog.Embedded()), "actions.json is not that of WiredSwift: run Scripts/actions.sh");
    }

    public void TheCatalogueIsRead()
    {
        Check.Same(1, Catalog.Version);
        var menus = Catalog.Menus.Where(menu => menu.IsOn(ActionCatalog.Windows)).Select(menu => menu.Id);
        // Neither the menu of the application nor that of the windows: those of the Mac.
        Check.Same("connection edit view chats messages boards files help", string.Join(' ', menus));
        var view = Catalog.Menus.Single(menu => menu.Id == "view");
        Check.Same("Affichage", view.Title("fr", ActionCatalog.Windows));
        Check.Same("Présentation", view.Title("fr", ActionCatalog.Mac));
        Check.Same("Connexion", Catalog.Menus.Single(menu => menu.Id == "connection").Title("fr", ActionCatalog.Windows));
        // A language it does not have: English.
        Check.Same("Connection", Catalog.Menus.Single(menu => menu.Id == "connection").Title("es", ActionCatalog.Windows));
        Check.That(Catalog.Actions.Count > 60 && Catalog.Actions.All(action => Catalog.MenuOf(action) is not null && action.Titles.ContainsKey("en") && action.Titles.ContainsKey("fr")));
        Check.That(!Catalog.ActionsOn(ActionCatalog.Windows).Any(action => action.Id is "app.about" or "app.settings"));
        Check.That(Catalog.ActionsOn(ActionCatalog.Windows).Any(action => action.Id == "connection.quit"));
        // A submenu of the favourites: no command, no key, not among the shortcuts of the settings.
        var favourites = Catalog.Actions.Where(action => action.IsSubmenu).ToList();
        Check.Same("connection.open_bookmark connection.open_bookmark_new_window", string.Join(' ', favourites.Select(action => action.Id)));
        Check.That(favourites.All(action => action.Submenu == "favorites" && action.Mac is null && action.Windows is null && Table().Find(action.Id) is null));
    }

    public void EveryShortcutOfTheCatalogueIsWrittenAsItIsRead()
    {
        var count = 0;
        foreach (var written in Catalog.Actions.SelectMany(action => new[] { action.Mac, action.Windows }).OfType<string>())
        {
            Check.Same(written, Key(written).ToString());
            count++;
        }
        Check.That(count > 70);
        foreach (var bad in new[] { "", "ctrl+", "ctrl+ctrl+A", "meta+A", "ctrl+AB", "+A", "ctrl+ " }) Check.That(Shortcut.Parse(bad) is null, bad);
        Check.Same("ctrl+shift+D", Key("ctrl+shift+d").ToString());
        Check.Same("ctrl++", Key("ctrl++").ToString());
        Check.Same("ctrl+alt+shift+F2", Shortcut.Of(KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Ctrl, "f2")!.Value.ToString());
        Check.That(Key("Return").IsSameAs(Key("Enter")) && !Key("ctrl+Enter").IsSameAs(Key("Enter")));
    }

    public void WindowsCanBeAskedForEveryShortcutOfWindows()
    {
        foreach (var action in Catalog.ActionsOn(ActionCatalog.Windows))
            if (action.DefaultOn(ActionCatalog.Windows) is { } shortcut) Check.That(shortcut.Code is { } code && Shortcut.KeyOf(code) is { } back && Key(back).IsSameAs(new(KeyModifiers.None, shortcut.Key)), action.Id);
        Check.Same(188, Key("ctrl+,").Code);
        Check.Same((int)'D', Key("ctrl+D").Code);
        Check.Same(0x70, Key("F1").Code);
        Check.Same("Backspace", Shortcut.KeyOf(0x08));
        Check.Same(null, Shortcut.KeyOf(0x10));
        Check.That(Key("cmd+K").Code is not null && Shortcut.Parse("ctrl+é")!.Value.Code is null);
    }

    public void ShortcutsAreWrittenAsWindowsDoes()
    {
        var texts = new KeyTexts();
        Check.Same("Ctrl+Keys_Shift+D", Key("ctrl+shift+D").Display(texts));
        Check.Same("Ctrl+Alt+C", Key("ctrl+alt+C").Display(texts));
        Check.Same("Alt+←", Key("alt+Left").Display(texts));
        Check.Same("Keys_Delete", Key("Delete").Display(texts));
        Check.Same("Alt+Keys_Enter", Key("alt+Enter").Display(texts));
        Check.Same("Ctrl+,", Key("ctrl+,").Display(texts));
    }

    /// <summary>The rule of every client, and the defaults of Windows that keep it.</summary>
    public void TwoActionsShareAShortcutOnlyInTwoSections()
    {
        CatalogAction Of(string id) => Catalog.Actions.Single(action => action.Id == id);
        Check.That(ActionCatalog.MayShare(Of("boards.reply"), Of("messages.reply")));
        Check.That(!ActionCatalog.MayShare(Of("boards.reply"), Of("boards.quote")));
        Check.That(!ActionCatalog.MayShare(Of("boards.reply"), Of("connection.disconnect")));
        Check.That(!ActionCatalog.MayShare(Of("edit.find"), Of("view.errors")));
        var table = Table();
        Check.Same("", string.Join(", ", table.Clashes().Select(clash => $"{clash.One.Id} {clash.Other.Id}")));
        // The same for the Mac.
        var mac = new ShortcutTable(Catalog, ActionCatalog.Mac, [], new Dictionary<string, string>(), _ => { });
        Check.Same("", string.Join(", ", mac.Clashes().Select(clash => $"{clash.One.Id} {clash.Other.Id}")));
    }

    public void WhatWindowsKeepsCannotBeChanged()
    {
        var table = Table();
        foreach (var id in new[] { "connection.settings", "connection.close_window", "connection.quit" }) Check.That(table.IsFixed(id), id);
        Check.That(!table.IsFixed("connection.disconnect") && !table.IsFixed("chats.new_public"));
        Check.Same(KeyVerdict.Fixed, table.Weigh("connection.quit", Key("ctrl+Q")));
        Check.That(!table.Set("connection.close_window", Key("ctrl+Q")));
        Check.Same(KeyVerdict.Reserved, table.Weigh("connection.disconnect", Key("ctrl+V")));
        Check.Same(KeyVerdict.Reserved, table.Weigh("connection.disconnect", Key("alt+F4")));
        Check.That(!table.Set("connection.disconnect", Key("ctrl+Z")));
        Check.Same("ctrl+D", table.Of("connection.disconnect")!.Value.ToString());
        // Written by hand in the settings: counts for nothing.
        var written = Table(new() { ["connection.disconnect"] = "ctrl+C", ["connection.quit"] = "ctrl+Q", ["edit.find"] = "nonsense" });
        Check.Same("ctrl+D", written.Of("connection.disconnect")!.Value.ToString());
        Check.Same("alt+F4", written.Of("connection.quit")!.Value.ToString());
        Check.Same("ctrl+F", written.Of("edit.find")!.Value.ToString());
    }

    public void AShortcutTakenIsReplacedOnlyWhenAsked()
    {
        List<IReadOnlyDictionary<string, string>> kept = [];
        var table = Table(kept: kept);
        var changes = 0;
        table.Changed += () => changes++;
        Check.Same(KeyVerdict.Taken, table.Weigh("edit.chat_about", Key("ctrl+D")));
        Check.Same("connection.disconnect", table.Holders("edit.chat_about", Key("ctrl+D")).Single().Id);
        // Two sections: no conflict.
        Check.Same(KeyVerdict.Free, table.Weigh("messages.reply", Key("ctrl+R")));
        Check.Same(KeyVerdict.Free, table.Weigh("files.reload", Key("ctrl+R")));
        Check.Same(KeyVerdict.Taken, table.Weigh("files.reload", Key("Delete")));
        // A global one meets them all.
        Check.Same(2, table.Holders("edit.find", Key("ctrl+R")).Count);
        // Replaced: the other is left without one, and says so.
        Check.That(table.Set("edit.chat_about", Key("ctrl+D")));
        Check.That(table.Of("connection.disconnect") is null && table.IsLost("connection.disconnect") && table.IsChanged("connection.disconnect"));
        Check.That(table.IsChanged("edit.chat_about") && table.Of("edit.chat_about")!.Value.ToString() == "ctrl+D");
        Check.Same(1, changes);
        Check.Same("ctrl+D", kept[^1]["edit.chat_about"]);
        Check.Same("", kept[^1]["connection.disconnect"]);
        // Back as at first: the one that took it loses it.
        table.Reset("connection.disconnect");
        Check.That(table.Of("edit.chat_about") is null && !table.IsChanged("connection.disconnect") && !kept[^1].ContainsKey("connection.disconnect"));
        // None at all, for an action that had one.
        Check.That(table.Set("view.errors", null) && table.Of("view.errors") is null && kept[^1]["view.errors"] == "");
        // Given its own again: nothing is kept for it.
        Check.That(table.Set("view.errors", Key("ctrl+shift+E")) && !kept[^1].ContainsKey("view.errors"));
        // One that had none.
        Check.That(table.Set("chats.new_public", Key("ctrl+alt+P")) && table.Of("chats.new_public")!.Value.ToString() == "ctrl+alt+P");
        table.ResetAll();
        Check.That(kept[^1].Count == 0 && table.Of("chats.new_public") is null && table.Of("connection.disconnect")!.Value.ToString() == "ctrl+D" && table.Of("edit.chat_about")!.Value.ToString() == "ctrl+shift+D");
        Check.That(!table.Actions.Any(action => ClientActions.NotYet.ContainsKey(action.Id)) && table.Find("help.help") is null);
    }

    /// <summary>What was chosen comes back with the settings, and is seen by every window at once.</summary>
    public void TheShortcutsAreKeptInTheSettings()
    {
        using var stage = new Stage();
        var model = stage.Model;
        var seen = 0;
        model.Shortcuts.Changed += () => seen++;
        model.Shortcuts.Set("chats.leave", Key("ctrl+alt+Q"));
        Check.That(seen == 1 && model.Preferences.Shortcuts["chats.leave"] == "ctrl+alt+Q");
        var written = stage.Store.LoadPreferences();
        Check.Same("ctrl+alt+Q", written.Shortcuts["chats.leave"]);
        var again = ClientActions.Table(written.Shortcuts, _ => { });
        Check.Same("ctrl+alt+Q", again.Of("chats.leave")!.Value.ToString());
    }

    [GeneratedRegex("""^\s*\["([a-z_.]+)"\] = """, RegexOptions.Multiline)] private static partial Regex Wired();

    /// <summary>Each action of the catalogue for Windows does something in the menus, or is said to be missing, with why.</summary>
    public void EveryActionIsDoneOrSaidMissing()
    {
        var source = Path.Combine(Repository.Root, "App", "src", "Wired.App", "Menus.cs");
        if (!File.Exists(source)) throw new SkippedException("the sources are not here");
        var done = Wired().Matches(File.ReadAllText(source)).Select(match => match.Groups[1].Value).ToList();
        Check.Same(done.Count, done.Distinct().Count());
        var all = Catalog.ActionsOn(ActionCatalog.Windows).Select(action => action.Id).ToHashSet();
        Check.Same("", string.Join(' ', done.Where(id => !all.Contains(id))));
        Check.Same("", string.Join(' ', done.Where(ClientActions.NotYet.ContainsKey)));
        Check.Same("", string.Join(' ', all.Where(id => !done.Contains(id) && !ClientActions.NotYet.ContainsKey(id))));
        Check.That(ClientActions.NotYet.Keys.All(all.Contains) && ClientActions.NotYet.Values.All(why => why.Length > 20));
    }

    public void ASearchIgnoresCaseAccentsAndSpaces() => Check.Same("ctrl+majd", ClientActions.Folded("Ctrl + Maj D")) ;
}
