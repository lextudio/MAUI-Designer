using MAUIDesigner.Preview;

using Xunit;

namespace MAUIDesigner.Preview.Tests;

public sealed class PreviewTargetPolicyTests
{
    static readonly SimulatorDevice[] Devices =
    [
        new("old-iphone", "iPhone 15", "iOS", "17.2", "Shutdown"),
        new("new-iphone", "iPhone 17 Pro", "iOS", "26.1", "Shutdown"),
        new("booted-iphone", "iPhone 16e", "iOS", "26.0", "Booted"),
        new("ipad", "iPad Pro 13-inch (M4)", "iOS", "26.1", "Shutdown"),
    ];

    static readonly string[] Emulators = ["maui_preview_35", "pixel_7_api35"];

    static PreviewTarget Default(bool ios, bool android = false) =>
        PreviewTargetPolicy.ProjectDefault(ios, android, Devices, Emulators);

    [Fact]
    public void WithoutMobileSupportTheProjectDefaultsToMacOS()
    {
        Assert.Equal(PreviewTarget.MacOS, Default(ios: false));
    }

    [Fact]
    public void ABootedIphoneWins()
    {
        var target = Default(ios: true);
        Assert.Equal(PreviewPlatform.IosSimulator, target.Platform);
        Assert.Equal("booted-iphone", target.Device!.Udid);
    }

    [Fact]
    public void WithoutABootedDeviceTheNewestIphoneWins()
    {
        var offline = Devices.Where(d => !d.IsBooted).ToArray();
        var target = PreviewTargetPolicy.ProjectDefault(true, false, offline, Emulators);
        Assert.Equal("new-iphone", target.Device!.Udid);
    }

    [Fact]
    public void AnIpadIsTheLastResort()
    {
        var iPads = Devices.Where(d => d.IsIPad).ToArray();
        var target = PreviewTargetPolicy.ProjectDefault(true, false, iPads, Emulators);
        Assert.Equal("ipad", target.Device!.Udid);
    }

    [Fact]
    public void NoDevicesFallsBackToMacOS()
    {
        Assert.Equal(PreviewTarget.MacOS, PreviewTargetPolicy.ProjectDefault(true, false, [], []));
    }

    [Fact]
    public void AndroidIsTheDefaultWhenOnlyAndroidIsSupported()
    {
        var target = Default(ios: false, android: true);
        Assert.Equal(PreviewPlatform.AndroidEmulator, target.Platform);
        Assert.Equal("maui_preview_35", target.AndroidEmulator);
        Assert.Equal("maui_preview_35 — Android emulator", target.DisplayName);
    }

    [Fact]
    public void IosStillWinsWhenBothAreSupported()
    {
        Assert.Equal("booted-iphone", Default(ios: true, android: true).Device!.Udid);
    }

    [Fact]
    public void RememberedTargetsWinWhenStillValid()
    {
        Assert.Equal(PreviewTarget.MacOS, PreviewTargetPolicy.Resolve("mac", true, true, Devices, Emulators, out var source));
        Assert.Equal(PreviewTargetSource.Remembered, source);

        var remembered = PreviewTargetPolicy.Resolve("ios:new-iphone", true, true, Devices, Emulators, out source);
        Assert.Equal("new-iphone", remembered.Device!.Udid);
        Assert.Equal(PreviewTargetSource.Remembered, source);

        var android = PreviewTargetPolicy.Resolve("android:pixel_7_api35", true, true, Devices, Emulators, out source);
        Assert.Equal("pixel_7_api35", android.AndroidEmulator);
        Assert.Equal(PreviewTargetSource.Remembered, source);
    }

    [Fact]
    public void AGoneDeviceFallsBackToTheProjectDefault()
    {
        var target = PreviewTargetPolicy.Resolve("ios:deleted-udid", true, true, Devices, Emulators, out var source);
        Assert.Equal("booted-iphone", target.Device!.Udid);
        Assert.Equal(PreviewTargetSource.ProjectDefault, source);
    }

    [Fact]
    public void AGoneEmulatorFallsBackToTheProjectDefault()
    {
        var target = PreviewTargetPolicy.Resolve("android:deleted-avd", false, true, Devices, Emulators, out var source);
        Assert.Equal("maui_preview_35", target.AndroidEmulator);
        Assert.Equal(PreviewTargetSource.ProjectDefault, source);
    }

    [Fact]
    public void RememberedPlatformsAreIgnoredWhenTheProjectLostSupport()
    {
        var target = PreviewTargetPolicy.Resolve("ios:new-iphone", false, true, Devices, Emulators, out var source);
        Assert.Equal(PreviewPlatform.AndroidEmulator, target.Platform);
        Assert.Equal(PreviewTargetSource.ProjectDefault, source);

        var noAndroid = PreviewTargetPolicy.Resolve("android:pixel_7_api35", false, false, Devices, Emulators, out source);
        Assert.Equal(PreviewTarget.MacOS, noAndroid);
        Assert.Equal(PreviewTargetSource.ProjectDefault, source);
    }

