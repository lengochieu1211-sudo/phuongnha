using System.Text;

namespace MeetingAI.Core.Services;

/// <summary>
/// Lightweight thread-safe rolling file logger writing to %LocalAppData%\MeetingAI\logs\meetingai.log
/// for diagnosing Windows audio device, WebView2, or API issues.
/// </summary>
public static class AppLogger
{
    private const long MaxLogBytes = 2 * 1024 * 1024; // 2 MB rolling cap
    private static readonly object LockObj = new();
    private static string? _root;
    public static void ConfigureBaseDirectory(string directory) => _root = Path.GetFullPath(directory);

    public static string LogsDirectory
    {
        get
        {
            var dir = Path.Combine(_root ?? SettingsStore.GetDefaultAppDataDirectory(), "logs");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string LogFilePath => Path.Combine(LogsDirectory, "meetingai.log");

    public static void Info(string message) => Write("INFO", message, null);
    public static void Warn(string message) => Write("WARN", message, null);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            lock (LockObj)
            {
                var path = LogFilePath;
                if (File.Exists(path) && new FileInfo(path).Length > MaxLogBytes)
                {
                    var backup = Path.Combine(LogsDirectory, "meetingai.prev.log");
                    File.Move(path, backup, overwrite: true);
                }

                var sb = new StringBuilder();
                sb.Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append("] [").Append(level).Append("] ").AppendLine(message);
                if (ex != null)
                {
                    sb.AppendLine(ex.ToString());
                }
                File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Never let logging crash the application
        }
    }
}
