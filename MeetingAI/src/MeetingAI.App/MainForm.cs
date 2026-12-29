using System.Diagnostics;
using System.Drawing;
using MeetingAI.Core.Interfaces;
using MeetingAI.Core.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MeetingAI.App;

public sealed partial class MainForm : Form, IDesktopDialogService
{
    private readonly string _appUrl;
    private readonly SettingsStore _settingsStore;
    private readonly IAudioRecorder _recorder;
    private readonly Action _finalizeActiveRecording;
    private readonly WebView2 _webView;
    private readonly NotifyIcon _trayIcon;
    private readonly System.Windows.Forms.Timer _trayStatusTimer;
    private bool _reallyExiting;
    private bool _webViewFallbackShown;

    public MainForm(
        string appUrl,
        SettingsStore settingsStore,
        IAudioRecorder recorder,
        Action finalizeActiveRecording)
    {
        _appUrl = appUrl;
        _settingsStore = settingsStore;
        _recorder = recorder;
        _finalizeActiveRecording = finalizeActiveRecording;

        Text = "MeetingAI — Ghi âm & Tóm tắt Cuộc họp AI";
        Width = 1360;
        Height = 860;
        MinimumSize = new Size(820, 600);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(15, 23, 42);
        Icon = CreateDefaultAppIcon();

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(15, 23, 42)
        };
        Controls.Add(_webView);

        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("Mở MeetingAI", null, (_, _) => RestoreFromTray());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Thoát hoàn toàn", null, (_, _) => RequestFullExit());

        _trayIcon = new NotifyIcon
        {
            Text = "MeetingAI - Trợ lý cuộc họp AI",
            Icon = Icon,
            Visible = true,
            ContextMenuStrip = trayMenu
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();

        _trayStatusTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _trayStatusTimer.Tick += (_, _) => UpdateTrayTooltip();
        _trayStatusTimer.Start();

        Load += async (_, _) => await InitializeWebViewAsync();
        FormClosing += OnMainFormClosing;
    }

