namespace MeetingAI.Core.Interfaces;

public interface IDesktopDialogService
{
    string? PickAudioFile();
    string? PickWhisperModelFile();
    string? PickSaveFile(string suggestedFileName, string filter);
    void OpenFolderInExplorer(string folderPath);
}
