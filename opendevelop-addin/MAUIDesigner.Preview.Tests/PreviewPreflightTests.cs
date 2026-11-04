using Xunit;

namespace MAUIDesigner.Preview.Tests;

public sealed class PreviewPreflightTests
{
    [Fact]
    public void MacOnlyNeedsTheHost()
    {
        var ok = PreviewPreflight.Evaluate(PreviewPlatform.MacOSAppKit, new PreflightFacts(true, null, false));
        Assert.True(ok.Ok);
        Assert.Single(ok.Items);

        var missing = PreviewPreflight.Evaluate(PreviewPlatform.MacOSAppKit, new PreflightFacts(false, null, false));
        Assert.False(missing.Ok);
        Assert.Contains("macOS host", missing.Problem);
    }

    [Fact]
    public void IosChecksToolingDeviceAndHostInThatOrder()
    {
        var result = PreviewPreflight.Evaluate(PreviewPlatform.IosSimulator,
            new PreflightFacts(false, "Xcode command line tools are not installed (xcode-select --install).", false));
        Assert.Equal(["Xcode simulator tools", "Simulator device", "Design host"], result.Items.Select(i => i.Name));
        Assert.All(result.Items, i => Assert.False(i.Ok));
        // The first thing to fix is the tooling, with the reason the provider gave.
        Assert.StartsWith("Xcode simulator tools: Xcode command line tools", result.Problem);
    }

    [Fact]
    public void ADeletedDeviceIsReportedEvenWhenToolingIsFine()
    {
        var result = PreviewPreflight.Evaluate(PreviewPlatform.AndroidEmulator, new PreflightFacts(true, null, false));
        Assert.False(result.Ok);
        Assert.Equal("Emulator device: no longer exists on this machine; pick another device in the picker", result.Problem);
        Assert.True(result.Items.Single(i => i.Name == "Android SDK and emulator").Ok);
    }

    [Fact]
    public void EverythingPresentIsOk()
    {
        var result = PreviewPreflight.Evaluate(PreviewPlatform.IosSimulator, new PreflightFacts(true, null, true));
        Assert.True(result.Ok);
        Assert.Null(result.Problem);
    }
}
