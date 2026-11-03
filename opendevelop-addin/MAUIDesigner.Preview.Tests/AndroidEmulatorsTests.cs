using MAUIDesigner.Preview;

using Xunit;

namespace MAUIDesigner.Preview.Tests;

public sealed class AndroidEmulatorsTests
{
    [Fact]
    public void ParsesOneAvdPerLine()
    {
        Assert.Equal(["maui_preview_35", "pixel_7_api35"],
            AndroidEmulators.Parse("pixel_7_api35\r\n\r\nmaui_preview_35\n"));
    }

    [Fact]
    public void IgnoresInfoLinesAndDuplicates()
    {
        Assert.Equal(["avd"],
            AndroidEmulators.Parse("INFO | Stderr is not a terminal\navd\navd\n"));
    }

    [Fact]
    public void EmptyOutputYieldsNothing()
    {
        Assert.Empty(AndroidEmulators.Parse(""));
        Assert.Empty(AndroidEmulators.Parse("\n\n"));
    }

    [Fact]
    public void SdkRootsHonourTheEnvironmentAndThePlatformDefault()
    {
        string? previousHome = Environment.GetEnvironmentVariable("ANDROID_HOME");
        string? previousRoot = Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT");
        try
        {
            Environment.SetEnvironmentVariable("ANDROID_HOME", "/custom/sdk");
            Environment.SetEnvironmentVariable("ANDROID_SDK_ROOT", null);
            Assert.Equal("/custom/sdk", AndroidEmulators.SdkRoots().First());
            Assert.Contains(AndroidEmulators.SdkRoots(), root => root.EndsWith("Android/sdk", StringComparison.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable("ANDROID_HOME", previousHome);
            Environment.SetEnvironmentVariable("ANDROID_SDK_ROOT", previousRoot);
        }
    }
}
