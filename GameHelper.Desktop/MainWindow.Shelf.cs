using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GameHelper.Desktop;

/// <summary>Shelf browsing: layout, ordering, filters, the collapsible details and the actions reached from a game.</summary>
public partial class MainWindow
{
    private string _filter = "all";
    private string? _genre;

    private ShelfView View => _model.View.Current;
    private bool Browsing => !_showStatistics && !_showGlobalSettings;

    private void OnLayout(object sender, RoutedEventArgs e) => SetLayout((string)((Button)sender).Tag);
    private void SetLayout(string layout)
    {
        _layout = layout;
        _model.View.Save(View with { Look = layout });
        // Clear first: changing template, panel and container style one by one would realize the shelf three times.
        GameList.ItemsPanel = (ItemsPanelTemplate)Resources[layout switch { "grid" => "CardsPanel", "list" => "RowsPanel", _ => "SpinesPanel" }];
        GameList.ItemContainerStyle = (Style)Resources[layout switch { "grid" => "CardItem", "list" => "RowItem", _ => "SpineItem" }];
        GameList.ItemTemplate = (DataTemplate)Resources[layout switch { "grid" => "CardTemplate", "list" => "RowTemplate", _ => "SpineTemplate" }];
        // Cards carry their own right gap; letting it run past the page edge keeps the last column flush.
        GameList.Margin = new Thickness(0, 0, layout == "grid" ? -CardColumnGap : 0, 0);
        ListHeader.Visibility = layout == "list" ? Visibility.Visible : Visibility.Collapsed;
        ArrangeShelf(); UpdateStudioGeometry();
    }

