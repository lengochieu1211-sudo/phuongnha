using System.Reflection;
using MeetingAI.App.Audio;
using MeetingAI.Core.Services;

namespace MeetingAI.App;

internal static class Program
{
    private const string MutexName = "MeetingAI_SingleInstance_WinApp_v1";
    private const string WakeEventName = "MeetingAI_WakeWindow_Event_v1";

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == WhisperProcessRunner.WorkerArgument)
        {
            Environment.ExitCode = args.Length == 2 ? WhisperProcessRunner.RunWorkerAsync(args[1]).GetAwaiter().GetResult() : 2;
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            AppLogger.Error("UI ThreadException", e.Exception);
            MessageBox.Show(
                $"Đã xảy ra lỗi không mong muốn: {e.Exception.Message}\n\nChi tiết đã được ghi tại:\n{AppLogger.LogFilePath}",
                "MeetingAI - Lỗi ứng dụng",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                AppLogger.Error("AppDomain UnhandledException", ex);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLogger.Error("UnobservedTaskException", e.Exception);
            e.SetObserved();
        };

        AppLogger.Info("MeetingAI starting...");

        using var singleInstanceMutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            // Signal the running instance to immediately restore its window from System Tray
            try
            {
                using var wakeEvt = EventWaitHandle.OpenExisting(WakeEventName);
                wakeEvt.Set();
            }
            catch
            {
                MessageBox.Show(
                    "MeetingAI đang chạy sẵn ở khay hệ thống (System Tray).",
                    "MeetingAI",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            return;
        }

        using var wakeHandle = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
        using var shutdownCts = new CancellationTokenSource();

        var settingsStore = new SettingsStore();
        var meetingRepo = new MeetingRepository();
        var recovered = meetingRepo.RecoverPendingRecordings();
        var recoveredJobs = meetingRepo.RecoverInterruptedAiJobs();
        if (recoveredJobs > 0) AppLogger.Info($"Recovered {recoveredJobs} interrupted AI job(s); retained recording and checkpoint.");
        if (recovered > 0) AppLogger.Info($"Recovered {recovered} interrupted recording(s).");
        using var recorder = new WindowsAudioRecorder();
        var llmService = new LlmService();
        var whisperRunner = new WhisperProcessRunner(Environment.ProcessPath ?? throw new InvalidOperationException("Không xác định được EXE."));
        var sttService = new SttService(localRunner: whisperRunner);
        var whisperManager = new LocalWhisperManager();

        MainForm? mainForm = null;
        var dialogBridge = new DeferredDialogService(() => mainForm);

        using var apiServer = new LocalWebApiServer(
            settingsStore,
            meetingRepo,
            recorder,
            llmService,
            sttService,
            whisperManager,
            ResolveEmbeddedAsset,
            dialogBridge,
            recoveredRecordingCount: recovered, captionRunner: whisperRunner);

        apiServer.Start();
        AppLogger.Info("Local server ready: " + apiServer.BaseUrl);

        mainForm = new MainForm(
            apiServer.LaunchUrl,
            settingsStore,
            recorder,
            () => apiServer.FinalizeActiveRecordingIfAny());

        // Background listener restores the running window if user double-clicks MeetingAI.exe again
        var wakeThread = new Thread(() =>
        {
            try
            {
                var handles = new WaitHandle[] { wakeHandle, shutdownCts.Token.WaitHandle };
                while (!shutdownCts.IsCancellationRequested)
                {
                    int idx = WaitHandle.WaitAny(handles);
                    if (idx == 0) mainForm?.RestoreFromTraySafe();
                    else break;
                }
            }
            catch (Exception ex) { AppLogger.Error("Tray wake listener stopped", ex); }
        })
        {
            IsBackground = true,
            Name = "MeetingAI-SingleInstanceWake"
        };
        wakeThread.Start();

        Application.ApplicationExit += (_, _) =>
        {
            shutdownCts.Cancel();
            try { apiServer.FinalizeActiveRecordingIfAny(); } catch (Exception ex) { AppLogger.Error("Finalization interrupted during shutdown", ex); }
        };

        Application.Run(mainForm);
        shutdownCts.Cancel();
        wakeThread.Join(1500);
        AppLogger.Info("MeetingAI closed normally.");
    }

    private static (byte[] Bytes, string ContentType)? ResolveEmbeddedAsset(string relativePath)
    {
        var assembly = Assembly.GetExecutingAssembly();
        if (relativePath == "build-info.json")
        {
            var metadata = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToDictionary(x => x.Key, x => x.Value);
            var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? assembly.GetName().Version?.ToString() ?? "";
            return (System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
            {
                version, buildTimestampUtc = metadata.GetValueOrDefault("BuildTimestampUtc"),
                sourceCommit = metadata.GetValueOrDefault("SourceCommit"), originalSourceDate = "2026-12-28",
                channel = "TEST"
            }), "application/json; charset=utf-8");
        }
        var sanitized = relativePath.Replace('/', '.').Replace('\\', '.').TrimStart('.');
        var resourceName = $"MeetingAI.App.wwwroot.{sanitized}";

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream == null) return null;

        using var ms = new MemoryStream();
        stream.CopyTo(ms);

        var contentType = Path.GetExtension(relativePath).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "application/javascript; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".ico" => "image/x-icon",
            ".json" => "application/json; charset=utf-8",
            _ => "application/octet-stream"
        };

        return (ms.ToArray(), contentType);
    }

    private sealed class DeferredDialogService : MeetingAI.Core.Interfaces.IDesktopDialogService
    {
        private readonly Func<MainForm?> _getForm;
        public DeferredDialogService(Func<MainForm?> getForm) => _getForm = getForm;

        public string? PickAudioFile() => _getForm()?.PickAudioFile();
        public string? PickWhisperModelFile() => _getForm()?.PickWhisperModelFile();
        public string? PickSaveFile(string suggestedFileName, string filter) => _getForm()?.PickSaveFile(suggestedFileName, filter);
        public Task<bool> ExportPdfAsync(string html, string targetPath) => _getForm()?.ExportPdfAsync(html, targetPath) ?? Task.FromResult(false);
        public void OpenFolderInExplorer(string folderPath) => _getForm()?.OpenFolderInExplorer(folderPath);
    }
}
