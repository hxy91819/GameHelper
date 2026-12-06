using System.IO.Pipes;
using GameHelper.Core.Abstractions;
using GameHelper.Core.Models;
using GameHelper.Infrastructure.Ipc;
using GameHelper.Infrastructure.Processes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GameHelper.ConsoleHost.Services;

internal sealed class GameLibraryServer(IGameLibrary library, IConfigPathProvider config, ILogger<GameLibraryServer> logger, ConsoleRuntimeActions? console = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var snapshots = new SemaphoreSlim(1);
        var configPath = config.ConfigPath;
        await Task.WhenAll(
            ServeConnectionsAsync(GameLibraryPipe.NameFor(configPath), false, snapshots, stoppingToken),
            ServeConnectionsAsync(GameLibraryPipe.ListNameFor(configPath), true, snapshots, stoppingToken)).ConfigureAwait(false);
    }

    private async Task ServeConnectionsAsync(string pipeName, bool listOnly, SemaphoreSlim snapshots, CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut,
                    1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stoppingToken).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                var request = await GameLibraryPipe.ReadAsync<GameLibraryRequest>(pipe, timeout.Token).ConfigureAwait(false);
                GameLibraryResponse response;
                try
                {
                    response = (await ExecuteRequestAsync(request, listOnly, snapshots, timeout.Token).ConfigureAwait(false))
                        with { RuntimeProcessId = Environment.ProcessId };
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Game library request failed: {Operation}", request.Operation);
                    response = new GameLibraryResponse { Error = ex.Message };
                }
                await GameLibraryPipe.WriteAsync(pipe, response, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Library connection ended");
                try { await Task.Delay(100, stoppingToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task<GameLibraryResponse> ExecuteRequestAsync(GameLibraryRequest request, bool listOnly,
        SemaphoreSlim snapshots, CancellationToken token)
    {
        if (listOnly && request.Operation != GameLibraryOperation.List)
            return new GameLibraryResponse { Error = "此连接仅支持读取游戏列表。" };
        // The original single-instance pipe retains its admission and operation ordering.
        // The separate List endpoint can pass Launch, but not Save/Reload or other operations.
        var excludesList = request.Operation != GameLibraryOperation.Launch;
        if (excludesList) await snapshots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await (ConsoleRuntimeActions.Handles(request.Operation) && console is not null
                ? console.ExecuteAsync(request, token) : library.ExecuteAsync(request, token)).ConfigureAwait(false);
        }
        finally { if (excludesList) snapshots.Release(); }
    }
}
