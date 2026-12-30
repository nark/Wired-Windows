using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.Desktop.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>The accounts, the bans, the log, the history and the settings of a server, for those who may.</summary>
public sealed partial class AdministrationView : UserControl
{
    private ServerModel? server;
    private SettingsDraft? shown;
    private bool isShowing;

    internal event Action<AccountDraft>? AccountAsked;
    internal event Action<AdministrationModel, AccountModel>? DeleteAsked;
    /// <summary>The address is filled in when the ban comes from a line that names one.</summary>
    internal event Action<AdministrationModel, string?>? BanAsked;
    internal event Action<ServerModel, PersonModel, ModerationKind>? ModerationAsked;
    internal event Action<LinkedServersModel, LinkedServerModel?, string>? LinksAsked;

    public AdministrationView()
    {
        InitializeComponent();
        var texts = Desk.Texts;
        (Period.Title, Period.Values) = (texts["Acts_Period"], () => [.. (Model?.History.Periods ?? []).Select((period, index) => new KeyValuePair<string, string>($"{index}", period.Text))]);
        Period.Picked += index => { if (Model is { } model && int.TryParse(index, out var at) && at < model.History.Periods.Count) model.History.Period = model.History.Periods[at]; ShowFilters(); };
        void Filter(PickList list, string key, Func<ActsList, ActsFilter> of)
        {
            (list.Title, list.AllText, list.Values) = (texts[$"Acts_{key}"], texts[$"ActsAll_{key}"], () => Model is { } model ? of(model.History).Values : []);
            list.Picked += value => { if (Model is { } model) of(model.History).Chosen = value; ShowFilters(); };
        }
        Filter(NickFilter, "Nick", history => history.Nick);
        Filter(LoginFilter, "Login", history => history.Login);
        Filter(AddressFilter, "Address", history => history.Address);
        Filter(CategoryFilter, "Category", history => history.Category);
        (LevelFilter.Title, LevelFilter.AllText, LevelFilter.Values) = (texts["Log_Level"], texts["Log_AllLevels"], () => Model is { } model ? [.. new uint[] { 3, 2, 1 }.Select(level => new KeyValuePair<string, string>($"{level}", model.FromLevelName(level)))] : []);
        (LogPeriodFilter.Title, LogPeriodFilter.AllText, LogPeriodFilter.Values) = (texts["Log_Period"], texts["LogPeriod_All"], () => Model is { } model
            ? [.. new[] { LogPeriod.LastHour, LogPeriod.Today, LogPeriod.Last24Hours, LogPeriod.Last7Days, LogPeriod.Day }.Select(period => new KeyValuePair<string, string>($"{period}", model.PeriodName(period)))] : []);
        LogPeriodFilter.Picked += period => { if (Model is { } model) model.LogPeriod = Enum.TryParse<LogPeriod>(period, out var chosen) ? chosen : LogPeriod.All; ShowFilters(); };
        LevelFilter.Picked += level => { if (Model is { } model) model.OnlyLevel = uint.TryParse(level, out var chosen) ? chosen : null; ShowFilters(); };
        (KindFilter.Title, KindFilter.AllText, KindFilter.Values) = (texts["Account_Kind"], texts["Account_AllKinds"], () => [new("users", texts["Account_OnlyUsers"]), new("groups", texts["Account_OnlyGroups"])]);
        Links.Asked += (links, one, act) => LinksAsked?.Invoke(links, one, act);
        Dashboard.PartAsked += part => { if (Model is { } model) model.Part = part; };
        Dashboard.BanAsked += address => { if (Model is { } model) BanAsked?.Invoke(model, address); };
        KindFilter.Picked += kind => { if (Model is { } model) model.OnlyGroups = kind is null ? null : kind == "groups"; ShowFilters(); };
    }

