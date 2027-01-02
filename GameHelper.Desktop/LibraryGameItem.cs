using System.Globalization;
using System.IO;
using System.Windows.Media;
using GameHelper.Core.Models;

namespace GameHelper.Desktop;

/// <summary>Shelf sections in display order; games that cannot start here always come last.</summary>
internal enum ShelfSection { Recent, Resting, Completed, Unplayed, Away }

public sealed class LibraryGameItem : ObservableState
{
    private ControllerSupport _controller = new();
    public ControllerSupport Controller => _controller;
    public string ConsoleControllerLabel => Controller is { Status: "unlisted", Manual: null }
        ? "Steam 未标注手柄支持" : Controller.Label;
    internal int ControllerVersion;
    internal (string Executable, string Target, uint? AppId)? ControllerIdentity;
    internal bool ControllerQueued;
    internal Task ControllerLoading = Task.CompletedTask;
    internal DateTimeOffset ControllerRefreshAfter;
    internal void SetController(ControllerSupport value)
    {
        _controller = value;
        Changed(nameof(Controller));
        Changed(nameof(ConsoleControllerLabel));
    }
    internal const string DefaultDs4WindowsPath = @"D:\Program Files\DS4Windows\DS4Windows\DS4Windows.exe";
    private bool _useDs4Windows;
    private string _ds4WindowsPath;
    private string _name;
    private string _executable;
    private string _target;
    private string _arguments;
    private string _directory;
    private string _speed;
    private string _speedHotkeys;
    private bool _hdr;
    private bool? _monitorModeEnabled;
    private bool _adult;
    private bool _savedAdult;
    private bool _enabled;
    private bool _useSpeed;
    private bool _dirty;
    private string _state;
    private long _minutes;
    private DateTime? _runningStartedAt;
    private string? _runningElapsed;
    private ImageSource? _artwork;
    private ImageSource? _bannerArtwork;
    private ImageSource? _detailArtwork;
    private bool _artworkIsCover;
    private string _posterStatus = "正在读取海报…";
    private int _artworkVersion;
    private readonly LibraryGame _baseline;
    private GameInstallation _installation;
    internal Task ArtworkLoading { get; set; } = Task.CompletedTask;

    public LibraryGameItem(LibraryGame row)
    {
        _baseline = row;
        ActionEditor = new GameActionEditor(row.Config.Actions, ActionsEdited);
        LastPlayedAt = row.LastPlayedAt;
        _installation = row.Installation;
        DataKey = row.Config.DataKey;
        _palette = GamePalette.Fallback(DataKey);
        Revision = row.Revision;
        _name = row.Config.DisplayName ?? DataKey;
        _executable = row.Config.Executable ?? string.Empty;
        _target = row.Config.Launch?.Target ?? row.Config.ExecutablePath ?? string.Empty;
        _useDs4Windows = row.Config.Launch?.Ds4WindowsPath is not null;
        _ds4WindowsPath = row.Config.Launch?.Ds4WindowsPath ?? DefaultDs4WindowsPath;
        _arguments = row.Config.Launch?.Arguments ?? string.Empty;
        _directory = row.Config.Launch?.WorkingDirectory ?? string.Empty;
        _hdr = row.Config.HdrEnabled;
        _monitorModeEnabled = row.Config.MonitorModeEnabled;
        _adult = row.Config.Adult;
        _savedAdult = row.Config.Adult;
        _enabled = row.Config.IsEnabled;
        _useSpeed = row.Config.SpeedMultiplier is not null;
        _speed = (row.Config.SpeedMultiplier ?? 1.5).ToString(CultureInfo.CurrentCulture);
        _speedHotkeys = SpeedHotkey.FormatLines(row.Config.SpeedHotkeys);
        Processes = row.Processes ?? []; LaunchRequestId = row.LaunchRequestId; LaunchProcessId = row.LaunchProcessId;
        _state = row.State;
        _minutes = row.TotalMinutes;
        _runningStartedAt = row.RunningStartedAt;
    }

