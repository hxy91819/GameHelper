using System.Diagnostics;
using System.Globalization;
using System.Management;
using GameHelper.Core.Models;
using GameHelper.Infrastructure.Ipc;
using GameHelper.Infrastructure.Providers;

namespace GameHelper.Tests.EndToEnd;

public sealed partial class PublishedMonitorEndToEndTests
{
    [WindowsOnlyFact]
    public async Task PublishedRuntimeRestartReusesSharedCompanionKeeper()
    {
        if (!TryGuard(out var exePath)) return;
        using var sandbox = CreateSandbox();
        var batch = ConfigureCompanionBatch(sandbox, 2);
        var originalId = 0;
        try
        {
            var client = new GameLibraryPipe(sandbox.ConfigPath);
            byte[] ownership;
            string registry;
            using (var original = StartApp(exePath!, sandbox))
            {
                originalId = original.Id;
                await WaitForCompanionHostAsync(original, sandbox);
                await LaunchCompanionBatchAsync(client);
                await WaitForCompanionsAsync(batch.Markers);
                Assert.Equal(1, CountKeepers(original.Id));
                registry = Assert.Single(Directory.GetFiles(Path.Combine(sandbox.GameHelperDir, "action-processes"), "*.json"));
                ownership = await File.ReadAllBytesAsync(registry);
                await original.KillRootAsync(); // Production directory swap stops the runtime, not its child tree.
            }

            using var replacement = StartApp(exePath!, sandbox);
            try
            {
                await WaitForCompanionHostAsync(replacement, sandbox);
                await LaunchCompanionBatchAsync(client);
                Assert.Equal(ownership, await File.ReadAllBytesAsync(registry));
                Assert.All(batch.Markers, marker => Assert.Single(File.ReadAllLines(marker)));
                Assert.All(batch.Markers, marker => Assert.False(CompanionExited(marker)));
                Assert.Equal(0, CountKeepers(replacement.Id));
            }
            finally { StopAppAndSweepSessions(replacement); }
        }
        finally
        {
            await ReleaseCompanionBatchAsync(batch);
            if (originalId > 0)
                await WaitUntilAsync(() => CountKeepers(originalId, sandbox.RootDir) == 0,
                    ReadyTimeout, "keeper releases sandbox before cleanup");
        }
    }

    [CompanionPerformanceFact]
    public async Task PublishedCompanionLaunchPerformanceBaseline()
    {
        if (!TryGuard(out var exePath)) return;
        const int samples = 6;
        using var sandbox = CreateSandbox();
        // Same isolated host and Release path across samples. Each batch releases its trees
        // and waits for all keepers to exit so the next first-launch sample includes cold start.
        ConfigureCompanionBatch(sandbox, 0);
        using var app = StartApp(exePath!, sandbox);
        try
        {
            await WaitForCompanionHostAsync(app, sandbox);
            var client = new GameLibraryPipe(sandbox.ConfigPath);
            await LaunchCompanionBatchAsync(client); // Common JIT/IPC warm-up, excluded from every series.
            for (var sample = 0; sample < samples; sample++)
            {
                foreach (var count in new[] { 0, 1, 3 })
                {
                    var batch = await SaveCompanionBatchAsync(sandbox, client, count);
                    try
                    {
                        var first = await LaunchCompanionBatchAsync(client);
                        await WaitForCompanionsAsync(batch.Markers);
                        var keepers = CountKeepers(app.Id);
                        var reuse = await LaunchCompanionBatchAsync(client);
                        Assert.All(batch.Markers, marker => Assert.Single(File.ReadAllLines(marker)));
                        output.WriteLine(FormattableString.Invariant($"COMPANION,{count},{sample + 1},{first:F3},{reuse:F3},{keepers}"));
                    }
                    finally
                    {
                        await ReleaseCompanionBatchAsync(batch);
                        await WaitUntilAsync(() => CountKeepers(app.Id) == 0, ReadyTimeout, "empty keeper exits");
                    }
                }
            }
        }
        finally { StopAppAndSweepSessions(app); }
    }

    private Task WaitForCompanionHostAsync(AppHandle app, Sandbox sandbox) => WaitUntilOutputAsync(app, sandbox,
        value => value.Contains("GameAutomationService started"), ReadyTimeout, "companion runtime ready");

