using Android.App;
using Android.Content;
using Android.OS;
using Android.Runtime;

using ICSharpCode.SharpDevelop.Designer.Remote;

using MAUIDesigner.Ddp;

using Microsoft.Maui;
using Microsoft.Maui.Controls;

// The design child talks to the IDE over a loopback socket; without INTERNET Android denies it
// with "Permission denied" (a Release APK carries no permissions of its own).
[assembly: UsesPermission("android.permission.INTERNET")]

namespace MAUIDesigner.Host.Droid;

/// <summary>
/// The MAUI application of the design child. It exists so MAUI initialises its Android handlers
/// and a UI thread SynchronizationContext exists; the design pages never use this window.
/// </summary>
[Application]
public sealed class DesignApplication(IntPtr handle, JniHandleOwnership ownership)
    : MauiApplication(handle, ownership)
{
    protected override MauiApp CreateMauiApp() => MauiProgram.Create();
}

public static class MauiProgram
{
    public static MauiApp Create() => MauiApp.CreateBuilder().UseMauiApp<DesignApp>().Build();
}

/// <summary>One MAUI window, kept for the MAUI context the renderer needs. The previews replace
/// its content as frames are rendered.</summary>
public sealed class DesignApp : Microsoft.Maui.Controls.Application
{
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new ContentPage());
        window.Created += (_, _) =>
        {
            var context = window.Handler?.MauiContext
                ?? throw new InvalidOperationException("The MAUI window has no MauiContext.");
            HostStartup.Start(context);
        };
        return window;
    }
}

/// <summary>
/// The launcher activity. It passes the `--port`/`--token` the IDE put in the launch intent to the
/// DDP bootstrap and then does nothing else: there is no UI here beyond the rendered preview.
/// </summary>
[Activity(Label = "MAUI Design Host", MainLauncher = true, Theme = "@style/DesignerTheme",
    ConfigurationChanges = Android.Content.PM.ConfigChanges.ScreenSize | Android.Content.PM.ConfigChanges.Orientation)]
public sealed class DesignActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        HostStartup.SetArguments(Intent);
    }
}

/// <summary>Starts the DDP connection with the launch intent's port/token, on a worker thread with
/// RPC dispatch marshalled to the Android main thread.</summary>
public static class HostStartup
{
    public const string ReadyPrefix = "MAUIDesigner.Host.Android";

    static string[]? arguments;
    static bool started;

    /// <summary>Reads the `--port N --token T` pair the IDE passes as intent extras.</summary>
    public static void SetArguments(Intent? intent)
    {
        string? port = intent?.GetStringExtra("port");
        string? token = intent?.GetStringExtra("token");
        if (!string.IsNullOrEmpty(port) && !string.IsNullOrEmpty(token))
            arguments = ["--port", port, "--token", token];
    }

    public static void Start(IMauiContext context)
    {
        if (started || arguments == null)
            return;
        started = true;

        var renderer = new DroidMauiRenderer(context);
        var mainContext = new MainThreadSynchronizationContext();
        Console.WriteLine($"{ReadyPrefix}: runtime={System.Environment.Version} renderer=Android");
        var worker = new Thread(() =>
        {
            int exitCode = DesignerChildHost.Run(
                arguments,
                ReadyPrefix,
                token => new MauiDesignerHostService(token, renderer: renderer),
                rpcSynchronizationContext: mainContext);
            // The parent went away or asked us to stop: leave with it.
            MainThread.BeginInvokeOnMainThread(() => System.Environment.Exit(exitCode));
        })
        {
            IsBackground = true,
            Name = "DDP connection",
        };
        worker.Start();
    }
}

/// <summary>A SynchronizationContext that marshals to the Android main thread.</summary>
internal sealed class MainThreadSynchronizationContext : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) =>
        MainThread.BeginInvokeOnMainThread(() => d(state));
}
