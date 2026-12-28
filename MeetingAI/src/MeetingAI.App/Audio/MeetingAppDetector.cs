using System.Runtime.InteropServices;
using System.Text;

namespace MeetingAI.App.Audio;

/// <summary>
/// Lightweight Win32 EnumWindows meeting detector (< 1ms per scan, zero Process.GetProcesses handle churn).
/// Detects Microsoft Teams, Zoom, Google Meet, Cisco Webex, Skype, Discord, and Zalo calls.
/// </summary>
public static class MeetingAppDetector
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    public static string DetectActiveMeetingApp()
    {
        try
        {
            var detected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            EnumWindows((hWnd, _) =>
            {
                if (!IsWindowVisible(hWnd)) return true;

                int len = GetWindowTextLength(hWnd);
                if (len <= 0 || len > 512) return true;

                var sb = new StringBuilder(len + 1);
                if (GetWindowText(hWnd, sb, sb.Capacity) <= 0) return true;

                var title = sb.ToString();

                if (title.Contains("Microsoft Teams", StringComparison.OrdinalIgnoreCase) ||
                    title.EndsWith("| Teams", StringComparison.OrdinalIgnoreCase))
                {
                    detected.Add("Microsoft Teams");
                }
                else if (title.Contains("Zoom Meeting", StringComparison.OrdinalIgnoreCase) ||
                         title.Contains("Zoom Workplace", StringComparison.OrdinalIgnoreCase) ||
                         title.StartsWith("Zoom ", StringComparison.OrdinalIgnoreCase) ||
                         title.Equals("Zoom", StringComparison.OrdinalIgnoreCase))
                {
                    detected.Add("Zoom");
                }
                else if (title.Contains("Google Meet", StringComparison.OrdinalIgnoreCase) ||
                         title.StartsWith("Meet - ", StringComparison.OrdinalIgnoreCase) ||
                         title.Contains("Meet – ", StringComparison.OrdinalIgnoreCase))
                {
                    detected.Add("Google Meet");
                }
                else if (title.Contains("Webex", StringComparison.OrdinalIgnoreCase))
                {
                    detected.Add("Cisco Webex");
                }
                else if (title.Contains("Skype", StringComparison.OrdinalIgnoreCase))
                {
                    detected.Add("Skype");
                }
                else if (title.Contains("Discord", StringComparison.OrdinalIgnoreCase))
                {
                    detected.Add("Discord");
                }
                else if (title.Contains("Zalo Call", StringComparison.OrdinalIgnoreCase) ||
                         title.Contains("Cuộc gọi Zalo", StringComparison.OrdinalIgnoreCase))
                {
                    detected.Add("Zalo Call");
                }

                return true;
            }, IntPtr.Zero);

            if (detected.Count == 0) return string.Empty;

            string[] priority = ["Microsoft Teams", "Zoom", "Google Meet", "Cisco Webex", "Zalo Call", "Skype", "Discord"];
            foreach (var app in priority)
            {
                if (detected.Contains(app)) return app;
            }
            return detected.First();
        }
        catch
        {
            return string.Empty;
        }
    }
}
