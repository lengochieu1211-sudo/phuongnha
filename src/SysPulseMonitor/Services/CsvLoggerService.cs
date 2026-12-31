using System.Globalization;
using System.Text;
using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

/// <summary>
/// Continuous hardware telemetry CSV logger (UTF-8 with BOM for clean Excel opening on Windows).
/// </summary>
public sealed class CsvLoggerService : IDisposable
{
    private readonly object _lock = new();
    private StreamWriter? _writer;

    public bool IsLogging { get; private set; }
    public string? CurrentFilePath { get; private set; }
    public string? LastWriteError { get; private set; }

    public string Start(string? customPath = null)
    {
        lock (_lock)
        {
            StopLocked(); CurrentFilePath=null; LastWriteError=null;

            string path = customPath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "SysPulseMonitor",
                "Logs",
                $"SysPulse-Log-{DateTime.Now:yyyyMMdd-HHmmss}.csv");

            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            bool writeHeader = !File.Exists(path) || new FileInfo(path).Length == 0;
            var candidate = new StreamWriter(path, append: true, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true))
            {
                AutoFlush = true
            };

            try
            {
                if(writeHeader)candidate.WriteLine("Timestamp,CPU_Temp_C,CPU_Load_Pct,CPU_Clock_MHz,CPU_Power_W,GPU_Temp_C,GPU_Load_Pct,RAM_Load_Pct,RAM_Used_GB,Hottest_Drive_Temp_C,Battery_Pct,Battery_Wear_Pct,Net_Down_KBps,Net_Up_KBps");
            }
            catch{candidate.Dispose();throw;}
            _writer=candidate;

            CurrentFilePath = path;
            IsLogging = true;
            return path;
        }
    }

    public void Append(HardwareSnapshot snap)
    {
        lock (_lock)
        {
            if (!IsLogging || _writer == null) return;
            try
            {
                var ic = CultureInfo.InvariantCulture;
                string F(float? v) => v.HasValue && float.IsFinite(v.Value) ? v.Value.ToString("0.##", ic) : "";
                string D(double? v) => v.HasValue && double.IsFinite(v.Value) ? v.Value.ToString("0.##", ic) : "";

                var gpu = snap.PrimaryGpu;
                string line = string.Join(",",
                    snap.Timestamp.ToString("yyyy-MM-dd HH:mm:ss", ic),
                    F(snap.Cpu.PackageTempC),
                    F(snap.Cpu.TotalLoadPercent),
                    F(snap.Cpu.CurrentClockMhz),
                    F(snap.Cpu.PackagePowerW),
                    F(gpu?.CoreTempC),
                    F(gpu?.CoreLoadPercent),
                    snap.Memory.LoadPercent.ToString("0.#", ic),
                    snap.Memory.UsedGb.ToString("0.00", ic),
                    F(snap.HottestDriveTempC),
                    F(snap.Battery.ChargePercent),
                    D(snap.Battery.WearLevelPercent),
                    (snap.Network.DownloadBytesPerSec / 1024f).ToString("0.#", ic),
                    (snap.Network.UploadBytesPerSec / 1024f).ToString("0.#", ic));

                _writer.WriteLine(line);
            }
            catch(Exception ex)
            {
                LastWriteError=ex.Message;
                StopLocked();
            }
        }
    }

    public void Stop()
    {
        lock (_lock) StopLocked();
    }

    private void StopLocked()
    {
        IsLogging = false;
        try { _writer?.Dispose(); } catch { }
        _writer = null;
    }

    public void Dispose() => Stop();
}
