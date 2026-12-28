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
        var config = JsonSerializer.Serialize(new[] { "whisper-1.9.6-5min-v1", await Hash(audio, ct), await Hash(model, ct), language, prompt ?? "" });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(config)));
    }

    public static SpeechCheckpoint Load(string? path, string fingerprint, int count)
    {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try
            {
                var saved = JsonSerializer.Deserialize<SpeechCheckpoint>(File.ReadAllText(path));
                if (saved != null && saved.Fingerprint == fingerprint && saved.ChunkCount == count &&
                    saved.CompletedChunks >= 0 && saved.CompletedChunks <= count &&
                    saved.Segments != null && saved.Languages != null) return saved;
            }
            catch (JsonException) { }
            catch (IOException) { }
        }
        return new SpeechCheckpoint { Fingerprint = fingerprint, ChunkCount = count };
    }

    public void Save(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this));
        File.Move(temp, path, true);
    }
}
