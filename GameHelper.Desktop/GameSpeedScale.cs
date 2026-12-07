namespace GameHelper.Desktop;

/// <summary>Piecewise slider scale. 1–2× gets 64% of the track without reducing the full range.</summary>
internal static class GameSpeedScale
{
    internal const double MaximumPosition = 100;
    private const double NormalPosition = 16;
    private const double DoublePosition = 80;

    internal static double RoundToTick(double speed) => Math.Round(speed * 10, MidpointRounding.AwayFromZero) / 10;

    internal static double ToPosition(double speed) => speed switch
    {
        <= 1 => (speed - LibraryGameItem.MinSpeedValue) * NormalPosition / (1 - LibraryGameItem.MinSpeedValue),
        <= 2 => NormalPosition + (speed - 1) * (DoublePosition - NormalPosition),
        _ => DoublePosition + (speed - 2) * (MaximumPosition - DoublePosition) / (LibraryGameItem.MaxSpeedValue - 2)
    };

    internal static double ToSpeed(double position) => position switch
    {
        <= NormalPosition => LibraryGameItem.MinSpeedValue + position / NormalPosition * (1 - LibraryGameItem.MinSpeedValue),
        <= DoublePosition => 1 + (position - NormalPosition) / (DoublePosition - NormalPosition),
        _ => 2 + (position - DoublePosition) / (MaximumPosition - DoublePosition) * (LibraryGameItem.MaxSpeedValue - 2)
    };
}