    private void ShowFilters()
    {
        if (Model is not { } model) return;
        var (isHistory, isLog, isAccounts) = (model.Part == AdministrationPart.Acts, model.Part == AdministrationPart.Log, model.Part == AdministrationPart.Accounts);
        Filters.Visibility = Paint.ShownIf(isHistory || isLog || isAccounts);
        foreach (var list in new[] { Period, NickFilter, LoginFilter, AddressFilter, CategoryFilter }) list.Visibility = Paint.ShownIf(isHistory);
        (LevelFilter.Visibility, KindFilter.Visibility) = (Paint.ShownIf(isLog), Paint.ShownIf(isAccounts));
        (LogPeriodFilter.Visibility, Consultations.Visibility) = (Paint.ShownIf(isLog), Paint.ShownIf(isHistory));
        LogDay.Visibility = Paint.ShownIf(isLog && model.LogPeriod == LogPeriod.Day);
        Consultations.IsChecked = model.History.ShowsConsultations;
        LogPeriodFilter.Choose(model.LogPeriod == LogPeriod.All ? null : $"{model.LogPeriod}", model.LogPeriod == LogPeriod.All ? null : model.PeriodName(model.LogPeriod));
        if (LogDay.Date?.Date != model.LogDay) LogDay.Date = model.LogDay;
        var history = model.History;
        Period.Choose($"{history.Periods.ToList().IndexOf(history.Period)}", history.Period.Text);
        foreach (var (list, filter) in new[] { (NickFilter, history.Nick), (LoginFilter, history.Login), (AddressFilter, history.Address), (CategoryFilter, history.Category) }) list.Choose(filter.Chosen, filter.ChosenText);
        LevelFilter.Choose(model.OnlyLevel is { } level ? $"{level}" : null, model.OnlyLevel is { } shown ? model.FromLevelName(shown) : null);
        KindFilter.Choose(model.OnlyGroups is { } groups ? groups ? "groups" : "users" : null, model.OnlyGroups is { } only ? Desk.Texts[only ? "Account_OnlyGroups" : "Account_OnlyUsers"] : null);
        ShowSummary();
    }

    /// <summary>What a period or the activity comes down to, under the list.</summary>
    private void ShowSummary()
    {
        var text = Model is not { } model ? null : model.Part == AdministrationPart.Activity ? model.Activity.Summary : model.Part == AdministrationPart.Acts && model.History.IsTruncated ? Desk.Texts["Acts_Truncated"] : null;
        (Summary.Text, Summary.Visibility) = (text ?? "", Paint.Shown(text));
    }
    internal void FocusSearch() { if (Tools.Visibility == Visibility.Visible) Search.Focus(FocusState.Keyboard); }

    internal AdministrationModel? Model => server?.Administration;

    internal ServerModel? Server
    {
        get => server;
        set
        {
            if (server == value) return;
            Follow(false);
            server = value;
            Follow(true);
            Dashboard.Server = value;
            Links.Server = value;
            Search.Text = Model?.Search ?? "";
            shown = null;
            Bindings.Update();
            Show();
        }
    }

    private void Follow(bool isOn)
    {
        if (Model is not { } model) return;
        model.PropertyChanged -= Changed;
        model.History.PropertyChanged -= PartChanged;
        model.Activity.PropertyChanged -= PartChanged;
        if (!isOn) return;
        model.PropertyChanged += Changed;
        model.History.PropertyChanged += PartChanged;
        model.Activity.PropertyChanged += PartChanged;
    }
    private void PartChanged(object? sender, PropertyChangedEventArgs e) { if (sender is ActivityList) ShowSummary(); else ShowFilters(); }

