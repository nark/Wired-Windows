using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>To hide someone, to show them again and to report them: at the foot of the menus of a person, a message, a thread and a post, always with the same words.</summary>
internal static class PersonActs
{
    /// <param name="person">Null for what is the user's own: nothing is added.</param>
    public static void Add(MenuFlyout menu, ServerModel server, Concerned? person, Action<ServerModel, Concerned> report)
    {
        if (person is null) return;
        // Symbols where the others have them.
        var hasSymbols = menu.Items.OfType<MenuFlyoutItem>().All(item => item.Icon is not null);
        if (menu.Items.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        void Item(string text, string glyph, Action action, string? tip = null)
        {
            var item = new MenuFlyoutItem { Text = text };
            if (hasSymbols) item.Icon = new FontIcon { Glyph = glyph };
            if (tip is not null) ToolTipService.SetToolTip(item, tip);
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        if (server.IsHidden(person)) Item(Desk.Texts.Format("Hiding_Show", person.Name), "\uE7B3", () => server.ShowAgain(person));
        else if (server.CanHide(person)) Item(Desk.Texts.Format("Hiding_Hide", person.Name), "\uED1A", () => server.Hide(person), Desk.Texts["Hiding_About"]);
        if (server.IsOnline) Item(Desk.Texts["Report_Menu"], "\uE7C1", () => report(server, person));
    }
}
