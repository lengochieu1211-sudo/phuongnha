using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using MeetingAI.App.Audio;
using MeetingAI.Core.Services;

namespace MeetingAI.Native;

internal static class Program
{
    internal static string BuildInfo
    {
        get
        {
            var a = Assembly.GetExecutingAssembly();
            var meta = a.GetCustomAttributes<AssemblyMetadataAttribute>().ToDictionary(x => x.Key, x => x.Value);
            return $"{a.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]} · {meta.GetValueOrDefault("BuildTimestampUtc")} · {meta.GetValueOrDefault("SourceCommit")}";
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == WhisperProcessRunner.WorkerArgument)
        {
            var root = Environment.GetEnvironmentVariable("MEETINGAI_NATIVE_PROFILE");
            if (!string.IsNullOrWhiteSpace(root)) AppLogger.ConfigureBaseDirectory(root);
            Environment.ExitCode = args.Length == 2 ? WhisperProcessRunner.RunWorkerAsync(args[1]).GetAwaiter().GetResult() : 2;
            return;
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (_, e) =>
        {
            AppLogger.Error("Native UI error", e.Exception);
            MessageBox.Show("Đã ghi nhật ký lỗi. " + e.Exception.Message, "MeetingAI Native", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => AppLogger.Error("Native host fatal error", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { AppLogger.Error("Native task error", e.Exception); e.SetObserved(); };
        try
        {
            bool appData = args.Contains("--appdata", StringComparer.OrdinalIgnoreCase);
            var root = Path.GetFullPath(appData
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MeetingAI.Native.TEST")
                : Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? throw new InvalidOperationException("Không tìm thấy thư mục EXE."), "Data"));
            Directory.CreateDirectory(root);
            // Protect one profile even when the same portable folder is launched twice.
            string mutexName = "MeetingAI_Native_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.ToUpperInvariant())));
            using var mutex = new Mutex(true, mutexName, out bool first);
            if (!first) { MessageBox.Show("MeetingAI Native đang mở dữ liệu này."); return; }
            var probe = Path.Combine(root, ".write-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, ""); File.Delete(probe);
            AppLogger.ConfigureBaseDirectory(root);
            Environment.SetEnvironmentVariable("MEETINGAI_NATIVE_PROFILE", root);
            AppLogger.Info("Native Portable started. No WebView2 or HTTP listener.");
            var settings = new SettingsStore(root, portablePaths: true);
            var repo = new MeetingRepository(root, portablePaths: true);
            int recovered = repo.RecoverPendingRecordings();
            int jobs = repo.RecoverInterruptedAiJobs();
            using var recorder = new WindowsAudioRecorder();
            var runner = new WhisperProcessRunner(Environment.ProcessPath ?? throw new InvalidOperationException("Không tìm thấy EXE."));
            var whisper = new LocalWhisperManager(root);
            var dialogs = new NativeDialogs(app.Dispatcher);
            using var command = new LocalWebApiServer(settings, repo, recorder, new LlmService(),
                new SttService(localRunner: runner), whisper, _ => null, dialogs, recoveredRecordingCount: recovered,
                captionRunner: runner, inProcessOnly: true);
            var window = new MainWindow(command, settings, repo, whisper, root, recovered, jobs);
            app.MainWindow = window;
            app.Run(window);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Native startup failed", ex);
            MessageBox.Show("Không mở được MeetingAI Native: " + ex.Message +
                "\nNếu thư mục chỉ đọc, chạy với --appdata hoặc chuyển vào thư mục có quyền ghi.", "MeetingAI Native", MessageBoxButton.OK, MessageBoxImage.Error);
            Environment.ExitCode = 1;
        }
    }
}