    public void RestoreFromTraySafe()
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(RestoreFromTray); } catch { }
        }
        else
        {
            RestoreFromTray();
        }
    }

    private void UpdateTrayTooltip()
    {
        if (!_trayIcon.Visible) return;
        if (_recorder.IsRecording)
        {
            var st = _recorder.GetStatus();
            var ts = TimeSpan.FromSeconds(Math.Max(0, st.ElapsedSeconds));
            var statusLabel = st.IsPaused ? "Tạm dừng" : "Đang ghi âm";
            // NotifyIcon.Text limit is 63 chars on Windows
            var text = $"MeetingAI - {statusLabel} ({(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2})";
            _trayIcon.Text = text.Length > 63 ? text[..63] : text;
        }
        else
        {
            _trayIcon.Text = "MeetingAI - Trợ lý cuộc họp AI";
        }
    }

    private void RequestFullExit()
    {
        if (_recorder.IsRecording)
        {
            var confirm = MessageBox.Show(
                "MeetingAI đang ghi âm cuộc họp!\n\nBạn có muốn dừng, TỰ ĐỘNG LƯU file ghi âm vào lịch sử cuộc họp rồi thoát không?",
                "Đang ghi âm cuộc họp",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (confirm != DialogResult.Yes) return;
        }
        // Even after capture has stopped, persisting its history may have
        // failed. Do not exit on an explicit user-requested close until saved.
        if (!TryFinalizeBeforeClose(showError: true)) return;

        _reallyExiting = true;
        Close();
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            var userDataDir = Path.Combine(SettingsStore.GetDefaultAppDataDirectory(), "WebView2Data");
            Directory.CreateDirectory(userDataDir);

            var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
            await _webView.EnsureCoreWebView2Async(env);

            _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            _webView.CoreWebView2.Settings.IsZoomControlEnabled = true;
            _webView.CoreWebView2.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (!string.IsNullOrWhiteSpace(e.Uri))
                {
                    OpenExternalUrl(e.Uri);
                }
            };

            _webView.CoreWebView2.ProcessFailed += (_, e) =>
            {
                AppLogger.Warn("WebView2 process failed: " + e.ProcessFailedKind);
                // The host/server/recorder are independent of the UI renderer.
                // Do not close MeetingAI or restart an active recording.
                if (IsDisposed || _reallyExiting ||
                    e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)) return;
                try { BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || _reallyExiting || _webViewFallbackShown) return;
                    ShowWebViewFallbackUi("Giao diện WebView2 bị gián đoạn; ghi âm và xử lý cục bộ vẫn hoạt động nếu chưa dừng.", false);
                })); } catch (Exception ex) { AppLogger.Error("WebView2 recovery dispatch failed", ex); }
            };

            _webView.CoreWebView2.NavigationCompleted += (_, e) =>
            {
                if (e.IsSuccess)
                {
                    AppLogger.Info("Embedded interface loaded.");
#if MEETINGAI_CI_CAPTURE
                    StartGuideCaptureIfRequested();
#endif
                }
                else AppLogger.Warn("Embedded interface navigation failed: " + e.WebErrorStatus);
            };
            _webView.Source = new Uri(_appUrl);
        }
        catch (Exception ex)
        {
            ShowWebViewFallbackUi(ex.Message);
        }
    }

    private void ShowWebViewFallbackUi(string errorDetail, bool autoOpenBrowser = true)
    {
        if (_webViewFallbackShown) return;
        _webViewFallbackShown = true;
        AppLogger.Warn("WebView2 fallback UI active.");
        Controls.Remove(_webView);

        var panel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(15, 23, 42),
            Padding = new Padding(48)
        };

        var title = new Label
        {
            Text = "MeetingAI đang chạy ở chế độ trình duyệt",
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 18, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(48, 48)
        };

        var desc = new Label
        {
            Text = "Giao diện nhúng WebView2 chưa khởi động được. Có thể do thiếu Runtime hoặc lỗi khởi tạo.\n" +
                   "Có thể mở giao diện cục bộ bằng trình duyệt; xuất PDF trực tiếp cần WebView2.\n\n" +
                   $"Địa chỉ cục bộ: {new Uri(_appUrl).GetLeftPart(UriPartial.Authority)}\nChi tiết: {errorDetail}",
            ForeColor = Color.FromArgb(203, 213, 225),
            Font = new Font("Segoe UI", 10.5f),
            Size = new Size(780, 140),
            Location = new Point(48, 100)
        };

        var openBrowserBtn = new Button
        {
            Text = "Mở MeetingAI trên Trình duyệt ngay",
            BackColor = Color.FromArgb(59, 130, 246),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 11, FontStyle.Bold),
            Size = new Size(300, 44),
            Location = new Point(48, 260),
            Cursor = Cursors.Hand
        };
        openBrowserBtn.Click += (_, _) => OpenExternalUrl(_appUrl);

        var installBtn = new Button
        {
            Text = "Tải Microsoft Edge WebView2 Runtime",
            BackColor = Color.FromArgb(30, 41, 59),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10),
            Size = new Size(280, 44),
            Location = new Point(366, 260),
            Cursor = Cursors.Hand
        };
        installBtn.Click += (_, _) => OpenExternalUrl("https://developer.microsoft.com/en-us/microsoft-edge/webview2/");

        panel.Controls.Add(title);
        panel.Controls.Add(desc);
        panel.Controls.Add(openBrowserBtn);
        panel.Controls.Add(installBtn);
        Controls.Add(panel);

        if (autoOpenBrowser) OpenExternalUrl(_appUrl);
    }

    private void OnMainFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_reallyExiting && e.CloseReason == CloseReason.UserClosing)
        {
            var settings = _settingsStore.GetSnapshot();
            if (_recorder.IsRecording || settings.MinimizeToTray)
            {
                e.Cancel = true;
                Hide();
                _trayIcon.ShowBalloonTip(
                    2500,
                    "MeetingAI đang chạy ngầm",
                    _recorder.IsRecording
                        ? "Ứng dụng vẫn đang ghi âm cuộc họp. Nhấn đúp vào biểu tượng khay hệ thống để mở lại."
                        : "Nhấn đúp vào biểu tượng khay hệ thống để mở lại MeetingAI.",
                    ToolTipIcon.Info);
                return;
            }
        }

        // A user close without tray mode must obey the same save barrier.
        // Windows shutdown cannot reliably show a modal dialog; retain the
        // durable pending marker and log the failure for the next launch.
        if (!_reallyExiting)
        {
            bool interactive = e.CloseReason == CloseReason.UserClosing;
            if (!TryFinalizeBeforeClose(interactive) && interactive)
            {
                e.Cancel = true;
                return;
            }
        }

        _trayStatusTimer.Stop();
        _trayStatusTimer.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
    }

    private bool TryFinalizeBeforeClose(bool showError)
    {
        try { _finalizeActiveRecording(); return true; }
        catch (Exception ex)
        {
            AppLogger.Error("Unable to finalize recording before exit; pending WAV retained", ex);
            if (showError)
            {
                MessageBox.Show(this, "Chưa thể lưu bản ghi. MeetingAI chưa thoát để bảo vệ dữ liệu.\n" +
                    "Hãy thử Dừng & Lưu lại.\n" + ex.Message,
                    "MeetingAI - Chưa lưu xong", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return false;
        }
    }

    private void RestoreFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }
        TopMost = true;
        Activate();
        TopMost = false;
    }

    public string? PickAudioFile()
    {
        return RunOnUiThread(() =>
        {
            using var dlg = new OpenFileDialog
            {
                Title = "Chọn file ghi âm cuộc họp",
                Filter = "File âm thanh (*.wav;*.mp3;*.m4a;*.ogg;*.flac;*.webm;*.mp4;*.wma;*.aac)|*.wav;*.mp3;*.m4a;*.ogg;*.flac;*.webm;*.mp4;*.wma;*.aac|Tất cả file (*.*)|*.*",
                CheckFileExists = true
            };
            return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileName : null;
        });
    }

    public string? PickWhisperModelFile()
    {
        return RunOnUiThread(() =>
        {
            using var dlg = new OpenFileDialog
            {
                Title = "Chọn file model Whisper GGML (.bin)",
                Filter = "Whisper GGML Model (*.bin)|*.bin|Tất cả file (*.*)|*.*",
                CheckFileExists = true
            };
            return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileName : null;
        });
    }

    public string? PickSaveFile(string suggestedFileName, string filter)
    {
        return RunOnUiThread(() =>
        {
            using var dlg = new SaveFileDialog
            {
                Title = "Lưu biên bản cuộc họp",
                FileName = suggestedFileName,
                Filter = filter
            };
            return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileName : null;
        });
    }

    public Task<bool> ExportPdfAsync(string html, string targetPath)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        async void Print()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "MeetingAI_pdf_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempDir);
                var source = Path.Combine(tempDir, "document.html");
                var pdf = Path.Combine(tempDir, "document.pdf");
                await File.WriteAllTextAsync(source, html, new System.Text.UTF8Encoding(false));
                using var preview = new Form { Text = "MeetingAI – Xuất PDF", Width = 850, Height = 650, StartPosition = FormStartPosition.CenterParent };
                using var view = new WebView2 { Dock = DockStyle.Fill };
                preview.Controls.Add(view);
                preview.Show(this);
                await view.EnsureCoreWebView2Async(_webView.CoreWebView2?.Environment);
                view.CoreWebView2.Settings.IsScriptEnabled = false;
                view.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                view.CoreWebView2.NavigationCompleted += (_, e) => loaded.TrySetResult(e.IsSuccess);
                view.CoreWebView2.Navigate(new Uri(source).AbsoluteUri);
                if (!await loaded.Task.WaitAsync(TimeSpan.FromSeconds(30))) { done.TrySetResult(false); return; }
                var settings = view.CoreWebView2.Environment.CreatePrintSettings();
                settings.PageWidth = 210.0 / 25.4;
                settings.PageHeight = 297.0 / 25.4;
                settings.MarginTop = settings.MarginBottom = 0.5;
                settings.MarginLeft = settings.MarginRight = 0.5;
                settings.ShouldPrintBackgrounds = true;
                settings.ShouldPrintHeaderAndFooter = false;
                if (!await view.CoreWebView2.PrintToPdfAsync(pdf, settings) ||
                    !File.Exists(pdf) || new FileInfo(pdf).Length < 100)
                { done.TrySetResult(false); return; }
                // Preserve an existing output until PDF generation succeeds.
                var adjacent = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try { File.Copy(pdf, adjacent); File.Move(adjacent, targetPath, true); }
                finally { if (File.Exists(adjacent)) File.Delete(adjacent); }
                done.TrySetResult(true);
            }
            catch (Exception ex) { AppLogger.Error("PDF export", ex); done.TrySetResult(false); }
            finally { try { Directory.Delete(tempDir, true); } catch { } }
        }
        try { if (InvokeRequired) BeginInvoke((Action)Print); else Print(); }
        catch { done.TrySetResult(false); }
        return done.Task;
    }

    public void OpenFolderInExplorer(string folderPath)
    {
        try
        {
            Directory.CreateDirectory(folderPath);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{folderPath}\"",
                UseShellExecute = true
            });
        }
        catch { }
    }

    private T? RunOnUiThread<T>(Func<T?> action)
    {
        if (InvokeRequired)
        {
            return (T?)Invoke(action);
        }
        return action();
    }

    private static void OpenExternalUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch { }
    }

    private static Icon CreateDefaultAppIcon()
    {
        try
        {
            var asm = System.Reflection.Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream("MeetingAI.App.Assets.app.ico");
            if (stream != null)
            {
                return new Icon(stream);
            }
        }
        catch { }

        try
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                var extracted = Icon.ExtractAssociatedIcon(exePath);
                if (extracted != null) return extracted;
            }
        }
        catch { }

        return SystemIcons.Application;
    }
}
