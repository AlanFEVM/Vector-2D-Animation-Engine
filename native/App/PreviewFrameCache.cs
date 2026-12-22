using System.Drawing.Imaging;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

// Private to one preview and its fixed output size. Each file has a table of
// band lengths followed by independent lossless bands of premultiplied BGRA.
internal sealed class PreviewFrameCache
{
    private readonly string _directory;
    private readonly Size _size;
    private readonly int _stride;
    private readonly int _bandBytes;
    private readonly int[] _lengths;
    private readonly int[] _offsets;
    private readonly byte[] _encoded;

    internal sealed class FrameBuffer(int length)
    {
        internal byte[] Pixels { get; } = GC.AllocateUninitializedArray<byte>(length, pinned: true);
        internal IntPtr Address => Marshal.UnsafeAddrOfPinnedArrayElement(Pixels, 0);
    }

    private readonly FrameBuffer _first;
    private FrameBuffer? _second;

    internal PreviewFrameCache(string directory, Size size)
    {
        _directory = directory;
        _size = size;
        _stride = checked(size.Width * 4);
        var bytes = checked(_stride * size.Height);
        // Bound each decoder's working set. Large bands compete for cache with
        // the simultaneous upload of the previous frame on the UI thread.
        var rows = Math.Clamp(96 * 1024 / _stride, 1, size.Height);
        _bandBytes = rows * _stride;
        _lengths = new int[(size.Height + rows - 1) / rows];
        _offsets = new int[_lengths.Length];
        _encoded = GC.AllocateUninitializedArray<byte>(bytes);
        _first = new FrameBuffer(bytes);
    }

    private string FramePath(int index) => Path.Combine(_directory, $"frame_{index:D6}.v2df");
    private int BandSize(int index) => Math.Min(_bandBytes, _encoded.Length - index * _bandBytes);

    internal void Write(int index, Bitmap bitmap, CancellationToken token)
    {
        if (bitmap.Size != _size) throw new InvalidDataException("Unexpected preview frame size.");
        var data = bitmap.LockBits(new Rectangle(Point.Empty, _size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            if (data.Stride == _stride) Marshal.Copy(data.Scan0, _first.Pixels, 0, _encoded.Length);
            else
                for (var y = 0; y < _size.Height; y++)
                    Marshal.Copy(data.Scan0 + y * data.Stride, _first.Pixels, y * _stride, _stride);
        }
        finally { bitmap.UnlockBits(data); }

        Parallel.For(0, _lengths.Length, new ParallelOptions { CancellationToken = token }, i =>
        {
            var offset = i * _bandBytes;
            var bytes = BandSize(i);
            // Equal length denotes raw pixels. Incompressible data never expands.
            _lengths[i] = BrotliEncoder.TryCompress(_first.Pixels.AsSpan(offset, bytes),
                _encoded.AsSpan(offset, bytes), out var length, quality: 1, window: 22) ? length : bytes;
        });
        using var output = new FileStream(FramePath(index), FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536);
        output.Write(MemoryMarshal.AsBytes(_lengths.AsSpan()));
        for (var i = 0; i < _lengths.Length; i++)
        {
            var buffer = _lengths[i] == BandSize(i) ? _first.Pixels : _encoded;
            output.Write(buffer, i * _bandBytes, _lengths[i]);
        }
    }

    // The player issues a single read at a time. Choose the back buffer by the
    // displayed image, not frame parity: seeking can discard a completed read.
    internal Task<Bitmap> ReadAsync(int index, Image? displayed)
    {
        var front = displayed?.Tag;
        return Task.Run(() =>
        {
            var back = ReferenceEquals(front, _first)
                ? _second ??= new FrameBuffer(_encoded.Length)
                : _first;
            var pixels = back.Pixels;
            using (var input = File.OpenRead(FramePath(index)))
            {
                input.ReadExactly(MemoryMarshal.AsBytes(_lengths.AsSpan()));
                var total = 0;
                for (var i = 0; i < _lengths.Length; i++)
                {
                    var bytes = BandSize(i);
                    if (_lengths[i] <= 0 || _lengths[i] > bytes) throw new InvalidDataException("Invalid preview band size.");
                    _offsets[i] = total;
                    total += _lengths[i];
                }
                input.ReadExactly(_encoded, 0, total);
            }
            Parallel.For(0, _lengths.Length, i =>
            {
                var offset = i * _bandBytes;
                var bytes = BandSize(i);
                var source = _encoded.AsSpan(_offsets[i], _lengths[i]);
                var destination = pixels.AsSpan(offset, bytes);
                if (source.Length == bytes) source.CopyTo(destination);
                else if (!BrotliDecoder.TryDecompress(source, destination, out var written) || written != bytes)
                    throw new InvalidDataException("Invalid preview band.");
            });
            // GDI+ borrows this pinned array. Keep it alive until the image is released.
            return new Bitmap(_size.Width, _size.Height, _stride, PixelFormat.Format32bppPArgb,
                back.Address) { Tag = back };
        });
    }
}
