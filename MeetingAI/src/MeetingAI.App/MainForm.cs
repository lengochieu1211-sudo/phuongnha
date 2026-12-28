using System.Diagnostics;
using System.Drawing;
using MeetingAI.Core.Interfaces;
using MeetingAI.Core.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MeetingAI.App;

public sealed class MainForm : Form, IDesktopDialogService
{
    private readonly string _appUrl;
    private readonly SettingsStore _settingsStore;
    private readonly IAudioRecorder _recorder;
    private readonly Action _finalizeActiveRecording;
    private readonly WebView2 _webView;
    private readonly NotifyIcon _trayIcon;
    private readonly System.Windows.Forms.Timer _trayStatusTimer;
    private bool _reallyExiting;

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
        MinimumSize = new Size(1020, 680);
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
            try { _finalizeActiveRecording(); } catch { }
        }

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
            _webView.CoreWebView2.Settings.IsZoomControlEnabled = false;
            _webView.CoreWebView2.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (!string.IsNullOrWhiteSpace(e.Uri))
                {
                    OpenExternalUrl(e.Uri);
                }
            };

            _webView.Source = new Uri(_appUrl);
        }
        catch (Exception ex)
        {
            ShowWebViewFallbackUi(ex.Message);
        }
    }

    private void ShowWebViewFallbackUi(string errorDetail)
    {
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
            Text = "Máy tính chưa cài Microsoft Edge WebView2 Runtime nên giao diện nhúng chưa mở được.\n" +
                   "Bạn vẫn có thể dùng đầy đủ 100% tính năng (ghi âm Teams/Zoom, chuyển text, tóm tắt AI) ngay trên trình duyệt!\n\n" +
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

        OpenExternalUrl(_appUrl);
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

        // On real exit or Windows shutdown, safely save any active recording into MeetingRepository!
        if (_recorder.IsRecording)
        {
            try { _finalizeActiveRecording(); } catch { }
        }

        _trayStatusTimer.Stop();
        _trayStatusTimer.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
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
