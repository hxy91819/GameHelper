using GameHelper.Desktop.Input;

namespace GameHelper.Tests;

public sealed class DesktopControllerOwnershipTests
{
    [Fact]
    public async Task ListenerResumesWhenLibraryReleasesInput()
    {
        var scope = Scope();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Assert.False(await DesktopControllerOwnership.WaitForReleaseAsync(scope, timeout.Token));
        Task<bool> release;
        using (DesktopControllerOwnership.Claim(scope))
        {
            release = DesktopControllerOwnership.WaitForReleaseAsync(scope, timeout.Token);
            Assert.False(release.IsCompleted);
        }
        Assert.True(await release);
        Assert.False(await DesktopControllerOwnership.WaitForReleaseAsync(scope, timeout.Token));
    }

    [Fact]
    public async Task ListenerResumesWhenOwnerDisappearsWithoutReleasingInput()
    {
        var scope = Scope();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var exit = new ManualResetEventSlim();
        var claimed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Mutex? simulatedOwner = null;
        var thread = new Thread(() =>
        {
            // Windows abandons a mutex when its owning thread or process disappears.
            simulatedOwner = new Mutex(true, DesktopControllerOwnership.SignalName(scope));
            claimed.TrySetResult();
            exit.Wait();
        }) { IsBackground = true };
        thread.Start();
        try
        {
            await claimed.Task.WaitAsync(timeout.Token);
            var release = DesktopControllerOwnership.WaitForReleaseAsync(scope, timeout.Token);
            Assert.False(release.IsCompleted);
            exit.Set();
            Assert.True(await release);
        }
        finally
        {
            exit.Set();
            Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
            simulatedOwner?.Dispose();
        }
        Assert.False(await DesktopControllerOwnership.WaitForReleaseAsync(scope, timeout.Token));
    }

    private static string Scope() => @"Local\GameHelper.WakeTest." + Guid.NewGuid().ToString("N");
}
