using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace GameHelper.Desktop;

/// <summary>Local private-collection credential. A salted hash verifier, never the password itself.</summary>
internal sealed class PrivateCollectionPasswordStore
{
    internal const int MinimumLength = 4;
    internal const int MaximumLength = 32;
    private const int CurrentVersion = 1;
    private const int DefaultIterations = 210_000;
    private const int MinimumIterations = 10_000;
    private const int MaximumIterations = 1_000_000;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly string? _path;
    private readonly bool _canPersist;
    private readonly Action? _beforeDerivation;
    private readonly object _operationGate = new();
    private volatile Credential? _credential;

    internal PrivateCollectionPasswordStore(string? configPath, bool readOnly = false, Action? beforeDerivation = null)
    {
        _canPersist = !readOnly && configPath is not null;
        _path = configPath is null ? null : Path.GetFullPath(configPath) + ".private-collection.json";
        _credential = Read(_path);
        _beforeDerivation = beforeDerivation;
    }

    internal bool HasPassword => _credential is not null;
    internal bool CanPersist => _canPersist;

    internal Task SetAsync(string password, CancellationToken cancellationToken = default) =>
        RunAsync(() => Set(password, cancellationToken), cancellationToken);

    internal Task<bool> VerifyAsync(string? password, CancellationToken cancellationToken = default) =>
        RunAsync(() => Verify(password), cancellationToken);

    internal Task ChangeAsync(string current, string next, CancellationToken cancellationToken = default) => RunAsync(() =>
    {
        if (!Verify(current)) throw new ArgumentException("当前密码不正确。", nameof(current));
        cancellationToken.ThrowIfCancellationRequested();
        Set(next, cancellationToken);
    }, cancellationToken);

    internal Task ClearAsync(string current, CancellationToken cancellationToken = default) => RunAsync(() =>
    {
        if (!Verify(current)) throw new ArgumentException("当前密码不正确。", nameof(current));
        EnsureWritable();
        cancellationToken.ThrowIfCancellationRequested();
        File.Delete(_path!);
        _credential = null;
    }, cancellationToken);

    // All dialogs using this store share one operation lane. A change checks the old
    // password and writes the replacement in the same operation, never on the dispatcher.
    private Task<T> RunAsync<T>(Func<T> operation, CancellationToken cancellationToken) => Task.Run(() =>
    {
        lock (_operationGate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return operation();
        }
    }, cancellationToken);

    private Task RunAsync(Action operation, CancellationToken cancellationToken) =>
        RunAsync(() => { operation(); return true; }, cancellationToken);

    private void Set(string password, CancellationToken cancellationToken)
    {
        EnsureWritable();
        if (Validate(password) is { } error) throw new ArgumentException(error, nameof(password));
        var salt = RandomNumberGenerator.GetBytes(16);
        var credential = new Credential(CurrentVersion, Convert.ToBase64String(salt),
            Convert.ToBase64String(Hash(password, salt, DefaultIterations)), DefaultIterations);
        cancellationToken.ThrowIfCancellationRequested();
        DesktopDocumentStore.Write(_path!, credential);
        _credential = credential;
    }

    private bool Verify(string? password)
    {
        if (_credential is not { } credential || string.IsNullOrEmpty(password)) return false;
        try
        {
            var salt = Convert.FromBase64String(credential.Salt);
            var expected = Convert.FromBase64String(credential.Hash);
            var iterations = Math.Clamp(credential.Iterations, MinimumIterations, MaximumIterations);
            return CryptographicOperations.FixedTimeEquals(Hash(password, salt, iterations), expected);
        }
        catch (FormatException) { return false; }
    }

    /// <summary>Letters are case-insensitive so the console keyboard can enter the same password.</summary>
    internal static string? Validate(string password) =>
        password.Length is < MinimumLength or > MaximumLength ? $"密码需为 {MinimumLength}–{MaximumLength} 位字母或数字。"
        : !password.All(char.IsAsciiLetterOrDigit) ? "密码只能使用字母和数字。" : null;

