using System.Diagnostics;
using System.Text;
using System.Text.Json;

using ICSharpCode.SharpDevelop.Designer.Remote;

using MAUIDesigner.Preview;

using StreamJsonRpc;

namespace MAUIDesigner.Ddp.Client;

/// <summary>
/// In-process half of the MAUI design surface speaking to the Android child, mirroring
/// <see cref="MauiSurfaceHostClient"/> (macOS) and <see cref="MauiIosSimulatorSurfaceHostClient"/>
/// (iOS). keep-in-sync: the three files carry the same forwarding surface.
/// <para>
/// The child runs in an Android emulator. The addin installs the APK with <c>adb install</c> and
/// starts it with <c>adb shell am start</c>, passing the port and token as intent extras; the child
/// connects back over <c>adb reverse</c> (the emulator's 127.0.0.1 is forwarded to the host's
/// 127.0.0.1), so the DDP transport is unchanged. The process this client tracks is a small shell
/// script that sets the reverse, starts the app and waits for it to exit; the handshake ignores
/// the process-id pairing for the same reason as iOS (the script's pid is not the app's).
/// </para>
/// </summary>
public sealed class MauiAndroidEmulatorSurfaceHostClient : IDesignHostClient,
    IDesignHostPropertyReset, IDesignHostEventBinding, IDesignHostBounds, IDesignHostHitTesting,
    IDesignHostTheme, IDesignHostCapabilities, IDesignHostClipboard, IDesignHostDesignSize
{
    const string PackageName = "com.lextudio.mauidesigner.host.android";

    readonly AndroidConnection connection;
    readonly DesignerDocumentRpcClient document;
    Process? logcat;
    CancellationTokenSource? logcatCancellation;

    MauiAndroidEmulatorSurfaceHostClient(AndroidConnection connection, string documentId)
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

    /// <summary>Raised when the child goes away, so the surface can show why.</summary>
    public event EventHandler HostExited
    {
        add => connection.HostExited += value;
        remove => connection.HostExited -= value;
    }

    /// <param name="emulatorName">The AVD the preview picker names. When null, the connected
    /// emulator is used (see <see cref="ResolveSerial"/>).</param>
    public static async Task<MauiAndroidEmulatorSurfaceHostClient> StartAsync(
        string apkPath,
        string documentId,
        string? emulatorName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apkPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(documentId);
        if (!File.Exists(apkPath))
            throw new FileNotFoundException("The Android MAUI design host APK is not installed next to the addin (expected Host/MAUIDesigner.Host.Android.apk).", apkPath);

        string adb = AndroidEmulators.LocateAdb()
            ?? throw new InvalidOperationException("adb was not found. Install the Android SDK (platform-tools) or set ANDROID_HOME.");
        string serial = ResolveSerial(adb, emulatorName);
        Report($"Installing the design host on {serial}");
        await RunAdbAsync(adb, serial, ["install", "-r", apkPath], cancellationToken);

        var connection = new AndroidConnection(adb, serial, apkPath);
        await connection.StartConnectionAsync(cancellationToken);
        var client = new MauiAndroidEmulatorSurfaceHostClient(connection, documentId);
        client.StartLogcat(adb, serial);
        return client;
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

    public Task<DesignerCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default) =>
        connection.InvokeAsync<DesignerCapabilities>("design/capabilities", new { }, cancellationToken);

    /// <summary>The emulator screen's real logical size and density, as [width, height, scale].</summary>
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

    public Task PingAsync(CancellationToken cancellationToken = default) =>
        connection.InvokeAsync<object>("ping", new { }, cancellationToken);

    public Task ShutdownAsync(CancellationToken cancellationToken = default) =>
        connection.InvokeAsync<object>("shutdown", new { }, cancellationToken);

    public void TerminateHost()
    {
        connection.TerminateHost();
        connection.TerminateApp();
    }

    public void Dispose()
    {
        connection.OutputLineReceived -= OnOutputLineReceived;
        logcatCancellation?.Cancel();
        try
        {
            ShutdownAsync().Wait(TimeSpan.FromSeconds(3));
        }
        catch (Exception)
        {
        }

        try { logcat?.Kill(entireProcessTree: true); } catch (Exception) { }
        try { logcat?.Dispose(); } catch (Exception) { }
        connection.Dispose();
    }

    void OnOutputLineReceived(object? sender, string line) => OutputLineReceived?.Invoke(line);

    /// <summary>Forwards the child's own output (it logs to logcat's DOTNET tag) to the IDE.</summary>
    void StartLogcat(string adb, string serial)
    {
        try
        {
            logcatCancellation = new CancellationTokenSource();
            var startInfo = new ProcessStartInfo(adb, $"-s {serial} logcat -s DOTNET:I")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            logcat = Process.Start(startInfo);
            if (logcat == null)
                return;
            _ = PumpAsync(logcat.StandardOutput, logcatCancellation.Token);
            _ = PumpAsync(logcat.StandardError, logcatCancellation.Token);
        }
        catch (Exception)
        {
            // Diagnostics only: the child still works without its log.
        }
    }

    async Task PumpAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested
                && await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                if (line.Length > 0)
                    OutputLineReceived?.Invoke(line);
            }
        }
        catch (Exception)
        {
        }
    }

    Task<DesignerSessionState> MutateAsync(
        string method, object arguments, CancellationToken cancellationToken)
    {
        return connection.InvokeAsync<DesignerSessionState>(method, WithIdentity(arguments), cancellationToken);
    }

    object WithIdentity(object arguments)
    {
        var identity = new Dictionary<string, object?>
        {
            ["sessionId"] = SessionId,
            ["documentId"] = DocumentId,
        };

        foreach (System.Reflection.PropertyInfo property in arguments.GetType().GetProperties())
            identity[property.Name] = property.GetValue(arguments);

        return identity;
    }

    /// <summary>Picks the emulator to install into: the named AVD when it is the running one, else
    /// the only connected device, else the first connected emulator.</summary>
    static string ResolveSerial(string adb, string? emulatorName)
    {
        string? overrideSerial = Environment.GetEnvironmentVariable("MAUIDESIGNER_ANDROID_SERIAL");
        if (!string.IsNullOrWhiteSpace(overrideSerial))
            return overrideSerial;

        var devices = ListDevices(adb);
        if (devices.Count == 0)
            throw new InvalidOperationException(
                "No Android emulator is connected. Start one with `emulator -avd <name>` (the preview picker lists the AVDs).");

        if (!string.IsNullOrWhiteSpace(emulatorName))
        {
            // The serial is normally emulator-<port>; ask the device for its AVD name.
            foreach (var serial in devices)
            {
                if (string.Equals(DeviceAvdName(adb, serial), emulatorName, StringComparison.OrdinalIgnoreCase))
                    return serial;
            }
        }

        return devices.FirstOrDefault(d => d.StartsWith("emulator-", StringComparison.Ordinal)) ?? devices[0];
    }

    static IReadOnlyList<string> ListDevices(string adb)
    {
        try
        {
            var startInfo = new ProcessStartInfo(adb, "devices")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            using var process = Process.Start(startInfo);
            if (process == null)
                return [];
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(15_000);
            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(line => line.EndsWith("\tdevice", StringComparison.Ordinal))
                .Select(line => line[..line.IndexOf('\t')])
                .ToArray();
        }
        catch (Exception)
        {
            return [];
        }
    }

    static string? DeviceAvdName(string adb, string serial) => RunAdb(adb, serial, ["emu", "avd", "name"])?.Trim();

    static async Task RunAdbAsync(string adb, string serial, string[] arguments, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(adb, $"-s {serial} {string.Join(' ', arguments.Select(Quote))}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("adb could not be started.");
        string stdout = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        string stderr = await process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"adb {arguments[0]} failed (exit {process.ExitCode}).{Environment.NewLine}{stdout}{stderr}");
    }

    static string? RunAdb(string adb, string serial, string[] arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo(adb, $"-s {serial} {string.Join(' ', arguments.Select(Quote))}")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            using var process = Process.Start(startInfo);
            if (process == null)
                return null;
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(15_000);
            return process.ExitCode == 0 ? output : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    static string Quote(string argument) => argument.Contains(' ') ? "\"" + argument + "\"" : argument;

    static void Report(string message) => Console.Error.WriteLine("[android host] " + message);

    sealed class AndroidConnection : DesignerHostProcessClient
    {
        readonly string adb;
        readonly string serial;
        readonly string apkPath;
        readonly string scriptPath;

        public AndroidConnection(string adb, string serial, string apkPath)
        {
            this.adb = adb;
            this.serial = serial;
            this.apkPath = apkPath;
            scriptPath = Path.Combine(Path.GetTempPath(), "maui-android-host-" + Guid.NewGuid().ToString("N") + ".sh");
        }

        public Task StartConnectionAsync(CancellationToken cancellationToken) => StartAsync(cancellationToken);

        // Only feeds the base class's existence check; the app is launched by the script below.
        protected override string GetChildDllPath() => apkPath;

        protected override string? DotnetHostPath => "/bin/sh";

        /// <summary>The script is written next to the temp files so the base class can start it
        /// with a plain argument string (no shell quoting of a large inline programme).</summary>
        protected override string BuildCommandLine(string childDll, int port, string token)
        {
            string script = $"""
                set -e
                ADB={Quote(adb)}
                S={serial}
                $ADB -s $S reverse tcp:{port} tcp:{port} >/dev/null
                $ADB -s $S shell am force-stop {PackageName} >/dev/null 2>&1 || true
                ACT=$($ADB -s $S shell cmd package resolve-activity --brief {PackageName} | tr -d '\r' | tail -1)
                $ADB -s $S shell am start -n "$ACT" --es port {port} --es token {token} >/dev/null
                PID=""
                for i in 1 2 3 4 5 6 7 8 9 10; do
                  PID=$($ADB -s $S shell pidof {PackageName} | tr -d '\r')
                  if [ -n "$PID" ]; then break; fi
                  sleep 1
                done
                if [ -z "$PID" ]; then echo "MAUIDesigner.Host.Android: not running" >&2; exit 1; fi
                $ADB -s $S shell "while [ -d /proc/$PID ]; do sleep 2; done"
                $ADB -s $S reverse --remove tcp:{port} >/dev/null 2>&1 || true
                """;
            File.WriteAllText(scriptPath, script.Replace("\r\n", "\n"));
            return scriptPath;
        }

        protected override TimeSpan HandshakeTimeout => TimeSpan.FromSeconds(180);

        protected override async Task OnConnectedAsync(JsonRpc rpc, string token, CancellationToken cancellationToken)
        {
            var handshake = await rpc.InvokeWithParameterObjectAsync<HostHandshake>("initialize",
                new { token, protocolVersion = DesignerProtocol.Version, sessionId = SessionId }, cancellationToken)
                .WaitAsync(HandshakeTimeout, cancellationToken).ConfigureAwait(false);
            if (handshake.ProtocolVersion != DesignerProtocol.Version)
                throw new InvalidDataException($"The Android designer host speaks protocol {handshake.ProtocolVersion}; this build expects {DesignerProtocol.Version}.");
            if (handshake.SessionId != SessionId)
                throw new InvalidDataException("The Android designer host did not echo the expected session id.");
            // The tracked process is the shell script, not the app: the token is the identity check.
        }

        /// <summary>Force-stops the app (the script then exits by itself).</summary>
        public void TerminateApp()
        {
            try
            {
                var startInfo = new ProcessStartInfo(adb, $"-s {serial} shell am force-stop {PackageName}")
                {
                    RedirectStandardError = true,
                    UseShellExecute = false,
                };
                using var process = Process.Start(startInfo);
                process?.WaitForExit(15_000);
            }
            catch (Exception)
            {
                // Best effort.
            }
        }
    }
}
