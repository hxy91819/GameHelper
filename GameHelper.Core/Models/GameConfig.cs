using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace GameHelper.Core.Models;

/// <summary>
/// Represents a single game's automation settings and metadata.
/// </summary>
public class GameConfig
{
    /// <summary>Copies all stored fields, retaining reference equality semantics for game entries.
    /// Callers replacing mutable collections must detach those collections themselves.</summary>
    public GameConfig Copy() => (GameConfig)MemberwiseClone();

    /// <summary><c>speedAttach</c> policy value: attach as soon as the first game process starts (legacy behavior).</summary>
    public const string SpeedAttachPolicyImmediate = "immediate";

    /// <summary><c>speedAttach</c> policy value: defer the attach while a mod loader is detected beside the executable (default).</summary>
    public const string SpeedAttachPolicyAuto = "auto";

    /// <summary>
    /// Stable business key used by playtime storage and aggregation.
    /// This key must be globally unique to avoid cross-game data aggregation collisions.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    public string DataKey { get; set; } = string.Empty;

    /// <summary>
    /// Executable identity used for matching. This can be either an absolute executable path or an executable file name.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    public string? Executable { get; set; }

    /// <summary>
    /// Optional display-friendly name for UI surfaces. Falls back to <see cref="DataKey"/> when omitted.
    /// </summary>
    public string? DisplayName { get; set; }

    /// <summary>Hide this game from ordinary library collections; explicit adult collection only.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Adult { get; set; }

    /// <summary>
    /// Whether this game participates in automation (monitoring/HDR/playtime).
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Desired HDR state while this game is active. Current HDR controller may be a NoOp.
    /// </summary>
    public bool HdrEnabled { get; set; } = false;

    /// <summary>When false, this game does not participate in automatic DDC preset switching. Omitted preserves participation.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? MonitorModeEnabled { get; set; }

    /// <summary>
    /// Optional Cheat Engine speed multiplier. A null value leaves the game speed unchanged.
    /// </summary>
    public double? SpeedMultiplier { get; set; }

    /// <summary>Optional in-game CE speed presets and primary/original toggle shortcuts.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<SpeedHotkey>? SpeedHotkeys { get; set; }

    /// <summary>
    /// Optional policy controlling when the speed controller attaches Cheat Engine after the game starts.
    /// <c>auto</c> (default) defers the attach while a mod loader (BepInEx/MelonLoader) is detected beside the
    /// executable, until the loader reports its chainloader startup complete (timeout-bounded). <c>immediate</c>
    /// attaches on the first process activation regardless of mod loaders. A null value means auto.
    /// </summary>
    public string? SpeedAttach { get; set; }

    /// <summary>Optional launch entry; legacy absolute executable paths remain launchable.</summary>
    public GameLaunchOptions? Launch { get; set; }

    /// <summary>Ordered executable actions; absent preserves legacy configuration output.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<GameAction>? Actions { get; set; }

    /// <summary>Catalog intake time; legacy entries remain unknown instead of inventing a date.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? AddedAt { get; set; }

    /// <summary>
    /// Immutable identity view derived from <see cref="Executable"/>.
    /// </summary>
    [JsonIgnore]
    public ExecutableIdentity? ExecutableIdentity =>
        global::GameHelper.Core.Models.ExecutableIdentity.TryCreate(Executable, out var identity) ? identity : null;

    /// <summary>
    /// Optional absolute executable path derived from <see cref="Executable"/>.
    /// </summary>
    [JsonIgnore]
    public string? ExecutablePath => ExecutableIdentity?.Path;

    /// <summary>
    /// Executable file name derived from <see cref="Executable"/>.
    /// </summary>
    [JsonIgnore]
    public string? ExecutableName => ExecutableIdentity?.Name;
}
