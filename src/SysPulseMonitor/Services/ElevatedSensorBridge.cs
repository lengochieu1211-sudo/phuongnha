using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text;
using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

/// <summary>
/// Per-session read-only sensor worker. The normal UI owns the local pipe,
/// only the current Windows SID has access, and one random handshake is used.
/// No scheduled task, service, keyboard hooks, or remote command channel.
/// </summary>
internal sealed class ElevatedSensorBridge : IDisposable
{
    private readonly object _gate = new();
    private CancellationTokenSource? _stop;
    private Task? _session;
    private HardwareSnapshot? _latest;
    private DateTime _receivedUtc;
    private bool _disposed;
    internal bool IsRunning { get { lock (_gate) return _session is { IsCompleted: false }; } }

    internal bool Start(int intervalMs, Action<string> onFinished)
    {
        lock (_gate)
        {
            if (_disposed || _session is { IsCompleted: false }) return false;
            _latest = null;
            _stop?.Dispose();
            _stop = new CancellationTokenSource();
            var token = _stop.Token;
            _session = Task.Run(() => RunUiServerAsync(Math.Clamp(intervalMs, 500, 10000), onFinished, token));
            return true;
        }
    }

    internal HardwareSnapshot? LatestFresh()
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            if (_latest == null || now - _receivedUtc > TimeSpan.FromSeconds(20) ||
                !SensorBridgeProtocol.IsFreshSample(_latest.Timestamp, now)) return null;
            return _latest;
        }
    }

    private async Task RunUiServerAsync(int interval, Action<string> onFinished, CancellationToken token)
    {
        string reason = "";
        string pipeName = "SysPulse.Sensor." + Guid.NewGuid().ToString("N");
        string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        Process? child = null;
        try
        {
            var sid = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("No Windows SID");
            var security = new PipeSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new PipeAccessRule(sid, PipeAccessRights.FullControl, AccessControlType.Allow));
            using var server = NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.In, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 65536, 0, security);
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) throw new InvalidOperationException("Executable path unavailable");
            var psi = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" };
            psi.ArgumentList.Add("--sensor-worker");
            psi.ArgumentList.Add(pipeName);
            psi.ArgumentList.Add(secret);
            psi.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            psi.ArgumentList.Add(interval.ToString(System.Globalization.CultureInfo.InvariantCulture));
            child = Process.Start(psi) ?? throw new InvalidOperationException("Worker did not start");
            using var connect = CancellationTokenSource.CreateLinkedTokenSource(token);
            connect.CancelAfter(TimeSpan.FromSeconds(60));
            await server.WaitForConnectionAsync(connect.Token);
            var handshake = await SensorBridgeProtocol.ReadFrameAsync(server, 64, connect.Token);
            if (!CryptographicOperations.FixedTimeEquals(handshake, Encoding.ASCII.GetBytes(secret)))
                throw new InvalidDataException("Sensor handshake mismatch");
            while (!token.IsCancellationRequested)
            {
                using var read = CancellationTokenSource.CreateLinkedTokenSource(token);
                read.CancelAfter(TimeSpan.FromSeconds(Math.Max(30, interval / 1000 + 25)));
                var bytes = await SensorBridgeProtocol.ReadFrameAsync(server, SensorBridgeProtocol.MaxFrame, read.Token);
                var snapshot = SensorBridgeProtocol.Decode(bytes);
                if (!snapshot.IsAdministrator) throw new InvalidDataException("Worker did not report elevated access");
                lock (_gate)
                {
                    _latest = snapshot;
                    _receivedUtc = DateTime.UtcNow;
                }
            }
        }
        catch (OperationCanceledException) { reason = token.IsCancellationRequested ? "" : "timeout"; }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { reason = "cancelled"; }
        catch (Exception ex) { reason = ex.GetType().Name; }
        finally
        {
            lock (_gate) _latest = null;
            child?.Dispose(); // the worker sees pipe disconnect and independently exits
            try { onFinished(reason); } catch { }
        }
    }

    internal static bool IsWorkerCommand(string[] args) =>
        args.Length > 0 && args[0].Equals("--sensor-worker", StringComparison.Ordinal);

    internal static async Task RunWorkerAsync(string[] args)
    {
        if (args.Length != 5 || !args[1].StartsWith("SysPulse.Sensor.", StringComparison.Ordinal) ||
            args[1].Length != "SysPulse.Sensor.".Length + 32 ||
            !Guid.TryParseExact(args[1].Substring("SysPulse.Sensor.".Length), "N", out _) ||
            args[2].Length != 64 || !args[2].All(Uri.IsHexDigit) ||
            !int.TryParse(args[3], out int parentId) || parentId <= 0 ||
            !int.TryParse(args[4], out int interval) || interval < 500 || interval > 10000) return;
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return;
        try
        {
            using var parent = Process.GetProcessById(parentId);
            if (parent.HasExited || parent.SessionId != Process.GetCurrentProcess().SessionId) return;
            // Identification only: the server cannot impersonate the elevated worker.
            using var pipe = new NamedPipeClientStream(".", args[1], PipeDirection.Out,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await pipe.ConnectAsync(deadline.Token);
            await SensorBridgeProtocol.WriteFrameAsync(pipe, Encoding.ASCII.GetBytes(args[2]), deadline.Token);
            using var monitor = new HardwareMonitorService();
            monitor.Initialize();
            while (!parent.HasExited && pipe.IsConnected)
            {
                var snapshot = monitor.Poll();
                using var write = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                await SensorBridgeProtocol.WriteFrameAsync(pipe, SensorBridgeProtocol.Encode(snapshot), write.Token);
                await Task.Delay(interval);
            }
        }
        catch { /* parent closed, UAC/session error, or sensor failure: exit quietly */ }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _latest = null;
            _stop?.Cancel();
        }
    }
}
