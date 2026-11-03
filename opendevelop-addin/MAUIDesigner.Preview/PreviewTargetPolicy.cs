namespace MAUIDesigner.Preview;

/// <summary>
/// The single place that decides which preview target a document opens with:
/// the project's capabilities gate what may be offered, a remembered choice wins when it is
/// still valid, and everything else falls back to a deterministic project-derived default.
/// </summary>
public static class PreviewTargetPolicy
{
    /// <summary>The project-derived default: a booted iPhone, else the newest iPhone, else an
    /// iPad, else the first Android emulator, else macOS (also when the project supports neither
    /// mobile platform).</summary>
    public static PreviewTarget ProjectDefault(
        bool iosAvailable,
        bool androidAvailable,
        IReadOnlyList<SimulatorDevice> devices,
        IReadOnlyList<string> androidEmulators)
    {
        if (!iosAvailable && !androidAvailable)
            return PreviewTarget.MacOS;

        if (iosAvailable)
        {
            var candidates = devices.Where(d => d.CanPreview).ToArray();
            var device = candidates.FirstOrDefault(d => d.IsBooted && d.IsIPhone)
                ?? candidates.Where(d => d.IsIPhone).OrderByDescending(d => d.ParsedRuntimeVersion).FirstOrDefault()
                ?? candidates.FirstOrDefault(d => d.IsBooted)
                ?? candidates.OrderByDescending(d => d.ParsedRuntimeVersion).FirstOrDefault();
            if (device != null)
                return PreviewTarget.ForDevice(device);
        }

        // No iOS device is usable (or iOS is not supported): Android next, then the Mac.
        string? emulator = androidAvailable ? androidEmulators.FirstOrDefault() : null;
        return emulator == null ? PreviewTarget.MacOS : PreviewTarget.ForEmulator(emulator);
    }

    /// <summary>Resolves a remembered key. A key that names a device this machine no longer has,
    /// or a platform the project no longer targets, is ignored instead of failing.</summary>
    public static PreviewTarget Resolve(
        string? rememberedKey,
        bool iosAvailable,
        bool androidAvailable,
        IReadOnlyList<SimulatorDevice> devices,
        IReadOnlyList<string> androidEmulators,
        out PreviewTargetSource source)
    {
        if (!PreviewTarget.TryParseKey(rememberedKey, out var platform, out var identity, out var orientation))
        {
            source = PreviewTargetSource.ProjectDefault;
            return ProjectDefault(iosAvailable, androidAvailable, devices, androidEmulators);
        }

        if (platform == PreviewPlatform.MacOSAppKit)
        {
            source = PreviewTargetSource.Remembered;
            return PreviewTarget.MacOS;
        }

        if (platform == PreviewPlatform.IosSimulator)
        {
            var device = devices.FirstOrDefault(d =>
                d.CanPreview && string.Equals(d.Udid, identity, StringComparison.OrdinalIgnoreCase));
            if (device == null || !iosAvailable)
            {
                source = PreviewTargetSource.ProjectDefault;
                return ProjectDefault(iosAvailable, androidAvailable, devices, androidEmulators);
            }

            source = PreviewTargetSource.Remembered;
            return PreviewTarget.ForDevice(device).WithOrientation(orientation);
        }

        var emulator = androidEmulators.FirstOrDefault(e =>
            string.Equals(e, identity, StringComparison.OrdinalIgnoreCase));
        if (emulator == null || !androidAvailable)
        {
            source = PreviewTargetSource.ProjectDefault;
            return ProjectDefault(iosAvailable, androidAvailable, devices, androidEmulators);
        }

        source = PreviewTargetSource.Remembered;
        return PreviewTarget.ForEmulator(emulator).WithOrientation(orientation);
    }

    /// <summary>Targets to list in the picker: macOS always, iOS devices and Android emulators
    /// only when the project supports them.</summary>
    public static IReadOnlyList<PreviewTarget> Available(
        bool iosAvailable,
        bool androidAvailable,
        IReadOnlyList<SimulatorDevice> devices,
        IReadOnlyList<string> androidEmulators)
    {
        var targets = new List<PreviewTarget> { PreviewTarget.MacOS };
        if (iosAvailable)
        {
            targets.AddRange(devices
                .Where(d => d.CanPreview)
                .OrderBy(d => d.IsIPad)               // phones first
                .ThenByDescending(d => d.ParsedRuntimeVersion)
                .ThenBy(d => d.Name, StringComparer.Ordinal)
                .Select(PreviewTarget.ForDevice));
        }

        if (androidAvailable)
            targets.AddRange(androidEmulators.Select(PreviewTarget.ForEmulator));

        return targets;
    }
}
