using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using GameHelper.Core.Utilities;
using GameHelper.Infrastructure.Storage.Sqlite;

namespace RuntimeBaselines;

internal static partial class Program
{
    private const string GameKey = "baseline-game";
    private const string GameConfigText = "games: []\n";

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args is ["child"])
            {
                Thread.Sleep(TimeSpan.FromSeconds(4));
                return 0;
            }
            if (args is not [var mode, var sandbox, var countText, var result])
                throw new ArgumentException("Expected <etw|seed|cold|warm|writer> <sandbox> <count> <result-file>.");
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Environment.SetEnvironmentVariable("GAMEHELPER_DATA_DIR", sandbox);
            Environment.SetEnvironmentVariable("GAMEHELPER_CONSOLEHOST_DISABLE_SINGLE_INSTANCE", "1");
            var count = int.Parse(countText, CultureInfo.InvariantCulture);
            object? rows = mode switch
            {
                "seed" => Seed(),
                "etw" => RunEtwAsync(count).GetAwaiter().GetResult(),
                "cold" or "warm" or "writer" => RunWpf(mode, count),
                _ => throw new ArgumentException("Unknown mode: " + mode)
            };
            File.WriteAllText(result, JsonSerializer.Serialize(rows));
            return 0;
        }
        catch (Exception ex)
        {
            if (args.Length == 4) File.WriteAllText(args[3] + ".error", ex.ToString());
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static object? Seed()
    {
        var config = AppDataPath.GetConfigPath();
        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        File.WriteAllText(config, GameConfigText);
        var factory = new SqliteConnectionFactory();
        new SqliteDatabaseInitializer(factory).InitializeAsync().GetAwaiter().GetResult();
        using (var connection = factory.OpenConnection())
        {
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO config_scopes(config_path) VALUES($p);";
            command.Parameters.AddWithValue("$p", config);
            command.ExecuteNonQuery();
        }
        new SqliteControllerSupportStore(factory, TimeProvider.System).SaveManual(config, GameKey, true);
        return null;
    }

    private static double Milliseconds(long start, long end) => Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;
}
