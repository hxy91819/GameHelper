using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GameHelper.Core.Abstractions;
using GameHelper.Core.Models;
using GameHelper.Desktop;
using Xunit.Abstractions;

namespace GameHelper.Tests;

public sealed class ConsoleShelfRefreshTests(ITestOutputHelper output)
{
    [WindowsOnlyFact]
    public Task PollingPreservesContainersAndSelectionWithoutSuppressingRuntimeStateOrRatings() => OnSta(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "gh-console-shelf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var http = new System.Net.Http.HttpClient();
        var configuration = Path.Combine(root, "config.yml");
        var backend = new SnapshotLibrary();
        using var model = new LibraryViewModel(backend, null, new SteamPosterLibrary(configuration, allowNetwork: false),
            metadataConfigPath: configuration, genreClient: new(http, root));
        var window = new ConsoleModeWindow(null, model);
        // Drive the same tick explicitly without relying on wall clock or opening an HWND.
        Field<DispatcherTimer>(window, "refresh").Stop();
        var shelf = Field<ListBox>(window, "shelf");
        var surface = (FrameworkElement)window.Content;
        void Layout()
        {
            surface.Measure(new Size(1280, 720));
            surface.Arrange(new Rect(0, 0, 1280, 720));
            surface.UpdateLayout();
        }
        async Task Tick(params LibraryGame[] rows)
        {
            backend.Rows = rows;
            await Field<ConsoleRuntimeRefresh>(window, "runtimeRefresh").TickAsync();
            Layout();
        }
        try
        {
            if (Environment.GetEnvironmentVariable("GAMEHELPER_MEASURE_CONSOLE_SHELF") == "1")
            {
                await Tick(Enumerable.Range(0, 240).Select(index => Row($"game-{index:000}")).ToArray());
                MeasureShelf(window, Layout);
            }

            // The second snapshot comes from newly deserialized rows, not the first response object.
            await Tick(Row("alpha"), Row("bravo"));
            shelf.SelectedIndex = 1; Layout();
            var source = shelf.ItemsSource;
            var selected = Assert.IsType<LibraryGameItem>(shelf.SelectedItem);
            var container = Assert.IsType<ListBoxItem>(shelf.ItemContainerGenerator.ContainerFromItem(selected));
            await Tick(Row("alpha"), Row("bravo"));
            Assert.Same(source, shelf.ItemsSource);
            Assert.Same(selected, shelf.SelectedItem);
            Assert.Same(container, shelf.ItemContainerGenerator.ContainerFromItem(selected));

            // A different revision needs a new row even though the key remains the same.
            // Last-played changes the sort, and adding/removing entries still reaches the shelf.
            var bravo = Row("BRAVO", revision: "2") with { LastPlayedAt = DateTimeOffset.UnixEpoch };
            bravo.Config.DisplayName = "Renamed Bravo";
            await Tick(Row("alpha"), bravo, Row("charlie"));
            Assert.Equal(new[] { "BRAVO", "alpha", "charlie" }, Keys(shelf));
            Assert.Equal("Renamed Bravo", Assert.IsType<LibraryGameItem>(shelf.SelectedItem).Name);
            Assert.NotSame(selected, shelf.SelectedItem);
            await Tick(bravo, Row("charlie"));
            Assert.Equal(new[] { "BRAVO", "charlie" }, Keys(shelf));
            Assert.Equal("BRAVO", Assert.IsType<LibraryGameItem>(shelf.SelectedItem).DataKey);

            var detailLaunch = Field<Button>(window, "detailLaunchButton");
            var launch = Field<ConsoleLaunchState>(window, "launchState");
            var request = Guid.NewGuid();
            var session = Guid.NewGuid();
            backend.Invitation = new(session, "BRAVO", DateTime.UnixEpoch, DateTime.UnixEpoch.AddMinutes(15), 15, null, 0);
            Assert.True(launch.Begin("BRAVO", "Renamed Bravo", request));
            source = shelf.ItemsSource;
            var running = bravo with { State = "运行中", LaunchRequestId = Guid.NewGuid(), LaunchProcessId = 44,
                Processes = [new("BRAVO", session, 44, DateTime.UnixEpoch)] };
            await Tick(running, Row("charlie"));
            Assert.Same(source, shelf.ItemsSource);
            Assert.Equal("回到游戏", detailLaunch.Content);
            Assert.Equal(WindowState.Normal, window.WindowState);
            await Tick(running with { LaunchRequestId = request }, Row("charlie"));
            Assert.Same(source, shelf.ItemsSource);
            Assert.Equal(WindowState.Minimized, window.WindowState);
            Assert.Equal(0, backend.InvitationRequests);

            await Tick(bravo, Row("charlie"));
            Assert.Same(source, shelf.ItemsSource);
            Assert.Equal("启动游戏", detailLaunch.Content);
            Assert.Equal(1, backend.InvitationRequests);
            Assert.Contains(Texts(surface), text => text.Text == "本局体验如何？");
            await Tick(bravo, Row("charlie"));
            Assert.Same(source, shelf.ItemsSource);
            Assert.Equal(1, backend.InvitationRequests);
        }
        finally
        {
            window.Close();
            Directory.Delete(root, true);
        }
    });

    private void MeasureShelf(ConsoleModeWindow window, Action layout)
    {
        var reload = typeof(ConsoleModeWindow).GetMethod("Reload", BindingFlags.NonPublic | BindingFlags.Instance)!
            .CreateDelegate<Action>(window);
        const int warmups = 8;
        const int samples = 30;
        for (var i = 0; i < warmups; i++) { reload(); layout(); }
        var ticks = new long[samples];
        var bytes = new long[samples];
        for (var i = 0; i < samples; i++)
        {
            var start = Stopwatch.GetTimestamp();
            var before = GC.GetAllocatedBytesForCurrentThread();
            reload(); layout();
            bytes[i] = GC.GetAllocatedBytesForCurrentThread() - before;
            ticks[i] = Stopwatch.GetTimestamp() - start;
        }
        Array.Sort(ticks);
        Array.Sort(bytes);
        var p50 = Stopwatch.GetElapsedTime(0, ticks[14]).TotalMilliseconds;
        var p95 = Stopwatch.GetElapsedTime(0, ticks[28]).TotalMilliseconds;
        output.WriteLine(FormattableString.Invariant($"console-shelf rows=240 warmups={warmups} samples={samples} p50-ms={p50:F3} p95-ms={p95:F3} p50-bytes={bytes[14]} p95-bytes={bytes[28]}"));
    }

    private static T Field<T>(ConsoleModeWindow window, string name) =>
        (T)typeof(ConsoleModeWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;

    private static string[] Keys(ListBox shelf) => shelf.Items.Cast<LibraryGameItem>().Select(game => game.DataKey).ToArray();

    private static IEnumerable<TextBlock> Texts(DependencyObject visual)
    {
        if (visual is TextBlock text) yield return text;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(visual); index++)
            foreach (var descendant in Texts(VisualTreeHelper.GetChild(visual, index))) yield return descendant;
    }

    private static LibraryGame Row(string key, string revision = "1") => new()
    {
        Config = new() { DataKey = key, DisplayName = key, IsEnabled = true }, Revision = revision, State = "未运行",
        Installation = new(GameInstallationState.Installed, "isolated")
    };

    private sealed class SnapshotLibrary : IGameLibrary
    {
        internal IReadOnlyList<LibraryGame> Rows { get; set; } = [];
        internal RatedSession? Invitation { get; set; }
        internal int InvitationRequests { get; private set; }
        public Task<GameLibraryResponse> ExecuteAsync(GameLibraryRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Operation == GameLibraryOperation.ConsoleRating)
            {
                Assert.Equal(Invitation?.SessionId, request.SessionId);
                InvitationRequests++;
                return Task.FromResult(new GameLibraryResponse { Success = true, RatedSession = Invitation });
            }
            Assert.Equal(GameLibraryOperation.List, request.Operation);
            return Task.FromResult(new GameLibraryResponse { Success = true, Games = Rows });
        }
    }

    private static Task OnSta(Func<Task> test)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await test(); completion.SetResult(); }
                catch (Exception ex) { completion.SetException(ex); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            }));
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(90));
    }
}
