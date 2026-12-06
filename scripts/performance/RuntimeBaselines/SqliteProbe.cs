using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using GameHelper.Core.Abstractions;
using GameHelper.Core.Models;
using GameHelper.Core.Utilities;
using GameHelper.Desktop;
using GameHelper.Desktop.Input;
using GameHelper.Infrastructure.Ipc;
using GameHelper.Infrastructure.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace RuntimeBaselines;

internal static partial class Program
{
    private static List<object> RunWpf(string mode, int samples)
    {
        // The host constructor schedules Startup, even without Application.Run.
        // The isolated archive's hook leaves its resource initialization intact.
        Environment.SetEnvironmentVariable("GAMEHELPER_BASELINE_NO_STARTUP", "1");
        var finished = new TaskCompletionSource<List<object>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.InitializeComponent();
                var dispatcher = Dispatcher.CurrentDispatcher;
                dispatcher.BeginInvoke(new Action(async () =>
                {
                    try { finished.SetResult(await MeasureLaunchesAsync(mode, samples)); }
                    catch (Exception ex) { finished.SetException(ex); }
                }));
                // Do not show either native window. A normal console-window Close would restore
                // the desktop and steal focus. The one-shot probe process owns this background STA.
                Dispatcher.Run();
            }
            catch (Exception ex) { finished.TrySetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return finished.Task.WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
    }

