using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GameHelper.Core.Models;
using Microsoft.Win32;

namespace GameHelper.Desktop;

public partial class MainWindow : Window
{
    private ConsoleModeWindow? _consoleMode;
    internal void OpenConsoleMode()
    {
        if (_consoleMode is not null) { WindowForegroundActivation.Restore(_consoleMode); return; }
        _consoleMode = new ConsoleModeWindow(this, _model);
        _consoleMode.Closed += (_,_) => _consoleMode = null;
        WindowForegroundActivation.Restore(_consoleMode);
    }
    private void OnConsoleMode(object sender, RoutedEventArgs e) => OpenConsoleMode();
    private void OnEmptyAction(object sender, RoutedEventArgs e)
    {
        if (_model.IsCatalogEmpty) OnAddMenu(sender, e);
        else
        {
            var clearAll = string.IsNullOrWhiteSpace(_model.Search);
            _model.ClearLibraryFilters();
            if (clearAll)
            {
                _genre = null; _filter = "all"; ArrangeShelf();
            }
        }
    }

    private void OnAddAction(object sender, RoutedEventArgs e) => _model.Selected?.ActionEditor.Add();
    private void OnRemoveAction(object sender, RoutedEventArgs e)
    { if (sender is FrameworkElement { DataContext: GameActionItem item }) _model.Selected?.ActionEditor.Remove(item); }
    private void OnMoveActionUp(object sender, RoutedEventArgs e)
    { if (sender is FrameworkElement { DataContext: GameActionItem item }) _model.Selected?.ActionEditor.Move(item, -1); }
    private void OnMoveActionDown(object sender, RoutedEventArgs e)
    { if (sender is FrameworkElement { DataContext: GameActionItem item }) _model.Selected?.ActionEditor.Move(item, 1); }
    private void OnChooseAction(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: GameActionItem item }) return;
        var dialog = new OpenFileDialog { Filter = "程序 (*.exe)|*.exe" };
        if (dialog.ShowDialog(this) == true) item.Path = dialog.FileName;
    }

    private void OnRatingHistory(object sender, RoutedEventArgs e)
    {
        if (_model.Selected is { } game) new SessionReviewWindow(_model.Library, game.DataKey, game.Name) { Owner = this }.ShowDialog();
    }
    private readonly LibraryViewModel _model;
    private readonly MainWindowLaunchWindowHandoff _launchHandoff;
    private readonly DispatcherTimer _refreshTimer;
    private bool _showStatistics;
    private bool _showGlobalSettings;
    private string _layout = "spine";

    // Poster geometry is fixed; a wider window gains columns instead of stretching cards.
    // Keep these values in sync with CardTemplate and CardsPanel in MainWindow.xaml.
    internal const double CardWidth = 164;
    internal const double CardHeight = 246;
    internal const double CardColumnGap = 16;
    internal const double CardItemWidth = CardWidth + CardColumnGap;
    public static readonly DependencyProperty CardColumnsProperty = DependencyProperty.Register(nameof(CardColumns), typeof(int), typeof(MainWindow), new PropertyMetadata(4));
    public int CardColumns { get => (int)GetValue(CardColumnsProperty); set => SetValue(CardColumnsProperty, value); }
    public static readonly DependencyProperty CardPosterHeightProperty = DependencyProperty.Register(nameof(CardPosterHeight), typeof(double), typeof(MainWindow), new PropertyMetadata(CardHeight));
    public double CardPosterHeight { get => (double)GetValue(CardPosterHeightProperty); set => SetValue(CardPosterHeightProperty, value); }
    public static readonly DependencyProperty DetailWidthProperty = DependencyProperty.Register(nameof(DetailWidth), typeof(double), typeof(MainWindow), new PropertyMetadata(340d));
    public double DetailWidth { get => (double)GetValue(DetailWidthProperty); set => SetValue(DetailWidthProperty, value); }
    public static readonly DependencyProperty ContentInsetsProperty = DependencyProperty.Register(nameof(ContentInsets), typeof(Thickness), typeof(MainWindow), new PropertyMetadata(new Thickness(26, 20, 26, 26)));
    public Thickness ContentInsets { get => (Thickness)GetValue(ContentInsetsProperty); set => SetValue(ContentInsetsProperty, value); }
    public static readonly DependencyProperty SearchWidthProperty = DependencyProperty.Register(nameof(SearchWidth), typeof(double), typeof(MainWindow), new PropertyMetadata(260d));
    public double SearchWidth { get => (double)GetValue(SearchWidthProperty); set => SetValue(SearchWidthProperty, value); }
    public static readonly DependencyProperty ChipNameWidthProperty = DependencyProperty.Register(nameof(ChipNameWidth), typeof(double), typeof(MainWindow), new PropertyMetadata(220d));
    public double ChipNameWidth { get => (double)GetValue(ChipNameWidthProperty); set => SetValue(ChipNameWidthProperty, value); }
    public static readonly DependencyProperty WeekWidthProperty = DependencyProperty.Register(nameof(WeekWidth), typeof(GridLength), typeof(MainWindow), new PropertyMetadata(new GridLength(290)));
    public GridLength WeekWidth { get => (GridLength)GetValue(WeekWidthProperty); set => SetValue(WeekWidthProperty, value); }
    public static readonly DependencyProperty GenreColumnProperty = DependencyProperty.Register(nameof(GenreColumn), typeof(GridLength), typeof(MainWindow), new PropertyMetadata(new GridLength(150)));
    public GridLength GenreColumn { get => (GridLength)GetValue(GenreColumnProperty); set => SetValue(GenreColumnProperty, value); }
    public static readonly DependencyProperty TimeColumnProperty = DependencyProperty.Register(nameof(TimeColumn), typeof(GridLength), typeof(MainWindow), new PropertyMetadata(new GridLength(160)));
    public GridLength TimeColumn { get => (GridLength)GetValue(TimeColumnProperty); set => SetValue(TimeColumnProperty, value); }
    public static readonly DependencyProperty ListNameWidthProperty = DependencyProperty.Register(nameof(ListNameWidth), typeof(double), typeof(MainWindow), new PropertyMetadata(300d));
    public double ListNameWidth { get => (double)GetValue(ListNameWidthProperty); set => SetValue(ListNameWidthProperty, value); }
    /// <summary>Number of fixed-width cards that fit on one wrapped row.</summary>
    /// <remarks>CardsPanel offsets the default ListBox template's 2 DIP side padding, so this matches the real wrapped row.</remarks>
    internal static int CardColumnsFor(double gameListWidth) =>
        Math.Max(1, (int)(gameListWidth / CardItemWidth));

    private void UpdateStudioGeometry()
    {
        var narrow = ActualWidth <= 1100;
        CardPosterHeight = CardHeight;
        DetailWidth = Math.Clamp(ActualWidth * .27, 296, 360);
        SearchWidth = narrow ? 180 : 260; ChipNameWidth = narrow ? 110 : 220;
        if (GameList.ActualWidth <= 0) return;
        var shelf = GameList.ActualWidth;
        CardColumns = CardColumnsFor(shelf);
        WeekWidth = new GridLength(shelf < 700 ? 230 : 290);
        // The list gives up genres first, then the time bars, so names and switches always stay readable.
        GenreColumn = new GridLength(shelf < 800 ? 0 : 150); TimeColumn = new GridLength(shelf < 680 ? 58 : 160);
        ListNameWidth = Math.Max(90, shelf - 20 - 40 - GenreColumn.Value - TimeColumn.Value - 88 - 58 - 92 - 100);
    }

    private void OnGameListSizeChanged(object sender, SizeChangedEventArgs e) => UpdateStudioGeometry();

    public MainWindow(LibraryViewModel model)
    {
        _model = model;
        InitializeComponent();
        _launchHandoff = new MainWindowLaunchWindowHandoff(this, GameList);
        _model.LaunchWindowHandoff = _launchHandoff;
        SizeChanged += (_, _) => UpdateStudioGeometry();
        Loaded += (_, _) => { UpdateStudioGeometry(); };
        DataContext = model;
        model.PropertyChanged += OnSettingsSelectionChanged;
        UpdateThemeButton();
        model.PropertyChanged += OnModelChanged;
        _model.SetInstallationGroup("all");
        SetLayout(View.Look); UpdateDetails();
        StatisticsPage.DataContext = model.Statistics;
        StatisticsPage.Connect(model.Library, model.ReportWithJournal);
        GlobalSettingsPage.Connect(model.Library);
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _refreshTimer.Tick += OnTick;
        _refreshTimer.Start();
        PreviewKeyDown += OnKeyboard;
        Loaded += (_, _) => ConnectControllerLifecycle();
        var closingAfterSave = false;
        Closing += async (_, args) =>
        {
            if (closingAfterSave) return;
            args.Cancel = true;
            IsEnabled = false;
            _refreshTimer.Stop();
            try { await _model.FlushDraftsAsync(); closingAfterSave = true; Dispatcher.BeginInvoke(new Action(Close)); }
            catch (InvalidOperationException ex) { IsEnabled = true; _refreshTimer.Start(); MessageBox.Show(this, ex.Message, "草稿未保存"); }
        };
        Closed += (_, _) => { _model.PropertyChanged -= OnSettingsSelectionChanged; _model.PropertyChanged -= OnModelChanged; _refreshTimer.Stop(); _refreshTimer.Tick -= OnTick; DisconnectControllerLifecycle(); _model.Dispose(); };
    }

    private void UpdateThemeButton() => ThemeButton.ToolTip = (Application.Current as App)?.Theme?.IsLight == true ? "换成深色" : "换成浅色";

    private async void OnTheme(object sender, RoutedEventArgs e)
    {
        if ((Application.Current as App)?.Theme is not { } theme) return;
        try { await theme.SetAsync(!theme.IsLight); UpdateThemeButton(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        { _model.Status = "主题偏好未能保存：" + ex.Message; }
    }

    private async void OnTick(object? sender, EventArgs e) { if (_launchHandoff.Tracking || !_showStatistics) await _model.RefreshAsync(); }
    private void Navigate(bool statistics) => ShowPage(statistics, false);
    private void ShowPage(bool statistics, bool settings)
    {
        if (_showStatistics == statistics && _showGlobalSettings == settings) return;
        _showStatistics = statistics; _showGlobalSettings = settings;
        Title = statistics ? "GameHelper · 档案" : settings ? "GameHelper · 设置" : "GameHelper · 游戏库";
        StatisticsPage.Visibility = statistics ? Visibility.Visible : Visibility.Collapsed;
        GlobalSettingsPage.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        LibraryPage.Visibility = Browsing ? Visibility.Visible : Visibility.Collapsed;
        SettingsBar.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        LibraryNav.Tag = Browsing ? "current" : null; StatisticsNav.Tag = statistics ? "current" : null; GlobalSettingsNav.Tag = settings ? "current" : null;
        WorkspaceScroll.ScrollToTop(); UpdateDetails();
    }
    private async void OnGlobalSettings(object sender, RoutedEventArgs e) { LeavePrivateCollection(); ShowPage(false, true); await GlobalSettingsPage.EnsureLoadedAsync(); }
    internal Task ShowSettingsForSnapshotAsync() { ShowPage(false, true); return GlobalSettingsPage.EnsureLoadedAsync(); }
    private async void OnSaveSettings(object sender, RoutedEventArgs e) => await GlobalSettingsPage.SaveAsync();
    private async void OnStatistics(object sender, RoutedEventArgs e) { LeavePrivateCollection(); Navigate(true); await _model.Statistics.EnsureLoadedAsync(); }
    private async void OnLibrary(object sender, RoutedEventArgs e) { LeavePrivateCollection(); Navigate(false); await _model.RefreshAsync(); await _model.LoadWeeklyAsync(); }
    /// <summary>Every main tab leads out of the private collection and locks it again.</summary>
    private void LeavePrivateCollection() { if (_model.InAdultCollection) SelectGenre(null); }
    private async void OnRefreshLibrary(object sender, RoutedEventArgs e)
    {
        if (_showGlobalSettings) { await GlobalSettingsPage.LoadAsync(); return; }
        if (_showStatistics) { await _model.Statistics.RefreshAsync(); return; }
        await _model.RefreshAsync(); await _model.LoadWeeklyAsync();
    }
    private string? _settingsGameKey;
    private void OnSettings(object sender, RoutedEventArgs e)
    { if (_model.Selected is not null) { _settingsGameKey = _model.Selected.DataKey; SettingsPanel.Visibility = Visibility.Visible; } }
    private void OnSettingsSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryViewModel.Selected) && SettingsPanel.Visibility == Visibility.Visible && _model.Selected?.DataKey != _settingsGameKey)
            SettingsPanel.Visibility = Visibility.Collapsed;
    }
    private void OnCloseSettings(object sender, RoutedEventArgs e) => SettingsPanel.Visibility = Visibility.Collapsed;
    private void OnAddMenu(object sender, RoutedEventArgs e) => ShowMenu(sender, [new("选择游戏程序…", OnAdd), .. ScanEntries(), new("从 Steam 添加…", OnSteam)]);
    private void OnManage(object sender, RoutedEventArgs e) => ShowMenu(sender, [new("刷新", OnRefreshLibrary),
        new("重新载入（放弃未保存的修改）", OnReload, Enabled: _model.Ready), new("补全缺少的海报…", OnMatchMissingPosters, Enabled: _model.Ready),
        new("私人收藏…", OpenPrivateCollection), new("私人收藏密码…", OnPrivatePassword)]);
    // Remembered roots rescan in one click.
    private IEnumerable<MenuEntry> ScanEntries() =>
        [new("扫描游戏目录…", OnScanDirectory), .. _model.RecentScanDirectories.Select(directory =>
            new MenuEntry("重新扫描 " + directory, async (_, _) => await ScanAsync(await _model.RescanDirectoryAsync(directory))))];
    private void OnPrivatePassword(object sender, RoutedEventArgs e) =>
        PrivateCollectionPasswordWindow.Manage(this, _model.PrivateCollection);
    private async void OnEditJournal(object sender, RoutedEventArgs e)
    {
        var control = (FrameworkElement)sender;
        control.IsEnabled = false;
        try { if (await _model.EditSelectedJournalAsync() is { } editor) new JournalEditor(editor) { Owner = this }.ShowDialog(); }
        catch (Exception ex) { _model.Status = "手帐未能读取：" + ex.Message; }
        finally { control.IsEnabled = true; }
    }

    private async void OnControllerManual(object sender, RoutedEventArgs e)
    {
        if (DataContext is LibraryViewModel vm && sender is FrameworkElement element)
            await vm.SetControllerManualAsync((element.Tag as string) switch { "yes" => true, "no" => false, _ => null });
    }
    private void OnEditGenres(object sender, RoutedEventArgs e)
    {
        if (_model.Selected is not { } game) return;
        var dialog = new GenreEditorWindow(_model, game) { Owner = this };
        dialog.ShowDialog();
    }
    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "选择用于识别游戏的 exe", Filter = "游戏程序|*.exe", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) await _model.AddAsync(dialog.FileName);
    }

    private async void OnPoster(object sender, RoutedEventArgs e)
    {
        if (_model.Selected is not { } game) return;
        var dialog = new SteamPosterWindow(_model, game.Name) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        try { await _model.AssociatePosterAsync(game, dialog.SelectedAppId); }
        catch (Exception ex) { _model.Status = "海报关联未能保存：" + ex.Message; }
    }

    private async void OnScanDirectory(object sender, RoutedEventArgs e)
    {
        var folder = new OpenFolderDialog { Title = "选择游戏库目录或单个游戏目录", Multiselect = false };
        if (folder.ShowDialog(this) != true) return;
        await ScanAsync(await _model.DiscoverDirectoryAsync(folder.FolderName));
    }

    private async Task ScanAsync(LocalGameScan? scan)
    {
        if (scan is null) return;
        var dialog = new DirectoryImportWindow(scan, _model.IgnoredScanPrograms, _model.SetScanIgnored) { Owner = this };
        if (dialog.ShowDialog() == true) await _model.ImportDirectoryAsync(dialog.SelectedGames);
    }

    private void OnMatchMissingPosters(object sender, RoutedEventArgs e)
    {
        if (_model.Ready) new MissingPostersWindow(_model) { Owner = this }.ShowDialog();
    }

    private void OnChooseEntry(object sender, RoutedEventArgs e)
    {
        if (_model.Selected is null) return;
        var dialog = new OpenFileDialog { Title = "选择原本使用的游戏启动入口", Filter = "游戏程序或快捷方式|*.exe;*.lnk;*.url", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) _model.Selected.Target = dialog.FileName;
    }

    private void OnChooseDs4Windows(object sender, RoutedEventArgs e)
    {
        if (_model.Selected is null) return;
        var dialog = new OpenFileDialog { Title = "选择 DS4Windows 程序", Filter = "程序|*.exe", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) _model.Selected.Ds4WindowsPath = dialog.FileName;
    }

    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        if (_model.Selected is not { } game) return;
        if (MessageBox.Show(this, $"从目录移除“{game.Name}”？历史游玩记录会保留。", "移除游戏", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            await _model.RemoveAsync();
    }

    private async void OnReload(object sender, RoutedEventArgs e)
    {
        if (_showGlobalSettings) { await GlobalSettingsPage.LoadAsync(); return; }
        if (_showStatistics) { await _model.Statistics.RefreshAsync(); return; }
        if (_model.HasUnsavedChanges && MessageBox.Show(this, "放弃未保存的修改并重新载入？", "重新载入", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await _model.RefreshAsync(discardDrafts: true);
    }

    private async void OnSteam(object sender, RoutedEventArgs e)
    {
        var games = await _model.DiscoverAsync();
        if (games.Count == 0) return;
        var dialog = new SteamImportWindow(games) { Owner = this };
        if (dialog.ShowDialog() == true) await _model.ImportAsync(dialog.SelectedAppIds);
    }

    private void OnKeyboard(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && (e.Key == Key.K || (e.Key == Key.F && !_showGlobalSettings)))
        {
            if (_showStatistics && e.Key == Key.F) StatisticsPage.FocusSearch();
            else { SearchBox.Focus(); SearchBox.SelectAll(); }
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            // Escape backs out one step at a time, innermost first.
            if (SettingsPanel.Visibility == Visibility.Visible) SettingsPanel.Visibility = Visibility.Collapsed;
            else if (SearchBox.IsKeyboardFocused && SearchBox.Text.Length > 0) SearchBox.Clear();
            else if (!Browsing) Navigate(false);
            else if (DetailCard.Visibility == Visibility.Visible) ShowDetails(false);
            else return;
            e.Handled = true;
        }
    }

    /// <summary>Read-only rendering probe against an explicitly selected running host.</summary>
    public Task CaptureAsync(string directory) =>
        new MainWindowSnapshot(this, _model, _refreshTimer.Stop, Navigate, SetInstallationGroup, SetLayout, UpdateThemeButton, () => _showStatistics)
            .CaptureAsync(directory);
}
