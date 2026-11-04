using System.Globalization;
using System.Text.RegularExpressions;

namespace MAUIDesigner.Preview;

/// <summary>The size of the macOS preview window, in device-independent units. A macOS page has no
/// device screen to take its size from, so the user picks one; it is remembered per project.</summary>
public static class WindowSizes
{
    /// <summary>What the macOS host renders at until told otherwise (a phone-shaped window).</summary>
    public static (int Width, int Height) HostDefault { get; } = (390, 844);

    public const int Min = 200;
    public const int Max = 8192;

    /// <summary>The offered sizes, default first. "Custom…" is a menu entry, not a size.</summary>
    public static IReadOnlyList<(int Width, int Height)> Presets { get; } =
        [HostDefault, (1024, 768), (1280, 800), (1440, 900)];

    public static string Label((int Width, int Height) size) =>
        size == HostDefault
            ? $"Default ({size.Width} × {size.Height})"
            : $"{size.Width} × {size.Height}";

    /// <summary>The key kept in user settings: "1280x800".</summary>
    public static string Key((int Width, int Height) size) => $"{size.Width}x{size.Height}";

    /// <summary>Parses "1280x800", "1280 × 800" or "1280, 800". Null when it is not two whole numbers
    /// inside <see cref="Min"/>..<see cref="Max"/>, so a bad setting or typo never reaches the host.</summary>
    public static (int Width, int Height)? TryParse(string? text)
    {
        var match = Regex.Match(text ?? "", @"^\s*(\d{1,5})\s*(?:x|×|,)\s*(\d{1,5})\s*$", RegexOptions.IgnoreCase);
        if (!match.Success
            || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var width)
            || !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var height))
            return null;
        return width is >= Min and <= Max && height is >= Min and <= Max ? (width, height) : null;
    }
}