    private IReadOnlyList<string> _genres = [];
    public IReadOnlyList<string> Genres => _genres;
    public string GenreLabel => SavedAdult ? "私人收藏" + (_genres.Count == 0 ? "" : " · " + string.Join(" · ", _genres))
        : _genres.Count == 0 ? "未分类" : string.Join(" · ", _genres);
    /// <summary>Privacy filtering follows the saved classification, never an unsaved checkbox.</summary>
    internal bool SavedAdult => _savedAdult;
    public bool Adult { get => _adult; set { if (Set(ref _adult, value)) Edited(); } }
    internal Task GenresLoading { get; set; } = Task.CompletedTask;
    internal int GenreVersion { get; set; }
    internal (string Executable, string Target)? GenreIdentity { get; set; }
    internal void SetGenres(IReadOnlyList<string> genres)
    {
        if (_genres.SequenceEqual(genres, StringComparer.OrdinalIgnoreCase)) return;
        _genres = genres.ToArray();
        Changed(nameof(Genres)); Changed(nameof(GenreLabel));
    }
    public GameActionEditor ActionEditor { get; private set; }
    private void ActionsEdited() { Edited(); Changed(nameof(ActionEditor)); }
    public string DataKey { get; }
    public string Revision { get; }
    public DateTimeOffset? LastPlayedAt { get; private set; }
    public string LastPlayedLabel => LastPlayedAt is { } date ? $"最近游玩 {date.LocalDateTime:MM/dd HH:mm}" : "尚无已完成记录";
    public string Name { get => _name; set { if (Set(ref _name, value)) Edited(); } }
    public string Executable { get => _executable; set { if (Set(ref _executable, value)) Edited(); } }
    public string Target { get => _target; set { if (Set(ref _target, value)) { Edited(); ChangedLaunch(); } } }
    public string Arguments { get => _arguments; set { if (Set(ref _arguments, value)) Edited(); } }
    public string Directory { get => _directory; set { if (Set(ref _directory, value)) Edited(); } }
    public string Speed { get => _speed; set { if (Set(ref _speed, value)) { Edited(); Changed(nameof(SpeedSliderPosition)); } } }
    public string SpeedHotkeys { get => _speedHotkeys; set { if (Set(ref _speedHotkeys, value)) Edited(); } }
    /// <summary>倍速滑块允许的最小倍率。</summary>
    public const double MinSpeedValue = 0.1;
    /// <summary>倍速滑块允许的最大倍率；超出区间的历史配置在写入滑块值时被收拢进来。</summary>
    public const double MaxSpeedValue = 10;
    /// <summary>倍速滑块的数值视图：读取时落到滑块区间（未填按 1.5），写入时按 0.1 步进取整并同步回 <see cref="Speed"/> 文本。</summary>
    public double SpeedValue
    {
        get => Math.Clamp(TryParseSpeed(_speed) ?? 1.5, MinSpeedValue, MaxSpeedValue);
        set
        {
            value = Math.Clamp(value, MinSpeedValue, MaxSpeedValue);
            value = GameSpeedScale.RoundToTick(value);
            var text = value.ToString("0.##", CultureInfo.CurrentCulture);
            if (_speed == text) return;
            _speed = text;
            Edited();
            Changed(nameof(Speed));
            Changed(nameof(SpeedSliderPosition));
        }
    }
    public double SpeedSliderPosition
    {
        // Show the closest tick without changing a hand-tuned saved value until edited.
        get => GameSpeedScale.ToPosition(GameSpeedScale.RoundToTick(SpeedValue));
        set => SpeedValue = GameSpeedScale.ToSpeed(value);
    }
    public static DoubleCollection SpeedSliderTicks { get; } = CreateSpeedSliderTicks();
    private static DoubleCollection CreateSpeedSliderTicks()
    {
        var ticks = new DoubleCollection(Enumerable.Range(1, 100).Select(step => GameSpeedScale.ToPosition(step / 10d)));
        ticks.Freeze();
        return ticks;
    }
    public bool Hdr { get => _hdr; set { if (Set(ref _hdr, value)) Edited(); } }
    public bool SwitchMonitorMode
    {
        get => _monitorModeEnabled != false;
        set { if (value != SwitchMonitorMode) { _monitorModeEnabled = value; Changed(); Edited(); } }
    }
    public bool Enabled { get => _enabled; set { if (Set(ref _enabled, value)) Edited(); } }
    public bool UseSpeed { get => _useSpeed; set { if (Set(ref _useSpeed, value)) Edited(); } }
    public bool UseDs4Windows { get => _useDs4Windows; set { if (Set(ref _useDs4Windows, value)) Edited(); } }
    public string Ds4WindowsPath { get => _ds4WindowsPath; set { if (Set(ref _ds4WindowsPath, value)) Edited(); } }
    public bool IsDirty { get => _dirty; private set => Set(ref _dirty, value); }
    public string State { get => _state; private set => Set(ref _state, value); }
    internal IReadOnlyList<GameProcess> Processes { get; private set; } = [];
    internal Guid? LaunchRequestId { get; private set; }
    internal int? LaunchProcessId { get; private set; }
    public bool IsRunning => IsRunningState(_state);
    public string LaunchLabel => IsRunning ? "游戏运行中" : State == "启动中" ? "正在启动…" : IsAway ? "不在本机" : _minutes > 0 ? "▶  继续玩" : "▶  开始玩";
    /// <summary>What the next launch will do, in order; or why it cannot start.</summary>
    public string LaunchHint => IsRunning ? string.Empty
        : IsAway ? "程序已不在原来的位置，游玩记录仍然保留。重新安装到原位置会自动恢复。"
        : string.IsNullOrWhiteSpace(Target) ? "还没有记录这款游戏的位置。指定一次程序，以后就能从这里启动。"
        : InstallationState == GameInstallationState.Unknown && InstallationDetail.Contains("未连接", StringComparison.Ordinal) ? InstallationDetail
        : string.Join(" → ", new[] { Hdr ? "打开 HDR" : null, UseDs4Windows ? "启动 DS4Windows" : "关闭 DS4Windows", "打开游戏", UseSpeed ? $"变速到 {Speed}×" : null }.Where(step => step is not null));
    /// <summary>The configured program is confirmed gone, so launching cannot work.</summary>
    public bool IsAway => !IsRunning && InstallationState == GameInstallationState.Missing;
    /// <summary>Short reason this game cannot be started here; empty when it can.</summary>
    public string PresenceLabel => IsRunning ? string.Empty : IsAway ? "不在本机" : string.IsNullOrWhiteSpace(Target) ? "未记录位置" : string.Empty;
    public bool CannotStart => PresenceLabel.Length > 0;
    private void ChangedLaunch()
    {
        foreach (var name in new[] { nameof(LaunchLabel), nameof(LaunchHint), nameof(IsAway), nameof(PresenceLabel), nameof(CannotStart), nameof(CardBadge) }) Changed(name);
    }
    public string? RunningClock => IsRunning ? _runningElapsed ?? "正在计时" : null;
    internal double Hours => _minutes / 60d;
    internal long Minutes => _minutes;
    internal SpineArt? SpineArt { get; private set; }
    internal double SpineWidth => GameSpine.WidthFor(_minutes);
    public double ListBarWidth => Math.Clamp(_minutes / 60d * .9, _minutes > 0 ? 2 : 0, 90);
    public string SpineTip => $"{Name}\n{(_minutes > 0 ? StatisticsViewModel.Duration(_minutes) : "还没玩过")}{(CannotStart ? "\n" + PresenceLabel : "")}";
    private GamePalette _palette;
    internal GamePalette Palette { get => _palette; private set { if (Set(ref _palette, value)) Changed(nameof(MarkBrush)); } }
    public Brush MarkBrush => _palette.Mark;
    /// <summary>Catalog order and shelf group are presentation state owned by the library view model.</summary>
    internal int ShelfOrder { get; set; }
    internal ShelfSection Section { get; set; }
    public string SectionName => Section switch
    {
        ShelfSection.Recent => "最近", ShelfSection.Resting => "放了一阵", ShelfSection.Completed => "已通关",
        ShelfSection.Unplayed => "还没开始", _ => "现在启动不了"
    };
    public string PlayedAgo(DateTimeOffset now)
    {
        if (LastPlayedAt is not { } date) return _minutes > 0 ? "日期未知" : "还没玩过";
        var days = (now.LocalDateTime.Date - date.LocalDateTime.Date).Days;
        return days <= 0 ? "今天" : days == 1 ? "昨天" : days < 7 ? $"{days} 天前" : days < 31 ? $"{days / 7} 周前" : days < 365 ? $"{days / 30} 个月前" : $"{date.LocalDateTime:yyyy/MM}";
    }
    public string LastPlayedAgo => PlayedAgo(DateTimeOffset.Now);
    public string PlaySummary => _minutes > 0 ? $"一共 {StatisticsViewModel.Duration(_minutes)}，{LastPlayedAgo}玩过" : "还没玩过";
    internal static bool IsRunningState(string state) => state is "运行中" or "运行中·外部";
    /// <summary>状态徽章文本：运行中卡片附加本局实时计时的 mm:ss，其他状态原样。</summary>
    public string StateDisplay => IsRunning && _runningElapsed is not null ? $"{_state} · {_runningElapsed}" : _state;
    /// <summary>运行中卡片的会话计时行；停止运行后为 null。</summary>
    public string? RunningSessionLine => IsRunning && _runningElapsed is not null ? $"本次已玩 {_runningElapsed}" : null;
    public ImageSource? Artwork { get => _artwork; private set => Set(ref _artwork, value); }
    public bool ArtworkIsCover { get => _artworkIsCover; private set { if (Set(ref _artworkIsCover, value)) Changed(nameof(ArtworkIsIcon)); } }
    public bool ArtworkIsIcon => !ArtworkIsCover;
    public string PosterStatus { get => _posterStatus; private set => Set(ref _posterStatus, value); }
    public ImageSource? CoverArtwork => ArtworkIsCover ? Artwork : null;
    public ImageSource? BannerArtwork => _bannerArtwork;
    public ImageSource? DetailArtwork => _detailArtwork;
    public string CardBadge => IsRunning ? StateDisplay : CannotStart ? PresenceLabel : Hdr ? "HDR" : string.Empty;
    public string CardSummary => $"{_minutes / 60d:0.#} 小时";
    public string HoursValue => $"{_minutes / 60d:0.#}";
    public string TotalHours => $"{_minutes / 60d:0.#} 小时";
    public string LastPlayedShort => LastPlayedAt is { } date ? date.LocalDateTime.ToString("MM/dd") : "尚未游玩";
    public string Playtime => $"历史时长 {_minutes / 60d:0.#} 小时";
    public string Summary => !Enabled ? "自动化已暂停" : string.Join(" · ", new[] { Hdr ? "HDR" : "SDR", UseSpeed ? $"{Speed}×" : null }.Where(value => value is not null));
    public string Initial => string.IsNullOrEmpty(Name) ? "G" : StringInfo.GetNextTextElement(Name);
    public GameInstallationState InstallationState => _installation.State;
    public string InstallationLabel => _installation.State switch { GameInstallationState.Installed => "本机已安装", GameInstallationState.Missing => "本地未找到", _ => "安装位置待确认" };
    public string InstallationDetail => _installation.Description;

