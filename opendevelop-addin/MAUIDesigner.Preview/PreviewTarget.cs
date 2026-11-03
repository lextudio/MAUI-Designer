namespace MAUIDesigner.Preview;

/// <summary>Which native renderer the designer runs: the AppKit child on macOS, or the UIKit
/// child inside an iOS Simulator device.</summary>
public enum PreviewPlatform
{
    MacOSAppKit,
    IosSimulator,
    AndroidEmulator,
}

/// <summary>Which way a device-shaped preview is oriented. macOS has no orientation.</summary>
public enum PreviewOrientation
{
    Portrait,
    Landscape,
}

/// <summary>A preview choice: a platform, the device it runs on (an iOS simulator device or an
/// Android emulator AVD), and the orientation (portrait unless the user turned the device).</summary>
public sealed record PreviewTarget(PreviewPlatform Platform, SimulatorDevice? Device = null,
    PreviewOrientation Orientation = PreviewOrientation.Portrait, string? AndroidEmulator = null)
{
    public static PreviewTarget MacOS { get; } = new(PreviewPlatform.MacOSAppKit);

    public static PreviewTarget ForDevice(SimulatorDevice device) => new(PreviewPlatform.IosSimulator, device);

    public static PreviewTarget ForEmulator(string avdName) =>
        new(PreviewPlatform.AndroidEmulator, AndroidEmulator: avdName);

    /// <summary>Only a device-shaped target has an orientation; the macOS window does not.</summary>
    public bool SupportsOrientation => Platform != PreviewPlatform.MacOSAppKit;

    /// <summary>Stable key for remembering the choice: "mac", "ios:&lt;udid&gt;",
    /// "android:&lt;avd&gt;", each device form optionally followed by ":landscape" (portrait is
    /// the default and is not spelled out).</summary>
    public string Key => Platform switch
    {
        PreviewPlatform.MacOSAppKit => "mac",
        PreviewPlatform.IosSimulator => "ios:" + Device!.Udid + (Orientation == PreviewOrientation.Landscape ? ":landscape" : ""),
        _ => "android:" + AndroidEmulator + (Orientation == PreviewOrientation.Landscape ? ":landscape" : ""),
    };

    public PreviewTarget WithOrientation(PreviewOrientation orientation) => this with { Orientation = orientation };

    public PreviewTarget Toggled() => WithOrientation(Orientation == PreviewOrientation.Landscape
        ? PreviewOrientation.Portrait
        : PreviewOrientation.Landscape);

    public string DisplayName => Platform switch
    {
        PreviewPlatform.MacOSAppKit => "macOS (AppKit)",
        PreviewPlatform.IosSimulator => Device!.DisplayName,
        _ => AndroidEmulator + " — Android emulator",
    };

    /// <summary>The picker binds its items straight to this type; a record's default ToString would
    /// print the whole object graph.</summary>
    public override string ToString() => DisplayName;

    public static bool TryParseKey(string? key, out PreviewPlatform platform, out string? udid,
        out PreviewOrientation orientation)
    {
        platform = PreviewPlatform.MacOSAppKit;
        udid = null;
        orientation = PreviewOrientation.Portrait;
        if (string.IsNullOrWhiteSpace(key))
            return false;
        if (string.Equals(key, "mac", StringComparison.OrdinalIgnoreCase))
            return true;
        string android = ParsePrefixed(key, "android:", PreviewPlatform.AndroidEmulator, ref platform, ref orientation);
        if (android.Length > 0)
        {
            udid = android;
            return true;
        }

        string ios = ParsePrefixed(key, "ios:", PreviewPlatform.IosSimulator, ref platform, ref orientation);
        if (ios.Length > 0)
        {
            udid = ios;
            return true;
        }

        return false;
    }

    static string ParsePrefixed(string key, string prefix, PreviewPlatform value,
        ref PreviewPlatform platform, ref PreviewOrientation orientation)
    {
        if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || key.Length <= prefix.Length)
            return "";
        string rest = key[prefix.Length..].Trim();
        const string LandscapeSuffix = ":landscape";
        if (rest.EndsWith(LandscapeSuffix, StringComparison.OrdinalIgnoreCase))
        {
            orientation = PreviewOrientation.Landscape;
            rest = rest[..^LandscapeSuffix.Length];
        }

        if (rest.Length == 0)
            return "";
        platform = value;
        return rest;
    }

    public static bool TryParseKey(string? key, out PreviewPlatform platform, out string? udid) =>
        TryParseKey(key, out platform, out udid, out _);
}

/// <summary>Where the current preview target came from, for the status report and the UI tooltip.</summary>
public enum PreviewTargetSource
{
    /// <summary>No remembered choice: derived from the project's target frameworks.</summary>
    ProjectDefault,

    /// <summary>Remembered from this project's last explicit choice.</summary>
    Remembered,

    /// <summary>Set for this session only (a DevFlow action, or before the project had a choice).</summary>
    ExplicitSession,
}
