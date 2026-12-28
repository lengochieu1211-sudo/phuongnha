using System.Text;

namespace MeetingAI.Core.Services;

public sealed class WavHeaderInfo
{
    public ushort AudioFormat { get; set; } // 1 = PCM, 3 = IEEE Float
    public ushort Channels { get; set; }
    public int SampleRate { get; set; }
    public ushort BitsPerSample { get; set; }
    public long DataOffset { get; set; }
    public long DataLength { get; set; }
    public double DurationSeconds =>
        SampleRate > 0 && Channels > 0 && BitsPerSample > 0
            ? (double)DataLength / (SampleRate * Channels * (BitsPerSample / 8.0))
            : 0;
}

public sealed class AudioChunkInfo
{
    public string FilePath { get; set; } = string.Empty;
    public double StartOffsetSeconds { get; set; }
    public double DurationSeconds { get; set; }
    public bool IsTemporary { get; set; }
}

public static class WavUtils
{
    public static WavHeaderInfo? ReadHeader(string wavPath)
    {
        if (!File.Exists(wavPath)) return null;
        using var fs = File.OpenRead(wavPath);
        return ReadHeader(fs);
    }

    public static WavHeaderInfo? ReadHeader(Stream stream)
    {
        if (stream.Length < 44) return null;
        stream.Position = 0;
        using var br = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);

        var riff = new string(br.ReadChars(4));
        if (riff != "RIFF") return null;
        _ = br.ReadInt32(); // file size - 8
        var wave = new string(br.ReadChars(4));
        if (wave != "WAVE") return null;

        var info = new WavHeaderInfo();
        bool foundFmt = false;
        bool foundData = false;

        while (stream.Position + 8 <= stream.Length)
        {
            var chunkId = new string(br.ReadChars(4));
            var chunkSize = br.ReadUInt32();
            var chunkDataStart = stream.Position;

            if (chunkId == "fmt " && chunkSize >= 16)
            {
                info.AudioFormat = br.ReadUInt16();
                info.Channels = br.ReadUInt16();
                info.SampleRate = br.ReadInt32();
                _ = br.ReadInt32(); // byte rate
                _ = br.ReadUInt16(); // block align
                info.BitsPerSample = br.ReadUInt16();
                foundFmt = true;
            }
            else if (chunkId == "data")
            {
                info.DataOffset = chunkDataStart;
                // Handle standard WAV and >2GB/incomplete header sizes gracefully
                long available = stream.Length - chunkDataStart;
                info.DataLength = chunkSize == 0 || chunkSize > available ? available : chunkSize;
                foundData = true;
                break;
            }

            var nextPos = chunkDataStart + chunkSize + (chunkSize % 2);
            if (nextPos > stream.Length) break;
            stream.Position = nextPos;
        }

