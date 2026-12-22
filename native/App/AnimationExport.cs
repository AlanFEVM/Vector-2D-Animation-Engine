using System.Buffers;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal enum AnimationExportFormat { Mp4, WebM, WebP, PngSequence }

internal readonly record struct AnimationExportSettings(
    AnimationExportFormat Format, Size Size, int FirstFrame, int LastFrame, decimal Fps,
    bool IncludeBackground, int Quality, string? EncoderPath, string? CameraId, decimal TimelineFps)
{
    // A PNG export preserves Cel numbering. Preview files are numbered by output sample.
    internal bool IsPreview { get; init; }
    private bool PreserveTimelineFrames => IsSequence && !IsPreview;
    public const int MaximumDimension = 4096;
    public int FrameCount
    {
        get
        {
            var timelineFrames = LastFrame - FirstFrame + 1;
            if (PreserveTimelineFrames || timelineFrames <= 0) return timelineFrames;
            return Math.Max(1, (int)Math.Round(timelineFrames * Fps / TimelineFps, MidpointRounding.AwayFromZero));
        }
    }

    public (int Frame, double SecondsIntoFrame) GetTimelineSample(int outputIndex)
    {
        if (PreserveTimelineFrames) return (FirstFrame + outputIndex, 0);

        var timelinePosition = outputIndex * TimelineFps / Fps;
        var frameOffset = (int)timelinePosition;
        return (FirstFrame + frameOffset, (double)((timelinePosition - frameOffset) / TimelineFps));
    }

    public bool IsSequence => Format == AnimationExportFormat.PngSequence;
    public bool SupportsAlpha => Format is AnimationExportFormat.WebP or AnimationExportFormat.PngSequence;

    public string Extension => Format switch
    {
        AnimationExportFormat.Mp4 => "mp4",
        AnimationExportFormat.WebM => "webm",
        AnimationExportFormat.WebP => "webp",
        _ => "png"
    };
}

internal static class AnimationExport
{
    internal const int LosslessQuality = 3;

    private static int EncoderQuality(AnimationExportFormat format, int preset) => format switch
    {
        AnimationExportFormat.Mp4 => 22 - preset * 4,
        AnimationExportFormat.WebM => 35 - preset * 9,
        AnimationExportFormat.WebP => 65 + preset * 15,
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    internal static string? FindEncoder()
    {
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
        var localTools = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Vector2DAnimationEngine", "Tools");
        foreach (var directory in directories.Prepend(localTools).Prepend(AppContext.BaseDirectory))
        {
            var path = directory.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(path)) continue;
            var executable = Path.Combine(path, "ffmpeg.exe");
            if (File.Exists(executable)) return executable;
        }
        return null;
    }

