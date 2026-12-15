using System.Diagnostics;
using System.Globalization;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace VectorAnimationEngine;

internal static class DubbingAudioFile
{
    internal const int SampleRate = DubbingTimeline.Rate;
    internal const int MaxBytes = DubbingTimeline.MaxSourceBytes;
    private const int MaxInputFileBytes = 640 * 1024 * 1024;

    internal static string? FormatForPath(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".wav" => "wav",
        ".mp3" => "mp3",
        ".flac" => "flac",
        ".ogg" => "ogg",
        ".m4a" => "mov",
        ".aac" => "aac",
        _ => null
    };

    internal static byte[] Read(string path, string? encoder = null)
    {
        using var file = File.OpenRead(Path.GetFullPath(path));
        if (file.Length is <= 0 or > MaxInputFileBytes) throw DecodeFailure();
        return FormatForPath(path) switch
        {
            "wav" => ReadWave(file),
            null => throw DecodeFailure(),
            var demuxer => Decode(file.Name, demuxer, encoder)
        };
    }

    internal static void Write(Stream output, byte[] pcm)
    {
        if ((pcm.Length & 1) != 0) throw new ArgumentException("Incomplete PCM sample.", nameof(pcm));
        using var writer = new BinaryWriter(output, Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write((uint)pcm.Length + 36u);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((ushort)1); // PCM
        writer.Write((ushort)1); // mono
        writer.Write(SampleRate);
        writer.Write(SampleRate * 2);
        writer.Write((ushort)2);
        writer.Write((ushort)16);
        writer.Write("data"u8);
        writer.Write(pcm.Length);
        writer.Write(pcm);
    }

    private static InvalidDataException InvalidWave() => new(UiLocalization.T("Invalid or incomplete WAV file."));
    private static InvalidDataException TooLong() => new(UiLocalization.T("Audio exceeds the 32 MiB decoded limit."));
    private static InvalidDataException DecodeFailure() => new(UiLocalization.T("Could not decode the audio file."));

    private static byte[] ReadWave(Stream file)
    {
        Span<byte> header = stackalloc byte[12];
        if (file.Length < header.Length) throw InvalidWave();
        file.ReadExactly(header);
        if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..].SequenceEqual("WAVE"u8)
            || ReadUInt32LittleEndian(header[4..]) != file.Length - 8) throw InvalidWave();

