using System.Diagnostics;
using System.Globalization;
using System.Text;

using StreamJsonRpc;

using ICSharpCode.SharpDevelop.Designer.Remote;

using MAUIDesigner.Preview;

namespace MAUIDesigner.Ddp.Client;

/// <summary>
/// In-process half of the MAUI design surface speaking to the iOS Simulator child, mirroring
/// <see cref="MauiSurfaceHostClient"/> for the UIKit renderer. keep-in-sync: the two files carry
/// the same forwarding surface; any DDP change must land in both.
/// <para>
/// The child runs inside the iOS Simulator: it cannot be spawned directly. The add-in itself
/// boots the simulator, installs the <c>MAUIDesigner.Host.iOS.app</c> bundle and asks
/// <c>simctl launch --console</c> to start it with <c>--port N --token T</c>. That child's
/// stdout/stderr flow through simctl into the redirected pipes of its own process (which stays
/// alive for the app's lifetime, exactly like the macOS AppKit child), so the inherited
/// pump/log/timeout machinery works unchanged. What cannot carry over is the process-id pairing:
/// the <c>simctl</c> process is ours, its <see cref="System.Diagnostics.Process.Id"/> is not the
/// app's. The handshake ignores it (see <see cref="IosSimulatorConnection"/>); the token is the
/// proof of identity.
/// </para>
/// </summary>
public sealed class MauiIosSimulatorSurfaceHostClient : IDesignHostClient,
    IDesignHostPropertyReset, IDesignHostEventBinding, IDesignHostBounds, IDesignHostHitTesting,
    IDesignHostTheme, IDesignHostCapabilities, IDesignHostClipboard, IDesignHostDesignSize
{
    readonly IosSimulatorHostProcess connection;
    readonly DesignerDocumentRpcClient document;

    MauiIosSimulatorSurfaceHostClient(IosSimulatorHostProcess connection, string documentId)
    {
        this.connection = connection;
        DocumentId = documentId;
        this.document = new DesignerDocumentRpcClient(connection, connection.SessionId, documentId);
        connection.OutputLineReceived += OnOutputLineReceived;
    }

    public int ProcessId => connection.ProcessId;

    public bool IsAlive => connection.IsAlive;

    public string ChildLog => connection.ChildLog;

    public string SessionId => connection.SessionId;

    public string DocumentId { get; }

    /// <summary>Raised for every line the child writes to stderr, for the IDE's output pad.</summary>
    public event Action<string>? OutputLineReceived;

    /// <summary>Raised when the child process goes away, so the surface can show why.</summary>
    public event EventHandler HostExited
    {
        add => connection.HostExited += value;
        remove => connection.HostExited -= value;
    }

    /// <param name="udid">The simulator the preview picker names; null picks the booted/newest
    /// iPhone (see <c>MAUIDesigner.Preview</c> for the same policy the picker uses).</param>
    public static async Task<MauiIosSimulatorSurfaceHostClient> StartAsync(
        string hostBundlePath,
        string documentId,
        string? udid = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostBundlePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);
        if (!Directory.Exists(hostBundlePath))
            throw new FileNotFoundException("The iOS MAUI design host is not installed next to the addin (expected Host/MAUIDesigner.Host.iOS.app).", hostBundlePath);

        string bundleId = IosSimulatorHostProcess.ReadBundleId(hostBundlePath, "com.lextudio.mauidesigner.host.ios");
        udid = string.IsNullOrWhiteSpace(udid) ? DefaultSimulatorUdid() : udid;
        Console.Error.WriteLine("[iOS host] Preparing simulator " + udid + " for " + bundleId);
        await IosSimulatorHostProcess.PrepareAsync(udid, hostBundlePath, cancellationToken);

        var connection = new IosSimulatorHostProcess(hostBundlePath, udid, bundleId, "MAUI");
        await connection.StartConnectionAsync(cancellationToken);
        return new MauiIosSimulatorSurfaceHostClient(connection, documentId);
    }

    public Task<DesignerSessionState> OpenAsync(DesignerDocumentSnapshot snapshot, CancellationToken cancellationToken = default, DesignerViewport? viewport = null) =>
        document.OpenAsync(snapshot, viewport, cancellationToken);

    public Task<DesignerSessionState> UpdateAsync(DesignerDocumentSnapshot snapshot, CancellationToken cancellationToken = default, DesignerViewport? viewport = null) =>
        document.UpdateAsync(snapshot, viewport, cancellationToken);

    public Task<DesignerEditSet> FlushAsync(long baseVersion, CancellationToken cancellationToken = default) =>
        document.FlushAsync(baseVersion, cancellationToken);

    public Task<DesignerSessionState> SetPropertyAsync(long baseVersion, string elementId, string propertyName, string value, CancellationToken cancellationToken = default) =>
        document.SetPropertyAsync(baseVersion, elementId, propertyName, value, cancellationToken);

    public Task<DesignerSessionState> SetEventAsync(long baseVersion, string elementId, string eventName, string handlerName, CancellationToken cancellationToken = default) =>
        document.SetEventAsync(baseVersion, elementId, eventName, handlerName, cancellationToken);

    public Task<DesignerSessionState> AddElementAsync(long baseVersion, string parentId, DesignerToolboxItemInfo item, string proposedName, double x, double y, DesignerDropTarget? dropTarget = null, CancellationToken cancellationToken = default) =>
        document.AddElementAsync(baseVersion, parentId, item, proposedName, x, y, dropTarget!, cancellationToken);

    public Task<DesignerSessionState> SetBoundsAsync(long baseVersion, string elementId, double x, double y, double width, double height, CancellationToken cancellationToken = default) =>
        document.SetBoundsAsync(baseVersion, elementId, x, y, width, height, cancellationToken);

    public Task<DesignerSessionState> DeleteElementsAsync(long baseVersion, string[] elementIds, CancellationToken cancellationToken = default) =>
        document.DeleteElementsAsync(baseVersion, elementIds, cancellationToken);

    public Task<DesignerSessionState> RenameAsync(long baseVersion, string elementId, string newName, CancellationToken cancellationToken = default) =>
        document.RenameAsync(baseVersion, elementId, newName, cancellationToken);

    public Task<DesignerHitTestResult> HitTestAsync(long baseVersion, double x, double y, CancellationToken cancellationToken = default) =>
        document.HitTestAsync(baseVersion, x, y, cancellationToken);

    public Task<DesignerSessionState> ResetPropertyAsync(long baseVersion, string elementId, string propertyName, CancellationToken cancellationToken = default) =>
        MutateAsync("design/reset-property", new { baseVersion, elementId, propertyName }, cancellationToken);

    public Task<DesignerSessionState> SetThemeAsync(long baseVersion, string theme, CancellationToken cancellationToken = default) =>
        MutateAsync("design/theme", new { baseVersion, theme }, cancellationToken);

    public Task<DesignerSessionState> SetDesignSizeAsync(long baseVersion, double width, double height, CancellationToken cancellationToken = default) =>
        MutateAsync("design/set-design-size", new { baseVersion, width, height }, cancellationToken);

    public Task<string[]> CopyElementsAsync(long baseVersion, string[] elementIds, CancellationToken cancellationToken = default) =>
        connection.InvokeAsync<string[]>("design/copy-elements", WithIdentity(new { baseVersion, elementIds }), cancellationToken);

    /// <summary>
    /// The simulator device's real logical size and pixel scale, as [width, height, scale], or null
    /// when the host does not report one. Primitive array on purpose: this client is MIT and must
    /// not share a DTO type with the host assembly.
    /// </summary>
    /// <summary>Asks the child to round the screen when it composes frames (design units).</summary>
    public Task SetCornerRadiusAsync(double radius, CancellationToken cancellationToken = default) =>
        connection.InvokeAsync<object>("design/set-corner-radius", new { radius }, cancellationToken);

    public async Task<(double Width, double Height, double Scale)?> GetDeviceMetricsAsync(CancellationToken cancellationToken = default)
    {
        double[]? metrics = await connection.InvokeAsync<double[]?>("design/device-metrics", new { }, cancellationToken);
        if (metrics is not [var width, var height, var scale] || width <= 0 || height <= 0 || scale <= 0)
            return null;
        return (width, height, scale);
    }

    public Task<DesignerCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default) =>
        connection.InvokeAsync<DesignerCapabilities>("design/capabilities", new { }, cancellationToken);

    public Task PingAsync(CancellationToken cancellationToken = default) =>
        connection.InvokeAsync<object>("ping", new { }, cancellationToken);

    public Task ShutdownAsync(CancellationToken cancellationToken = default) =>
        connection.InvokeAsync<object>("shutdown", new { }, cancellationToken);

    public void TerminateHost()
    {
        // The simctl forwarder goes down with the process tree here; the app itself keeps
        // running otherwise, so kill the app explicitly as well.
        connection.TerminateHost();
        connection.TerminateSimulatedApp();
    }

    public void Dispose()
    {
        connection.OutputLineReceived -= OnOutputLineReceived;
        try
        {
            ShutdownAsync().Wait(TimeSpan.FromSeconds(3));
        }
        catch (Exception)
        {
        }

        connection.Dispose();
    }

    void OnOutputLineReceived(object? sender, string line) => OutputLineReceived?.Invoke(line);

    Task<DesignerSessionState> MutateAsync(
        string method, object arguments, CancellationToken cancellationToken)
    {
        return connection.InvokeAsync<DesignerSessionState>(method, WithIdentity(arguments), cancellationToken);
    }

    object WithIdentity(object arguments)
    {
        // Every call carries the session and document identity so a host that outlived its
        // document rejects the call instead of mutating a stale one.
        var identity = new Dictionary<string, object?>
        {
            ["sessionId"] = SessionId,
            ["documentId"] = DocumentId,
        };

        foreach (System.Reflection.PropertyInfo property in arguments.GetType().GetProperties())
        {
            identity[property.Name] = property.GetValue(arguments);
        }

        return identity;
    }

    /// <summary>The device the preview picker would choose when none is named: a booted iPhone,
    /// else the newest iPhone. The environment override still wins, for scripted runs.</summary>
    static string DefaultSimulatorUdid()
    {
        string? overrideUdid = Environment.GetEnvironmentVariable("MAUIDESIGNER_IOS_UDID");
        var devices = SimulatorDevices.Query();
        if (!string.IsNullOrWhiteSpace(overrideUdid))
            return overrideUdid;
        var target = PreviewTargetPolicy.ProjectDefault(iosAvailable: true, androidAvailable: false, devices, []);
        return target.Device?.Udid
            ?? throw new InvalidOperationException("No iPhone or iPad simulator is available. Install one with Xcode's Settings > Components.");
    }
}
