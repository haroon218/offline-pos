namespace OfflinePos.App.Infrastructure;

/// <summary>
/// How much to zoom the pages so they fit the screen. Pages are designed for at least 1060 × 660;
/// smaller screens (1366 × 768 at 125 %, 1280 × 720 …) are zoomed out, big monitors are zoomed in a little.
/// </summary>
public static class UiScale
{
    public const double DesignWidth = 1060;
    public const double DesignHeight = 660;

    /// <summary>Zoom in use now (1 = 100 %).</summary>
    public static double Current { get; set; } = 1;

    /// <summary>The fixed zoom chosen in Settings, or null for automatic.</summary>
    public static double? Fixed(string? setting) =>
        int.TryParse(setting, out var pct) && pct is >= 50 and <= 200 ? pct / 100.0 : null;

    public static double For(double pageWidth, double pageHeight, string? setting)
    {
        if (Fixed(setting) is double z) return z;
        if (pageWidth <= 0 || pageHeight <= 0) return 1;
        var r = Math.Min(pageWidth / DesignWidth, pageHeight / DesignHeight);
        if (r < 1) return Math.Max(0.78, Math.Round(r, 2));
        // Big monitors: a little larger so text is comfortable to read from a distance.
        if (r >= 1.45) return Math.Min(1.25, Math.Round(1.1 + (r - 1.45) * 0.3, 2));
        return 1;
    }
}