    // The model tells its last property last: everything is up to date by then.
    private void Changed(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName is nameof(AdministrationModel.CanSaveSettings) or "") Show(); }

    private void Show()
    {
        if (Model is not { } model) return;
        isShowing = true;
        if (!Parts.Items.Select(item => item.Tag).OfType<AdministrationPart>().SequenceEqual(model.Parts))
        {
            Parts.Items.Clear();
            foreach (var part in model.Parts) Parts.Items.Add(new SelectorBarItem { Text = Desk.Texts[$"Admin_{part}"], Tag = part });
        }
        Parts.SelectedItem = Parts.Items.FirstOrDefault(item => item.Tag is AdministrationPart part && part == model.Part);
        isShowing = false;

        var isDashboard = model.Part == AdministrationPart.Dashboard;
        var isLinks = model.Part == AdministrationPart.Links;
        var isPage = model.Part == AdministrationPart.Settings || isDashboard || isLinks;
        Links.Visibility = Paint.ShownIf(isLinks);
        (List.Visibility, Tools.Visibility) = (Paint.HiddenIf(isPage), Paint.HiddenIf(isPage));
        Dashboard.Visibility = Paint.ShownIf(isDashboard);
        if (isDashboard) Dashboard.Show();
        Settings.Visibility = Paint.ShownIf(model.Part == AdministrationPart.Settings && model.HasSettings);
        NewUser.Visibility = Paint.ShownIf(model.Part == AdministrationPart.Accounts && model.CanCreateUser);
        NewGroup.Visibility = Paint.ShownIf(model.Part == AdministrationPart.Accounts && model.CanCreateGroup);
        NewBan.Visibility = Paint.ShownIf(model.Part == AdministrationPart.Bans && model.CanAddBan);
        OnlyTransfers.Visibility = Paint.ShownIf(model.Part == AdministrationPart.Activity);
        OnlyTransfers.IsChecked = model.Activity.OnlyTransfers;
        // Forgotten from the list itself.
        if (model.Search.Length == 0 && Search.Text.Trim().Length > 0) Search.Text = "";
        var (template, items) = model.Part switch
        {
            AdministrationPart.Accounts => ("AccountTemplate", (object)model.Accounts), AdministrationPart.Activity => ("ActivityTemplate", model.Activity.Shown), AdministrationPart.Bans => ("BanTemplate", model.Bans),
            AdministrationPart.Log => ("LogTemplate", model.Log), _ => ("ActTemplate", model.Acts),
        };
        if (!isPage && !ReferenceEquals(List.ItemTemplate, Resources[template])) { List.ItemsSource = null; List.ItemTemplate = (DataTemplate)Resources[template]; }
        if (!isPage && !ReferenceEquals(List.ItemsSource, items)) List.ItemsSource = items;
        ShowFilters();
        if (model.Part == AdministrationPart.Settings && model.Settings is { } settings && shown != settings) Fill(settings);
        Save.IsEnabled = model.CanSaveSettings;
    }

    private void PartChosen(SelectorBar sender, SelectorBarSelectionChangedEventArgs e) { if (!isShowing && Model is { } model && sender.SelectedItem?.Tag is AdministrationPart part) model.Part = part; }
    private void SearchChanged(object sender, TextChangedEventArgs e) { if (Model is { } model) model.Search = Search.Text; }
    private void ReloadClicked(object sender, RoutedEventArgs e) => Model?.Shelf.Load();
    private void NewUserClicked(object sender, RoutedEventArgs e) => Model?.Create(isGroup: false, Given);
    private void NewGroupClicked(object sender, RoutedEventArgs e) => Model?.Create(isGroup: true, Given);
    private void NewBanClicked(object sender, RoutedEventArgs e) { if (Model is { } model) BanAsked?.Invoke(model, null); }
    private void ConsultationsClicked(object sender, RoutedEventArgs e) { if (Model is { } model) model.History.ShowsConsultations = Consultations.IsChecked == true; }
    private void LogDayChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs e) { if (Model is { } model && sender.Date is { } day) model.LogDay = day.Date; }
    private void Given(AccountDraft? draft, string? problem) { if (draft is not null) AccountAsked?.Invoke(draft); else if (problem is not null) server?.Say(problem); }
    private void RowClicked(object sender, ItemClickEventArgs e) { if (e.ClickedItem is AccountModel account && Model is { } model && model.CanEdit(account)) model.Edit(account, Given); }

    private static void Item(MenuFlyout menu, string key, bool isShown, Action action)
    {
        if (!isShown) return;
        var item = new MenuFlyoutItem { Text = Desk.Texts[key] };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private void AccountMenuOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        if (menu.Target.DataContext is not AccountModel account || Model is not { } model) return;
        Item(menu, "AccountMenu_Edit", model.CanEdit(account), () => model.Edit(account, Given));
        Item(menu, account.IsGroup ? "AccountMenu_NewGroupLike" : "AccountMenu_NewUserLike", account.IsGroup ? model.CanCreateGroup : model.CanCreateUser, () => model.CreateLike(account, Given));
        Item(menu, "AccountMenu_Delete", model.CanDelete(account), () => DeleteAsked?.Invoke(model, account));
        Item(menu, "LineMenu_Copy", true, () => Desk.Copy(account.Name));
    }

    private void OnlyTransfersClicked(object sender, RoutedEventArgs e) { if (Model is { } model) model.Activity.OnlyTransfers = OnlyTransfers.IsChecked == true; }

    private void ActivityMenuOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        if (menu.Target.DataContext is not ActivityModel one || server is not { } here) return;
        Item(menu, "PersonMenu_Disconnect", one.Person.CanBeDisconnected && !one.IsServer, () => ModerationAsked?.Invoke(here, one.Person, ModerationKind.Disconnect));
        Item(menu, "PersonMenu_Ban", one.Person.CanBeBanned && !one.IsServer, () => ModerationAsked?.Invoke(here, one.Person, ModerationKind.Ban));
        Item(menu, "ActivityMenu_CopyPath", one.Path is not null, () => Desk.Copy(one.Path!));
        Item(menu, "LineMenu_Copy", one.Path is null, () => Desk.Copy(one.Nick));
    }

    private void LogMenuOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        if (menu.Target.DataContext is not LogLineModel line || Model is not { } model) return;
        Item(menu, "LogMenu_Around", true, () => { model.ShowAround(line); Search.Text = ""; ShowFilters(); });
        Item(menu, "LineMenu_Copy", true, () => Desk.Copy($"{line.Time}\t{line.LevelText}\t{line.Text}"));
    }

    private void ActMenuOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        if (menu.Target.DataContext is not ActModel act || Model is not { } model) return;
        var (login, address) = (act.Login, act.Address);
        if (login.Length > 0) Item(menu, "ActMenu_OnlyAccount", true, () => { model.History.Login.Chosen = login; ShowFilters(); });
        if (address.Length > 0) Item(menu, "ActMenu_OnlyAddress", true, () => { model.History.Address.Chosen = address; ShowFilters(); });
        Item(menu, "LineMenu_Copy", true, () => Desk.Copy(act.ToString()));
        if (address.Length > 0) Item(menu, "ActMenu_Ban", model.CanAddBan, () => BanAsked?.Invoke(model, address));
    }

    private void BanMenuOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        if (menu.Target.DataContext is not BanModel ban || Model is not { } model) return;
        Item(menu, "BanMenu_Lift", model.CanRemoveBan, () => model.RemoveBan(ban, problem => { if (problem is not null) server?.Say(problem); }));
        Item(menu, "LineMenu_Copy", true, () => Desk.Copy(ban.Address));
    }

    // Settings

    private async void Fill(SettingsDraft settings)
    {
        shown = settings;
        (ServerName.Text, About.Text, Trackers.ItemsSource, Categories.Text) = (settings.Name, settings.Description, settings.Trackers, settings.Categories);
        (Downloads.Value, Uploads.Value, DownloadSpeed.Value, UploadSpeed.Value) = (settings.Downloads, settings.Uploads, settings.DownloadSpeed, settings.UploadSpeed);
        (Registers.IsOn, IsTracker.IsOn) = (settings.Registers, settings.IsTracker);
        Limits.Text = settings.LimitsAbout;
        Banner.Source = settings.Banner is { } data ? await Paint.Picture(data) : null;
        Banner.Visibility = Paint.ShownIf(Banner.Source is not null);
    }

    private async void BannerClicked(object sender, RoutedEventArgs e)
    {
        if (shown is not { } settings || await Desk.PickPicture() is not { } path || await Paint.BannerFrom(path) is not { } banner) return;
        settings.Banner = banner;
        Banner.Source = await Paint.Picture(banner);
        Banner.Visibility = Paint.ShownIf(Banner.Source is not null);
    }

    private void AddTrackerClicked(object sender, RoutedEventArgs e) => shown?.Trackers.AddOne();
    private void RemoveTrackerClicked(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not RegistrationDraft one) return;
        shown?.Trackers.Remove(one);
        // The button that had the focus is gone.
        AddTracker.Focus(FocusState.Programmatic);
    }
#pragma warning disable CA1822 // The code made from the XAML calls it on the view.
    private void TrackerPasswordChanged(object sender, RoutedEventArgs e) { if (sender is PasswordBox { DataContext: RegistrationDraft one } box && box.Password.Length > 0) one.Password = box.Password; }
#pragma warning restore CA1822

    private void SaveClicked(object sender, RoutedEventArgs e)
    {
        if (shown is not { } settings) return;
        (settings.Name, settings.Description, settings.Categories) = (ServerName.Text, About.Text.ReplaceLineEndings("\n"), Categories.Text);
        (settings.Downloads, settings.Uploads, settings.DownloadSpeed, settings.UploadSpeed) = (Downloads.Value, Uploads.Value, DownloadSpeed.Value, UploadSpeed.Value);
        (settings.Registers, settings.IsTracker) = (Registers.IsOn, IsTracker.IsOn);
        Save.IsEnabled = false;
        settings.Save(problem =>
        {
            Save.IsEnabled = true;
            Outcome.Text = problem ?? Desk.Texts["Settings_Saved"];
        });
    }
}
