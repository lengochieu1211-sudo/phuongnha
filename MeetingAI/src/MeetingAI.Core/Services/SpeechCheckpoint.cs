using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MeetingAI.Core.Models;

namespace MeetingAI.Core.Services;

// Local-only progress. A completed chunk is saved atomically and only reused
// when both content hashes, settings and chunk count match.
public sealed class SpeechCheckpoint
{
    public string Fingerprint { get; set; } = "";
    public int ChunkCount { get; set; }
    public int CompletedChunks { get; set; }
    public List<TranscriptSegment> Segments { get; set; } = new();
    public List<string> Languages { get; set; } = new();

    public static async Task<string> GetFingerprintAsync(string audio, string model, string language, string? prompt, CancellationToken ct)
    {
        static async Task<string> Hash(string p, CancellationToken ct)
        {
            await using var stream = File.OpenRead(p);
            return Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
        }
        var config = JsonSerializer.Serialize(new[] { "whisper-1.9.6-5min-v4-pcm-review", await Hash(audio, ct), await Hash(model, ct), language, prompt ?? "" });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(config)));
    }

    // Cloud progress is tied to the original and actual PCM input and never stores credentials.
    public static async Task<string> GetCloudFingerprintAsync(string original, string source, string provider,
        string endpoint, string model, string language, string? prompt, CancellationToken ct)
    {
        static async Task<string> Hash(string path, CancellationToken token)
        {
            await using var stream = File.OpenRead(path);
            return Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
        }
        var originalHash = await Hash(original, ct);
        var sourceHash = original == source ? originalHash : await Hash(source, ct);
        var config = JsonSerializer.Serialize(new[] { "cloud-stt-lazy-120-v1", originalHash, sourceHash, provider, endpoint, model, language, prompt ?? "" });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(config)));
    }

    // Preserve the original fingerprint for five-minute legacy checkpoints.
    // New shorter partitions get a different key so incompatible boundaries
    // can never be mistaken for completed audio.
    public static string ForChunkDuration(string legacyFingerprint,int seconds)
        => seconds==300?legacyFingerprint:Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(legacyFingerprint+"|lazy-pcm-v1|"+seconds.ToString(System.Globalization.CultureInfo.InvariantCulture))));

    public static SpeechCheckpoint Load(string? path, string fingerprint, int count, IReadOnlyList<AudioChunkInfo>? chunks = null)
    {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try
            {
                var saved = JsonSerializer.Deserialize<SpeechCheckpoint>(File.ReadAllText(path));
                if (saved != null && saved.Fingerprint == fingerprint && saved.ChunkCount == count &&
                    saved.CompletedChunks >= 0 && saved.CompletedChunks <= count &&
                    saved.Segments != null && saved.Languages != null && IsValid(saved, chunks)) return saved;
            }
            catch (JsonException) { }
            catch (IOException) { }
        }
        return new SpeechCheckpoint { Fingerprint = fingerprint, ChunkCount = count };
    }

    private static bool IsValid(SpeechCheckpoint saved, IReadOnlyList<AudioChunkInfo>? chunks)
    {
        if (saved.CompletedChunks == 0) return saved.Segments.Count == 0;
        if (chunks != null && chunks.Count != saved.ChunkCount) return false;
        double limit = chunks == null ? double.PositiveInfinity :
            chunks[saved.CompletedChunks - 1].StartOffsetSeconds + chunks[saved.CompletedChunks - 1].DurationSeconds;
        return saved.Segments.All(s => s != null && !string.IsNullOrWhiteSpace(s.Text) &&
            double.IsFinite(s.StartSeconds) && double.IsFinite(s.EndSeconds) &&
            s.StartSeconds >= 0 && s.EndSeconds >= s.StartSeconds && s.EndSeconds <= limit + 1);
    }

    public void Save(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, this);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, true);
    }
}
