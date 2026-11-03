using System.Diagnostics;
using System.Reflection;
using System.Xml;

using Android.Graphics;
using Android.Views;

using ICSharpCode.SharpDevelop.Designer.Remote;

using MAUIDesigner.Ddp;
using MAUIDesigner.Host; // MauiReflectionTypeCatalog (shared source)

using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace MAUIDesigner.Host.Droid;

/// <summary>
/// Renders MAUI XAML with the real Android handlers into the emulator's activity and reports where
/// each element landed. Must run on the main thread; every DDP call is dispatched there. The page
/// is also shown in the emulator, at the design's pixel size in the top-left corner.
/// </summary>
public sealed class DroidMauiRenderer : IMauiDesignRenderer, IMauiTypeCatalog
{
    readonly MauiReflectionTypeCatalog catalog = new();

    /// <summary>The Properties pad's metadata comes from the same real types the renderer uses.</summary>
    public MauiTypeInfo? Describe(string xamlTypeName) => catalog.Describe(xamlTypeName);

    static readonly MethodInfo LoadFromXaml = typeof(Microsoft.Maui.Controls.Xaml.Extensions)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Single(method => method.Name == nameof(Microsoft.Maui.Controls.Xaml.Extensions.LoadFromXaml)
            && method.IsGenericMethodDefinition
            && method.GetParameters() is [_, { ParameterType: var text }] && text == typeof(string));

    readonly IMauiContext context;
    Android.Views.View? attached;

    public DroidMauiRenderer(IMauiContext context) => this.context = context;

    /// <summary>The emulator screen's own logical size and density: what the canvas should be.</summary>
    public MauiDeviceMetrics? DeviceMetrics
    {
        get
        {
            var metrics = (Platform.CurrentActivity ?? context.Context as Android.App.Activity)?.Resources?.DisplayMetrics;
            if (metrics == null || metrics.Density <= 0)
                return null;
            return new MauiDeviceMetrics(
                metrics.WidthPixels / metrics.Density,
                metrics.HeightPixels / metrics.Density,
                metrics.Density);
        }
    }

    public MauiRenderResult Render(string xaml, long sequence, double width, double height, string theme)
    {
        if (!MainThread.IsMainThread)
        {
            var task = new TaskCompletionSource<MauiRenderResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            MainThread.BeginInvokeOnMainThread(() => task.SetResult(Render(xaml, sequence, width, height, theme)));
            return task.Task.GetAwaiter().GetResult();
        }

        // The app theme is process-wide in MAUI; AppThemeBinding and theme-aware defaults read it.
        if (Microsoft.Maui.Controls.Application.Current is { } application)
            application.UserAppTheme = string.Equals(theme, "Dark", StringComparison.OrdinalIgnoreCase) ? AppTheme.Dark : AppTheme.Light;

        var stopwatch = Stopwatch.StartNew();
        VisualElement root;
        try
        {
            root = Materialize(xaml);
        }
        catch (Exception exception)
        {
            return MauiRenderResult.Failed("MAUI could not load this XAML: " + exception.GetBaseException().Message);
        }

        // A page renders itself; any other root (ContentView, a layout, ...) is previewed inside
        // a plain page, but its paths and bounds stay its own.
        Page page = root as Page ?? new ContentPage { Content = (Microsoft.Maui.Controls.View)root };
        if (!page.IsSet(VisualElement.BackgroundColorProperty) && !page.IsSet(VisualElement.BackgroundProperty))
        {
            page.BackgroundColor = string.Equals(theme, "Dark", StringComparison.OrdinalIgnoreCase)
                ? Microsoft.Maui.Graphics.Color.FromArgb("#1C1C1E")
                : Microsoft.Maui.Graphics.Colors.White;
        }

        page.Measure(width, height);
        page.Arrange(new Microsoft.Maui.Graphics.Rect(0, 0, width, height));

        var view = (Android.Views.View)Microsoft.Maui.Platform.ElementExtensions.ToPlatform(page, context);
        double density = context.Context!.Resources!.DisplayMetrics!.Density;
        if (density <= 0)
            density = 1;

        int pixelWidth = Math.Max(1, (int)Math.Round(width * density));
        int pixelHeight = Math.Max(1, (int)Math.Round(height * density));
        // Platform coordinates are pixels; the page was arranged in MAUI units above.
        int widthSpec = Android.Views.View.MeasureSpec.MakeMeasureSpec(pixelWidth, MeasureSpecMode.Exactly);
        int heightSpec = Android.Views.View.MeasureSpec.MakeMeasureSpec(pixelHeight, MeasureSpecMode.Exactly);
        view.Measure(widthSpec, heightSpec);
        view.Layout(0, 0, pixelWidth, pixelHeight);

        var pixels = new byte[pixelWidth * pixelHeight * 4];
        using (var bitmap = Bitmap.CreateBitmap(pixelWidth, pixelHeight, Bitmap.Config.Argb8888!)!)
        using (var canvas = new Canvas(bitmap))
        {
            view.Draw(canvas);
            var argb = new int[pixelWidth * pixelHeight];
            bitmap.GetPixels(argb, 0, pixelWidth, 0, 0, pixelWidth, pixelHeight);
            ToBgra(argb, pixels);
        }

        // Show it in the emulator too, at the design's own pixel size (the content parent would
        // otherwise stretch it to the device's different resolution).
        Show(view, pixelWidth, pixelHeight);

        var bounds = new Dictionary<string, MauiElementBounds>();
        Collect(root, "", 0, 0, bounds);

        var frame = new DesignerRenderFrame
        {
            Sequence = sequence,
            Width = pixelWidth,
            Height = pixelHeight,
            Dpi = pixelWidth / width,
            Data = DesignerFrameCodec.EncodeDeflateBase64(pixels),
            RenderMs = stopwatch.Elapsed.TotalMilliseconds,
        };
        return new MauiRenderResult(frame, bounds);
    }

