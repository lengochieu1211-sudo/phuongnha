using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

public sealed class ModelDownloadProgress
{
    public string ModelId { get; set; } = string.Empty;
    public bool IsDownloading { get; set; }
    public long DownloadedBytes { get; set; }
    public long TotalBytes { get; set; }
    public double Percent => TotalBytes > 0 ? Math.Round(DownloadedBytes * 100.0 / TotalBytes, 1) : 0;
    public string StatusMessage { get; set; } = string.Empty;
    public string? Error { get; set; }
    public string? CompletedFilePath { get; set; }
}

public sealed class LocalWhisperManager
{
    private readonly string _modelsDir;
    private readonly HttpClient _http;
    private readonly object _lock = new();
    private ModelDownloadProgress _progress = new();
    private CancellationTokenSource? _downloadCts;

    public string ModelsDirectory => _modelsDir;

    public LocalWhisperManager(string? baseDirectory = null, HttpClient? httpClient = null)
    {
        var root = baseDirectory ?? SettingsStore.GetDefaultAppDataDirectory();
        _modelsDir = Path.Combine(root, "models");
        Directory.CreateDirectory(_modelsDir);
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
    }

    public IReadOnlyList<LocalWhisperModelCatalogItem> GetCatalog()
    {
        var items = new List<LocalWhisperModelCatalogItem>
        {
            new()
            {
                Id = "tiny",
                Name = "Whisper Tiny (Đa ngôn ngữ)",
                FileName = "ggml-tiny.bin",
                SizeLabel = "~75 MB",
                QualityNote = "Siêu nhẹ, chạy nhanh trên mọi máy không có GPU. Độ chính xác tiếng Việt ở mức cơ bản.",
                DownloadUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-tiny.bin"
            },
            new()
            {
                Id = "base",
                Name = "Whisper Base (Đa ngôn ngữ)",
                FileName = "ggml-base.bin",
                SizeLabel = "~142 MB",
                QualityNote = "Nhẹ, nhanh, phù hợp họp tiếng Anh hoặc thử nghiệm nhanh.",
                DownloadUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.bin"
            },
            new()
            {
                Id = "small",
                Name = "Whisper Small (Khuyên dùng cho CPU)",
                FileName = "ggml-small.bin",
                SizeLabel = "~466 MB",
                QualityNote = "Cân bằng rất tốt giữa tốc độ và độ chính xác tiếng Việt trên laptop Windows.",
                DownloadUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small.bin"
            },
            new()
            {
                Id = "medium",
                Name = "Whisper Medium (Chính xác cao)",
                FileName = "ggml-medium.bin",
                SizeLabel = "~1.5 GB",
                QualityNote = "Nhận diện tiếng Việt + thuật ngữ tiếng Anh rất tốt, nên dùng trên máy có RAM >= 8GB.",
                DownloadUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-medium.bin"
            },
            new()
            {
                Id = "large-v3-turbo-q5",
                Name = "Whisper Large-v3 Turbo Q5 (Tốt nhất)",
                FileName = "ggml-large-v3-turbo-q5_0.bin",
                SizeLabel = "~574 MB",
                QualityNote = "Bản nén lượng tử Q5 của Large-v3 Turbo: cực nhanh, cực chuẩn tiếng Việt, dung lượng nhỏ gọn!",
                DownloadUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-large-v3-turbo-q5_0.bin"
            }
        };

        foreach (var item in items)
        {
            var fullPath = Path.Combine(_modelsDir, item.FileName);
            if (File.Exists(fullPath) && new FileInfo(fullPath).Length > 1024 * 1024)
            {
                item.IsDownloaded = true;
                item.LocalPath = fullPath;
            }
        }

        // Also include any custom .bin files dropped into the models folder
        var knownFiles = items.Select(i => i.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(_modelsDir, "*.bin"))
        {
            var fn = Path.GetFileName(file);
            if (!knownFiles.Contains(fn))
            {
                var sizeMb = Math.Round(new FileInfo(file).Length / (1024.0 * 1024.0), 1);
                items.Add(new LocalWhisperModelCatalogItem
                {
                    Id = Path.GetFileNameWithoutExtension(fn),
                    Name = $"Model tuỳ chỉnh ({fn})",
                    FileName = fn,
                    SizeLabel = $"{sizeMb} MB",
                    QualityNote = "File GGML model người dùng tự nạp.",
                    IsDownloaded = true,
                    LocalPath = file
                });
            }
        }

        return items;
    }

    /// <summary>Use explicitly selected model first, then an existing downloaded CPU-friendly model.
    /// Never starts a download or substitutes a cloud provider.</summary>
    public string ResolveInstalledModel(string? selectedPath)
    {
        if (!string.IsNullOrWhiteSpace(selectedPath) && File.Exists(selectedPath)) return selectedPath;
        var catalog = GetCatalog().Where(m => m.IsDownloaded && !string.IsNullOrWhiteSpace(m.LocalPath)).ToList();
        foreach (var id in new[] { "small", "base", "tiny", "large-v3-turbo-q5", "medium" })
        {
            var match = catalog.FirstOrDefault(m => m.Id == id);
            if (match?.LocalPath != null) return match.LocalPath;
        }
        return catalog.FirstOrDefault()?.LocalPath ?? string.Empty;
    }

    public ModelDownloadProgress GetDownloadProgress()
    {
        lock (_lock)
        {
            return new ModelDownloadProgress
            {
                ModelId = _progress.ModelId,
                IsDownloading = _progress.IsDownloading,
                DownloadedBytes = _progress.DownloadedBytes,
                TotalBytes = _progress.TotalBytes,
                StatusMessage = _progress.StatusMessage,
                Error = _progress.Error,
                CompletedFilePath = _progress.CompletedFilePath
            };
        }
    }

