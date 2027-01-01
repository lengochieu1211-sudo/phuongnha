using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

// The elevated worker publishes snapshots only. No executable commands, paths,
// or hardware-control requests are accepted on the wire.
internal static class SensorBridgeProtocol
{
    internal const int MaxFrame = 8 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        IgnoreReadOnlyProperties = true
    };

    // Receipt freshness alone is insufficient if a slow worker sends an old reading.
    internal static bool IsFreshSample(DateTime timestamp, DateTime nowUtc)
    {
        var utc = timestamp.ToUniversalTime();
        return utc <= nowUtc.AddSeconds(2) && nowUtc - utc <= TimeSpan.FromSeconds(30);
    }

    internal static byte[] Encode(HardwareSnapshot snapshot) =>
        JsonSerializer.SerializeToUtf8Bytes(snapshot, Options);

    internal static HardwareSnapshot Decode(byte[] bytes) =>
        JsonSerializer.Deserialize<HardwareSnapshot>(bytes, Options)
        ?? throw new InvalidDataException("Empty sensor snapshot");

    internal static async Task WriteFrameAsync(Stream stream, byte[] bytes, CancellationToken token)
    {
        if (bytes.Length is < 1 or > MaxFrame) throw new InvalidDataException("Invalid sensor frame");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, token);
        await stream.WriteAsync(bytes, token);
        await stream.FlushAsync(token);
    }

    internal static async Task<byte[]> ReadFrameAsync(Stream stream, int maximum, CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header.AsMemory(), token);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 1 || length > maximum || length > MaxFrame)
            throw new InvalidDataException("Invalid sensor frame length");
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes.AsMemory(), token);
        return bytes;
    }
}