    private static async Task<double> LaunchCompanionBatchAsync(GameLibraryPipe client)
    {
        var timer = Stopwatch.StartNew();
        var response = await client.ExecuteAsync(new() { Operation = GameLibraryOperation.Launch, DataKey = ProbeDataKey });
        Assert.True(response.Success, response.Error);
        return timer.Elapsed.TotalMilliseconds;
    }

    private sealed record CompanionBatch(string Release, string[] Markers, GameAction[] Actions);

    private static CompanionBatch ConfigureCompanionBatch(Sandbox sandbox, int count)
    {
        var batch = BuildCompanionBatch(sandbox, count);
        new YamlConfigProvider(sandbox.ConfigPath).Change(settings =>
        {
            settings.Games[0].IsEnabled = false; // Deliberately isolate pre-launch ownership from game exit tracking.
            settings.Games[0].Launch = new() { Target = sandbox.ProbeExePath, Arguments = "1" };
            settings.Games[0].Actions = [..batch.Actions];
        });
        return batch;
    }

    private static async Task<CompanionBatch> SaveCompanionBatchAsync(Sandbox sandbox, GameLibraryPipe client, int count)
    {
        var batch = BuildCompanionBatch(sandbox, count);
        var list = await client.ExecuteAsync(new() { Operation = GameLibraryOperation.List });
        var row = Assert.Single(list.Games);
        row.Config.Actions = [..batch.Actions];
        var saved = await client.ExecuteAsync(new() { Operation = GameLibraryOperation.Save, DataKey = ProbeDataKey,
            ExpectedRevision = row.Revision, Game = row.Config });
        Assert.True(saved.Success, saved.Error);
        return batch;
    }

    private static CompanionBatch BuildCompanionBatch(Sandbox sandbox, int count)
    {
        var companion = Path.Combine(sandbox.RootDir, "gh-owned-companion.exe");
        if (!File.Exists(companion)) File.Copy(sandbox.ProbeExePath, companion);
        var prefix = Path.Combine(sandbox.RootDir, Guid.NewGuid().ToString("N"));
        var release = prefix + ".release";
        var markers = Enumerable.Range(0, count).Select(n => prefix + $".{n}.pid").ToArray();
        var actions = markers.Select(marker => new GameAction { When = "beforeLaunch", Type = "run", Path = companion,
            Arguments = $"\"{marker}\" \"{release}\" 90", SingleInstance = true }).ToArray();
        return new(release, markers, actions);
    }

    private Task WaitForCompanionsAsync(string[] markers) => WaitUntilAsync(() => markers.All(path => File.Exists(path)
        && int.TryParse(ReadTextFile(path).Trim(), out _)), ReadyTimeout, "owned companions entered");

    private async Task ReleaseCompanionBatchAsync(CompanionBatch batch)
    {
        File.WriteAllText(batch.Release, "go");
        await WaitUntilAsync(() => batch.Markers.All(CompanionExited), ReadyTimeout, "owned companions exited");
    }

    private static bool CompanionExited(string marker) => ReadTextFile(marker).Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .All(line => !int.TryParse(line.Trim(), CultureInfo.InvariantCulture, out var pid) || Exited(pid));

    private static bool Exited(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return process.HasExited; }
        catch (ArgumentException) { return true; }
    }

    private static int CountKeepers(int parent, string? inSandbox = null)
    {
        using var search = new ManagementObjectSearcher(FormattableString.Invariant(
            $"SELECT ExecutablePath FROM Win32_Process WHERE ParentProcessId = {parent} AND (Name = 'powershell.exe' OR Name LIKE 'GameHelper.ActionKeeper.%.exe')"));
        using var processes = search.Get();
        if (inSandbox is null) return processes.Count;
        var count = 0;
        foreach (ManagementObject process in processes)
        {
            using (process)
                if (process["ExecutablePath"] is string path && path.StartsWith(inSandbox + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) count++;
        }
        return count;
    }
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class CompanionPerformanceFactAttribute : FactAttribute
{
    public CompanionPerformanceFactAttribute()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("GAMEHELPER_MEASURE_COMPANIONS") != "1")
            Skip = "Companion performance sampling requires Windows and GAMEHELPER_MEASURE_COMPANIONS=1.";
    }
}
