using System.Net;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameHelper.Desktop;
using GameHelper.Infrastructure.Artwork;

namespace GameHelper.Tests;

public sealed class NintendoArtworkTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gh-nintendo", Guid.NewGuid().ToString("N"));
    private string Covers => Path.Combine(_root, "covers");
    public NintendoArtworkTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, true);

    private SteamPosterLibrary Library(HttpClient http, TimeProvider? clock = null) => new(Path.Combine(_root, "config.yml"), true,
        new SteamArtworkClient(http, Path.Combine(_root, "cache"), LocalGameArtwork.IsValidPoster), _ => null,
        coversDirectory: Covers, nintendo: new NintendoArtworkClient(http, clock));

    [Fact]
    public async Task AutomaticMatch_SplitsJoinedNameAndStoresPosterAndBannerWithoutSteamId()
    {
        using var handler = new Handler(); using var http = new HttpClient(handler);
        var library = Library(http);
        Assert.True(await library.MatchNintendoAsync("dread", "MetroidDread", "unlocated.exe", "", CancellationToken.None));
        Assert.Contains("q=Metroid%20Dread", handler.Searches.Single(), StringComparison.Ordinal);
        Assert.False(library.HasAssociation("dread"));
        var loaded = await library.LoadAsync("dread", "unlocated.exe", "", CancellationToken.None, false);
        Assert.True(loaded.IsCover);
        var poster = Frame(Path.Combine(Covers, "dread.jpg"));
        Assert.Equal((800, 1200), (poster.PixelWidth, poster.PixelHeight));
        Assert.True(LocalGameArtwork.IsWideBannerImage(Path.Combine(Covers, "dread.banner.jpg")));
    }

    [Theory]
    [InlineData("Metroid")]
    [InlineData("Metroid Dread 2")]
    public async Task AutomaticMatch_RequiresTheSameTitle(string title)
    {
        using var handler = new Handler(); using var http = new HttpClient(handler);
        Assert.False(await Library(http).MatchNintendoAsync("dread", title, "unlocated.exe", "", CancellationToken.None));
        Assert.False(Directory.Exists(Covers));
    }

    [Fact]
    public async Task UserCoversAndSteamIdentityAreNeverReplaced()
    {
        using var handler = new Handler(); using var http = new HttpClient(handler);
        var library = Library(http);
        Directory.CreateDirectory(Covers);
        var mine = Path.Combine(Covers, "dread.png"); await File.WriteAllTextAsync(mine, "mine");
        Assert.False(await library.MatchNintendoAsync("dread", "Metroid Dread", "unlocated.exe", "", CancellationToken.None));
        var game = new NintendoArtworkGame(1, "Metroid Dread", Handler.Square, Handler.Wide);
        Assert.True(await library.UseNintendoAsync("dread", "unlocated.exe", "", game, CancellationToken.None));
        Assert.Equal("mine", await File.ReadAllTextAsync(mine));
        Assert.False(File.Exists(Path.Combine(Covers, "dread.jpg")));
        Assert.True(File.Exists(Path.Combine(Covers, "dread.banner.jpg")));
        Assert.False(await library.UseNintendoAsync("dread", "unlocated.exe", "", game, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => library.UseNintendoAsync("steam", "unlocated.exe", "steam://rungameid/620", game, CancellationToken.None));
    }

    [Fact]
    public async Task Search_AsksNintendoOnlyWithoutConfidentSteamResultAndSurvivesItsOutage()
    {
        using var handler = new Handler(); using var http = new HttpClient(handler);
        var library = Library(http);
        Assert.Equal(620u, (await library.SearchCandidatesAsync("Portal 2", "Portal 2", CancellationToken.None)).Best?.Steam?.AppId);
        Assert.Empty(handler.Searches);
        var found = await library.SearchCandidatesAsync("Metroid Dread", "Metroid Dread", CancellationToken.None);
        Assert.Equal("Metroid Dread", found.Best?.Nintendo?.Name);
        Assert.Contains(found.Candidates, item => item.Steam is not null);
        handler.Broken = true;
        var outage = await library.SearchCandidatesAsync("Metroid Dread", "Metroid Dread", CancellationToken.None);
        Assert.Null(outage.Best); Assert.NotEmpty(outage.Candidates); Assert.NotNull(outage.Warning);
    }

    [Fact]
    public async Task Outage_RetriesOnceThenPausesAutomaticSearchesForFiveMinutes()
    {
        using var handler = new Handler { Broken = true }; using var http = new HttpClient(handler);
        var clock = new Clock(); var library = Library(http, clock);
        Task<bool> Match() => library.MatchNintendoAsync("dread", "Metroid Dread", "unlocated.exe", "", CancellationToken.None);
        Assert.False(await Match()); Assert.Equal(2, handler.Searches.Count);
        Assert.False(await Match()); Assert.Equal(2, handler.Searches.Count);
        handler.Broken = false; clock.Now += TimeSpan.FromMinutes(5);
        Assert.True(await Match());
    }

    [Fact]
    public async Task Download_RejectsOtherHosts()
    {
        using var http = new HttpClient(new Handler());
        await Assert.ThrowsAsync<ArgumentException>(() => new NintendoArtworkClient(http).DownloadAsync("https://example.com/eu/media/images/a.jpg", false, CancellationToken.None));
    }

    [Fact]
    public void Composer_KeepsWholeSquareOverDarkerBackdropAndLeavesPortraitUntouched()
    {
        var poster = PosterComposer.ToPoster(Png(1000, 1000))!;
        using var stream = new MemoryStream(poster);
        var frame = new FormatConvertedBitmap(BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgr32, null, 0);
        byte At(int x, int y) { var pixel = new byte[4]; frame.CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), pixel, 4, 0); return pixel[0]; }
        foreach (var (x, y) in new[] { (5, 210), (795, 990) }) Assert.InRange(At(x, y), 190, 210);
        foreach (var (x, y) in new[] { (400, 50), (400, 1150) }) Assert.InRange(At(x, y), 110, 130);
        var portrait = Png(600, 900);
        Assert.Same(portrait, PosterComposer.ToPoster(portrait));
        Assert.Null(PosterComposer.ToPoster(new byte[100]));
    }

    private static BitmapFrame Frame(string path) => BitmapFrame.Create(new MemoryStream(File.ReadAllBytes(path)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    private static byte[] Png(int width, int height)
    {
        var pixels = new byte[width * height * 4]; Array.Fill(pixels, (byte)200);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4)));
        using var stream = new MemoryStream(); encoder.Save(stream); return stream.ToArray();
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Handler : HttpMessageHandler
    {
        public const string Square = "https://www.nintendo.com/eu/media/images/sq_image500w.jpg";
        public const string Wide = "https://www.nintendo.com/eu/media/images/wide_image500w.jpg";
        public List<string> Searches { get; } = [];
        public bool Broken { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            HttpContent content;
            if (uri.Host == "searching.nintendo-europe.com")
            {
                Searches.Add(uri.AbsoluteUri);
                content = new StringContent(Broken ? "" : $$"""{"response":{"docs":[{"fs_id":"1","title":"Metroid Dread","image_url_sq_s":"{{Square}}","image_url_h2x1_s":"{{Wide}}"},{"fs_id":"2","title":"Evil","image_url_sq_s":"https://example.com/a.jpg"}] } }""");
            }
            else if (uri.Host == "www.nintendo.com")
            {
                content = new ByteArrayContent(uri.AbsolutePath.Contains("wide", StringComparison.Ordinal) ? Png(1000, 500) : Png(1000, 1000));
                content.Headers.ContentType = new("image/png");
            }
            else content = new StringContent(uri.Host == "store.steampowered.com"
                ? """{"items":[{"id":620,"name":"Portal 2","type":"app"}]}"""
                : """{"response":{"store_items":[{"appid":620,"name":"Portal 2","type":0}]}}""");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    /// <summary>Opt-in check against the real catalogue; images are kept in the given directory for inspection.</summary>
    [NintendoLiveFact]
    public async Task Live_FindsAndComposesRealArtwork()
    {
        var output = Environment.GetEnvironmentVariable("GAMEHELPER_TEST_NINTENDO_POSTER")!;
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
        var library = new SteamPosterLibrary(Path.Combine(_root, "config.yml"), true, new SteamArtworkClient(http, _root, _ => false), _ => null,
            coversDirectory: output, nintendo: new NintendoArtworkClient(http));
        Assert.True(await library.MatchNintendoAsync("dread", "MetroidDread", "unlocated.exe", "", CancellationToken.None));
        var cadence = await library.SearchCandidatesAsync("CadenceOfHyrule", "CadenceOfHyrule", CancellationToken.None);
        Assert.Null(cadence.Best);
        var choice = cadence.Candidates.First(item => item.Nintendo?.Name.StartsWith("Cadence of Hyrule", StringComparison.Ordinal) == true);
        Assert.True(await library.UseNintendoAsync("cadence", "unlocated.exe", "", choice.Nintendo!, CancellationToken.None));
    }
}

public sealed class NintendoLiveFactAttribute : FactAttribute
{
    public NintendoLiveFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GAMEHELPER_TEST_NINTENDO_POSTER")))
            Skip = "Set GAMEHELPER_TEST_NINTENDO_POSTER to an output directory to query Nintendo of Europe.";
    }
}
