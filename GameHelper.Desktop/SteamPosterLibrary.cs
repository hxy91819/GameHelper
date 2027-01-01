using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Media;
using GameHelper.Core.Utilities;
using GameHelper.Infrastructure.Artwork;
using Microsoft.Win32;

namespace GameHelper.Desktop;

internal sealed record GameArtwork(ImageSource? Image, bool IsCover, string Description);

/// <summary>One selectable search result: a Steam game to associate, or Nintendo art to store as a local cover.</summary>
internal sealed record PosterCandidate(SteamArtworkGame? Steam, NintendoArtworkGame? Nintendo)
{
    public string Name => Steam?.Name ?? Nintendo!.Name + " · 任天堂";
    public string Identity => Steam is { } steam ? $"{steam.Name}\nSteam {steam.AppId}" : $"{Nintendo!.Name}\n任天堂欧洲站";
}
internal sealed record PosterSearch(IReadOnlyList<PosterCandidate> Candidates, PosterCandidate? Best, string? Warning);

/// <summary>Artwork belongs to the desktop; associations never change launch or automation settings.</summary>
internal sealed class SteamPosterLibrary
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false })
    { Timeout = TimeSpan.FromSeconds(20) };
    private readonly SteamArtworkClient _client;
    private readonly NintendoArtworkClient? _nintendo;
    private readonly string? _linksPath;
    private readonly string? _coversDirectory;
    private readonly bool _allowNetwork;
    private Dictionary<string, uint> _links;
    private readonly DesktopDocument<Dictionary<string, uint>> _document;
    private readonly Func<uint, string?> _localPoster;

    public SteamPosterLibrary(string? configPath, bool allowNetwork, IDesktopDocumentReader? reader = null) : this(configPath, allowNetwork,
        new SteamArtworkClient(Http, Path.Combine(AppDataPath.GetGameHelperDirectory(), "cache", "steam-posters"), LocalGameArtwork.IsValidPoster), LocalPoster, reader,
        Path.Combine(AppDataPath.GetGameHelperDirectory(), "covers"), new NintendoArtworkClient(Http)) { }

    internal SteamPosterLibrary(string? configPath, bool allowNetwork, SteamArtworkClient client, Func<uint, string?> localPoster, IDesktopDocumentReader? reader = null,
        string? coversDirectory = null, NintendoArtworkClient? nintendo = null)
    {
        _nintendo = nintendo;
        _allowNetwork = allowNetwork;
        _linksPath = configPath is null ? null : configPath + ".desktop-artwork.json";
        _client = client;
        _localPoster = localPoster;
        _coversDirectory = string.IsNullOrWhiteSpace(coversDirectory) ? null : coversDirectory;
        _document = new(_linksPath, () => new(), reader: reader);
        var saved = _document.Read();
        _links = _document.UsesSqlite ? new(saved, StringComparer.OrdinalIgnoreCase) : saved;
    }

    internal bool AllowNetwork => _allowNetwork;
    internal uint? AssociatedAppId(string dataKey) => _links.TryGetValue(dataKey, out var linked) ? linked : null;

    public Task<IReadOnlyList<SteamArtworkGame>> SearchAsync(string query, CancellationToken cancellationToken) => _client.SearchAsync(query, cancellationToken);
    internal bool HasAssociation(string dataKey) => _links.ContainsKey(dataKey);
    internal async Task<bool> MatchNameAsync(string dataKey, string title, CancellationToken cancellationToken)
    {
        if (HasAssociation(dataKey)) return false;
        var found = await SearchAsync(title, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (HasAssociation(dataKey) || SteamArtworkNameMatcher.BestMatch(title, found) is not { } exact) return false;
        return await Task.Run(() => TryAssociateMissing(dataKey, exact.AppId), cancellationToken);
    }
    /// <summary>Automatic matches never replace an association the user saved while the search was running.</summary>
    private bool TryAssociateMissing(string dataKey, uint appId)
    {
        lock (_saveGate)
        {
            if (HasAssociation(dataKey)) return false;
            SaveCore(dataKey, appId);
            return true;
        }
    }
    /// <summary>Steam first; Nintendo is asked only when Steam has no confident result for this game.</summary>
    internal async Task<PosterSearch> SearchCandidatesAsync(string query, string title, CancellationToken cancellationToken)
    {
        var steam = await SearchAsync(query, cancellationToken);
        var candidates = steam.Select(item => new PosterCandidate(item, null)).ToList();
        if (SteamArtworkNameMatcher.BestMatch(title, steam) is { } best) return new(candidates, candidates.First(item => item.Steam == best), null);
        if (_nintendo is null || !_allowNetwork) return new(candidates, null, null);
        try
        {
            var found = (await _nintendo.SearchAsync(query, cancellationToken)).Select(item => new PosterCandidate(null, item)).ToList();
            var exact = NintendoArtworkClient.ExactMatch(title, found.Select(item => item.Nintendo!).ToList());
            return new([.. candidates, .. found], found.FirstOrDefault(item => exact is not null && item.Nintendo == exact), null);
        }
        catch (HttpRequestException ex) { return new(candidates, null, ex.Message); }
    }

    /// <summary>Automatic fallback for games without any Steam identity. An unreachable Nintendo host never fails the Steam batch.</summary>
    internal async Task<bool> MatchNintendoAsync(string dataKey, string title, string executable, string target, CancellationToken cancellationToken)
    {
        if (_nintendo is not { Available: true } || !_allowNetwork || !CanStoreCover(dataKey) || LocalCoverPaths(dataKey).Any()
            || await HasSteamIdentityAsync(dataKey, executable, target, cancellationToken)) return false;
        try
        {
            return NintendoArtworkClient.ExactMatch(title, await _nintendo.SearchAsync(title, cancellationToken)) is { } exact
                && await StoreNintendoAsync(dataKey, exact, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)) { return false; }
    }

    /// <summary>Stores a user-chosen Nintendo result; returns false when the game already had both images.</summary>
    internal async Task<bool> UseNintendoAsync(string dataKey, string executable, string target, NintendoArtworkGame game, CancellationToken cancellationToken)
    {
        if (!CanStoreCover(dataKey)) throw new InvalidOperationException("此游戏的标识不能用作封面文件名，无法保存任天堂图片。");
        if (await HasSteamIdentityAsync(dataKey, executable, target, cancellationToken))
            throw new InvalidOperationException("此游戏已关联 Steam，会优先使用 Steam 海报。请选择 Steam 结果，或先恢复自动识别。");
        return await StoreNintendoAsync(dataKey, game, cancellationToken);
    }

    internal async Task<ImageSource?> PreviewAsync(NintendoArtworkGame game, CancellationToken cancellationToken)
    {
        if (_nintendo is null) return null;
        var bytes = await _nintendo.DownloadAsync(game.PosterUrl, thumbnail: true, cancellationToken);
        return await Task.Run(() => PosterComposer.ToPoster(bytes) is { } poster ? LocalGameArtwork.DecodePoster(poster) : null, cancellationToken);
    }

    private async Task<bool> HasSteamIdentityAsync(string dataKey, string executable, string target, CancellationToken cancellationToken) =>
        HasAssociation(dataKey) || await Task.Run(() => SteamArtworkIdentity.Resolve(executable, target), cancellationToken) is not null;

    // Only missing files are written: covers the user placed by hand are never replaced.
    private async Task<bool> StoreNintendoAsync(string dataKey, NintendoArtworkGame game, CancellationToken cancellationToken)
    {
        var stored = false;
        if (!LocalCoverPaths(dataKey).Any())
        {
            var bytes = await _nintendo!.DownloadAsync(game.PosterUrl, thumbnail: false, cancellationToken);
            var poster = await Task.Run(() => PosterComposer.ToPoster(bytes), cancellationToken) ?? throw new InvalidDataException("任天堂图片无法读取。");
            stored = await Task.Run(() => TryWriteCover(dataKey, string.Empty, poster), cancellationToken);
        }
        if (game.BannerUrl is not { } url || LocalCoverPaths(dataKey, ".banner").Any()) return stored;
        try
        {
            var banner = await _nintendo!.DownloadAsync(url, thumbnail: false, cancellationToken);
            if (LocalGameArtwork.IsValidPoster(banner)) stored |= await Task.Run(() => TryWriteCover(dataKey, ".banner", banner), cancellationToken);
        }
        // The wide image is optional; a stored poster stays useful without it.
        catch (Exception ex) when (stored && (ex is HttpRequestException or InvalidDataException or IOException or UnauthorizedAccessException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))) { }
        return stored;
    }

    private bool TryWriteCover(string dataKey, string suffix, byte[] bytes)
    {
        Directory.CreateDirectory(_coversDirectory!);
        var path = Path.Combine(_coversDirectory!, dataKey + suffix + ".jpg");
        try { AtomicFile.Write(path, temporary => File.WriteAllBytes(temporary, bytes), overwrite: false); return true; }
        catch (IOException) when (File.Exists(path)) { return false; }
    }

    internal async Task<ImageSource?> PreviewAsync(uint appId, CancellationToken cancellationToken)
    {
        var path = await _client.GetPosterAsync(appId, cancellationToken);
        return path is null ? null : await Task.Run(() => LocalGameArtwork.LoadPoster(path), cancellationToken);
    }

    public void Associate(string dataKey, uint? appId)
    {
        lock (_saveGate) SaveCore(dataKey, appId);
    }
    // Order: _saveGate -> SQLite writer; release writer before taking the projection admission gate.
    // The worker releases admission before directory lease -> SQLite writer, and never takes _saveGate.
    // Never take this gate under a SQLite transaction, directory lease or projection gate. Storage/queue admission must not
    // synchronously call back into Associate/this store; no UI dispatch, network, or user callbacks under the gate.
    private readonly object _saveGate = new();
    private void SaveCore(string dataKey, uint? appId)
    {
        if (_linksPath is null) throw new InvalidOperationException("此只读界面不能保存海报关联。");
        var next = new Dictionary<string, uint>(_links, StringComparer.OrdinalIgnoreCase);
        if (appId is > 0) next[dataKey] = appId.Value;
        else next.Remove(dataKey);
        _document.Write(next);
        _links = next;
    }

    public async Task<GameArtwork> LoadAsync(string dataKey, string executable, string target, CancellationToken cancellationToken, bool refresh)
    {
        uint? id = _links.TryGetValue(dataKey, out var linked) ? linked : null;
        id ??= await Task.Run(() => SteamArtworkIdentity.Resolve(executable, target), cancellationToken);
        var fallback = await Task.Run(() => LocalGameArtwork.LoadIcon(executable), cancellationToken);
        if (id is null)
        {
            // Games without a Steam page (itch.io and friends) show a locally placed covers/<dataKey> file; a Steam id, once known, keeps outranking it.
            var cover = await Task.Run(() => LocalCoverPaths(dataKey).Select(LocalGameArtwork.LoadPoster)
                .FirstOrDefault(image => image is not null), cancellationToken);
            return cover is not null ? new GameArtwork(cover, true, "本地封面") : new GameArtwork(fallback, false, "尚未关联 Steam 海报");
        }
        try
        {
            var cached = await Task.Run(() => _client.GetCachedPoster(id.Value) ?? _localPoster(id.Value), cancellationToken);
            if (!refresh && cached is not null && await Task.Run(() => LocalGameArtwork.LoadPoster(cached), cancellationToken) is { } local)
                return new GameArtwork(local, true, $"Steam 海报 · {id}");
            var downloaded = _allowNetwork ? await _client.GetPosterAsync(id.Value, cancellationToken, refresh) : cached;
            downloaded ??= cached;
            if (downloaded is not null && await Task.Run(() => LocalGameArtwork.LoadPoster(downloaded), cancellationToken) is { } poster)
                return new GameArtwork(poster, true, $"Steam 海报 · {id}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or JsonException or OperationCanceledException) { }
        return new GameArtwork(fallback, false, $"Steam {id} 海报暂不可用，可重新匹配后重试");
    }

    internal async Task<ImageSource?> LoadBannerAsync(string dataKey, string executable, string target, CancellationToken cancellationToken, bool header = false, bool refresh = false)
    {
        var linked = AssociatedAppId(dataKey);
        var id = linked ?? await Task.Run(() => SteamArtworkIdentity.Resolve(executable, target), cancellationToken);
        if (id is null)
        {
            // A dedicated wide image wins; keep existing single-file landscape covers working too.
            return await Task.Run(() => LocalCoverPaths(dataKey, ".banner").Concat(LocalCoverPaths(dataKey))
                .Where(LocalGameArtwork.IsWideBannerImage)
                .Select(LocalGameArtwork.LoadBanner).FirstOrDefault(image => image is not null), cancellationToken);
        }
        var path = await Task.Run(() => (header ? _client.GetCachedHeader(id.Value) : _client.GetCachedCapsule(id.Value)), cancellationToken);
        if ((path is null || refresh) && _allowNetwork) path = header ? await _client.GetHeaderAsync(id.Value, cancellationToken, refresh) : await _client.GetCapsuleAsync(id.Value, cancellationToken, refresh);
        return path is null ? null : await Task.Run(() => LocalGameArtwork.LoadBanner(path), cancellationToken);
    }

    private static string? LocalPoster(uint appId)
    {
        var steam = Environment.GetEnvironmentVariable("GAMEHELPER_STEAM_ROOT")
            ?? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (steam is null) return null;
        var cache = Path.Combine(steam, "appcache", "librarycache");
        var older = Path.Combine(cache, appId + "_library_600x900.jpg");
        if (File.Exists(older) && LocalGameArtwork.LoadPoster(older) is not null) return older;
        var modern = Path.Combine(cache, appId.ToString());
        if (!Directory.Exists(modern)) return null;
        return Directory.EnumerateFiles(modern, "*library_600x900*.jpg", SearchOption.TopDirectoryOnly)
            .FirstOrDefault(path => LocalGameArtwork.LoadPoster(path) is not null);
    }

    private bool CanStoreCover(string dataKey) => _coversDirectory is not null && dataKey.Length > 0 && dataKey.All(item => char.IsLetterOrDigit(item) || item is '-' or '_');

    /// <summary>Data keys are plain slugs (letters, digits, '-' and '_') to keep lookups inside covers.</summary>
    private IEnumerable<string> LocalCoverPaths(string dataKey, string suffix = "")
    {
        if (!CanStoreCover(dataKey)) return [];
        return new[] { "jpg", "jpeg", "png" }.Select(ext => Path.Combine(_coversDirectory!, dataKey + suffix + "." + ext))
            .Where(File.Exists);
    }
}