    public void CancelDownload()
    {
        lock (_lock)
        {
            _downloadCts?.Cancel();
        }
    }

    public bool DeleteModel(string modelId)
    {
        var item = GetCatalog().FirstOrDefault(i => string.Equals(i.Id, modelId, StringComparison.OrdinalIgnoreCase));
        if (item == null || string.IsNullOrWhiteSpace(item.LocalPath) || !File.Exists(item.LocalPath))
            return false;

        // Only allow deleting files inside our managed models directory
        var fullTarget = Path.GetFullPath(item.LocalPath);
        var managedRoot = Path.GetFullPath(_modelsDir);
        if (!fullTarget.StartsWith(managedRoot, StringComparison.OrdinalIgnoreCase))
            return false;

        File.Delete(fullTarget);
        return true;
    }

    /// <summary>
    /// Synchronously validates and marks download state as IsDownloading=true before launching background download,
    /// eliminating the race condition where the first UI poll sees IsDownloading=false and stops polling.
    /// </summary>
    public ModelDownloadProgress BeginDownload(string modelId, Action<string>? onCompleted = null)
    {
        var item = GetCatalog().FirstOrDefault(i => string.Equals(i.Id, modelId, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Không tìm thấy model Whisper '{modelId}'.");

        if (string.IsNullOrWhiteSpace(item.DownloadUrl))
            throw new InvalidOperationException("Model này không có link tải tự động.");

        var targetPath = Path.Combine(_modelsDir, item.FileName);
        if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 1024 * 1024)
        {
            onCompleted?.Invoke(targetPath);
            return new ModelDownloadProgress
            {
                ModelId = item.Id,
                IsDownloading = false,
                CompletedFilePath = targetPath,
                StatusMessage = $"Model {item.Name} đã có sẵn trên máy."
            };
        }

        CancellationToken token;
        ModelDownloadProgress snapshot;
        lock (_lock)
        {
            if (_progress.IsDownloading)
                throw new InvalidOperationException("Đang có một tiến trình tải model khác.");

            _downloadCts?.Dispose();
            _downloadCts = new CancellationTokenSource();
            token = _downloadCts.Token;
            _progress = new ModelDownloadProgress
            {
                ModelId = item.Id,
                IsDownloading = true,
                StatusMessage = $"Đang kết nối tải {item.Name}..."
            };
            snapshot = new ModelDownloadProgress
            {
                ModelId = _progress.ModelId,
                IsDownloading = _progress.IsDownloading,
                StatusMessage = _progress.StatusMessage
            };
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var path = await DownloadInternalAsync(item, targetPath, token);
                onCompleted?.Invoke(path);
            }
            catch { /* Error recorded in _progress */ }
        });

        return snapshot;
    }

    public Task<string> StartDownloadAsync(string modelId)
    {
        var item = GetCatalog().FirstOrDefault(i => string.Equals(i.Id, modelId, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Không tìm thấy model Whisper '{modelId}'.");

        if (string.IsNullOrWhiteSpace(item.DownloadUrl))
            throw new InvalidOperationException("Model này không có link tải tự động.");

        var targetPath = Path.Combine(_modelsDir, item.FileName);
        if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 1024 * 1024)
            return Task.FromResult(targetPath);

        CancellationToken token;
        lock (_lock)
        {
            if (_progress.IsDownloading)
                throw new InvalidOperationException("Đang có một tiến trình tải model khác.");

            _downloadCts?.Dispose();
            _downloadCts = new CancellationTokenSource();
            token = _downloadCts.Token;
            _progress = new ModelDownloadProgress
            {
                ModelId = item.Id,
                IsDownloading = true,
                StatusMessage = $"Đang kết nối tải {item.Name}..."
            };
        }

        return DownloadInternalAsync(item, targetPath, token);
    }

    private async Task<string> DownloadInternalAsync(LocalWhisperModelCatalogItem item, string targetPath, CancellationToken ct)
    {
        var tempPath = targetPath + ".downloading";
        try
        {
            using var resp = await _http.GetAsync(item.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();

            var total = resp.Content.Headers.ContentLength ?? 0;
            lock (_lock)
            {
                _progress.TotalBytes = total;
                _progress.StatusMessage = $"Đang tải {item.Name}...";
            }

            await using (var src = await resp.Content.ReadAsStreamAsync(ct))
            await using (var dst = File.Create(tempPath))
            {
                var buffer = new byte[81920];
                long downloaded = 0;
                int read;
                while ((read = await src.ReadAsync(buffer, ct)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                    downloaded += read;
                    lock (_lock)
                    {
                        _progress.DownloadedBytes = downloaded;
                    }
                }
            }

            File.Move(tempPath, targetPath, overwrite: true);
            lock (_lock)
            {
                _progress.IsDownloading = false;
                _progress.CompletedFilePath = targetPath;
                _progress.StatusMessage = $"Đã tải xong {item.Name}!";
            }
            return targetPath;
        }
        catch (OperationCanceledException)
        {
            TryDelete(tempPath);
            lock (_lock)
            {
                _progress.IsDownloading = false;
                _progress.StatusMessage = "Đã hủy tải model.";
                _progress.Error = "Đã hủy bởi người dùng.";
            }
            throw;
        }
        catch (Exception ex)
        {
            TryDelete(tempPath);
            lock (_lock)
            {
                _progress.IsDownloading = false;
                _progress.Error = ex.Message;
                _progress.StatusMessage = $"Lỗi tải model: {ex.Message}";
            }
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