        WaveFormat? format = null;
        long dataStart = 0;
        var dataSize = 0;
        var chunks = 0;
        while (file.Position < file.Length)
        {
            if (++chunks > 4096 || file.Length - file.Position < 8) throw InvalidWave();
            file.ReadExactly(header[..8]);
            var length = ReadInt32LittleEndian(header[4..]);
            if (length < 0 || length > file.Length - file.Position) throw InvalidWave();
            var end = file.Position + length;
            if (header[..4].SequenceEqual("fmt "u8))
            {
                if (format.HasValue || length < 16) throw InvalidWave();
                format = ReadFormat(file, length);
            }
            else if (header[..4].SequenceEqual("data"u8))
            {
                if (dataStart != 0 || length == 0) throw InvalidWave();
                dataStart = file.Position;
                dataSize = length;
            }
            // RIFF chunks are word-aligned. Some writers omit padding on the final 8-bit sample.
            file.Position = end == file.Length ? end : end + (length & 1);
        }
        if (format is not { } source || dataSize == 0 || dataSize % source.BlockSize != 0) throw InvalidWave();
        return ConvertWave(file, dataStart, dataSize / source.BlockSize, source);
    }

    private readonly record struct WaveFormat(int Rate, int Channels, int Bits, bool FloatingPoint)
    {
        internal int BlockSize => Channels * Bits / 8;
    }

    private static WaveFormat ReadFormat(Stream file, int length)
    {
        Span<byte> format = stackalloc byte[40];
        file.ReadExactly(format[..Math.Min(length, format.Length)]);
        var tag = ReadUInt16LittleEndian(format);
        var channels = ReadUInt16LittleEndian(format[2..]);
        var rate = ReadInt32LittleEndian(format[4..]);
        var bits = ReadUInt16LittleEndian(format[14..]);
        if (tag == 0xfffe) // WAVE_FORMAT_EXTENSIBLE
        {
            if (length < 40 || ReadUInt16LittleEndian(format[16..]) != length - 18
                || ReadUInt16LittleEndian(format[18..]) > bits) throw InvalidWave();
            var subtype = new Guid(format[24..]);
            tag = subtype == new Guid("00000001-0000-0010-8000-00aa00389b71") ? (ushort)1
                : subtype == new Guid("00000003-0000-0010-8000-00aa00389b71") ? (ushort)3 : (ushort)0;
        }
        if (channels is not (1 or 2) || rate is < 4000 or > 192000
            || !(tag == 1 && bits is 8 or 16 or 24 or 32 || tag == 3 && bits == 32))
            throw new InvalidDataException(UiLocalization.T("Choose mono or stereo PCM WAV (8–32 bits) or 32-bit float WAV."));
        var source = new WaveFormat(rate, channels, bits, tag == 3);
        if (ReadUInt16LittleEndian(format[12..]) != source.BlockSize
            || ReadInt32LittleEndian(format[8..]) != rate * source.BlockSize) throw InvalidWave();
        return source;
    }

    private static byte[] ConvertWave(Stream file, long dataStart, int inputCount, WaveFormat source)
    {
        var outputCount = ((long)inputCount * SampleRate + source.Rate / 2) / source.Rate;
        if (outputCount > MaxBytes / 2) throw TooLong();
        if (outputCount == 0) throw InvalidWave();
        var output = new byte[outputCount * 2];
        if (source is { Rate: SampleRate, Channels: 1, Bits: 16 })
        {
            file.Position = dataStart;
            file.ReadExactly(output);
            return output;
        }

        // Decode bounded windows with enough overlap for the filter on both sides. Global
        // sample positions prevent drift and keep adjacent blocks phase continuous.
        const int block = 8192;
        var filters = source.Rate == SampleRate ? null : CreateFilters(source.Rate);
        var radius = filters is null ? 0 : filters[0].Length / 2;
        var mono = new double[block * source.Rate / SampleRate + 2 * radius + 2];
        var bytes = new byte[mono.Length * source.BlockSize];
        for (var first = 0; first < outputCount; first += block)
        {
            var end = (int)Math.Min(outputCount, first + block);
            var start = Math.Max(0, (int)((long)first * source.Rate / SampleRate) - radius);
            var count = Math.Min(inputCount, (int)((long)(end - 1) * source.Rate / SampleRate) + radius + 1) - start;
            file.Position = dataStart + (long)start * source.BlockSize;
            file.ReadExactly(bytes.AsSpan(0, count * source.BlockSize));
            for (var i = 0; i < count; i++)
            {
                var sample = bytes.AsSpan(i * source.BlockSize, source.BlockSize);
                mono[i] = ReadSample(sample, source);
                if (source.Channels == 2)
                    mono[i] = (mono[i] + ReadSample(sample[(source.Bits / 8)..], source)) * 0.5;
            }
            for (var index = first; index < end; index++)
            {
                double value;
                if (filters is null) value = mono[index - first];
                else
                {
                    var position = (long)index * source.Rate;
                    var offset = (int)(position / SampleRate) - start - radius;
                    var weights = filters[position % SampleRate * filters.Length / SampleRate];
                    value = 0;
                    for (var tap = 0; tap < weights.Length; tap++)
                        value += mono[Math.Clamp(offset + tap, 0, count - 1)] * weights[tap];
                }
                WriteInt16LittleEndian(output.AsSpan(index * 2),
                    (short)Math.Clamp(Math.Round(value), short.MinValue, short.MaxValue));
            }
        }
        return output;
    }

    private static double ReadSample(ReadOnlySpan<byte> sample, WaveFormat source)
    {
        if (source.FloatingPoint)
        {
            var value = ReadSingleLittleEndian(sample);
            return float.IsFinite(value) ? value * 32768d : throw InvalidWave();
        }
        return source.Bits switch
        {
            8 => (sample[0] - 128) * 256,
            16 => ReadInt16LittleEndian(sample),
            24 => ReadInt16LittleEndian(sample[1..]) + sample[0] / 256d,
            32 => ReadInt32LittleEndian(sample) / 65536d,
            _ => throw InvalidWave()
        };
    }

    // Blackman-windowed sinc. Lower the cutoff and widen the kernel when downsampling
    // so high-frequency content cannot fold back into the dialogue band.
    private static double[][] CreateFilters(int rate)
    {
        var filters = new double[512][];
        var cutoff = Math.Min(1d, SampleRate / (double)rate);
        var radius = (int)Math.Ceiling(12 / cutoff);
        for (var phase = 0; phase < filters.Length; phase++)
        {
            var weights = filters[phase] = new double[radius * 2 + 1];
            var sum = 0d;
            for (var i = 0; i < weights.Length; i++)
            {
                var angle = Math.PI * (i - radius - (double)phase / filters.Length);
                var x = angle / radius;
                if (Math.Abs(x) > Math.PI) continue;
                var window = 0.42 + 0.5 * Math.Cos(x) + 0.08 * Math.Cos(2 * x);
                sum += weights[i] = window * (angle == 0 ? cutoff : Math.Sin(angle * cutoff) / angle);
            }
            for (var i = 0; i < weights.Length; i++) weights[i] /= sum;
        }
        return filters;
    }

    private static byte[] Decode(string path, string demuxer, string? encoder)
    {
        encoder ??= AnimationExport.FindEncoder()
            ?? throw new IOException(UiLocalization.T("Install FFmpeg or choose a PCM WAV file."));
        var start = new ProcessStartInfo(encoder)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in new[] { "-hide_banner", "-nostdin", "-loglevel", "error", "-xerror",
            "-protocol_whitelist", "file", "-f", demuxer, "-i", path, "-map", "0:a:0",
            "-ac", "1", "-ar", SampleRate.ToString(CultureInfo.InvariantCulture),
            "-c:a", "pcm_s16le", "-f", "s16le", "pipe:1" })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw DecodeFailure();
        try
        {
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            // Read one extra byte to detect overlong clips instead of importing a truncated take.
            var buffer = new byte[MaxBytes + 1];
            var count = process.StandardOutput.BaseStream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false)
                .AsTask().WaitAsync(TimeSpan.FromMinutes(1)).GetAwaiter().GetResult();
            if (count > MaxBytes) throw TooLong();
            if (!process.WaitForExit(5000) || process.ExitCode != 0 || count == 0 || (count & 1) != 0)
                throw DecodeFailure();
            errors.GetAwaiter().GetResult();
            return buffer[..count];
        }
        catch (TimeoutException) { throw DecodeFailure(); }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception ex) { AppLog.Warn($"Could not stop the audio decoder: {ex.Message}"); }
        }
    }
}
