using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

using ICSharpCode.SharpDevelop.Designer.Surface;

using MAUIDesigner.Preview;

namespace ICSharpCode.MauiDesigner;

/// <summary>
/// Builds the device body for a preview target. For iOS it reads the device's own definition from
/// the Xcode installation on this machine (CoreSimulator device types ship a vector
/// <c>framebufferMask</c> — the exact screen silhouette, including a Dynamic Island or notch
/// cut-out — and a <c>sensorBarImage</c>), rasterizes it locally and hands the canvas an alpha
/// mask. Nothing is bundled with the addin: a user without Xcode simply gets the vector fallback
/// (rounded corners, no cut-out), and macOS previews have no body at all.
/// </summary>
sealed class DeviceChromeProvider
{
    // Per-class screen geometry Apple does not expose as numbers (radius only shapes the BODY
    // corner; the screen silhouette itself comes from the mask). Sized in design units.
    const double IPhoneRadius = 55, IPhoneBezel = 5;
    const double IPhoneSeRadius = 0, IPhoneSeBezel = 14;
    const double IPadRadius = 18, IPadBezel = 12;
    const double AndroidRadius = 36, AndroidBezel = 6;

    /// <summary>The chrome for a target, or null for macOS. <paramref name="source"/> explains
    /// where it came from, for the status report.</summary>
    public (DesignerDeviceChrome? Chrome, string Source) For(PreviewTarget target, string theme)
    {
        if (target.Platform == PreviewPlatform.MacOSAppKit)
            return (null, "none");
        bool dark = string.Equals(theme, "Dark", StringComparison.OrdinalIgnoreCase);
        if (target.Platform == PreviewPlatform.AndroidEmulator)
            return Android(dark);

        var device = target.Device;
        if (device == null)
            return (null, "none");
        return FromXcode(device, dark);
    }

    /// <summary>The system home bar: dark on a light page, light on a dark page (it is the OS's
    /// own affordance, not the app's).</summary>
    static Brush HomeBar(bool dark) => dark
        ? new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF))
        : new SolidColorBrush(Color.FromArgb(0x8C, 0x00, 0x00, 0x00));

    static (DesignerDeviceChrome? Chrome, string Source) Android(bool dark) =>
        (new DesignerDeviceChrome
        {
            Kind = DesignerDeviceKind.Phone,
            ScreenCornerRadius = AndroidRadius,
            BezelThickness = AndroidBezel,
            // Android emulators here have no mask file; the rounded screen is close enough, and a
            // per-AVD punch-hole could be added from the emulator's own skin if it had one.
            HomeIndicator = false,
            HomeIndicatorBrush = HomeBar(dark),
            BodyBrush = new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1D)),
        }, "android-vector");

    static (DesignerDeviceChrome? Chrome, string Source) FromXcode(SimulatorDevice device, bool dark)
    {
        bool tablet = device.IsIPad;
        bool homeButton = device.IsIPhone && device.Name.Contains("SE", StringComparison.OrdinalIgnoreCase);
        double radius = tablet ? IPadRadius : homeButton ? IPhoneSeRadius : IPhoneRadius;
        double bezel = tablet ? IPadBezel : homeButton ? IPhoneSeBezel : IPhoneBezel;

        var chrome = new DesignerDeviceChrome
        {
            Kind = tablet ? DesignerDeviceKind.Tablet : DesignerDeviceKind.Phone,
            ScreenCornerRadius = radius,
            BezelThickness = bezel,
            Notch = NotchFor(device),
            HomeIndicator = !homeButton,
            HomeIndicatorBrush = HomeBar(dark),
        };
        return (chrome, "vector");
    }

    /// <summary>Dynamic Island, notch or none, from the model name. The cut-out is drawn over the
    /// page; Apple's per-device framebuffer mask is not used because the IDE's compositor does not
    /// apply opacity masks reliably (an inverted mask hides the whole preview).</summary>
    static DesignerNotchKind NotchFor(SimulatorDevice device)
    {
        if (!device.IsIPhone)
            return DesignerNotchKind.None;
        string name = device.Name;
        if (name.Contains("SE", StringComparison.OrdinalIgnoreCase))
            return DesignerNotchKind.None;
        // 16e is the only recent model with a notch instead of the island.
        if (name.Contains("16e", StringComparison.OrdinalIgnoreCase))
            return DesignerNotchKind.Notch;
        var match = System.Text.RegularExpressions.Regex.Match(name, @"iPhone (\d+)");
        if (match.Success && int.TryParse(match.Groups[1].Value, out int generation))
        {
            if (generation >= 15)
                return DesignerNotchKind.Island;
            if (generation == 14)
                return name.Contains("Pro", StringComparison.OrdinalIgnoreCase) ? DesignerNotchKind.Island : DesignerNotchKind.Notch;
            // iPhone X through 13 have the notch; anything older is a home-button phone.
            return name.Contains("X", StringComparison.OrdinalIgnoreCase) || generation >= 11
                ? DesignerNotchKind.Notch
                : DesignerNotchKind.None;
        }

        return DesignerNotchKind.Notch;
    }
}