    private static async Task<List<object>> MeasureLaunchesAsync(string mode, int samples)
    {
        var config = AppDataPath.GetConfigPath();
        using var model = new LibraryViewModel(new LaunchOnlyPipe(config), configPath: null, metadataConfigPath: config);
        var row = new LibraryGame
        {
            Config = new GameConfig
            {
                DataKey = GameKey, DisplayName = "Sandbox game", Executable = "sandbox.exe",
                Launch = new() { Target = Path.Combine(AppDataPath.GetGameHelperDirectory(), "not-launched.exe") }
            },
            Revision = "baseline",
            State = "未运行"
        };
        var game = new LibraryGameItem(row);
        // Seed an already visible item without a preflight controller metadata query. This allows
        // the cold sample to be the first SQLite Manual read in a new process, not the fourth.
        game.ControllerIdentity = (game.Executable, game.Target, null);
        game.ControllerRefreshAfter = DateTimeOffset.MaxValue;
        Field<ObservableCollection<LibraryGameItem>>(model, "_games").Add(game);
        typeof(LibraryViewModel).GetProperty(nameof(LibraryViewModel.Connected))!.SetValue(model, true);
        var desktop = new MainWindow(model);
        var window = new ConsoleModeWindow(desktop, model);
        Field<DispatcherTimer>(desktop, "_refreshTimer").Stop();
        Field<DispatcherTimer>(window, "refresh").Stop();
        Call(window, "Reload");
        var sqlTiming = typeof(SqliteControllerSupportStore).GetField("RuntimeBaselineManualTiming", PrivateStatic)
            ?? throw new InvalidOperationException("Invoke the probe via measure-runtime-baselines.ps1.");
        var sendTiming = typeof(GameLibraryPipe).GetField("RuntimeBaselineLaunchSending", PrivateStatic)
            ?? throw new InvalidOperationException("Invoke the probe via measure-runtime-baselines.ps1.");
        var result = new List<object>(samples);
        try
        {
            var needsWarmup = mode != "cold";
            using var writer = mode == "writer" ? StartWriter() : null;
            using var tx = writer?.BeginTransaction(deferred: false);
            if (writer is not null)
            {
                using var command = writer.CreateCommand();
                command.Transaction = tx;
                command.CommandText = "UPDATE controller_support_overrides SET supported=0 WHERE data_key=$key;";
                command.Parameters.AddWithValue("$key", GameKey);
                if (command.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("Writer failed to acquire and change the target row.");
            }
            for (var sample = needsWarmup ? -3 : 0; sample < samples; ++sample)
            {
                var measurement = new ManualMeasurement();
                sqlTiming.SetValue(null, (Action<long, long, bool?>)((a, b, supported) =>
                    measurement.QueryTicks.Add((a, b, supported))));
                sendTiming.SetValue(null, (Action<long>)(t => measurement.SendTick = t));

                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                await using var server = new NamedPipeServerStream(GameLibraryPipe.NameFor(config), PipeDirection.InOut,
                    1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                var received = ReceiveAsync(server, row, deadline.Token);
                try
                {
                    measurement.ConfirmTick = Stopwatch.GetTimestamp();
                    Call(window, "Handle", ControllerAction.Confirm);
                    await received;
                    while (model.IsBusy || Field<bool>(window, "actionBusy"))
                        await Task.Delay(1, deadline.Token);
                    if (measurement.QueryTicks is not [(var begin, var end, true)] || measurement.SendTick == 0
                        || !(measurement.ConfirmTick <= begin && begin <= end && end <= measurement.SendTick))
                        throw new InvalidOperationException("Expected one ordered query reading committed true and one send inside each WPF Confirm.");
                    if (sample >= 0) result.Add(new
                    {
                        Mode = mode, Sample = sample, ProcessId = Environment.ProcessId,
                        QueryMs = Milliseconds(begin, end),
                        ConfirmToSendMs = Milliseconds(measurement.ConfirmTick, measurement.SendTick),
                        ConfirmToQueryMs = Milliseconds(measurement.ConfirmTick, begin),
                        QueryToSendMs = Milliseconds(end, measurement.SendTick)
                    });
                    // Reset only probe state. Production's successful launch waits for a real monitored process.
                    Field<ConsoleLaunchState>(window, "launchState").Fail();
                    model.ConsoleLaunchRequestId = null;
                }
                catch (OperationCanceledException ex)
                {
                    throw new InvalidOperationException($"No complete launch for sample {sample}; {model.ActionError} "
                        + Field<string>(window, "interactionStatus"), ex);
                }
            }
            tx?.Rollback();
            return result;
        }
        finally
        {
            sqlTiming.SetValue(null, null);
            sendTiming.SetValue(null, null);
            Field<WindowControllerInput>(window, "input").Dispose();
        }
    }

    // SQLite's production WAL stays enabled. Hold a real writer transaction on the same
    // override row; the launcher must read the committed value, never the uncommitted false.
    private static SqliteConnection StartWriter() => new SqliteConnectionFactory().OpenConnection();

    private static async Task ReceiveAsync(NamedPipeServerStream server, LibraryGame row, CancellationToken token)
    {
        await server.WaitForConnectionAsync(token);
        var request = await GameLibraryPipe.ReadAsync<GameLibraryRequest>(server, token);
        if (request.Operation != GameLibraryOperation.Launch || request.DataKey != GameKey || request.LaunchRequestId is null)
            throw new InvalidOperationException($"Unexpected {request.Operation} request on the isolated test pipe.");
        await GameLibraryPipe.WriteAsync(server, new GameLibraryResponse { Success = true, Games = [row] }, token);
    }

    private static V Field<V>(object item, string name) => (V)item.GetType().GetField(name, PrivateInstance)!.GetValue(item)!;
    private static void Call(object item, string name, params object[] args) => item.GetType().GetMethod(name, PrivateInstance)!.Invoke(item, args);
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;

    private sealed class ManualMeasurement
    {
        internal long ConfirmTick;
        internal long SendTick;
        internal List<(long, long, bool?)> QueryTicks { get; } = [];
    }

    private sealed class LaunchOnlyPipe(string config) : IGameLibrary
    {
        private readonly GameLibraryPipe _pipe = new(config);

        public Task<GameLibraryResponse> ExecuteAsync(GameLibraryRequest request, CancellationToken cancellationToken = default) =>
            request.Operation == GameLibraryOperation.Launch
                ? _pipe.ExecuteAsync(request, cancellationToken)
                : Task.FromResult(new GameLibraryResponse { Success = true });
    }
}