    [Fact]
    public void GarbageKeysFallBackToTheProjectDefault()
    {
        Assert.Equal("booted-iphone", PreviewTargetPolicy.Resolve("nonsense", true, false, Devices, Emulators, out _).Device!.Udid);
        Assert.Equal("booted-iphone", PreviewTargetPolicy.Resolve(null, true, false, Devices, Emulators, out _).Device!.Udid);
        Assert.Equal("booted-iphone", PreviewTargetPolicy.Resolve("ios:", true, false, Devices, Emulators, out _).Device!.Udid);
    }

    [Fact]
    public void AvailableListsMacOSFirstPhonesThenEmulators()
    {
        var targets = PreviewTargetPolicy.Available(true, true, Devices, Emulators);
        Assert.Equal(PreviewTarget.MacOS, targets[0]);
        Assert.Equal(["new-iphone", "booted-iphone", "old-iphone", "ipad"],
            targets.Skip(1).Take(4).Select(t => t.Device!.Udid).ToArray());
        Assert.Equal(Emulators, targets.Skip(5).Select(t => t.AndroidEmulator).ToArray());
        Assert.Single(PreviewTargetPolicy.Available(false, false, Devices, Emulators));
    }

    [Fact]
    public void ToStringIsWhatThePickerShows()
    {
        Assert.Equal("macOS (AppKit)", PreviewTarget.MacOS.ToString());
        var device = new SimulatorDevice("udid", "iPhone 17 Pro", "iOS", "26.1", "Shutdown");
        Assert.Equal("iPhone 17 Pro — iOS 26.1", PreviewTarget.ForDevice(device).ToString());
        Assert.Equal("maui_preview_35 — Android emulator", PreviewTarget.ForEmulator("maui_preview_35").ToString());
    }

    [Fact]
    public void OrientationIsOnlyForDevices()
    {
        Assert.False(PreviewTarget.MacOS.SupportsOrientation);
        var device = new SimulatorDevice("abc-123", "iPhone", "iOS", "26.1", "Shutdown");
        var target = PreviewTarget.ForDevice(device);
        Assert.True(target.SupportsOrientation);
        Assert.Equal(PreviewOrientation.Landscape, target.Toggled().Orientation);
        Assert.Equal(PreviewOrientation.Portrait, target.Toggled().Toggled().Orientation);
        Assert.Equal(PreviewOrientation.Portrait, target.Orientation);
        Assert.True(PreviewTarget.ForEmulator("avd").SupportsOrientation);
    }

    [Fact]
    public void KeysRoundTrip()
    {
        Assert.True(PreviewTarget.TryParseKey("mac", out var platform, out var identity, out var orientation));
        Assert.Equal(PreviewPlatform.MacOSAppKit, platform);
        Assert.Null(identity);
        Assert.Equal(PreviewOrientation.Portrait, orientation);

        Assert.True(PreviewTarget.TryParseKey("ios:abc-123", out platform, out identity, out orientation));
        Assert.Equal(PreviewPlatform.IosSimulator, platform);
        Assert.Equal("abc-123", identity);

        Assert.True(PreviewTarget.TryParseKey("ios:abc-123:landscape", out platform, out identity, out orientation));
        Assert.Equal("abc-123", identity);
        Assert.Equal(PreviewOrientation.Landscape, orientation);

        Assert.True(PreviewTarget.TryParseKey("android:pixel_7", out platform, out identity, out orientation));
        Assert.Equal(PreviewPlatform.AndroidEmulator, platform);
        Assert.Equal("pixel_7", identity);

        Assert.True(PreviewTarget.TryParseKey("android:pixel_7:landscape", out platform, out identity, out orientation));
        Assert.Equal("pixel_7", identity);
        Assert.Equal(PreviewOrientation.Landscape, orientation);

        Assert.False(PreviewTarget.TryParseKey("", out _, out _));
        Assert.False(PreviewTarget.TryParseKey("iphone", out _, out _));
        var device = new SimulatorDevice("abc-123", "iPhone", "iOS", "26.1", "Shutdown");
        Assert.Equal("ios:abc-123", PreviewTarget.ForDevice(device).Key);
        Assert.Equal("ios:abc-123:landscape",
            PreviewTarget.ForDevice(device).WithOrientation(PreviewOrientation.Landscape).Key);
        Assert.Equal("android:avd", PreviewTarget.ForEmulator("avd").Key);
        Assert.Equal("android:avd:landscape",
            PreviewTarget.ForEmulator("avd").WithOrientation(PreviewOrientation.Landscape).Key);
    }

    [Fact]
    public void ARememberedLandscapeSurvivesProjectStartup()
    {
        var target = PreviewTargetPolicy.Resolve("ios:new-iphone:landscape", true, false, Devices, Emulators, out var source);
        Assert.Equal("new-iphone", target.Device!.Udid);
        Assert.Equal(PreviewOrientation.Landscape, target.Orientation);
        Assert.Equal(PreviewTargetSource.Remembered, source);
    }
}
