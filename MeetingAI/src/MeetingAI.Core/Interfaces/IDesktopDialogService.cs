namespace MeetingAI.Core.Interfaces;

public interface IDesktopDialogService
{
    string? PickAudioFile();
    string? PickWhisperModelFile();
    string? PickSaveFile(string suggestedFileName, string filter);
    Task<bool> ExportPdfAsync(string html, string targetPath) => Task.FromResult(false);
    void OpenFolderInExplorer(string folderPath);
}