    // The off-screen Stage and its graphics resources stay on one thread for the whole session.
    internal static Task<T> RunOnStaAsync<T>(Func<T> export, CancellationToken cancellation, bool interactive = false)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            WindowsFormsSynchronizationContext.AutoInstall = false;
            try
            {
                cancellation.ThrowIfCancellationRequested();
                completion.SetResult(export());
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                completion.SetCanceled(cancellation);
            }
            catch (Exception exception) { completion.SetException(exception); }
        })
        {
            Name = interactive ? "V2D Player" : "Animation export",
            IsBackground = true,
            Priority = interactive ? ThreadPriority.Normal : ThreadPriority.BelowNormal
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    internal static string Write(AnimationExportSettings settings, string destination,
        bool overwrite, Func<int, Bitmap> render, Action<int> progress, CancellationToken cancellation,
        DubbingTimeline? dubbing = null)
    {
        destination = Path.GetFullPath(destination);
        var directory = Path.GetDirectoryName(destination)!;
        // The last rename must stay on the destination volume. Keep partial output beside it.
        var work = Path.Combine(directory, $".v2d-export-{Guid.NewGuid():N}");
        Directory.CreateDirectory(work);
        try
        {
            if (settings.IsSequence)
            {
                var preview = settings.IsPreview ? new PreviewFrameCache(work, settings.Size) : null;
                for (var index = 0; index < settings.FrameCount; index++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    using var bitmap = render(index);
                    if (preview is not null) preview.Write(index, bitmap, cancellation);
                    else bitmap.Save(Path.Combine(work, $"frame_{settings.FirstFrame + index:D6}.png"), ImageFormat.Png);
                    progress(index + 1);
                }
                cancellation.ThrowIfCancellationRequested();
                Directory.Move(work, destination);
                return destination;
            }

            var encoded = Path.Combine(work, $"animation.{settings.Extension}");
            string? audioPath = null;
            if (dubbing is { Sources.Length: > 0 } && settings.Format is AnimationExportFormat.Mp4 or AnimationExportFormat.WebM)
            {
                var first = DubbingTimeline.FrameSample(settings.FirstFrame, settings.TimelineFps);
                // Respect both the selected source window and the rounded output frame count.
                var last = Math.Min(DubbingTimeline.FrameSample(settings.LastFrame + 1, settings.TimelineFps),
                    first + DubbingTimeline.FrameSample(settings.FrameCount, settings.Fps));
                if (dubbing.IsAudible(first, last))
                {
                    audioPath = Path.Combine(work, "mix.wav");
                    using var stream = new FileStream(audioPath, FileMode.CreateNew, FileAccess.Write);
                    DubbingAudioFile.Write(stream, dubbing.Mix(first, last, cancellation));
                }
            }
            Encode(settings, encoded, render, progress, cancellation, audioPath);
            return PublishVideo(encoded, destination, overwrite, cancellation);
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn($"Could not clean up animation export directory {work}: {ex.Message}");
            }
        }
    }

    private static string PublishVideo(string encoded, string destination, bool overwrite, CancellationToken cancellation)
    {
        var directory = Path.GetDirectoryName(destination)!;
        var name = Path.GetFileNameWithoutExtension(destination);
        var extension = Path.GetExtension(destination);
        var candidate = destination;
        for (var suffix = 2; ; suffix++)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                File.Move(encoded, candidate, overwrite);
                return candidate;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                // Windows may report a denied overwrite when a player holds the old file open.
                // Publish the completed encode under a new name without replacing any sibling.
                if (!File.Exists(candidate) && !Directory.Exists(candidate))
                    throw new IOException(string.Format(UiLocalization.T("Could not save the exported video to {0}."), candidate), ex);

                candidate = Path.Combine(directory, $"{name} ({suffix}){extension}");
                overwrite = false;
            }
        }
    }

    private static void Encode(AnimationExportSettings settings, string path,
        Func<int, Bitmap> render, Action<int> progress, CancellationToken cancellation, string? audioPath)
    {
        var startInfo = new ProcessStartInfo(settings.EncoderPath!)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardError = true
        };
        var rawFrames = settings.Format == AnimationExportFormat.Mp4;
        var fps = settings.Fps.ToString(CultureInfo.InvariantCulture);
        string[] input = rawFrames
            ? ["-f", "rawvideo", "-pixel_format", "bgra", "-video_size", $"{settings.Size.Width}x{settings.Size.Height}", "-framerate", fps]
            : ["-f", "image2pipe", "-framerate", fps, "-c:v", "png"];
        var quality = EncoderQuality(settings.Format, settings.Quality).ToString(CultureInfo.InvariantCulture);
        string[] output = settings.Format switch
        {
            AnimationExportFormat.Mp4 => ["-c:v", "libx264", "-preset", "medium", "-crf", quality,
                "-vf", "scale=out_color_matrix=bt709:out_range=tv:flags=area+accurate_rnd+full_chroma_int,format=yuv420p,"
                    + "setparams=range=limited:color_primaries=bt709:color_trc=iec61966-2-1:colorspace=bt709",
                "-profile:v", "high", "-tag:v", "avc1", "-movflags", "+faststart"],
            AnimationExportFormat.WebM => ["-c:v", "libvpx-vp9", "-b:v", "0", "-crf", quality,
                "-pix_fmt", "yuv420p"],
            AnimationExportFormat.WebP when settings.Quality == LosslessQuality =>
                ["-c:v", "libwebp_anim", "-lossless", "1", "-pix_fmt", "bgra", "-loop", "0"],
            _ => ["-c:v", "libwebp_anim", "-quality", quality, "-loop", "0"]
        };
        string[] common = ["-hide_banner", "-loglevel", "error", "-nostdin"];
        string[] audio = audioPath is null ? ["-an"] :
            ["-i", audioPath, "-map", "0:v:0", "-map", "1:a:0", "-c:a", rawFrames ? "aac" : "libopus", "-b:a", "128k"];
        foreach (var arg in common.Concat(input).Concat(["-i", "pipe:0"]).Concat(audio).Concat(output).Append(path))
            startInfo.ArgumentList.Add(arg);
        cancellation.ThrowIfCancellationRequested();
        using var process = Process.Start(startInfo) ?? throw new IOException("Could not start FFmpeg.");
        using var stopEncoder = cancellation.Register(() => StopEncoder(process));
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            var stream = process.StandardInput.BaseStream;
            using var png = new MemoryStream();
            for (var index = 0; index < settings.FrameCount; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (process.HasExited) throw new IOException("FFmpeg stopped before receiving all frames.");
                using var bitmap = render(index);
                if (rawFrames) WriteOpaqueFrame(stream, bitmap);
                else
                {
                    png.SetLength(0);
                    bitmap.Save(png, ImageFormat.Png);
                    png.WriteTo(stream);
                }
                progress(index + 1);
            }
            stream.Close();
            process.WaitForExit();
            cancellation.ThrowIfCancellationRequested();
            if (process.ExitCode != 0 || !File.Exists(path) || new FileInfo(path).Length == 0)
                throw new IOException("FFmpeg did not produce an animation.");
        }
        catch (IOException ex)
        {
            cancellation.ThrowIfCancellationRequested();
            // A broken pipe can reach us before the process has finished reporting the error.
            process.StandardInput.BaseStream.Close();
            process.WaitForExit();
            cancellation.ThrowIfCancellationRequested();
            var details = errors.GetAwaiter().GetResult().Trim();
            if (details.Length > 0) throw new IOException(details, ex);
            throw;
        }
        finally
        {
            StopEncoder(process);
            process.WaitForExit();
            errors.GetAwaiter().GetResult();
        }
    }

    private static void WriteOpaqueFrame(Stream stream, Bitmap frame)
    {
        // MP4 frames are already composited onto an opaque matte.
        var rowBytes = frame.Width * 4;
        var length = rowBytes * frame.Height;
        var buffer = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            var bits = frame.LockBits(new Rectangle(Point.Empty, frame.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                if (bits.Stride == rowBytes) Marshal.Copy(bits.Scan0, buffer, 0, length);
                else
                    for (var row = 0; row < frame.Height; row++)
                        Marshal.Copy(IntPtr.Add(bits.Scan0, row * bits.Stride), buffer, row * rowBytes, rowBytes);
            }
            finally { frame.UnlockBits(bits); }
            stream.Write(buffer, 0, length);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static void StopEncoder(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception ex)
        {
            AppLog.Warn($"Could not stop the animation encoder: {ex.Message}");
        }
    }
}
