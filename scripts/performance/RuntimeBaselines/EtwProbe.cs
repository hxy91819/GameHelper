using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using GameHelper.Core.Abstractions;
using GameHelper.Core.Models;
using GameHelper.Core.Utilities;
using GameHelper.Infrastructure.Processes;

namespace RuntimeBaselines;

internal static partial class Program
{
    private static async Task<object> RunEtwAsync(int rounds)
    {
        const int pairs = 16;
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var matchName = "ghm" + suffix + ".exe";
        var otherName = "ghn" + suffix + ".exe";
        var matchPath = Path.Combine(AppContext.BaseDirectory, matchName);
        var otherPath = Path.Combine(AppContext.BaseDirectory, otherName);
        File.Copy(Environment.ProcessPath!, matchPath);
        File.Copy(Environment.ProcessPath!, otherPath);
        try
        {
            var probe = new TimedEtw(matchName, otherName);
            using var monitor = new EtwProcessMonitor(probe, [matchName], pathResolver: probe);
            monitor.Configure(new ProcessObservationPolicy([matchName], observeStopEvents: true));
            monitor.ProcessStarted += _ => probe.MarkDelivery();
            monitor.ProcessStopped += info => probe.MarkDelivery(info.ProcessId);
            monitor.Start();
            var rows = new List<object>();
            // Round -1 starts the reader and JITs the instrumented path; only rounds 0+ enter the CSV.
            for (var round = -1; round < rounds; ++round)
            {
                var group = new List<(Process Process, bool Matched)>();
                try
                {
                    var burst = Stopwatch.StartNew();
                    for (var pair = 0; pair < pairs; ++pair)
                    {
                        group.Add((Start(matchPath), true));
                        group.Add((Start(otherPath), false));
                    }
                    burst.Stop();
                    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    foreach (var (process, _) in group) await process.WaitForExitAsync(deadline.Token);
                    while (group.Any(item => !probe.Observations.ContainsKey((item.Process.Id, "stop"))
                            || !probe.Observations.ContainsKey((item.Process.Id, "start"))))
                        await Task.Delay(25, deadline.Token);
                    foreach (var (process, matched) in group)
                    {
                        foreach (var kind in new[] { "start", "stop" })
                        {
                            var item = probe.Observations[(process.Id, kind)];
                            bool reconciled = kind == "stop" && probe.Reconciled.TryRemove(process.Id, out _);
                            if (matched != (item.DeliveredAt is not null || reconciled))
                                throw new InvalidOperationException($"Unexpected {kind} delivery in round {round} for PID {process.Id} ({matched}).");
                            if (round >= 0) rows.Add(new
                            {
                                Round = round, process.Id, Matched = matched, Kind = kind, BurstMs = burst.Elapsed.TotalMilliseconds,
                                KernelToReaderMs = (item.ReaderUtc - item.KernelUtc).TotalMilliseconds,
                                KernelToDeliveredMs = (item.DeliveredAt - item.KernelUtc)?.TotalMilliseconds,
                                ReaderToDeliveredMs = item.DeliveredAfterMs, Reconciled = reconciled,
                                item.InspectCalls, item.InspectMs, item.PathCalls, item.PathMs
                            });
                            probe.Observations.TryRemove((process.Id, kind), out _);
                        }
                    }
                }
                finally
                {
                    foreach (var (process, _) in group)
                    {
                        using (process)
                        {
                            if (!process.HasExited) { process.Kill(); await process.WaitForExitAsync(); }
                        }
                    }
                }
            }
            return rows;
        }
        finally
        {
            File.Delete(matchPath);
            File.Delete(otherPath);
        }

        static Process Start(string path)
        {
            var start = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("child");
            return Process.Start(start) ?? throw new InvalidOperationException("Failed to start isolated child.");
        }
    }

    private sealed class EtwSample(DateTime kernelUtc)
    {
        internal DateTime KernelUtc { get; } = kernelUtc;
        internal DateTime ReaderUtc { get; } = DateTime.UtcNow;
        internal long Ticks { get; } = Stopwatch.GetTimestamp();
        internal DateTime? DeliveredAt { get; set; }
        internal double? DeliveredAfterMs { get; set; }
        internal int InspectCalls { get; set; }
        internal double InspectMs { get; set; }
        internal int PathCalls { get; set; }
        internal double PathMs { get; set; }
    }

    private sealed class TimedEtw(string matchName, string otherName) : IEtwRuntime, IProcessPathResolver
    {
        private readonly EtwRuntime _runtime = new(null);
        private readonly WindowsProcessPathResolver _paths = new();
        [ThreadStatic] private static EtwSample? _current;
        internal ConcurrentDictionary<(int, string), EtwSample> Observations { get; } = new();
        internal ConcurrentDictionary<int, byte> Reconciled { get; } = new();

        public void EnsureElevated() => _runtime.EnsureElevated();
        public IEtwSession CreateSession(string name) => new TimedSession(this, _runtime.CreateSession(name));
        public IReadOnlyCollection<string> GetActiveSessionNames() => _runtime.GetActiveSessionNames();
        public void StopSession(string name) => _runtime.StopSession(name);
        public IReadOnlyList<EtwProcessEvent> CaptureExistingProcesses(ProcessObservationPolicy policy) => _runtime.CaptureExistingProcesses(policy);
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) => _runtime.DelayAsync(delay, cancellationToken);

        public ProcessProbe InspectProcess(int processId)
        {
            if (_current is not { } row) return _runtime.InspectProcess(processId);
            var start = Stopwatch.GetTimestamp();
            try { return _runtime.InspectProcess(processId); }
            finally { ++row.InspectCalls; row.InspectMs += Milliseconds(start, Stopwatch.GetTimestamp()); }
        }

        public string? TryResolveExecutablePath(int processId)
        {
            if (_current is not { } row) return _paths.TryResolveExecutablePath(processId);
            var start = Stopwatch.GetTimestamp();
            try { return _paths.TryResolveExecutablePath(processId); }
            finally { ++row.PathCalls; row.PathMs += Milliseconds(start, Stopwatch.GetTimestamp()); }
        }

        internal void MarkDelivery(int? stoppedPid = null)
        {
            if (_current is not { } row)
            {
                if (stoppedPid is int pid) Reconciled.TryAdd(pid, 0);
                return;
            }
            row.DeliveredAt = DateTime.UtcNow;
            row.DeliveredAfterMs = Milliseconds(row.Ticks, Stopwatch.GetTimestamp());
        }

        private void Measure(EtwProcessEvent e, string kind, Action<EtwProcessEvent> inner)
        {
            if (e.Info.ProcessId is not { } pid || !(e.Info.ExecutableName.Equals(matchName, StringComparison.OrdinalIgnoreCase)
                || e.Info.ExecutableName.Equals(otherName, StringComparison.OrdinalIgnoreCase)))
            {
                inner(e);
                return;
            }
            var row = new EtwSample(e.TimestampUtc);
            _current = row;
            try { inner(e); }
            finally
            {
                _current = null;
                Observations.TryAdd((pid, kind), row);
            }
        }

        private sealed class TimedSession(TimedEtw owner, IEtwSession inner) : IEtwSession
        {
            public bool IsAlive => inner.IsAlive;
            public void Start(Action<EtwProcessEvent> started, Action<EtwProcessEvent> stopped, Action ended) =>
                inner.Start(e => owner.Measure(e, "start", started), e => owner.Measure(e, "stop", stopped), ended);
            public void Dispose() => inner.Dispose();
        }
    }
}
