using System.IO;
using System.Diagnostics;
using System.Windows.Threading;
using MeetingAI.Core.Interfaces;
using Microsoft.Win32;
namespace MeetingAI.Native;

internal sealed class NativeDialogs(Dispatcher dispatcher) : IDesktopDialogService
{
    public string? PickAudioFile() => dispatcher.Invoke(() =>
    {
#if MEETINGAI_NATIVE_CI
        if (NativeSmoke.Enabled) return Environment.GetEnvironmentVariable("MEETINGAI_TEST_SPEECH_WAV");
#endif
        var d = new OpenFileDialog { Filter = "Âm thanh|*.wav;*.mp3;*.m4a;*.ogg;*.flac;*.webm;*.mp4;*.wma;*.aac;*.opus|Tất cả|*.*" };
        return d.ShowDialog() == true ? d.FileName : null;
    });
    public string? PickWhisperModelFile() => dispatcher.Invoke(() =>
    {
        var d = new OpenFileDialog { Filter = "Whisper model|*.bin" };
        return d.ShowDialog() == true ? d.FileName : null;
    });
    public string? PickSaveFile(string suggestedFileName, string filter) => dispatcher.Invoke(() =>
    {
        
#if MEETINGAI_NATIVE_CI
        if (NativeSmoke.Enabled) return Path.Combine(NativeSmoke.EvidenceDirectory!, suggestedFileName);
#endif
        var d = new SaveFileDialog { FileName = suggestedFileName, Filter = filter, OverwritePrompt = true };
        return d.ShowDialog() == true ? d.FileName : null;
    });
    public void OpenFolderInExplorer(string folderPath) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folderPath}\"") { UseShellExecute = true });
}