        return foundFmt && foundData ? info : null;
    }

    public static double GetDurationSeconds(string filePath)
    {
        try
        {
            var info = ReadHeader(filePath);
            return info?.DurationSeconds ?? 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Samples a WAV file quickly to detect near-silent recordings (peak amplitude below threshold),
    /// helping warn users if they selected the wrong Windows speaker/headset for Teams/Zoom.
    /// </summary>
    public static bool IsLikelySilentWav(string wavPath, float peakThreshold = 0.004f)
    {
        try
        {
            using var fs = File.OpenRead(wavPath);
            var header = ReadHeader(fs);
            if (header == null || header.DataLength <= 0 || header.BitsPerSample < 8 || header.Channels == 0)
                return true;

            fs.Position = header.DataOffset;
            int bytesPerSample = header.BitsPerSample / 8;
            int frameBytes = bytesPerSample * header.Channels;
            var buf = new byte[Math.Min(frameBytes * 4096, 65536)];
            long remaining = header.DataLength;
            float maxPeak = 0f;

            // Sample up to ~200 blocks across the file for instant O(1) performance even on 3-hour files
            long stride = remaining > buf.Length * 120L ? remaining / 120L : 0;
            stride -= stride % frameBytes;

            while (remaining > 0)
            {
                int toRead = (int)Math.Min(buf.Length, remaining);
                toRead -= toRead % frameBytes;
                if (toRead <= 0) break;

                int read = fs.Read(buf, 0, toRead);
                if (read <= 0) break;

                for (int off = 0; off + bytesPerSample <= read; off += bytesPerSample)
                {
                    float v = MathF.Abs(ReadSampleAsFloat(buf, off, header.AudioFormat, header.BitsPerSample));
                    if (v > maxPeak)
                    {
                        maxPeak = v;
                        if (maxPeak >= peakThreshold) return false;
                    }
                }

                if (stride > read)
                {
                    long skip = Math.Min(stride - read, remaining - read);
                    skip -= skip % frameBytes;
                    if (skip > 0) fs.Position += skip;
                    remaining -= (read + skip);
                }
                else
                {
                    remaining -= read;
                }
            }

            return maxPeak < peakThreshold;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Stream-converts any standard PCM (8/16/24/32-bit) or IEEE Float (32-bit) WAV into 16kHz 16-bit Mono PCM WAV
    /// using constant low memory (~1MB RAM) even for multi-hour 48kHz recordings.
    /// </summary>
    public static void ConvertWavTo16kMono(string inputWavPath, string outputWavPath)
    {
        using var input = File.OpenRead(inputWavPath);
        var header = ReadHeader(input) ?? throw new InvalidDataException("File WAV không hợp lệ hoặc không được hỗ trợ.");

        if (header.SampleRate <= 0 || header.Channels <= 0 || header.BitsPerSample < 8)
            throw new InvalidDataException("Thông số định dạng WAV không hợp lệ.");

        if (header.AudioFormat == 1 && header.SampleRate == 16000 && header.Channels == 1 && header.BitsPerSample == 16)
        {
            if (!string.Equals(Path.GetFullPath(inputWavPath), Path.GetFullPath(outputWavPath), StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputWavPath) ?? ".");
                File.Copy(inputWavPath, outputWavPath, overwrite: true);
            }
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outputWavPath) ?? ".");
        input.Position = header.DataOffset;

        int bytesPerSample = header.BitsPerSample / 8;
        int frameBytes = bytesPerSample * header.Channels;
        long remainingBytes = header.DataLength - (header.DataLength % frameBytes);

        const int blockFrames = 16384;
        var rawBuf = new byte[blockFrames * frameBytes];
        // Keep 1-sample carry-over from previous block for seamless linear interpolation across chunk boundaries
        var monoBlock = new float[blockFrames + 1];
        var outPcmBuf = new byte[65536];

        double step = header.SampleRate / 16000.0;
        double srcPos = 0.0;
        bool hasCarry = false;
        float carrySample = 0f;
        long totalOutputSamples = 0;

        using var outFs = File.Create(outputWavPath);
        using var bw = new BinaryWriter(outFs, Encoding.ASCII, leaveOpen: true);

        // Write placeholder header; we will patch exact dataSize at the end
        WriteWavHeader(bw, 16000, 1, 16, 0);

        int outBufIdx = 0;
        while (remainingBytes > 0)
        {
            int toRead = (int)Math.Min(rawBuf.Length, remainingBytes);
            toRead -= toRead % frameBytes;
            if (toRead <= 0) break;

            int read = input.Read(rawBuf, 0, toRead);
            if (read <= 0) break;
            int validBytes = read - (read % frameBytes);
            remainingBytes -= read;

            int framesRead = validBytes / frameBytes;
            if (framesRead == 0) break;

            int offsetInMono = 0;
            if (hasCarry)
            {
                monoBlock[0] = carrySample;
                offsetInMono = 1;
            }

            float invChannels = 1f / header.Channels;
            for (int f = 0; f < framesRead; f++)
            {
                float sum = 0f;
                int baseOffset = f * frameBytes;
                for (int c = 0; c < header.Channels; c++)
                {
                    sum += ReadSampleAsFloat(rawBuf, baseOffset + c * bytesPerSample, header.AudioFormat, header.BitsPerSample);
                }
                monoBlock[offsetInMono + f] = sum * invChannels;
            }

            int totalAvail = offsetInMono + framesRead;
            double maxPos = totalAvail - 1;

            while (srcPos <= maxPos)
            {
                int idx0 = (int)srcPos;
                int idx1 = Math.Min(idx0 + 1, totalAvail - 1);
                float frac = (float)(srcPos - idx0);
                float sample = monoBlock[idx0] * (1f - frac) + monoBlock[idx1] * frac;

                short pcm = (short)Math.Round(Math.Clamp(sample, -1f, 1f) * 32767f);
                outPcmBuf[outBufIdx++] = (byte)(pcm & 0xFF);
                outPcmBuf[outBufIdx++] = (byte)((pcm >> 8) & 0xFF);
                totalOutputSamples++;

                if (outBufIdx >= outPcmBuf.Length)
                {
                    outFs.Write(outPcmBuf, 0, outBufIdx);
                    outBufIdx = 0;
                }

                srcPos += step;
            }

            // Advance source cursor relative to the last carried sample
            carrySample = monoBlock[totalAvail - 1];
            hasCarry = true;
            srcPos -= (totalAvail - 1);
        }

        if (outBufIdx > 0)
        {
            outFs.Write(outPcmBuf, 0, outBufIdx);
        }

        // Patch final RIFF & data chunk sizes
        long dataBytes = totalOutputSamples * 2;
        uint safeDataBytes = (uint)Math.Min(dataBytes, uint.MaxValue - 36);
        outFs.Position = 0;
        WriteWavHeader(bw, 16000, 1, 16, safeDataBytes);
        outFs.Flush();
    }

    public static void Write16kMonoPcmWav(string outputPath, ReadOnlySpan<float> samples)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath) ?? ".");
        using var fs = File.Create(outputPath);
        using var bw = new BinaryWriter(fs, Encoding.ASCII);

        const int sampleRate = 16000;
        const short channels = 1;
        const short bitsPerSample = 16;
        uint dataSize = (uint)(samples.Length * 2);

        WriteWavHeader(bw, sampleRate, channels, bitsPerSample, dataSize);

        var pcmBytes = new byte[Math.Min(samples.Length * 2, 65536)];
        int offset = 0;
        while (offset < samples.Length)
        {
            int count = Math.Min(samples.Length - offset, pcmBytes.Length / 2);
            for (int i = 0; i < count; i++)
            {
                float clamped = Math.Clamp(samples[offset + i], -1f, 1f);
                short val = (short)Math.Round(clamped * 32767f);
                pcmBytes[i * 2] = (byte)(val & 0xFF);
                pcmBytes[i * 2 + 1] = (byte)((val >> 8) & 0xFF);
            }
            bw.Write(pcmBytes, 0, count * 2);
            offset += count;
        }
    }

    /// <summary>
    /// Splits a WAV file into chunks smaller than maxChunkBytes (default 18MB ~ 9.5 minutes at 16kHz mono)
    /// so long 2-3 hour meetings never exceed OpenAI/Groq/Gemini upload limits.
    /// </summary>
    public static List<AudioChunkInfo> SplitWavIntoChunks(string wavPath, string tempDir, long maxChunkBytes = 18 * 1024 * 1024)
    {
        var header = ReadHeader(wavPath);
        if (header == null)
        {
            return new List<AudioChunkInfo>
            {
                new() { FilePath = wavPath, StartOffsetSeconds = 0, DurationSeconds = 0, IsTemporary = false }
            };
        }

        var fileSize = new FileInfo(wavPath).Length;
        if (fileSize <= maxChunkBytes)
        {
            return new List<AudioChunkInfo>
            {
                new()
                {
                    FilePath = wavPath,
                    StartOffsetSeconds = 0,
                    DurationSeconds = header.DurationSeconds,
                    IsTemporary = false
                }
            };
        }

        Directory.CreateDirectory(tempDir);
        int blockAlign = header.Channels * (header.BitsPerSample / 8);
        int bytesPerSecond = header.SampleRate * blockAlign;
        long chunkDataBytes = Math.Max(blockAlign, (maxChunkBytes - 44) / blockAlign * blockAlign);

        var chunks = new List<AudioChunkInfo>();
        using var input = File.OpenRead(wavPath);
        input.Position = header.DataOffset;

        long remaining = header.DataLength;
        long bytesProcessed = 0;
        int index = 0;
        var copyBuf = new byte[65536];

        while (remaining > 0)
        {
            long thisChunkBytes = Math.Min(remaining, chunkDataBytes);
            thisChunkBytes -= thisChunkBytes % blockAlign;
            if (thisChunkBytes <= 0) break;

            var chunkPath = Path.Combine(tempDir, $"chunk_{index:D3}.wav");
            using (var outFs = File.Create(chunkPath))
            using (var bw = new BinaryWriter(outFs, Encoding.ASCII))
            {
                WriteWavHeader(bw, header.SampleRate, (short)header.Channels, (short)header.BitsPerSample, (uint)thisChunkBytes, header.AudioFormat);
                long left = thisChunkBytes;
                while (left > 0)
                {
                    int toRead = (int)Math.Min(copyBuf.Length, left);
                    int read = input.Read(copyBuf, 0, toRead);
                    if (read <= 0) break;
                    outFs.Write(copyBuf, 0, read);
                    left -= read;
                }
            }

            chunks.Add(new AudioChunkInfo
            {
                FilePath = chunkPath,
                StartOffsetSeconds = bytesPerSecond > 0 ? (double)bytesProcessed / bytesPerSecond : 0,
                DurationSeconds = bytesPerSecond > 0 ? (double)thisChunkBytes / bytesPerSecond : 0,
                IsTemporary = true
            });

            bytesProcessed += thisChunkBytes;
            remaining -= thisChunkBytes;
            index++;
        }

        return chunks;
    }

    private static void WriteWavHeader(BinaryWriter bw, int sampleRate, short channels, short bitsPerSample, uint dataSize, ushort audioFormat = 1)
    {
        short blockAlign = (short)(channels * (bitsPerSample / 8));
        int byteRate = sampleRate * blockAlign;

        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write((uint)(36 + dataSize));
        bw.Write(Encoding.ASCII.GetBytes("WAVE"));
        bw.Write(Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16);
        bw.Write(audioFormat);
        bw.Write(channels);
        bw.Write(sampleRate);
        bw.Write(byteRate);
        bw.Write(blockAlign);
        bw.Write(bitsPerSample);
        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(dataSize);
    }

    private static float ReadSampleAsFloat(byte[] buffer, int offset, ushort audioFormat, ushort bitsPerSample)
    {
        if (audioFormat == 3 && bitsPerSample == 32)
        {
            return BitConverter.ToSingle(buffer, offset);
        }

        return bitsPerSample switch
        {
            16 => BitConverter.ToInt16(buffer, offset) / 32768f,
            24 => (((sbyte)buffer[offset + 2] << 16) | (buffer[offset + 1] << 8) | buffer[offset]) / 8388608f,
            32 => BitConverter.ToInt32(buffer, offset) / 2147483648f,
            8 => (buffer[offset] - 128) / 128f,
            _ => 0f
        };
    }
}