    /// <summary>Sections describe the whole collection, so they step aside for a search, an explicit order or the plain list.</summary>
    private void ArrangeShelf()
    {
        _model.ArrangeShelf(View.Sort, View.Sort == "recent" && _layout != "list" && string.IsNullOrWhiteSpace(_model.Search));
        NowRow.Visibility = string.IsNullOrWhiteSpace(_model.Search) && !_model.InAdultCollection ? Visibility.Visible : Visibility.Collapsed;
        UpdateShelfTools();
    }
    private void UpdateShelfTools()
    {
        var group = _model.InstallationGroup;
        foreach (var button in new[] { SpineLayout, GridLayout, ListLayout }) Mark(button, (string)button.Tag == _layout);
        Mark(AllGroup, group == "all" && _filter == "all" && _genre is null); Mark(InstalledGroup, group == "installed");
        Mark(PadType, _filter == "pad"); Mark(HdrType, _filter == "hdr");
        GenreButton.Content = (_genre ?? "类型") + " ▾"; Mark(GenreButton, _genre is not null);
        GenreButton.Visibility = _model.InAdultCollection ? Visibility.Collapsed : Visibility.Visible;
        SortButton.Content = View.Sort switch { "time" => "按时长", "name" => "按名称", _ => "按最近玩" } + " ▾";
        var extra = group switch { "missing" => "不在本机", "unknown" => "状态待确认", _ => _filter switch { "unsupported" => "不支持手柄", "speed" => "用了变速", _ => null } };
        FilterButton.Content = (extra ?? "更多筛选") + " ▾"; Mark(FilterButton, extra is not null);
    }
    private static void Mark(Button button, bool on)
    {
        if (on) button.SetResourceReference(BackgroundProperty, "SelectedSurface"); else button.Background = Brushes.Transparent;
        button.SetResourceReference(ForegroundProperty, on ? "TextPrimary" : "Muted");
        System.Windows.Automation.AutomationProperties.SetItemStatus(button, on ? "已选" : string.Empty);
    }
    private bool _searching;
    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        // The box raises this while the window is still being constructed.
        if (!IsInitialized || _model is null) return;
        if (!Browsing) Navigate(false);
        var searching = !string.IsNullOrWhiteSpace(SearchBox.Text);
        if (searching == _searching) return;
        _searching = searching;
        Dispatcher.BeginInvoke(new Action(ArrangeShelf), DispatcherPriority.DataBind);
    }
    private void SetFilter(string filter) { _filter = filter; _model.SetFilter(filter); UpdateShelfTools(); }
    private void OnFilter(object sender, RoutedEventArgs e) { var filter = (string)((Button)sender).Tag; SetFilter(_filter == filter ? "all" : filter); }
    private void OnInstalledOnly(object sender, RoutedEventArgs e) => SetInstallationGroup(_model.InstallationGroup == "installed" ? "all" : "installed");
    private void OnAllGames(object sender, RoutedEventArgs e) { if (!_model.InAdultCollection) SelectGenre(null); SetFilter("all"); SetInstallationGroup("all"); }
    private void SetInstallationGroup(string group) { _model.SetInstallationGroup(group); UpdateShelfTools(); }
    private void SelectGenre(string? genre)
    {
        _genre = genre == LibraryViewModel.AdultCollection ? null : genre;
        _model.SetGenre(genre); ArrangeShelf();
    }
    private void OnGenreMenu(object sender, RoutedEventArgs e) => ShowMenu(sender,
        [new("所有类型", (_, _) => SelectGenre(null), _genre is null), .. _model.GenreGroups.Where(group => group.Name != LibraryViewModel.AdultCollection && group.Count > 0)
            .Select(group => new MenuEntry($"{group.Name}  {group.Count}", (_, _) => SelectGenre(group.Name), _genre == group.Name))]);
    private void OnSortMenu(object sender, RoutedEventArgs e) => ShowMenu(sender, [Sort("recent", "按最近玩"), Sort("time", "按时长"), Sort("name", "按名称")]);
    private MenuEntry Sort(string sort, string label) => new(label, (_, _) => { _model.View.Save(View with { Sort = sort }); ArrangeShelf(); }, View.Sort == sort);
    private void OnFiltersMenu(object sender, RoutedEventArgs e) => ShowMenu(sender, [Group("missing", "不在本机"), Group("unknown", "状态待确认"),
        Capability("unsupported", "不支持手柄"), Capability("speed", "用了变速"), new("清除筛选", OnAllGames)]);
    private MenuEntry Group(string group, string label) => new(label, (_, _) => SetInstallationGroup(_model.InstallationGroup == group ? "all" : group), _model.InstallationGroup == group);
    private MenuEntry Capability(string filter, string label) => new(label, (_, _) => SetFilter(_filter == filter ? "all" : filter), _filter == filter);

    private void OpenPrivateCollection(object sender, RoutedEventArgs e)
    {
        if (!_model.PrivateCollection.IsUnlocked && !PrivateCollectionPasswordWindow.Enter(this, _model.PrivateCollection)) return;
        Navigate(false); _model.Search = string.Empty;
        SelectGenre(LibraryViewModel.AdultCollection); SetFilter("all"); SetInstallationGroup("all");
    }

    // Details: one panel that follows the selection and remembers whether it is wanted.
    private void ShowDetails(bool show) { _model.View.Save(View with { Details = show }); UpdateDetails(); }
    private void OnHideDetails(object sender, RoutedEventArgs e) => ShowDetails(false);
    private void UpdateDetails()
    {
        var visible = Browsing && View.Details && _model.HasSelection;
        DetailCard.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible) _ = _model.LoadSelectedSessionsAsync();
    }
    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(LibraryViewModel.Selected): DetailScroll.ScrollToTop(); UpdateDetails(); break;
            case nameof(LibraryViewModel.HasSelection): UpdateDetails(); break;
            case nameof(LibraryViewModel.InstallationGroup): UpdateShelfTools(); break;
        }
    }

    private void OnShelfClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemAt(e.OriginalSource) is null || Ancestor<CheckBox>(e.OriginalSource) is not null) return;
        if (!View.Details) ShowDetails(true);
    }
    private void OnPosterMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ClickCount != 2 || Ancestor<CheckBox>(e.OriginalSource) is not null) return;
        LaunchSelected();
    }
    /// <summary>A running game is brought forward; starting it twice is never what a second launch means.</summary>
    private void LaunchSelected()
    {
        if (_model.Selected is { IsRunning: true } running) _ = _model.FocusGameAsync(running);
        else if (_model.Selected is { CannotStart: true } away) { ShowDetails(true); _model.Status = $"《{away.Name}》{away.PresenceLabel}，不能启动。"; }
        else _model.LaunchFromPoster();
    }
    private void OnShelfMenu(object sender, MouseButtonEventArgs e)
    {
        if (ItemAt(e.OriginalSource)?.DataContext is not LibraryGameItem game) return;
        _model.Selected = game; e.Handled = true;
        var busy = !_model.Ready;
        List<MenuEntry> entries = game.IsRunning
            ? [new("回到游戏", (_, _) => _ = _model.FocusGameAsync(game)), new("结束游戏…", OnStopGame)]
            : game.CannotStart ? [new("指定程序位置…", OnLocate, Enabled: !busy)]
            : [new("启动", (_, _) => _model.LaunchFromPoster(), Enabled: _model.LaunchCommand.CanExecute(null))];
        entries.AddRange([new("打开 HDR", (_, _) => _ = _model.SetOptionAsync(game, "hdr", !game.Hdr), game.Hdr, !busy),
            new("启动 DS4Windows", (_, _) => _ = _model.SetOptionAsync(game, "ds4", !game.UseDs4Windows), game.UseDs4Windows, !busy),
            new("写手帐…", OnEditJournal), new("每局评分与想法…", OnRatingHistory), new("换海报…", OnPoster, Enabled: !busy),
            new("游戏设置…", OnSettings), new("从游戏库移除…", OnRemove, Enabled: !busy)]);
        ShowMenu(GameList, entries, atPointer: true);
    }
    private static ListBoxItem? ItemAt(object source) => Ancestor<ListBoxItem>(source);
    private static T? Ancestor<T>(object source) where T : DependencyObject
    {
        for (var node = source as DependencyObject; node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (node is T match) return match;
        return null;
    }

    private void OnShelfKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is CheckBox) return;
        switch (e.Key)
        {
            case Key.Left: MoveSelection(-1); break;
            case Key.Right: MoveSelection(1); break;
            case Key.Up: MoveVertically(false); break;
            case Key.Down: MoveVertically(true); break;
            case Key.Enter: LaunchSelected(); break;
            default: return;
        }
        e.Handled = true;
    }
    private void MoveSelection(int offset)
    {
        if (GameList.Items.Count == 0) return;
        Select(GameList.SelectedIndex < 0 ? 0 : Math.Clamp(GameList.SelectedIndex + offset, 0, GameList.Items.Count - 1));
    }
    private void MoveVertically(bool down)
    {
        var areas = GameList.Items.Cast<object>().Select(item => GameList.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem { IsVisible: true } container
            ? container.TransformToAncestor(GameList).TransformBounds(new Rect(container.RenderSize)) : Rect.Empty).ToArray();
        if (areas.Length == 0 || areas.Any(area => area.IsEmpty)) return;
        Select(ShelfNavigation.Vertical(areas, GameList.SelectedIndex, down));
    }
    private void Select(int index)
    {
        if (index < 0) return;
        GameList.SelectedIndex = index;
        if (GameList.ItemContainerGenerator.ContainerFromItem(GameList.SelectedItem) is ListBoxItem container) { container.BringIntoView(); container.Focus(); }
    }

    // Now playing / recently played.
    private void Reveal(LibraryGameItem game)
    {
        Navigate(false);
        if (!GameList.Items.Contains(game)) { _model.Search = string.Empty; if (!_model.InAdultCollection) SelectGenre(null); SetFilter("all"); SetInstallationGroup("all"); }
        _model.Selected = game;
        Dispatcher.BeginInvoke(new Action(() => GameList.ScrollIntoView(game)), DispatcherPriority.Loaded);
    }
    private void OnFeatured(object sender, MouseButtonEventArgs e)
    {
        if (Ancestor<Button>(e.OriginalSource) is null && _model.FeaturedGame is { } game) { Reveal(game); ShowDetails(true); }
    }
    private void OnRunningChip(object sender, RoutedEventArgs e) { if (_model.RunningGame is { } game) { Reveal(game); ShowDetails(true); } }
    private void OnWeekGame(object? sender, string key)
    {
        if (_model.FindOrdinaryGame(key) is { } game) { Reveal(game); ShowDetails(true); }
    }
    private void OnContinue(object sender, RoutedEventArgs e)
    {
        if (_model.FeaturedGame is not { } game) return;
        Reveal(game); LaunchSelected();
    }
    private async void OnFocusGame(object sender, RoutedEventArgs e) { if (_model.Selected is { IsRunning: true } game) await _model.FocusGameAsync(game); }
    private async void OnStopGame(object sender, RoutedEventArgs e)
    {
        if (_model.Selected is not { IsRunning: true } game) return;
        if (MessageBox.Show(this, $"结束《{game.Name}》？没有存档的进度会丢失。", "结束游戏", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            await _model.StopGameAsync(game);
    }
    private async void OnLocate(object sender, RoutedEventArgs e)
    {
        if (_model.Selected is not { } game) return;
        var dialog = new OpenFileDialog { Title = $"《{game.Name}》现在在哪里？", Filter = "游戏程序|*.exe", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) await _model.RelocateAsync(game, dialog.FileName);
    }
    private async void OnOption(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: LibraryGameItem game, Tag: string option } box) await _model.SetOptionAsync(game, option, box.IsChecked == true);
    }
    private async void OnJournalTag(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: JournalTag tag })
            try { await _model.SetSelectedTagAsync(tag.Name, !tag.IsOn); }
            catch (Exception ex) { _model.Status = "手帐未能保存：" + ex.Message; }
    }

    internal sealed record MenuEntry(string Label, RoutedEventHandler Action, bool Checked = false, bool Enabled = true);
    private static void ShowMenu(object sender, IEnumerable<MenuEntry> entries, bool atPointer = false)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = atPointer ? System.Windows.Controls.Primitives.PlacementMode.MousePoint : System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.SetResourceReference(BackgroundProperty, "TooltipSurface"); menu.SetResourceReference(ForegroundProperty, "TextPrimary");
        foreach (var entry in entries)
        {
            // MenuItem treats "_" as an access-key marker, and paths or game names may contain it.
            var item = new MenuItem { Header = entry.Label.Replace("_", "__"), IsChecked = entry.Checked, IsEnabled = entry.Enabled };
            item.Click += entry.Action; menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
}
