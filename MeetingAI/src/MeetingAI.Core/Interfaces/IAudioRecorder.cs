using MeetingAI.Core.Models;

namespace MeetingAI.Core.Interfaces;

public sealed class RecordingStatusSnapshot
{
    public bool IsRecording { get; set; }
    public bool IsPaused { get; set; }
    public bool HasRecordingFault { get; set; }
    public bool HasPendingSave { get; set; }
    public double ElapsedSeconds { get; set; }
    public float SystemLevel { get; set; }
    public float MicLevel { get; set; }
    public bool? SystemSourceActive { get; set; }
    public bool? MicSourceActive { get; set; }
    public string? SystemDeviceName { get; set; }
    public string? MicDeviceName { get; set; }
    public bool IsAudioCheck { get; set; }
    public string? ActiveFilePath { get; set; }
    public RecordingMode Mode { get; set; }
    public string DetectedMeetingApp { get; set; } = string.Empty;
    public string? WarningMessage { get; set; }
    public MeetingAI.Core.Services.LiveCaptionSnapshot? LiveCaption { get; set; }
}

public interface IAudioRecorder : IDisposable
{
    bool IsRecording { get; }
    bool IsPaused { get; }

    IReadOnlyList<AudioDeviceInfo> GetOutputDevices();
    IReadOnlyList<AudioDeviceInfo> GetInputDevices();
    string DetectActiveMeetingApp();

    void StartRecording(
        string outputWavPath,
        RecordingMode mode,
        string? outputDeviceId,
        string? micDeviceId,
        float systemGain,
        float micGain);

    void UpdateGains(float systemGain, float micGain);
    void PauseRecording();
    void ResumeRecording();
    RecordingStatusSnapshot StopRecording();
    RecordingStatusSnapshot GetStatus();

    /// <summary>
    /// Returns duration in seconds for any audio format supported by the host OS (wav, mp3, m4a, etc.).
    /// </summary>
    double GetAudioDurationSeconds(string filePath);

    /// <summary>
    /// Converts any supported audio file (mp3, m4a, aac, wma, wav, etc.) to 16kHz 16-bit mono WAV if supported by the host OS.
    /// </summary>
    bool TryConvertToWhisperWav(string inputPath, string outputWavPath, out string? error, CancellationToken ct = default);
}