    private byte[] Hash(string password, byte[] salt, int iterations)
    {
        _beforeDerivation?.Invoke();
        return Rfc2898DeriveBytes.Pbkdf2(password.ToLowerInvariant(), salt, iterations, HashAlgorithmName.SHA256, 32);
    }

    private void EnsureWritable()
    {
        if (!_canPersist) throw new InvalidOperationException("当前界面不能保存私人收藏密码。");
    }

    private static Credential? Read(string? path)
    {
        if (path is null || !File.Exists(path)) return null;
        try
        {
            var credential = JsonSerializer.Deserialize<Credential>(File.ReadAllText(path), JsonOptions);
            return credential is { Version: CurrentVersion, Iterations: >= MinimumIterations and <= MaximumIterations }
                && TryDecode(credential.Salt, 16) && TryDecode(credential.Hash, 32) ? credential : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { return null; }
    }

    private static bool TryDecode(string? value, int length)
    {
        if (string.IsNullOrEmpty(value)) return false;
        try { return Convert.FromBase64String(value).Length == length; }
        catch (FormatException) { return false; }
    }

    private sealed record Credential(int Version, string Salt, string Hash, int Iterations);
}

/// <summary>Dispatcher-owned unlock state for one window over the shared credential.</summary>
internal sealed class PrivateCollectionAccess(PrivateCollectionPasswordStore store)
{
    internal PrivateCollectionPasswordStore Store => store;
    internal bool HasPassword => store.HasPassword;
    internal bool IsUnlocked { get; private set; }
    internal long UnlockGeneration { get; private set; }

    // The active prompt commits a successful result on the dispatcher, never in the worker.
    internal bool TryCompleteUnlock(long generation)
    {
        if (generation != UnlockGeneration) return false;
        IsUnlocked = true;
        return true;
    }

    internal void Lock()
    {
        UnlockGeneration++;
        IsUnlocked = false;
    }
}

/// <summary>Validation and error text for the password dialog, independent of WPF.</summary>
internal sealed class PrivateCollectionPasswordForm(PrivateCollectionPasswordStore store)
{
    internal string? Error { get; private set; }

    internal async Task<bool> UnlockAsync(string password, CancellationToken cancellationToken = default)
    {
        Error = null;
        if (string.IsNullOrEmpty(password)) { Error = "请输入密码。"; return false; }
        try { if (await store.VerifyAsync(password, cancellationToken)) return true; }
        catch (CryptographicException) { Error = "密码未能验证，请重试。"; return false; }
        Error = "密码不正确，请重试。";
        return false;
    }

    internal Task<bool> SetupAsync(string password, string confirm, CancellationToken cancellationToken = default)
    {
        if (ValidateNew(password, confirm) is { } error) { Error = error; return Task.FromResult(false); }
        return SaveAsync(() => store.SetAsync(password, cancellationToken), "密码未能保存：");
    }

    internal Task<bool> ChangeAsync(string current, string next, string confirm, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(current)) { Error = "请输入当前密码。"; return Task.FromResult(false); }
        if (ValidateNew(next, confirm) is { } error) { Error = error; return Task.FromResult(false); }
        return SaveAsync(() => store.ChangeAsync(current, next, cancellationToken), "密码未能保存：");
    }

    internal Task<bool> RemoveAsync(string current, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(current)) { Error = "请输入当前密码。"; return Task.FromResult(false); }
        return SaveAsync(() => store.ClearAsync(current, cancellationToken), "密码未能取消：");
    }

    private string? ValidateNew(string password, string confirm)
    {
        if (PrivateCollectionPasswordStore.Validate(password) is { } problem) return problem;
        return string.Equals(password, confirm, StringComparison.OrdinalIgnoreCase) ? null : "两次输入的新密码不一致。";
    }

    private async Task<bool> SaveAsync(Func<Task> action, string failurePrefix)
    {
        Error = null;
        try { await action(); return true; }
        catch (ArgumentException ex) { Error = ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        { Error = failurePrefix + ex.Message; }
        return false;
    }
}
