using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using GameHelper.Core.Abstractions;
using GameHelper.Core.Models;
using GameHelper.Desktop;

namespace GameHelper.Tests;

public sealed class PrivateCollectionPasswordViewTests
{
    [WindowsOnlyFact]
    public Task PendingVerificationYieldsToTheDispatcherAndOnlySubmitsOnce() => OnSta(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "gh-private-wait-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var derivations = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var config = Path.Combine(root, "config.yml");
            await new PrivateCollectionPasswordStore(config).SetAsync("abcd12");
            var access = new PrivateCollectionAccess(new PrivateCollectionPasswordStore(config, beforeDerivation: () =>
            {
                Interlocked.Increment(ref derivations);
                entered.TrySetResult();
                release.Task.Wait(TimeSpan.FromSeconds(4));
            }));
            var dialog = new PrivateCollectionPasswordWindow(access, PrivateCollectionPasswordMode.Enter);
            Prepare(dialog);
            var shown = dialog.Dispatcher.InvokeAsync(dialog.ShowDialog);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            try
            {
                dialog.CurrentPassword.Password = "abcd12";
                Click(dialog, "解锁");
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(dialog.IsVisible);
                Assert.False(access.IsUnlocked);
                Assert.False(FindButton(dialog, "解锁").IsEnabled);
                Capture(dialog, "private-password-pending.png");
                Click(dialog, "解锁");
                release.TrySetResult();
                Assert.True(await shown.Task.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.True(access.IsUnlocked);
                Assert.Equal(1, Volatile.Read(ref derivations));
            }
            finally
            {
                release.TrySetResult();
                if (dialog.IsVisible) dialog.Close();
            }
        }
        finally { Directory.Delete(root, true); }
    });

    [WindowsOnlyFact]
    public Task ClosingSetupDuringDerivationDoesNotWriteOrUnlock() => OnSta(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "gh-private-closed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new PrivateCollectionPasswordStore(Path.Combine(root, "config.yml"), beforeDerivation: () =>
        {
            entered.TrySetResult();
            release.Task.Wait(TimeSpan.FromSeconds(4));
        });
        var access = new PrivateCollectionAccess(store);
        var dialog = new PrivateCollectionPasswordWindow(access, PrivateCollectionPasswordMode.Setup);
        Prepare(dialog);
        try
        {
            var shown = dialog.Dispatcher.InvokeAsync(dialog.ShowDialog);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            dialog.NewPassword.Password = dialog.ConfirmPassword.Password = "abcd12";
            Click(dialog, "设置密码");
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Click(dialog, "取消");
            Assert.NotEqual(true, await shown.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            release.TrySetResult();
            // This verification uses the same serialized store and runs after the canceled setup.
            Assert.False(await store.VerifyAsync("abcd12"));
            Assert.False(store.HasPassword);
            Assert.False(access.IsUnlocked);
        }
        finally
        {
            release.TrySetResult();
            if (dialog.IsVisible) dialog.Close();
            Directory.Delete(root, true);
        }
    });

    [WindowsOnlyFact]
    public Task ConsoleCanCancelAndRetryWithoutAStaleUnlock() => OnSta(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "gh-private-console-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var derivations = 0;
        try
        {
            var config = Path.Combine(root, "config.yml");
            await new PrivateCollectionPasswordStore(config).SetAsync("ABCD");
            var store = new PrivateCollectionPasswordStore(config, beforeDerivation: () =>
            {
                if (Interlocked.Increment(ref derivations) != 1) return;
                entered.TrySetResult();
                release.Task.Wait(TimeSpan.FromSeconds(4));
            });
            var data = (await DesktopSideData.LoadAsync(config, readOnly: true)) with { PrivatePasswords = store };
            using var model = new LibraryViewModel(new PrivateLibrary(), null, data.Posters, metadataConfigPath: config, sideData: data);
            await model.RefreshAsync();
            var window = new ConsoleModeWindow(null, model);
            var surface = (FrameworkElement)window.Content;
            void Layout()
            {
                surface.Measure(new Size(1280, 720));
                surface.Arrange(new Rect(0, 0, 1280, 720));
                surface.UpdateLayout();
            }
            void Press(string text) { Layout(); Click(surface, text); }
            void Enter(string password)
            {
                Press("私人收藏");
                foreach (var letter in password) Press(letter.ToString());
                Press("完成");
            }
            bool HasText(string text) { Layout(); return Descendants<TextBlock>(surface).Any(node => node.Text == text); }
            try
            {
                Enter("ABCD");
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Layout();
                Assert.False(FindButton(surface, "完成").IsEnabled);
                Assert.True(FindButton(surface, "取消").IsEnabled);
                Press("完成");
                Press("取消");
                Assert.True(HasText("已取消输入密码。"));

                Enter("ABCE");
                release.TrySetResult();
                await UntilAsync(() => HasText("密码不正确，请重试。"));
                var shelf = Descendants<ListBox>(surface).Single();
                Assert.All(shelf.Items.Cast<LibraryGameItem>(), game => Assert.False(game.Adult));
                Assert.Equal(2, Volatile.Read(ref derivations));

                // The rejected attempt clears its field and a fresh valid entry still works.
                foreach (var letter in "ABCD") Press(letter.ToString());
                Press("完成");
                await UntilAsync(() => shelf.Items.Cast<LibraryGameItem>().Any(game => game.Adult));
                Assert.Equal("hidden", Assert.IsType<LibraryGameItem>(Assert.Single(shelf.Items)).DataKey);
                Press("全部游戏");
                Assert.All(shelf.Items.Cast<LibraryGameItem>(), game => Assert.False(game.Adult));
                Press("私人收藏");
                Assert.True(HasText("私人收藏需要密码"));
            }
            finally { window.Close(); }
        }
        finally
        {
            release.TrySetResult();
            Directory.Delete(root, true);
        }
    });

    private static async Task UntilAsync(Func<bool> predicate)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!predicate()) await Task.Delay(10, deadline.Token);
    }

    private sealed class PrivateLibrary : IGameLibrary
    {
        public Task<GameLibraryResponse> ExecuteAsync(GameLibraryRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameLibraryResponse { Success = true, Games =
            [
                new() { Config = new() { DataKey = "public", DisplayName = "public", Executable = "public.exe" } },
                new() { Config = new() { DataKey = "hidden", DisplayName = "hidden", Executable = "hidden.exe", Adult = true } }
            ] });
    }

    [WindowsOnlyFact]
    public Task SetupDialogWritesPasswordAndUnlocksTheCollection() => OnSta(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "gh-private-view-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var access = new PrivateCollectionAccess(new PrivateCollectionPasswordStore(Path.Combine(root, "config.yml")));
            var dialog = new PrivateCollectionPasswordWindow(access, PrivateCollectionPasswordMode.Setup);
            Prepare(dialog);
            dialog.Loaded += (_, _) => dialog.Dispatcher.BeginInvoke(new Action(() =>
            {
                Capture(dialog, "private-password-setup.png");
                dialog.NewPassword.Password = "abcd12";
                dialog.ConfirmPassword.Password = "ABCD12";
                Click(dialog, "设置密码");
            }), DispatcherPriority.ApplicationIdle);
            Assert.True(dialog.ShowDialog());
            Assert.True(access.IsUnlocked);
            Assert.True(access.Store.HasPassword);
        }
        finally { Directory.Delete(root, true); }
    });

    [WindowsOnlyFact]
    public Task WrongPasswordKeepsTheDialogOpenWithAnInlineError() => OnSta(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "gh-private-view-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var access = new PrivateCollectionAccess(new PrivateCollectionPasswordStore(Path.Combine(root, "config.yml")));
            await access.Store.SetAsync("abcd12");
            var dialog = new PrivateCollectionPasswordWindow(access, PrivateCollectionPasswordMode.Enter);
            Prepare(dialog);
            try
            {
                dialog.Show();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Capture(dialog, "private-password-enter.png");
                dialog.CurrentPassword.Password = "wrong1";
                var unlock = FindButton(dialog, "解锁");
                var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                unlock.IsEnabledChanged += (_, _) => { if (unlock.IsEnabled) completed.TrySetResult(); };
                Click(dialog, "解锁");
                await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Capture(dialog, "private-password-wrong.png");
                Assert.True(dialog.IsVisible);
                Assert.False(access.IsUnlocked);
                Assert.Equal("密码不正确，请重试。", dialog.ErrorText.Text);
                Assert.Equal(string.Empty, dialog.CurrentPassword.Password);
            }
            finally { dialog.Close(); }
        }
        finally { Directory.Delete(root, true); }
    });

    private static void Prepare(Window window)
    {
        window.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(
            new Uri("/GameHelper.Desktop;component/Themes/Dark.xaml", UriKind.Relative)));
        window.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(
            new Uri("/GameHelper.Desktop;component/Themes/FormControls.xaml", UriKind.Relative)));
        WindowSnapshot.PrepareOffscreen(window);
    }

    private static void Capture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("GAMEHELPER_TEST_VISUAL_OUTPUT") is not { Length: > 0 } output) return;
        Directory.CreateDirectory(output);
        WindowSnapshot.Save(window, Path.Combine(output, name));
    }

    private static void Click(DependencyObject root, string content)
    {
        FindButton(root, content).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static Button FindButton(DependencyObject root, string content) => Descendants<Button>(root).Single(button =>
        (button.Content is TextBlock text ? text.Text : button.Content as string) == content);

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, index);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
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
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    private static Task OnSta(Action test) => OnSta(() => { test(); return Task.CompletedTask; });
}
