using System.Diagnostics;

namespace MAUIDesigner.Preview;

/// <summary>Locates the Android SDK tools and lists the emulator AVDs the picker can offer.</summary>
public static class AndroidEmulators
{
    /// <summary>Parses `emulator -list-avds` output: one AVD name per line.</summary>
    public static IReadOnlyList<string> Parse(string listOutput) =>
        (listOutput ?? "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Length > 0 && !line.StartsWith("INFO", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

    public static IReadOnlyList<string> Query()
    {
        string? emulator = LocateEmulator();
        if (emulator == null)
            return [];
        try
        {
            var startInfo = new ProcessStartInfo(emulator, "-list-avds")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            using var process = Process.Start(startInfo);
            if (process == null)
                return [];
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(30_000);
            return process.ExitCode == 0 ? Parse(output) : [];
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>The Android SDK roots this machine may use, in priority order.</summary>
    public static IEnumerable<string> SdkRoots()
    {
        foreach (var variable in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
        {
            string? root = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(root))
                yield return root;
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsMacOS())
            yield return Path.Combine(home, "Library", "Android", "sdk");
        else if (OperatingSystem.IsWindows())
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            yield return Path.Combine(local, "Android", "Sdk");
        }
        else
            yield return Path.Combine(home, "Android", "Sdk");
    }

    public static string? LocateEmulator() => FindInSdk(Path.Combine("emulator", Executable("emulator")));

    public static string? LocateAdb() => FindInSdk(Path.Combine("platform-tools", Executable("adb")));

    static string Executable(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    static string? FindInSdk(string relativePath)
    {
        foreach (var root in SdkRoots())
        {
            string candidate = Path.Combine(root, relativePath);
            if (File.Exists(candidate))
                return candidate;
        }

        // Fall back to a PATH lookup: a developer may have the tools only on PATH.
        string executable = Path.GetFileName(relativePath);
        string? path = Environment.GetEnvironmentVariable("PATH");
        foreach (var directory in (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(directory, executable);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }
}
