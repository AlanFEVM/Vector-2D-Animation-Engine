using System.Buffers.Binary;
using System.Drawing.Drawing2D;
using System.Text.Json;

namespace VectorAnimationEngine;

internal static partial class FlashDocumentImporter
{
    // Protocol v2 stores one byte of path type after each little-endian float pair.
    // Validate the complete figure structure before passing anything to GDI+.
    internal static GraphicsPath ReadQ0Geometry(ReadOnlySpan<byte> data, CancellationToken token)
    {
        if (data.Length == 0 || data.Length % 9 != 0 || data.Length > 64 * 1024 * 1024)
            throw new InvalidDataException("Invalid q0fla geometry length.");
        var points = new PointF[data.Length / 9];
        var types = new byte[points.Length];
        var needStart = true;
        var cubic = 0;
        for (int i = 0; i < points.Length; i++, data = data[9..])
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            var x = BinaryPrimitives.ReadSingleLittleEndian(data);
            var y = BinaryPrimitives.ReadSingleLittleEndian(data[4..]);
            var type = data[8];
            var kind = type & 0x7f;
            var close = (type & 0x80) != 0;
            if (!float.IsFinite(x) || !float.IsFinite(y)
                || kind is not (0 or 1 or 3) || (needStart && kind != 0)
                || (kind == 0 && (close || (i > 0 && types[i - 1] == 0)))
                || (cubic != 0 && kind != 3))
                throw new InvalidDataException("Invalid q0fla path point.");
            if (kind == 3) cubic = (cubic + 1) % 3;
            if (close && cubic != 0) throw new InvalidDataException("Incomplete q0fla cubic.");
            needStart = close;
            types[i] = type;
            points[i] = new(x, y);
        }
        if (cubic != 0 || types[^1] == 0) throw new InvalidDataException("Incomplete q0fla path.");
        return new GraphicsPath(points, types);
    }

    private sealed partial class Q0Reader
    {
        private sealed record MorphInput(string Key, JsonElement Vectors)
        {
            internal readonly List<FlashImportDiagnostic> Notes = [];
            internal DrawingObjectDefinition? Result;
            internal Exception? Error;
        }

        private void FlushMorphs(List<MorphInput> batch)
        {
            using var trace = NavigationTrace.Measure();
            // Borrow only this layer's bounded JSON record. Each worker owns
            // its SVG renderer, drawing and notes. Join before disposing the
            // record and publish in wire order, including the first error.
            ParallelBatch.For(batch.Count, 2, (_, start, end) =>
            {
                for (int i = start; i < end; i++)
                {
                    if (token.IsCancellationRequested) return;
                    var item = batch[i];
                    try { item.Result = Vector(item.Vectors.EnumerateArray(), default, item.Notes); }
                    catch (Exception error) { item.Error = error; return; }
                }
            }, ParallelBatch.MaximumWorkerCountFor(4));
            token.ThrowIfCancellationRequested();
            foreach (var item in batch)
            {
                if (item.Error is { } error)
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
                _assets.Add(item.Key, item.Result!);
                _notes.AddRange(item.Notes);
            }
            batch.Clear();
        }

        private sealed record VectorInput(string Key, JsonElement Asset, byte[] Geometry)
        {
            internal List<FlashImportDiagnostic> Notes { get; } = [];
            internal DrawingObjectDefinition? Result;
        }

        private void ReadAssets(int count, Func<JsonElement, string> folder)
        {
            var batch = new List<VectorInput>(64);
            var startBytes = _bytes;
            for (int i = 0; i < count; i++)
            {
                using var record = Record();
                var asset = record.RootElement;
                var key = asset.GetProperty("id").GetUInt16().ToString(Invariant);
                if (asset.TryGetProperty("vector", out var vector))
                {
                    long length = 9L * vector.GetProperty("pointCount").GetInt32();
                    if (length is < 0 or > 64 * 1024 * 1024 || (_bytes += length) > 1024L * 1024 * 1024)
                        throw new InvalidDataException("q0fla geometry exceeds the import budget.");
                    var bytes = new byte[(int)length];
                    input.BaseStream.ReadExactly(bytes);
                    batch.Add(new(key, asset.Clone(), bytes));
                    if (batch.Count == 64 || _bytes - startBytes >= 4 * 1024 * 1024) Flush();
                }
                else
                {
                    Flush();
                    Add(key, BitmapAsset(asset, key, folder(asset)));
                }
                if (i % 64 == 0) progress?.Report(new("Converting Flash paths", i, count));
            }
            Flush();

            void Add(string key, DrawingObjectDefinition value)
            {
                if (!_assets.TryAdd(key, value)) throw new InvalidDataException("Duplicate q0fla asset.");
            }

            void Flush()
            {
                if (batch.Count == 0) return;
                // Each worker owns a fresh drawing. AppendPath only writes to that
                // drawing. Publish results and diagnostics on the reader in wire order.
                try
                {
                    ParallelBatch.For(batch.Count, 8, (_, start, end) =>
                    {
                        for (int i = start; i < end; i++)
                        {
                            token.ThrowIfCancellationRequested();
                            var item = batch[i];
                            using var geometry = item.Geometry.Length == 0 ? null : ReadQ0Geometry(item.Geometry, token);
                            var vector = item.Asset.GetProperty("vector");
                            item.Result = Vector(geometry is null ? [] : [vector],
                                item.Asset.GetProperty("gradient"), item.Notes, geometry);
                        }
                    });
                }
                catch (AggregateException error)
                {
                    token.ThrowIfCancellationRequested();
                    var cause = error.GetBaseException();
                    throw new InvalidDataException("q0fla: " + cause.Message, cause);
                }
                foreach (var item in batch)
                {
                    Add(item.Key, item.Result!);
                    _notes.AddRange(item.Notes);
                }
                batch.Clear();
                startBytes = _bytes;
            }
        }
    }
}
