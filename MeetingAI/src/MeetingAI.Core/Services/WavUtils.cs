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
    public long SourceByteOffset { get; set; }
    public long SourceByteLength { get; set; }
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

    /// <summary>Repairs only a known interrupted native 16 kHz PCM16 mono recording.
    /// The native writer emits a single final data chunk; stale sizes may understate the
    /// bytes already flushed. No audio samples are altered.</summary>
    public static double RepairInterruptedNativeRecording(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var h = ReadHeader(fs);
        if (h == null || h.AudioFormat != 1 || h.Channels != 1 ||
            h.SampleRate != 16000 || h.BitsPerSample != 16 || h.DataOffset < 44 ||
            fs.Length - h.DataOffset < 2 || fs.Length - 8 > uint.MaxValue)
            return 0;
        long data = fs.Length - h.DataOffset;
        // Ignore an incomplete final PCM sample, retaining all complete samples.
        data -= data % 2;
        // Keep the raw final byte on disk if present, but exclude it from the data chunk.
        using var bw = new BinaryWriter(fs, Encoding.ASCII, leaveOpen: true);
        fs.Position = 4;
        bw.Write((uint)(fs.Length - 8));
        fs.Position = h.DataOffset - 4;
        bw.Write((uint)data);
        bw.Flush();
        fs.Flush(flushToDisk: true);
        return data / 32000.0;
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

    // A constant PCM interval (including digital silence or DC) cannot carry
    // intelligible speech. Deliberately do not threshold quiet, fluctuating
    // signals: regional accents or very low mic levels must not be discarded.
    // Pad imperfect model timestamps; retain any returned text for review.
    public static bool HasConstantPcmInterval(string path, double start, double end, CancellationToken ct = default)
    {
        if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start) return false;
        using var fs = File.OpenRead(path);
        var h = ReadHeader(fs);
        if (h == null || h.AudioFormat != 1 || h.SampleRate != 16000 || h.Channels != 1 ||
            h.BitsPerSample != 16 || h.DataLength <= 0 || h.DataLength % 2 != 0 || h.DataLength > 9_600_000)
            return false;
        long samples = h.DataLength / 2;
        long first = (long)Math.Floor(Math.Clamp(start - 0.25, 0, h.DurationSeconds) * h.SampleRate);
        long last = (long)Math.Ceiling(Math.Clamp(end + 0.25, 0, h.DurationSeconds) * h.SampleRate);
        first = Math.Min(first, samples); last = Math.Min(last, samples);
        if (last - first < h.SampleRate / 5) return false;
        fs.Position = h.DataOffset + first * 2;
        using var reader = new BinaryReader(fs, Encoding.ASCII, leaveOpen: true);
        short value = reader.ReadInt16();
        for (long i = first + 1; i < last; i++)
        {
            if ((i & 4095) == 0) ct.ThrowIfCancellationRequested();
            if (reader.ReadInt16() != value) return false;
        }
        return true;
    }

    public sealed record SpeechGainProfile(double Peak, double Rms, double Gain)
    {
        public bool IsQuiet => Gain > 1.05;
    }

    // STT chunks are at most five minutes (9.6 MB). Analyze a bounded mono
    // PCM16 chunk, not a whole multihour recording. Raise only low-level
    // signals with enough dynamics, never silence, and cap amplification.
    public static SpeechGainProfile MeasureSpeechGain(string path, CancellationToken ct = default)
    {
        using var fs = File.OpenRead(path);
        var h = ReadHeader(fs);
        if (h == null || h.AudioFormat != 1 || h.Channels != 1 || h.SampleRate != 16000 ||
            h.BitsPerSample != 16 || h.DataLength <= 0 || h.DataLength > 10_000_000 || h.DataLength % 2 != 0)
            return new(0, 0, 1);
        fs.Position = h.DataOffset;
        byte[] buf = new byte[65536];
        long left = h.DataLength, count = 0;
        double peak = 0, sum = 0;
        while (left > 0)
        {
            ct.ThrowIfCancellationRequested();
            int n = (int)Math.Min(left, buf.Length);
            fs.ReadExactly(buf.AsSpan(0, n));
            for (int i = 0; i < n; i += 2)
            {
                double x = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(buf.AsSpan(i, 2)) / 32768.0;
                peak = Math.Max(peak, Math.Abs(x)); sum += x * x; count++;
            }
            left -= n;
        }
        double rms = Math.Sqrt(sum / Math.Max(1, count));
        double gain = peak >= 0.004 && peak < 0.25 && rms > 0 && rms < 0.035 && peak / rms >= 3
            ? Math.Max(1, Math.Min(8, Math.Min(0.70 / peak, 0.045 / rms))) : 1;
        return new(peak, rms, gain);
    }

    // Writes an independent temporary recognition input; source samples,
    // timestamps, duration and original recording are never modified.
    public static string PrepareQuietSpeechChunk(string source, string tempOutput, out SpeechGainProfile quality, CancellationToken ct = default)
    {
        quality = MeasureSpeechGain(source, ct);
        if (!quality.IsQuiet) return source;
        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(tempOutput), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Không ghi đè nguồn ghi âm gốc.");
        using var input = File.OpenRead(source);
        var h = ReadHeader(input) ?? throw new InvalidDataException("WAV không hợp lệ.");
        input.Position = h.DataOffset;
        string stage = tempOutput + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write))
            using (var bw = new BinaryWriter(output, Encoding.ASCII))
            {
                WriteWavHeader(bw, h.SampleRate, 1, 16, (uint)h.DataLength);
                byte[] buf = new byte[65536];
                long left = h.DataLength;
                while (left > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    int n = (int)Math.Min(left, buf.Length);
                    input.ReadExactly(buf.AsSpan(0, n));
                    for (int i = 0; i < n; i += 2)
                    {
                        var span = buf.AsSpan(i, 2);
                        short v = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(span);
                        short adjusted = (short)Math.Clamp(Math.Round(v * quality.Gain), short.MinValue, short.MaxValue);
                        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(span, adjusted);
                    }
                    output.Write(buf, 0, n);
                    left -= n;
                }
            }
            ct.ThrowIfCancellationRequested();
            File.Move(stage, tempOutput, overwrite: false);
            return tempOutput;
        }
        finally { if (File.Exists(stage)) try { File.Delete(stage); } catch { } }
    }

    /// <summary>
    /// Stream-converts any standard PCM (8/16/24/32-bit) or IEEE Float (32-bit) WAV into 16kHz 16-bit Mono PCM WAV
    /// using constant low memory (~1MB RAM) even for multi-hour 48kHz recordings.
    /// </summary>
    public static void ConvertWavTo16kMono(string inputWavPath, string outputWavPath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.Equals(Path.GetFullPath(inputWavPath), Path.GetFullPath(outputWavPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Không ghi đè file âm thanh gốc khi chuẩn hóa.");
        Directory.CreateDirectory(Path.GetDirectoryName(outputWavPath) ?? ".");
        string temp = outputWavPath + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            ConvertWavCore(inputWavPath, temp, ct);
            ct.ThrowIfCancellationRequested();
            File.Move(temp, outputWavPath, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static void ConvertWavCore(string inputWavPath, string outputWavPath, CancellationToken ct)
    {
        using var input = File.OpenRead(inputWavPath);
        var header = ReadHeader(input) ?? throw new InvalidDataException("File WAV không hợp lệ hoặc không được hỗ trợ.");

        if (!IsSupportedPcm(header))
            throw new InvalidDataException("WAV không hợp lệ hoặc không phải PCM 8/16/24/32-bit hay Float 32-bit. Hãy chuyển file WAV về PCM trước khi nhận diện.");
        if (header.AudioFormat == 1 && header.SampleRate == 16000 && header.Channels == 1 && header.BitsPerSample == 16)
        {
            // Copy in cancellable blocks; never leave a partial normalized output.
            input.Position = 0;
            using var output = File.Create(outputWavPath);
            var buffer = new byte[65536];
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                output.Write(buffer, 0, read);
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
            ct.ThrowIfCancellationRequested();
            int toRead = (int)Math.Min(rawBuf.Length, remainingBytes);
            toRead -= toRead % frameBytes;
            if (toRead <= 0) break;

            input.ReadExactly(rawBuf.AsSpan(0, toRead));
            int read = toRead;
            int validBytes = read;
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
                if (!float.IsFinite(sample)) sample = 0f;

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
        if (dataBytes > uint.MaxValue - 36) throw new IOException("File WAV chuẩn hóa vượt giới hạn định dạng RIFF.");
        uint safeDataBytes = (uint)dataBytes;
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
    private static bool IsSupportedPcm(WavHeaderInfo header)
    {
        if (header.SampleRate is <= 0 or > 768000 || header.Channels is <= 0 or > 64) return false;
        if (!(header.AudioFormat == 1 && (header.BitsPerSample is 8 or 16 or 24 or 32) || header.AudioFormat == 3 && header.BitsPerSample == 32)) return false;
        int frameBytes = header.Channels * (header.BitsPerSample / 8);
        return header.DataLength > 0 && header.DataLength % frameBytes == 0;
    }

    // Whisper-only, plan without writing all chunks to disk. Offsets are
    // sample-aligned and never modify the recording. Materialize one at a time.
    public static List<AudioChunkInfo> PlanWhisperChunks(string wavPath, string tempDir, int chunkSeconds, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (chunkSeconds is < 1 or > 300) throw new ArgumentOutOfRangeException(nameof(chunkSeconds));
        if (!SttService.CanUseNativePcmDirectly(wavPath)) throw new InvalidDataException("Whisper yêu cầu WAV PCM16 16kHz mono.");
        var header = ReadHeader(wavPath)!;
        long limit = checked(chunkSeconds * 32000L), size = header.DataLength;
        var list = new List<AudioChunkInfo>();
        string token = Guid.NewGuid().ToString("N");
        for(long offset=0;offset<size;offset+=limit)
        {
            ct.ThrowIfCancellationRequested();
            long length = Math.Min(limit,size-offset);
            bool temporary = size > limit || new FileInfo(wavPath).Length > limit + 44;
            list.Add(new AudioChunkInfo {
                FilePath = temporary ? Path.Combine(tempDir,$"chunk_{token}_{list.Count:D3}.wav") : wavPath,
                StartOffsetSeconds = offset / 32000.0, DurationSeconds = length / 32000.0,
                IsTemporary = temporary, SourceByteOffset = offset, SourceByteLength = length
            });
        }
        return list;
    }

    public static void MaterializeWhisperChunk(string wavPath, AudioChunkInfo chunk, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!chunk.IsTemporary) return;
        if (Path.GetFullPath(wavPath).Equals(Path.GetFullPath(chunk.FilePath),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Không ghi đè bản ghi gốc.");
        var header = ReadHeader(wavPath) ?? throw new InvalidDataException("WAV không hợp lệ.");
        if (header.AudioFormat!=1||header.Channels!=1||header.SampleRate!=16000||header.BitsPerSample!=16||
            chunk.SourceByteOffset<0||chunk.SourceByteLength<=0||chunk.SourceByteLength>9600000||
            chunk.SourceByteOffset%2!=0||chunk.SourceByteLength%2!=0||chunk.SourceByteOffset>header.DataLength-chunk.SourceByteLength)
            throw new InvalidDataException("Phạm vi chia đoạn không hợp lệ.");
        Directory.CreateDirectory(Path.GetDirectoryName(chunk.FilePath)!);
        string stage=chunk.FilePath+".part";
        try
        {
            using (var src=File.OpenRead(wavPath))
            using (var dst=new FileStream(stage,FileMode.CreateNew,FileAccess.Write))
            using (var bw=new BinaryWriter(dst,Encoding.ASCII,leaveOpen:true))
            {
                WriteWavHeader(bw,16000,1,16,(uint)chunk.SourceByteLength,1);
                src.Position=header.DataOffset+chunk.SourceByteOffset;
                long remaining=chunk.SourceByteLength;
                var buf=new byte[65536];
                while(remaining>0)
                {
                    ct.ThrowIfCancellationRequested();
                    int n=(int)Math.Min(remaining,buf.Length);
                    src.ReadExactly(buf.AsSpan(0,n));dst.Write(buf,0,n);remaining-=n;
                }
            }
            ct.ThrowIfCancellationRequested();
            File.Move(stage,chunk.FilePath,overwrite:false);
        }
        finally { try { File.Delete(stage); } catch(IOException) { } }
    }

    public static List<AudioChunkInfo> SplitWavIntoChunks(string wavPath, string tempDir, long maxChunkBytes = 18 * 1024 * 1024, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var header = ReadHeader(wavPath);
        if (header == null || !IsSupportedPcm(header))
            throw new InvalidDataException("Không thể chia file WAV không hợp lệ hoặc không có mẫu âm thanh.");
        if (maxChunkBytes <= 44 + header.Channels * (header.BitsPerSample / 8) || maxChunkBytes > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(maxChunkBytes));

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
        var created = new List<string>();
        string token = Guid.NewGuid().ToString("N");

        try
        {
        while (remaining > 0)
        {
            ct.ThrowIfCancellationRequested();
            long thisChunkBytes = Math.Min(remaining, chunkDataBytes);
            thisChunkBytes -= thisChunkBytes % blockAlign;
            if (thisChunkBytes <= 0) break;

            var chunkPath = Path.Combine(tempDir, $"chunk_{token}_{index:D3}.wav");
            created.Add(chunkPath);
            using (var outFs = new FileStream(chunkPath, FileMode.CreateNew, FileAccess.Write))
            using (var bw = new BinaryWriter(outFs, Encoding.ASCII))
            {
                WriteWavHeader(bw, header.SampleRate, (short)header.Channels, (short)header.BitsPerSample, (uint)thisChunkBytes, header.AudioFormat);
                long left = thisChunkBytes;
                while (left > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    int toRead = (int)Math.Min(copyBuf.Length, left);
                    input.ReadExactly(copyBuf.AsSpan(0, toRead));
                    outFs.Write(copyBuf, 0, toRead);
                    left -= toRead;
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

        ct.ThrowIfCancellationRequested();
        return chunks;
        }
        catch
        {
            foreach (var path in created) try { File.Delete(path); } catch { }
            throw;
        }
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