    private void Edited()
    {
        IsDirty = true;
        Changed(nameof(Summary)); Changed(nameof(LaunchHint)); Changed(nameof(SpineTip));
        Changed(nameof(Initial)); Changed(nameof(CardBadge));
    }

    public void RefreshRuntime(LibraryGame row)
    {
        if (_savedAdult != row.Config.Adult) { _savedAdult = row.Config.Adult; Changed(nameof(GenreLabel)); }
        LastPlayedAt = row.LastPlayedAt; Changed(nameof(LastPlayedLabel)); Changed(nameof(LastPlayedShort)); Changed(nameof(LastPlayedAgo)); Changed(nameof(PlaySummary)); Changed(nameof(CardBadge)); Changed(nameof(CardSummary)); Changed(nameof(TotalHours)); Changed(nameof(HoursValue));
        var startChanged = _runningStartedAt != row.RunningStartedAt;
        var stateChanged = _state != row.State;
        Processes = row.Processes ?? []; LaunchRequestId = row.LaunchRequestId; LaunchProcessId = row.LaunchProcessId;
        State = row.State;
        if (stateChanged) { Changed(nameof(IsRunning)); Changed(nameof(RunningClock)); ChangedLaunch(); }
        _runningStartedAt = row.RunningStartedAt;
        if (startChanged || !IsRunning) _runningElapsed = null;
        if (startChanged || stateChanged)
        {
            Changed(nameof(StateDisplay)); Changed(nameof(CardBadge));
            Changed(nameof(RunningSessionLine));
        }
        if (_installation != row.Installation)
        {
            _installation = row.Installation;
            Changed(nameof(InstallationState)); Changed(nameof(InstallationLabel)); Changed(nameof(InstallationDetail));
            ChangedLaunch(); Changed(nameof(SpineTip));
        }
        if (_minutes != row.TotalMinutes) { _minutes = row.TotalMinutes; Changed(nameof(Playtime)); Changed(nameof(CardSummary)); Changed(nameof(TotalHours)); Changed(nameof(HoursValue));
            Changed(nameof(SpineWidth)); Changed(nameof(SpineTip)); Changed(nameof(ListBarWidth)); Changed(nameof(PlaySummary)); Changed(nameof(LaunchLabel)); }
    }

