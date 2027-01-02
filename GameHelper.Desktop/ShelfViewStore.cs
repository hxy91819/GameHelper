using System.IO;

namespace GameHelper.Desktop;

/// <summary>How this library was last browsed. Losing it only resets the view, so failures never surface as errors.</summary>
internal sealed record ShelfView(string Look = "spine", string Sort = "recent", bool Details = true)
{
    internal ShelfView Normalized() => new(Look is "grid" or "list" ? Look : "spine", Sort is "time" or "name" ? Sort : "recent", Details);
}

internal sealed class ShelfViewStore(string? configPath)
{
    private readonly string? _path = configPath is null ? null : configPath + ".view.json";
    internal ShelfView Current { get; private set; } = DesktopDocumentStore.Read<ShelfView>(configPath is null ? null : configPath + ".view.json", () => new()).Normalized();
    internal void Save(ShelfView view)
    {
        if (view == Current) return;
        Current = view;
        if (_path is null) return;
        _ = Task.Run(() =>
        {
            try { lock (this) DesktopDocumentStore.Write(_path, Current); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        });
    }
}
