using System.Runtime.ExceptionServices;

namespace VectorAnimationEngine;

internal static partial class FlashDocumentImporter
{
    private sealed partial class ImportBuilder
    {
        // Workers own distinct scenes. Cross-references read only IDs, names and
        // declared durations. Font discovery and bitmap resources stay serial.
        internal void BuildLibrary(bool publishHidden)
        {
            var converted = 0;
            var workers = Math.Min(Environment.ProcessorCount, 6);
            var batch = new List<TimelineSpec>(workers * 32);
            foreach (var spec in library.Values)
            {
                cancellation.ThrowIfCancellationRequested();
                if (workers > 1 && editableGeometry && library.Count >= 8
                    && !spec.Xml.Descendants().Any(node => node.Name.LocalName is
                        "DOMBitmapInstance" or "BitmapFill" or "DOMStaticText"))
                {
                    batch.Add(spec);
                    if (batch.Count == batch.Capacity) Flush();
                    continue;
                }
                Flush();
                BuildOne(spec);
            }
            Flush();

            void BuildOne(TimelineSpec spec)
            {
                importProgress?.Report(new("Converting Flash symbols", converted, library.Count, spec.Name));
                Build(symbols[spec.Name], spec, publishHidden: publishHidden);
                importProgress?.Report(new("Converting Flash symbols", ++converted, library.Count, spec.Name));
            }

            void Flush()
            {
                if (batch.Count == 0) return;
                if (batch.Count == 1)
                {
                    BuildOne(batch[0]);
                    batch.Clear();
                    return;
                }

                var results = new (ImportBuilder Worker, List<FlashImportDiagnostic> Notes, ExceptionDispatchInfo? Error)[batch.Count];
                var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation };
                var budget = new LeafBudget(MaximumElements - _elements, MaximumStateKeys - _stateKeys,
                    512L * 1024 * 1024 - _retainedSvgBytes);
                // Start the largest outlines first, then publish in source order.
                var schedule = Enumerable.Range(0, batch.Count).OrderByDescending(i =>
                    batch[i].Xml.Descendants(batch[i].Xml.Name.Namespace + "Edge")
                        .Sum(edge => edge.Attribute("edges")?.Value.Length ?? 0)).ToArray();
                Parallel.ForEach(schedule, options, i =>
                {
                    var spec = batch[i];
                    var notes = new List<FlashImportDiagnostic>();
                    var worker = new ImportBuilder(commands, library, symbols, bitmaps, fps, notes,
                        true, animationOnly, convertedLegacy, null, cancellation, allowFallback) { _leafBudget = budget };
                    try
                    {
                        worker.Build(symbols[spec.Name], spec, publishHidden: publishHidden);
                        results[i] = (worker, notes, null);
                    }
                    catch (Exception error) { results[i] = (worker, notes, ExceptionDispatchInfo.Capture(error)); }
                });
                // Restore the serial numbering and diagnosis order regardless of scheduling.
                for (var i = 0; i < batch.Count; i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var (worker, notes, error) = results[i];
                    error?.Throw();
                    var scene = symbols[batch[i].Name].Scene;
                    for (var j = 0; j < scene.ObjectCount; j++)
                    {
                        scene.ObjectOrder[j] -= _elements;
                        if (scene.ObjectImportedComponent[j] != 0)
                            scene.ObjectImportedComponent[j] += _importedComponents;
                    }
                    _elements += worker._elements;
                    _stateKeys += worker._stateKeys;
                    _importedComponents += worker._importedComponents;
                    _retainedSvgBytes += worker._retainedSvgBytes;
                    HasArtwork |= worker.HasArtwork;
                    SkippedVisual |= worker.SkippedVisual;
                    ShapeMilliseconds += worker.ShapeMilliseconds;
                    NativeMilliseconds += worker.NativeMilliseconds;
                    diagnostics.AddRange(notes);
                    importProgress?.Report(new("Converting Flash symbols", ++converted, library.Count, batch[i].Name));
                }
                batch.Clear();
            }
        }

        private sealed class LeafBudget(int elements, int keys, long bytes)
        {
            internal int Elements = elements;
            internal int Keys = keys;
            internal long Bytes = bytes;
        }

        private LeafBudget? _leafBudget;
    }
}