    /// <summary>每秒推进运行中游戏的"本局已玩"计时（由 <see cref="LibraryViewModel"/> 的时钟驱动）。</summary>
    internal void OnSecondTick(DateTime now)
    {
        if (!IsRunning)
        {
            if (_runningElapsed is not null)
            {
                _runningElapsed = null;
                Changed(nameof(StateDisplay)); Changed(nameof(CardBadge));
                Changed(nameof(RunningSessionLine));
            }
            return;
        }

        if (_runningStartedAt is not { } start) return;
        var elapsed = now - start;
        if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
        var text = $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        if (text != _runningElapsed)
        {
            _runningElapsed = text;
            Changed(nameof(RunningClock)); Changed(nameof(StateDisplay)); Changed(nameof(CardBadge));
            Changed(nameof(RunningSessionLine));
        }
    }

    internal async Task LoadArtworkAsync(SteamPosterLibrary posters, CancellationToken cancellationToken, bool refresh = false)
    {
        var version = ++_artworkVersion;
        try
        {
            var artwork = await posters.LoadAsync(DataKey, Executable, Target, cancellationToken, refresh);
            var (palette, spineArt) = artwork.IsCover
                ? await Task.Run(() => (GamePalette.FromPoster(artwork.Image), SpineArt.FromPoster(artwork.Image)), cancellationToken) : (null, null);
            if (cancellationToken.IsCancellationRequested || version != _artworkVersion) return;
            SpineArt = spineArt;
            Artwork = artwork.Image;
            ArtworkIsCover = artwork.IsCover; Changed(nameof(CoverArtwork));
            Palette = palette ?? GamePalette.Fallback(DataKey);
            PosterStatus = artwork.Description;
            var banners = await Task.WhenAll(posters.LoadBannerAsync(DataKey, Executable, Target, cancellationToken, refresh: refresh),
                posters.LoadBannerAsync(DataKey, Executable, Target, cancellationToken, header: true, refresh: refresh));
            if (!cancellationToken.IsCancellationRequested && version == _artworkVersion)
            { _bannerArtwork = banners[0]; _detailArtwork = banners[1] ?? banners[0]; Changed(nameof(BannerArtwork)); Changed(nameof(DetailArtwork)); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Text.Json.JsonException)
        { if (version == _artworkVersion) PosterStatus = "海报暂不可用，可重新匹配后重试"; }
    }

    /// <summary>Keeps the visible poster while a saved revision reloads its artwork, so saving never flashes the cover away.</summary>
    internal void CarryArtwork(LibraryGameItem previous)
    {
        _artwork = previous._artwork; _artworkIsCover = previous._artworkIsCover; _posterStatus = previous._posterStatus;
        _bannerArtwork = previous._bannerArtwork; _detailArtwork = previous._detailArtwork; _palette = previous._palette; SpineArt = previous.SpineArt;
        _runningElapsed = _runningStartedAt == previous._runningStartedAt ? previous._runningElapsed : null;
        if (_controller == new ControllerSupport()) _controller = previous._controller;
    }

    internal LibraryDraft ExportDraft() => new(_baseline, Name, Executable, Target, Arguments, Directory, Speed, Hdr, Enabled, UseSpeed, UseDs4Windows, Ds4WindowsPath, SpeedHotkeys, ActionEditor.Snapshot() ?? [], Adult, _monitorModeEnabled);
    internal static LibraryGameItem RestoreDraft(LibraryDraft draft)
    {
        var item = new LibraryGameItem(draft.Baseline)
        {
            _name = draft.Name, _executable = draft.Executable, _target = draft.Target,
            _arguments = draft.Arguments, _directory = draft.Directory, _speed = draft.Speed, _speedHotkeys = draft.SpeedHotkeys,
            _hdr = draft.Hdr, _enabled = draft.Enabled, _useSpeed = draft.UseSpeed, _dirty = true,
            _adult = draft.Adult ?? draft.Baseline.Config.Adult,
            _monitorModeEnabled = draft.MonitorModeEnabled ?? draft.Baseline.Config.MonitorModeEnabled,
            _useDs4Windows = draft.UseDs4Windows, _ds4WindowsPath = draft.Ds4WindowsPath ?? DefaultDs4WindowsPath
        };
        item.ActionEditor = new GameActionEditor(draft.Actions ?? draft.Baseline.Config.Actions, item.ActionsEdited);
        return item;
    }

    public GameConfig ToConfig()
    {
        double? speed = null;
        if (UseSpeed)
        {
            if (!TryParseSpeed(Speed, out var parsed)) throw new ArgumentException("倍速必须是大于 0 的数字。");
            speed = parsed;
        }
        var hotkeys = SpeedHotkey.ParseLines(SpeedHotkeys);
        if (string.IsNullOrWhiteSpace(Name)) throw new ArgumentException("请输入游戏名称。");
        if (UseDs4Windows && string.IsNullOrWhiteSpace(Target)) throw new ArgumentException("启用 DS4Windows 前，请先配置游戏启动入口。");
        return new GameConfig
        {
            DataKey = DataKey, DisplayName = Name.Trim(), Executable = Executable.Trim(),
            Actions = ActionEditor.Save(),
            IsEnabled = Enabled, HdrEnabled = Hdr, Adult = Adult, SpeedMultiplier = speed, SpeedHotkeys = hotkeys,
            MonitorModeEnabled = _monitorModeEnabled,
            Launch = string.IsNullOrWhiteSpace(Target) ? null : new GameLaunchOptions
            {
                Target = Target.Trim(), Arguments = NullIfEmpty(Arguments), WorkingDirectory = NullIfEmpty(Directory),
                Ds4WindowsPath = UseDs4Windows ? Ds4WindowsPath.Trim() : null
            }
        };
    }

    private static string? NullIfEmpty(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static double? TryParseSpeed(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
        && double.IsFinite(value) && value > 0 ? value : null;

    private static bool TryParseSpeed(string? text, out double value)
    {
        var parsed = TryParseSpeed(text);
        value = parsed ?? 0;
        return parsed is not null;
    }
}
