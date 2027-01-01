using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameHelper.Infrastructure.Artwork;

/// <summary>A Switch title from Nintendo of Europe's public catalogue; it carries no Steam identity.</summary>
public sealed record NintendoArtworkGame(uint Id, string Name, string PosterUrl, string? BannerUrl);

/// <summary>Searches Nintendo of Europe's key-less catalogue and downloads bounded artwork from its own image host.</summary>
public sealed class NintendoArtworkClient(HttpClient http, TimeProvider? timeProvider = null)
{
    private const int ImageLimit = 5 * 1024 * 1024;
    private const string Thumbnail = "_image500w";
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(5);
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private long _retryAfterTicks;

    /// <summary>False for five minutes after a failed search, so a batch does not wait on an unreachable host per game.</summary>
    public bool Available => _clock.GetUtcNow().UtcTicks >= Interlocked.Read(ref _retryAfterTicks);

    public async Task<IReadOnlyList<NintendoArtworkGame>> SearchAsync(string query, CancellationToken cancellationToken)
    {
        var term = SearchTerm(query);
        if (term.Length is < 1 or > 120) return [];
        var url = "https://searching.nintendo-europe.com/en/select?wt=json&rows=8"
            + "&fl=" + Uri.EscapeDataString("fs_id,title,image_url,image_url_sq_s,image_url_h2x1_s,image_url_h16x9_s")
            + "&fq=" + Uri.EscapeDataString("type:GAME AND system_type:nintendoswitch*")
            + "&q=" + Uri.EscapeDataString(term);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var found = Parse(await ReadAsync(url, 512 * 1024, timeout.Token).ConfigureAwait(false));
                Interlocked.Exchange(ref _retryAfterTicks, 0);
                return found;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidDataException or IOException or OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // The catalogue occasionally answers with a non-JSON body; one immediate retry recovers it.
                if (attempt == 0 && !timeout.IsCancellationRequested) continue;
                Interlocked.Exchange(ref _retryAfterTicks, (_clock.GetUtcNow() + Cooldown).UtcTicks);
                throw new HttpRequestException("任天堂搜索暂不可用，请稍后重试。", ex);
            }
        }
    }

    /// <summary>The unique title equal to the game name; unlike Steam this secondary source never accepts fuzzy matches.</summary>
    public static NintendoArtworkGame? ExactMatch(string title, IReadOnlyList<NintendoArtworkGame> candidates)
    {
        var match = SteamArtworkNameMatcher.ExactMatch(title, candidates.Select(item => new SteamArtworkGame(item.Id, item.Name)).ToList());
        return match is null ? null : candidates.First(item => item.Id == match.AppId);
    }

    /// <summary>Downloads the original image, falling back to the 500px variant listed by the catalogue.</summary>
    public async Task<byte[]> DownloadAsync(string url, bool thumbnail, CancellationToken cancellationToken)
    {
        if (!IsImageUrl(url)) throw new ArgumentException("不是任天堂官方图片地址。", nameof(url));
        var original = url.Replace(Thumbnail, string.Empty, StringComparison.Ordinal);
        if (!thumbnail && original != url)
        {
            try { return await ReadAsync(original, ImageLimit, cancellationToken, image: true).ConfigureAwait(false); }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException) { }
        }
        return await ReadAsync(url, ImageLimit, cancellationToken, image: true).ConfigureAwait(false);
    }

    /// <summary>Also splits joined folder names ("CadenceOfHyrule"), which the catalogue cannot find as one word.</summary>
    internal static string SearchTerm(string query)
    {
        var term = SteamArtworkNameMatcher.SearchTerm(query);
        return term.Contains(' ', StringComparison.Ordinal) ? term : Regex.Replace(term, "(?<=[a-z])(?=[A-Z0-9])", " ");
    }

    private static List<NintendoArtworkGame> Parse(byte[] body)
    {
        using var json = JsonDocument.Parse(body);
        var found = new List<NintendoArtworkGame>();
        if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("response", out var response)
            || response.ValueKind != JsonValueKind.Object || !response.TryGetProperty("docs", out var docs) || docs.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Nintendo returned an unexpected response.");
        foreach (var item in docs.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !uint.TryParse(Text(item, "fs_id"), out var id) || id == 0
                || Text(item, "title") is not { Length: > 0 and <= 300 } title) continue;
            // Square key art first: packshots show the plastic case and an age rating.
            var poster = Image(item, "image_url_sq_s") ?? Image(item, "image_url");
            if (poster is not null) found.Add(new(id, title, poster, Image(item, "image_url_h16x9_s") ?? Image(item, "image_url_h2x1_s")));
        }
        return found;
    }

    private static string? Text(JsonElement item, string key) =>
        item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static string? Image(JsonElement item, string key) => Text(item, key) is { } url && IsImageUrl(url) ? url : null;
    private static bool IsImageUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort && uri.Host == "www.nintendo.com" && uri.AbsolutePath.StartsWith("/eu/media/images/", StringComparison.Ordinal);

    private async Task<byte[]> ReadAsync(string url, int limit, CancellationToken cancellationToken, bool image = false)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (image && response.Content.Headers.ContentType?.MediaType is not ("image/jpeg" or "image/png"))
            throw new InvalidDataException("Nintendo returned a non-image response.");
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Nintendo response exceeds the size limit.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (output.Length + read > limit) throw new InvalidDataException("Nintendo response exceeds the size limit.");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }
}