    /// <summary>ARG[B] pixels from <see cref="Bitmap.GetPixels(int[], int, int, int, int, int, int)"/>
    /// (0xAARRGGBB) to the premultiplied BGRA32 the shared canvas takes.</summary>
    static void ToBgra(int[] argb, byte[] destination)
    {
        for (int index = 0; index < argb.Length; index++)
        {
            int color = argb[index];
            int alpha = (color >> 24) & 0xFF;
            int red = (color >> 16) & 0xFF;
            int green = (color >> 8) & 0xFF;
            int blue = color & 0xFF;
            if (alpha != 255)
            {
                red = red * alpha / 255;
                green = green * alpha / 255;
                blue = blue * alpha / 255;
            }

            int offset = index * 4;
            destination[offset] = (byte)blue;
            destination[offset + 1] = (byte)green;
            destination[offset + 2] = (byte)red;
            destination[offset + 3] = (byte)alpha;
        }
    }

    /// <summary>Replaces the previously shown preview with this frame's view, without letting the
    /// activity's layout stretch it.</summary>
    void Show(Android.Views.View view, int pixelWidth, int pixelHeight)
    {
        var activity = Platform.CurrentActivity ?? context.Context as Android.App.Activity;
        if (activity == null)
            return;
        if (attached?.Parent is ViewGroup oldParent)
            oldParent.RemoveView(attached);
        attached = view;
        var layout = new Android.Widget.FrameLayout.LayoutParams(pixelWidth, pixelHeight)
        {
            Gravity = GravityFlags.Top | GravityFlags.Left,
        };
        activity.AddContentView(view, layout);
    }

    /// <summary>Creates the root's own type and loads the markup into it. Runtime XAML has no
    /// compiled code-behind, so x:Class and event handlers are stripped first.</summary>
    static VisualElement Materialize(string xaml)
    {
        var document = new XmlDocument { XmlResolver = null };
        document.LoadXml(xaml);
        XmlElement rootElement = document.DocumentElement
            ?? throw new InvalidOperationException("The document has no root element.");
        StripCodeBehind(rootElement);

        Type rootType = typeof(Button).Assembly.GetType("Microsoft.Maui.Controls." + rootElement.LocalName)
            ?? throw new InvalidOperationException($"'{rootElement.LocalName}' is not a MAUI control this preview can create.");
        if (Activator.CreateInstance(rootType) is not VisualElement root)
            throw new InvalidOperationException($"'{rootElement.LocalName}' is not a visual element.");

        LoadFromXaml.MakeGenericMethod(rootType).Invoke(null, [root, document.OuterXml]);
        return root;
    }

    /// <summary>x:Class names a type that does not exist in this process, and an event attribute
    /// names a method on it; MAUI rejects both at load time.</summary>
    static void StripCodeBehind(XmlElement element)
    {
        const string XamlNamespace = "http://schemas.microsoft.com/winfx/2009/xaml";
        element.RemoveAttribute("Class", XamlNamespace);
        element.RemoveAttribute("Subclass", XamlNamespace);
        var type = typeof(Button).Assembly.GetType("Microsoft.Maui.Controls." + element.LocalName);
        if (type is not null)
        {
            foreach (XmlAttribute attribute in element.Attributes.Cast<XmlAttribute>().ToList())
            {
                if (attribute.NamespaceURI.Length == 0 && type.GetEvent(attribute.LocalName) is not null)
                    element.Attributes.Remove(attribute);
            }
        }

        foreach (XmlElement child in element.ChildNodes.OfType<XmlElement>())
            StripCodeBehind(child);
    }

    /// <summary>Walks the realized tree in document order, producing the same paths
    /// MauiSessionStateBuilder uses ("" for the root, then child indexes).</summary>
    static void Collect(Element element, string path, double offsetX, double offsetY, Dictionary<string, MauiElementBounds> bounds)
    {
        double x = offsetX, y = offsetY;
        if (element is VisualElement visual)
        {
            x += visual.Frame.X;
            y += visual.Frame.Y;
            bounds[path] = new MauiElementBounds(x, y, visual.Frame.Width, visual.Frame.Height);
        }

        int index = 0;
        foreach (Element child in LogicalChildren(element))
        {
            Collect(child, path.Length == 0 ? index.ToString() : $"{path},{index}", x, y, bounds);
            index++;
        }
    }

    static IEnumerable<Element> LogicalChildren(Element element) => element switch
    {
        Layout layout => layout.Children.OfType<Element>(),
        ContentPage { Content: { } content } => [content],
        ContentView { Content: { } content } => [content],
        Border { Content: { } content } => [content],
        ScrollView { Content: { } content } => [content],
        _ => [],
    };
}
