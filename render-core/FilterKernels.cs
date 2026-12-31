using System.Runtime.InteropServices;

namespace Vector2D.RenderCore;

/// <summary>Optional synchronous CPU kernels. All buffer ownership stays with the caller.</summary>
internal static class FilterKernels
{
    private static readonly nint Module = LoadModule();
    private static readonly nint Axis = Export("v2d_blur_axis_v1");
    public static bool Available => Axis != 0;

    internal static nint Export(string name) =>
        Module != 0 && NativeLibrary.TryGetExport(Module, name, out var address) ? address : 0;

    private static nint LoadModule()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64
            || Environment.GetEnvironmentVariable("VECTOR_DISABLE_NATIVE_KERNELS") == "1") return 0;
        // Never search PATH or the working directory. Retain the successful
        // module for the lifetime of the renderer's process.
        var directory = Path.GetDirectoryName(typeof(FilterKernels).Assembly.Location);
        if (string.IsNullOrEmpty(directory)
            || !NativeLibrary.TryLoad(Path.Combine(directory, "Vector2D.Kernels.dll"), out var module)) return 0;
        return module;
    }

    public static bool TryBlur(ReadOnlySpan<float> input, Span<float> output, int width, int height,
        bool horizontal, int whole, double fraction, double inverse, int workers)
        => whole >= 0 && fraction is >= 0 and < 1 && inverse is > 0 and <= 1
            && Run(input, output, width, height, horizontal, whole, fraction, inverse, workers);

    public static bool TryFlashBlur(ReadOnlySpan<byte> input, Span<byte> output, int width, int height,
        bool horizontal, int whole, int weight, double divisor, int workers)
        => whole is >= 0 and <= 126 && weight is >= 0 and <= 255
            && divisor >= (whole * 2 + 1) * 255 + weight * 2 && divisor <= 65025
            && Run(input, output, width, height, horizontal, whole, weight, divisor, workers);

    private static unsafe bool Run<T>(ReadOnlySpan<T> input, Span<T> output, int width, int height,
        bool horizontal, int whole, double edge, double normalizer, int workers) where T : unmanaged
    {
        long count = (long)width * height;
        if (!Available || width <= 0 || height <= 0 || count > input.Length
            || count > output.Length || input.Overlaps(output)) return false;
        int lines = horizontal ? height : width;
        // Give each vertical job at least one cache line of columns. A
        // synchronous join is required before swapping the two planes.
        int jobs = Math.Clamp(workers, 1, horizontal ? lines : Math.Max(1, lines / 64));
        fixed (T* src = input, dst = output)
        {
            if (jobs == 1)
            {
                Invoke((nint)src, (nint)dst, 0, lines);
            }
            else
            {
                nint source = (nint)src, target = (nint)dst;
                Parallel.For(0, jobs, job => Invoke(source, target,
                    (int)((long)lines * job / jobs), (int)((long)lines * (job + 1) / jobs)));
            }
        }
        return true;

        void Invoke(nint source, nint target, int first, int end)
        {
            var kernel = (delegate* unmanaged[Cdecl]<nint, nint, int, int, int, int, int, int, int, double, double, void>)Axis;
            kernel(source, target, width, height, first, end, horizontal ? 1 : 0, typeof(T) == typeof(byte) ? 1 : 0,
                whole, edge, normalizer);
        }
    }
}
