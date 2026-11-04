namespace MAUIDesigner.Preview;

/// <summary>What the IDE found out about this machine for one preview target. Gathered by the
/// add-in (file checks, the shared device providers); <see cref="PreviewPreflight"/> turns it into a
/// plain-language verdict, so the rules are testable without a machine.</summary>
/// <param name="HostBundlePresent">The design host for this platform is deployed next to the add-in.</param>
/// <param name="ToolingProblem">Why the platform's tooling (Xcode simctl, Android SDK/emulator) cannot
/// be used, or null when it works. Always null for macOS.</param>
/// <param name="DeviceExists">The chosen simulator/emulator still exists on this machine.</param>
public sealed record PreflightFacts(bool HostBundlePresent, string? ToolingProblem, bool DeviceExists);

/// <summary>One line of the preflight report ("Simulator device: ok" / "... was deleted").</summary>
public sealed record PreflightItem(string Name, bool Ok, string Detail);

public sealed record PreflightResult(IReadOnlyList<PreflightItem> Items)
{
    public bool Ok => Items.All(i => i.Ok);

    /// <summary>The first thing to fix, as one sentence, or null when everything is fine.</summary>
    public string? Problem => Items.FirstOrDefault(i => !i.Ok) is { } bad ? bad.Name + ": " + bad.Detail : null;
}

public static class PreviewPreflight
{
    /// <summary>Checks, in the order a user would fix them: tooling, device, then the host bundle.
    /// Every check is reported so the status shows the whole picture, not only the first failure.</summary>
    public static PreflightResult Evaluate(PreviewPlatform platform, PreflightFacts facts)
    {
        var items = new List<PreflightItem>();
        if (platform != PreviewPlatform.MacOSAppKit)
        {
            string tooling = platform == PreviewPlatform.IosSimulator ? "Xcode simulator tools" : "Android SDK and emulator";
            items.Add(facts.ToolingProblem is { } problem
                ? new PreflightItem(tooling, false, problem)
                : new PreflightItem(tooling, true, "available"));
            string device = platform == PreviewPlatform.IosSimulator ? "Simulator device" : "Emulator device";
            items.Add(facts.DeviceExists
                ? new PreflightItem(device, true, "found")
                : new PreflightItem(device, false, "no longer exists on this machine; pick another device in the picker"));
        }

        items.Add(facts.HostBundlePresent
            ? new PreflightItem("Design host", true, "installed")
            : new PreflightItem("Design host", false, "not installed next to the add-in; rebuild the add-in so it bundles the " + HostName(platform) + " host"));
        return new PreflightResult(items);
    }

    static string HostName(PreviewPlatform platform) => platform switch
    {
        PreviewPlatform.IosSimulator => "iOS",
        PreviewPlatform.AndroidEmulator => "Android",
        _ => "macOS",
    };
}
