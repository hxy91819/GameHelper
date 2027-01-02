using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GameHelper.Core.Models;
using GameHelper.Desktop.Input;
using GameHelper.Infrastructure.Processes;

namespace GameHelper.Desktop;

/// <summary>Full-screen library with controller settings; launches use the existing catalog command.</summary>
internal sealed partial class ConsoleModeWindow : Window, ILaunchWindowHandoff
{
    private readonly LibraryViewModel model;
    private readonly MainWindow? library;
    private readonly ILaunchWindowHandoff previous;
    private readonly ListBox shelf = new();
    private readonly TextBlock heading = new() { FontSize = 44, Text = "今晚，继续冒险。" };
    private readonly ControllerHintBar help = new();
    private readonly ControllerHintBar globalHelp = new() { FontSize = 13 };
    private readonly TextBlock info = new() { FontSize = 24, TextWrapping = TextWrapping.Wrap };
    private readonly Grid details = new();
    private readonly Button detailLaunchButton = new() { FontSize = 26, Margin = new Thickness(0,25,0,0), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly GamePosterTile detailPoster = new() { Width = 220, Height = 310, HorizontalAlignment = HorizontalAlignment.Left };
    private string rating = "正在读取评分…";
    private bool closed;
    private readonly ConsoleLaunchState launchState = new(TimeProvider.System);
    private readonly PrivateCollectionAccess privateCollection;
    private readonly Border launchOverlay = new() { Background = new SolidColorBrush(Color.FromArgb(240, 13, 23, 34)), Child = new TextBlock { Text = "启动中…\n正在等待游戏进程 · 返回可关闭提示", FontSize = 32, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
    private readonly TextBlock status = new() { FontSize = 22 };
    private readonly WindowControllerInput input;
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromSeconds(1) };
    private int tab;
    private bool detail;
    private string? launchConfirmationKey;
    private string query = "";
    private readonly ConsoleRuntimeRefresh runtimeRefresh;
    private LibraryGameItem? Selected => shelf.SelectedItem as LibraryGameItem;
    internal ConsoleModeWindow(MainWindow? library, LibraryViewModel model)
    {
        this.library = library; this.model = model; previous = model.LaunchWindowHandoff;
        privateCollection = new(model.PrivatePasswords);
        Title = "GameHelper 主机模式"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        ConfigureTheme(Resources);
        BuildPresentation();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Up && !detail && overlayKind == ConsoleOverlay.None)
            {
                e.Handled = true;
                Handle(ControllerAction.Up);
                return;
            }
            if (e.Key != Key.Enter) return;
            if (!e.IsRepeat && overlayKind != ConsoleOverlay.LaunchConfirm && !launchState.ShowOverlay) return;
            if (!e.IsRepeat && overlayKind == ConsoleOverlay.LaunchConfirm &&
                actionOverlay.IsKeyboardFocusWithin && Keyboard.FocusedElement is Button) return;
            e.Handled = true;
            if (!e.IsRepeat) Handle(ControllerAction.Confirm);
        };
        KeyDown += (_, e) =>
        {
            var action = e.Key switch
            {
                Key.Left => ControllerAction.Left,
                Key.Right => ControllerAction.Right,
                Key.Enter => ControllerAction.Confirm,
                Key.Escape => ControllerAction.Back,
                Key.PageUp => ControllerAction.PreviousPage,
                Key.PageDown => ControllerAction.NextPage,
                Key.F2 => ControllerAction.SearchFinish,
                Key.F3 => ControllerAction.Auxiliary,
                _ => ControllerAction.None
            };
            if (action == ControllerAction.None) return;
            e.Handled = true;
            Handle(action);
        };
        input = new(this, actions => { UpdateHelp(); foreach (var a in actions) Handle(a); }, message => status.Text = message);
        Loaded += (_,_) => { PlaceOnLibraryMonitor(); library?.Hide(); model.LaunchWindowHandoff = this; Reload(); };
        runtimeRefresh = new(async () =>
        {
            if (launchState.Tracking && !model.IsBusy && model.HasActionError) launchState.Fail();
            if (!model.IsBusy) await model.RefreshAsync();
        }, RenderRuntimeAsync);
        refresh.Tick += Tick; refresh.Start();
        Closed += (_,_) =>
        {
            closed = true;
            privateCollection.Lock();
            runtimeRefresh.Stop();
            model.ConsoleLaunchRequestId = null;
            refresh.Stop();
            input.Dispose();
            model.LaunchWindowHandoff = previous;
            // Do not open a library that never opened or was already closed during app shutdown.
            if (library is null || new System.Windows.Interop.WindowInteropHelper(library).Handle == IntPtr.Zero) return;
            library.Show(); library.WindowState = WindowState.Normal; library.Activate();
        };
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Bounds, Work; public uint Flags; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    private void PlaceOnLibraryMonitor()
    {
        if (library is null) return;
        var handle = new System.Windows.Interop.WindowInteropHelper(library).Handle;
        var monitor = MonitorFromWindow(handle, 2);
        var screen = new MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(monitor, ref screen);
        var dpi = VisualTreeHelper.GetDpi(library);
        Left = screen.Bounds.Left / dpi.DpiScaleX; Top = screen.Bounds.Top / dpi.DpiScaleY;
        Width = (screen.Bounds.Right - screen.Bounds.Left) / dpi.DpiScaleX; Height = (screen.Bounds.Bottom - screen.Bounds.Top) / dpi.DpiScaleY;
    }
    private void Reload()
    {
        var visible = model.ConsoleCollectionGames(tab == 4)
            .Where(game => ConsoleInteractionPolicy.Matches(game.Name, query))
            .Select(game => (game, new ConsoleModePolicy.Entry(game.DataKey, game.LastPlayedAt,
                tab == 2 && JournalStatus.IsCompleted(model.ConsoleJournal(game.DataKey).Status),
                game.Controller.Status, game.Controller.Manual)));
        var ordered = ConsoleModePolicy.Select(visible, tab, TimeProvider.System).ToArray();
        // Existing items are updated in place by the view model. Rebind only when their actual
        // order, membership, or a replacement item changes, and always render runtime state.
        if (shelf.ItemsSource is not LibraryGameItem[] current || !current.SequenceEqual(ordered, ReferenceEqualityComparer.Instance))
            ReplaceShelf(ordered);
        Render();
    }

    private void ReplaceShelf(LibraryGameItem[] ordered)
    {
        var key = Selected?.DataKey;
        shelf.ItemsSource = ordered;
        shelf.SelectedItem = key is null ? null
            : Array.Find(ordered, game => string.Equals(game.DataKey, key, StringComparison.OrdinalIgnoreCase));
        if (key is not null && shelf.SelectedItem is null)
        {
            // A refreshed installation state may remove the open game. Return to the shelf rather
            // than displaying another game's details with the old confirmation or rating.
            detail = false; rating = "正在读取评分…";
            if (overlayKind is ConsoleOverlay.SystemMenu or ConsoleOverlay.Confirm)
            {
                overlayKind = ConsoleOverlay.None; menuRows.Clear(); confirmationAction = null;
            }
        }
        if (shelf.SelectedIndex < 0 && shelf.Items.Count > 0) shelf.SelectedIndex = 0;
    }
    private void Render()
    {
        if (!CanRevealLaunch) launchState.Back(); // Keep process tracking, dismiss presentation from another collection.
        if (overlayKind == ConsoleOverlay.LaunchConfirm && PendingLaunchConfirmation is null)
            DismissLaunchConfirmation();
        launchOverlay.Visibility = launchState.ShowOverlay ? Visibility.Visible : Visibility.Collapsed;
        details.Visibility = detail ? Visibility.Visible : Visibility.Collapsed;
        if (Selected is { } posterGame) { detailPoster.Artwork = posterGame.CoverArtwork; detailPoster.Label = posterGame.Initial; }
        detailLaunchButton.Content = Selected?.IsRunning == true ? "回到游戏" : "启动游戏";
        stopButton.Visibility = detail && Selected?.IsRunning == true ? Visibility.Visible : Visibility.Collapsed;
        if (Selected is { } g)
        {
            detailTitle.Text = g.Name;
            detailSummary.Text = $"{g.PlaySummary}{(model.ConsoleJournal(g.DataKey).Status is { Length: > 0 } journal && journal != JournalStatus.NotStarted ? "  ·  " + JournalStatus.Describe(journal) : "")}\n最近本局评分：{rating}";
            detailController.Text = g.ConsoleControllerLabel == g.Controller.Description
                ? g.ConsoleControllerLabel : $"{g.ConsoleControllerLabel}\n{g.Controller.Description}";
            detailSettings.Text = $"{g.Summary}  ·  DS4Windows {(g.UseDs4Windows ? "启用" : "关闭")}";
            info.Text = g.IsRunning ? "游戏正在运行。可以返回游戏，或从系统菜单结束游戏。" : "";
        }
        status.Text = (CanRevealLaunch ? launchState.Message : null) ?? (interactionStatus.Length > 0 ? interactionStatus : !string.IsNullOrEmpty(model.ActionError) ? model.ActionError : settingsStatus.Length > 0 ? settingsStatus : model.Status);
        UpdatePresentation(); RenderActionOverlay(); UpdateHelp();
    }
    /// <summary>Rendering probe: walks the read-only screens without launching, saving or confirming anything.</summary>
    internal async Task CaptureAsync(string directory)
    {
        async Task Shot(string name, params ControllerAction[] actions)
        {
            foreach (var action in actions) Handle(action);
            for (var wait = 0; wait < 40 && actionBusy; wait++) await Task.Delay(50);
            await Task.Delay(450); WindowSnapshot.Save(this, System.IO.Path.Combine(directory, name + ".png"));
        }
        await Shot("console"); await Shot("console-browse", ControllerAction.Right, ControllerAction.Right);
        await Shot("console-details", ControllerAction.Up); await Shot("console-settings", ControllerAction.Auxiliary);
        await Shot("console-menu", ControllerAction.Back, ControllerAction.Back, ControllerAction.Menu);
        await Shot("console-search", ControllerAction.Back, ControllerAction.SearchFinish);
        Handle(ControllerAction.Back);
    }

    private void Handle(ControllerAction action)
    {
        if (action == ControllerAction.ToggleConsoleMode)
        {
            if (!IsActive || WindowState == WindowState.Minimized) WindowForegroundActivation.Restore(this);
            else Close();
            return;
        }
        if (HandleActionOverlay(action)) return;
        if (launchState.ShowOverlay) { if (action == ControllerAction.Back) { launchState.Back(); Render(); } return; }
        if (action == ControllerAction.Back)
        {
            launchState.Back();
            if (detail)
            {
                detail = false;
                Render();
                shelf.Focus();
            }
            else Close();
            return;
        }
        if (action == ControllerAction.Confirm)
        {
            if (Selected is not { } game) return;
            if (game.IsRunning) { _ = FocusSelectedAsync(); return; }
            if (launchState.Tracking) { Render(); return; }
            _ = CheckAndStartGameAsync(game);
            return;
        }
        if (detail) return;
        if (action == ControllerAction.Up)
        {
            if (Selected is not { } game) return;
            detail = true;
            rating = "正在读取评分…";
            Render();
            detailLaunchButton.Focus();
            _ = LoadRatingAsync(game.DataKey);
            return;
        }
        if (action is ControllerAction.PreviousShelfPage or ControllerAction.NextShelfPage)
        { PageShelf(shelf, action == ControllerAction.NextShelfPage); UpdatePresentation(); return; }
        if (action is ControllerAction.PreviousPage or ControllerAction.NextPage)
        { OpenCollection(tab == 4 ? 0 : (tab + (action == ControllerAction.NextPage ? 1 : 3)) % 4); return; }
        var offset = action == ControllerAction.Left ? -1 : action == ControllerAction.Right ? 1 : 0;
        if (offset != 0 && shelf.Items.Count > 0) { shelf.SelectedIndex = Math.Clamp(shelf.SelectedIndex + offset,0,shelf.Items.Count-1); shelf.ScrollIntoView(shelf.SelectedItem); UpdatePresentation(); }
    }

    private LibraryGameItem? PendingLaunchConfirmation =>
        Selected is { IsRunning: false } game && game.DataKey == launchConfirmationKey && !launchState.Tracking
            ? game : null;

    private Task CheckAndStartGameAsync(LibraryGameItem game) => RunInteractionAsync(async () =>
    {
        // Read the saved override before launching, even if Steam metadata is still loading.
        var manual = await model.ReadConsoleControllerManualAsync(game);
        if (closed || Selected != game || game.IsRunning || overlayKind != ConsoleOverlay.None) return;
        if (ConsoleModePolicy.RequiresLaunchConfirmation(manual))
        {
            launchConfirmationKey = game.DataKey;
            overlayKind = ConsoleOverlay.LaunchConfirm;
        }
        else StartGame(game);
    });

    private void DismissLaunchConfirmation()
    {
        launchConfirmationKey = null;
        overlayKind = ConsoleOverlay.None;
    }

    private void StartGame(LibraryGameItem game)
    {
        model.Selected = game;
        if (model.LaunchCommand.CanExecute(null) && launchState.Begin(game.DataKey, game.Name))
        {
            model.ConsoleLaunchRequestId = launchState.RequestId;
            Render();
            model.LaunchFromPoster();
        }
        else Render();
    }
    internal static void PageShelf(ListBox shelf, bool next)
    {
        static T? Find<T>(DependencyObject parent) where T : DependencyObject
        {
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                var child = VisualTreeHelper.GetChild(parent, index);
                if (child is T match) return match;
                if (Find<T>(child) is { } descendant) return descendant;
            }
            return null;
        }
        // ScrollViewer.ViewportWidth may be in logical item units; the presenter is always measured in DIPs.
        var width = Find<ScrollContentPresenter>(shelf)?.ActualWidth ?? shelf.ActualWidth;
        var cardWidth = shelf.ItemContainerGenerator.ContainerFromIndex(0) is FrameworkElement card ? card.ActualWidth + card.Margin.Left + card.Margin.Right : width;
        if (Find<ScrollViewer>(shelf) is { } scroll) { if (next) scroll.PageRight(); else scroll.PageLeft(); }
        shelf.SelectedIndex = ConsoleInteractionPolicy.ShelfPage(shelf.SelectedIndex, shelf.Items.Count, width, cardWidth, next);
        if (shelf.SelectedItem is { } item) shelf.ScrollIntoView(item);
    }
    private async Task LoadRatingAsync(string key)
    {
        try { var value = await model.ConsoleRatingAsync(key); if (!closed && Selected?.DataKey == key) { rating = value; Render(); } }
        catch { if (!closed && Selected?.DataKey == key) { rating = "评分暂不可用"; Render(); } }
    }
    private async void Tick(object? sender, EventArgs e) => await runtimeRefresh.TickAsync();
    private async Task RenderRuntimeAsync()
    {
        if (closed) return;
        if (launchState.Tracking)
        {
            var game = model.ConsoleGames.FirstOrDefault(g => g.DataKey == launchState.Key);
            if (!model.IsBusy && model.HasActionError) launchState.Fail();
            if (game?.LaunchRequestId == launchState.RequestId && game?.IsRunning == true) ratingSession = game.Processes.FirstOrDefault()?.SessionId;
            var effect = launchState.Observe(game?.IsRunning == true, game?.LaunchRequestId, game?.LaunchProcessId);
            Reload();
            if (effect == ConsoleLaunchState.Effect.Minimize) WindowState = WindowState.Minimized;
            else if (effect == ConsoleLaunchState.Effect.Restore)
            {
                if (new System.Windows.Interop.WindowInteropHelper(this).Handle != IntPtr.Zero)
                    WindowForegroundActivation.Restore(this, detail ? detailLaunchButton : shelf);
                ratingDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
            }
        }
        else Reload();
        await CheckRatingInvitationAsync();
    }

    void ILaunchWindowHandoff.AllowForeground() => WindowsForegroundPermission.AllowAnyProcess();
    void ILaunchWindowHandoff.Minimize() { /* Wait for the monitored game, rather than request acceptance. */ }
}
