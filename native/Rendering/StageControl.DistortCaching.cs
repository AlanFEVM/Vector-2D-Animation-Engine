﻿using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal sealed partial class StageControl
{
    private const long DistortResultCacheBudgetBytes = 64L * 1024 * 1024;
    private const int DistortResultCacheMaximumEntries = 4096;
    private const int DistortBoundaryCacheMaximumEntries = 4096;
    private const long DistortBoundaryCacheBudgetBytes = 16L * 1024 * 1024;
    private readonly Dictionary<(VectorScene Scene, int ObjectIndex), DistortResultCacheEntry> _distortResultCache = new();
    private readonly Dictionary<(VectorScene Scene, int ObjectIndex), DistortBoundaryCacheEntry> _distortBoundaryCache = new();
    // A neighboring GPU frame can discard all scene references while
    // retaining a few independent native images within the same byte limit.
    private const int SharedBakeLimit = 64;
    private readonly List<DistortResultCacheEntry> _detachedBakes = [];
    private long _distortResultCacheBytes;
    private long _distortResultCacheSequence;
    private long _distortBoundaryCacheBytes;
    private readonly Dictionary<(VectorScene Scene, int ObjectIndex), BitmapPreviewRasterEntry> _bitmapPreviewRasters = new();
    private long _bitmapPreviewRasterBytes;
    private PendingDistortBake? _pendingDistortBake;
    private System.Windows.Forms.Timer? _distortBakeTimer;
    private long _distortBakeGeneration;
    // A worker can belong to a different exposure. Count actual requests
    // that had to draw a provisional image, including a busy queue.
    private long _deferredDistortDraws;

    private sealed record PendingDistortBake(WeakReference<VectorScene> Scene, int ObjectIndex,
        DistortResultState State, long Generation, CancellationTokenSource Cancellation, bool Composed)
    {
        internal bool IsScene(VectorScene? scene) => Scene.TryGetTarget(out var owner) && ReferenceEquals(owner, scene);
        internal bool Detached { get; set; }
        internal Task<(BitmapDistortRaster? Result, bool Completed)>? Task { get; set; }
        internal PendingDistortBake? Next { get; set; }
        internal long SourceBytes { get; init; }
        internal long RemainingBytes { get; set; }
    }

    internal int LastGdiDistortResultBuilds { get; private set; }
    internal int LastGdiDistortResultReuses { get; private set; }
    internal long DistortMeshBuildCount { get; private set; }
    internal long DistortResultBakeAttemptCount { get; private set; }
    internal long DistortResultBakeCompletedCount { get; private set; }
    internal long DistortBoundaryBuildCount { get; private set; }

    // Actual object inputs, rather than scene/UI revisions, let unrelated edits and
    // camera navigation keep an unchanged image's native-pixel distortion result.
    private readonly record struct DistortObjectGeometryState(
        ShapeKind Shape, long Revision, BitmapObjectData? BitmapData,
        float X, float Y, float Width, float Height, float Angle, float Stroke,
        IReadOnlyList<DistortWarp> Distortions);

    private readonly record struct DistortResultState(
        DistortObjectGeometryState Geometry, BitmapImageRasterKey Image, BitmapSampling Sampling);

    private sealed record DistortResultCacheEntry(DistortResultState State, BitmapDistortRaster? Result)
    {
        internal long LastUse { get; set; }
    }

    private sealed record DistortBoundaryCacheEntry(DistortObjectGeometryState State, PointF[][] Contours, long Bytes)
    {
        internal long LastUse { get; set; }
    }

    private sealed record BitmapPreviewRasterEntry(DistortResultState State, float Density, RectangleF View,
        BitmapDistortRaster Result)
    {
        internal long LastUse { get; set; }
        internal long Bytes => Result.Raster.Pixels.LongLength;
    }

    private bool TryDrawBitmapDistortionPreview(Graphics target, VectorScene scene, int index,
        SceneRenderPass pass, IReadOnlyList<DistortWarp> distortions)
    {
        if (scene.ShapeKind[index] != ShapeKind.Bitmap || pass != SceneRenderPass.Fill) return false;
        if (IsObjectHiddenForRendering(scene, index)) return true;
        if (!scene.TryGetBitmapObjectData(index, out var data)
            || !TryDecodeBitmapImage(data, out var source)) return false;
        var density = WorldLengthToScreen(1);
        var view = VisibleWorldBounds();
        var sampling = BitmapImageSampling(data.ImageAssetId);
        var state = new DistortResultState(GetDistortObjectGeometryState(scene, index, distortions), source.Key, sampling);
        var key = (scene, index);
        if (!_bitmapPreviewRasters.TryGetValue(key, out var entry) || entry.State != state || entry.Density != density
            || entry.View != view)
        {
            // This UI-only buffer is never uploaded as a shared asset or handed
            // to native/background bakes. Remove its old state before mutation.
            var reusable = entry?.Result.Raster;
            if (_bitmapPreviewRasters.Remove(key, out var previous)) _bitmapPreviewRasterBytes -= previous.Bytes;
            // Map original pixels directly at current screen precision. Shared-edge
            // coverage is resolved once, without thousands of GDI triangle clips.
            source = BitmapImageRasterizer.ApplyObjectClip(source, data);
            var result = BitmapDistortRasterizer.Rasterize(source, scene.Width[index], scene.Height[index],
                scene.X[index], scene.Y[index], scene.Angle[index], distortions, sampling,
                DistortBoundaryCacheBudgetBytes, viewportDensity: density, viewportBounds: view,
                reusablePreviewRaster: reusable);
            if (result is null) return false;
            entry = new BitmapPreviewRasterEntry(state, density, view, result);
            while (_bitmapPreviewRasters.Count > 0 && (_bitmapPreviewRasters.Count >= DistortBoundaryCacheMaximumEntries
                || _bitmapPreviewRasterBytes + entry.Bytes > DistortBoundaryCacheBudgetBytes))
            {
                var oldest = _bitmapPreviewRasters.MinBy(item => item.Value.LastUse);
                _bitmapPreviewRasters.Remove(oldest.Key);
                _bitmapPreviewRasterBytes -= oldest.Value.Bytes;
            }
            _bitmapPreviewRasters[key] = entry;
            _bitmapPreviewRasterBytes += entry.Bytes;
            DistortMeshBuildCount++;
        }
        entry.LastUse = ++_distortResultCacheSequence;
        DrawBitmapDistortResult(target, entry.Result, sampling, Color.FromArgb(scene.Argb[index]).A / 255f);
        return true;
    }

    private static DistortObjectGeometryState GetDistortObjectGeometryState(
        VectorScene scene, int objectIndex, IReadOnlyList<DistortWarp> distortions)
    {
        var bitmap = scene.TryGetBitmapObjectData(objectIndex, out var data) ? data : null;
        return new DistortObjectGeometryState(
            scene.ShapeKind[objectIndex], bitmap is null ? scene.GeometryRevision : 0, bitmap,
            scene.X[objectIndex], scene.Y[objectIndex], scene.Width[objectIndex], scene.Height[objectIndex],
            scene.Angle[objectIndex], scene.Stroke[objectIndex], distortions);
    }

    private bool TryDrawCachedBitmapDistortion(
        Graphics target, VectorScene scene, int objectIndex, SceneRenderPass pass,
        IReadOnlyList<DistortWarp> distortions)
    {
        if (pass != SceneRenderPass.Fill || scene.ShapeKind[objectIndex] != ShapeKind.Bitmap
            || IsObjectHiddenForRendering(scene, objectIndex)) return false;
        if (!TryGetCommittedBitmapDistortion(scene, objectIndex, distortions, out var result, out var sampling))
            return false;
        DrawBitmapDistortResult(target, result, sampling, Color.FromArgb(scene.Argb[objectIndex]).A / 255f);
        return true;
    }

    // The composition preview applies the same translation to the image and
    // every warp. Validate it against the original bake, never against the last
    // mouse sample, so rounding cannot accumulate over a long drag.
    private static bool TryTranslateDistortion(DistortResultCacheEntry? entry,
        DistortResultState next, out BitmapDistortRaster result)
    {
        result = null!;
        if (entry?.Result is not { } image) return false;
        var original = entry.State.Geometry;
        var current = next.Geometry;
        if (entry.State.Image != next.Image || entry.State.Sampling != next.Sampling
            || original with { X = current.X, Y = current.Y, Distortions = current.Distortions } != current
            || original.Distortions.Count != current.Distortions.Count) return false;

        var dx = current.X - original.X;
        var dy = current.Y - original.Y;
        var shift = System.Numerics.Matrix3x2.CreateTranslation(dx, dy);
        for (int i = 0; i < original.Distortions.Count; ++i)
            if (original.Distortions[i].AffineTransform(shift) != current.Distortions[i]) return false;
        var bounds = image.WorldBounds;
        bounds.Offset(dx, dy);
        result = image with { WorldBounds = bounds };
        return true;
    }

    // Rebuilding an editable exposure assigns new object and warp-array
    // identities. A native bake depends only on the decoded pixels, sampling,
    // clipping and the actual transform. Borrow an existing result without
    // another cache entry or retaining the new scene. Bound the work on misses.
    private DistortResultCacheEntry? FindEquivalentBake(DistortResultState state)
    {
        if (state.Geometry.BitmapData is not { VisibleContours: null } data
            || _distortResultCache.Count > SharedBakeLimit || state.Geometry.Distortions.Count > 64) return null;
        foreach (var entry in _distortResultCache.Values)
            if (Matches(entry)) return entry;
        foreach (var entry in _detachedBakes)
            if (Matches(entry)) return entry;
        return null;

        bool Matches(DistortResultCacheEntry entry)
        {
            var other = entry.State;
            return other.Image == state.Image && other.Sampling == state.Sampling && entry.Result is not null
                && other.Geometry.BitmapData is { VisibleContours: null } previous
                && previous.ImageAssetId == data.ImageAssetId
                && other.Geometry.Distortions.Count == state.Geometry.Distortions.Count
                && other.Geometry with { BitmapData = data, Distortions = state.Geometry.Distortions } == state.Geometry
                && other.Geometry.Distortions.SequenceEqual(state.Geometry.Distortions);
        }
    }

    // Both the layer cache and the draw must resolve the same finished pixels.
    // A lookup must never queue work or promote a temporary preview to a bake.
    private DistortResultCacheEntry? FindCommittedBake((VectorScene Scene, int ObjectIndex) key,
        DistortResultState state, out DistortResultCacheEntry? previous)
    {
        if (_distortResultCache.TryGetValue(key, out previous) && previous.State == state) return previous;
        return !Capture && !PlaybackActive && !VectorTransformPreviewActive
            && ReferenceEquals(key.Scene, UnderlayScene) && CachedDrawingFrame.Key is not null
            ? FindEquivalentBake(state) : null;
    }

    internal bool TryGetCommittedBitmapDistortion(VectorScene scene, int objectIndex,
        IReadOnlyList<DistortWarp> distortions, out BitmapDistortRaster result, out BitmapSampling sampling)
    {
        result = null!;
        sampling = default;
        // Only actively edited envelopes use the established lightweight preview.
        if (ReferenceEquals(scene, _distortPreviewScene) && _distortPreviewOverrides.ContainsKey(objectIndex)) return false;
        if (!scene.TryGetBitmapObjectData(objectIndex, out var data)
            || !TryDecodeBitmapImage(data, out var source)) return false;
        sampling = BitmapImageSampling(data.ImageAssetId);
        var key = (scene, objectIndex);
        var state = new DistortResultState(GetDistortObjectGeometryState(scene, objectIndex, distortions), source.Key, sampling);
        BitmapDistortRaster? raster;
        if (FindCommittedBake(key, state, out var cached) is { } finished)
        {
            finished.LastUse = ++_distortResultCacheSequence;
            raster = finished.Result;
            if (raster is null) return false;
            LastGdiDistortResultReuses++;
        }
        else if (VectorTransformPreviewActive && !PlaybackActive && ReferenceEquals(scene, UnderlayScene)
            && TryTranslateDistortion(cached, state, out var moved))
        {
            cached!.LastUse = ++_distortResultCacheSequence;
            LastGdiDistortResultReuses++;
            result = moved;
            return true;
        }
        else if (Capture && !PlaybackActive)
        {
            // A captured pointer is editing this image's geometry (skew, move, scale).
            // Native-pixel baking costs far more than a frame, so let the viewport
            // envelope preview draw the in-progress state; pointer release restores
            // the committed native result. Camera navigation keeps hitting the cache
            // above because it never changes this geometry state.
            return false;
        }
        else
        {
            // Large native-pixel warps must not freeze the first UI frame after
            // release. Offscreen/export draws retain synchronous final output.
            if (_paintInProgress && !_renderingCanvasOutput && !PlaybackActive && IsHandleCreated && Parent is not null
                && (long)source.PixelWidth * source.PixelHeight >= 256 * 256)
            {
                _deferredDistortDraws++;
                QueueBitmapDistortion(key, state, source, data);
                return false;
            }
            try
            {
                source = BitmapImageRasterizer.ApplyObjectClip(source, data);
                DistortResultBakeAttemptCount++;
                raster = BitmapDistortRasterizer.Rasterize(source, scene, objectIndex, distortions, sampling,
                    DistortResultCacheBudgetBytes);
                // Remember deterministic size/precision rejection as well, so camera
                // navigation does not retry an expensive native bake before fallback.
                StoreDistortResult(key, state, raster);
                if (raster is null) return false;
            }
            catch (Exception error) when (error is ArgumentException or OutOfMemoryException or ExternalException)
            {
                // Allocation/budget failures leave the original renderer available.
                return false;
            }
            DistortMeshBuildCount++;
            DistortResultBakeCompletedCount++;
            LastGdiDistortResultBuilds++;
        }
        result = raster;
        return true;
    }

    private void QueueBitmapDistortion((VectorScene Scene, int ObjectIndex) key,
        DistortResultState state, BitmapImageRaster source, BitmapObjectData data)
    {
        // A composed frame can contain several expensive warps. Schedule a
        // bounded chain while painting it. Only one rasterizer runs at a time
        // (its rows already run in parallel). Do not require another paint
        // between objects, or publish a frame with provisional pixels.
        bool composed = CachedDrawingFrame.Key is not null && ReferenceEquals(key.Scene, UnderlayScene);
        while (composed && _pendingDistortBake is { Task.IsCompleted: true } previous
            && (previous.ObjectIndex != key.ObjectIndex || !previous.IsScene(key.Scene)))
            CollectCompletedDistortion(previous);
        PendingDistortBake? tail = null;
        int count = 0;
        long sourceBytes = source.Pixels.LongLength;
        for (var pending = _pendingDistortBake; pending is not null; pending = pending.Next)
        {
            if (pending.ObjectIndex == key.ObjectIndex && pending.IsScene(key.Scene))
            {
                if (pending.State != state) pending.Cancellation.Cancel();
                return;
            }
            if (!composed || !pending.IsScene(key.Scene) || pending.Generation != _distortBakeGeneration) return;
            sourceBytes += pending.SourceBytes;
            if (++count >= 8 || sourceBytes > DistortResultCacheBudgetBytes) return;
            tail = pending;
        }
        var work = new PendingDistortBake(new(key.Scene), key.ObjectIndex, state, _distortBakeGeneration,
            new CancellationTokenSource(), composed) { SourceBytes = source.Pixels.LongLength };
        DistortResultBakeAttemptCount++;
        if (tail is null)
        {
            work.Task = Task.Run(() => Bake(DistortResultCacheBudgetBytes));
            _pendingDistortBake = work;
        }
        else
        {
            work.Task = tail.Task!.ContinueWith(prior => prior.IsCompletedSuccessfully
                ? Bake(tail.RemainingBytes) : (null, false), TaskScheduler.Default);
            tail.Next = work;
        }

        (BitmapDistortRaster? Result, bool Completed) Bake(long available)
        {
            work.RemainingBytes = available;
            if (available <= 0) return (null, false);
            BitmapDistortRaster? result = null;
            var completed = false;
            try
            {
                work.Cancellation.Token.ThrowIfCancellationRequested();
                var geometry = state.Geometry;
                var clipped = BitmapImageRasterizer.ApplyObjectClip(source, data);
                result = BitmapDistortRasterizer.Rasterize(clipped, geometry.Width, geometry.Height,
                    geometry.X, geometry.Y, geometry.Angle, geometry.Distortions, state.Sampling,
                    available, work.Cancellation.Token);
                // A failed fit in the tail is not a permanent rejection.
                // Retry with the full budget when this batch has drained.
                if (result is not null) work.RemainingBytes -= result.Raster.Pixels.LongLength;
                completed = result is not null || available == DistortResultCacheBudgetBytes;
            }
            catch (OperationCanceledException) { }
            catch (Exception error) when (error is ArgumentException or OutOfMemoryException or ExternalException)
            {
                AppLog.Info($"Background bitmap distortion could not allocate its result: {error.Message}");
                completed = available == DistortResultCacheBudgetBytes;
            }
            return (result, completed);
        }
        // Poll completion through the UI message loop: no worker depends on a
        // mutable SynchronizationContext or the Stage's recreatable HWND.
        if (_distortBakeTimer is null)
        {
            _distortBakeTimer = new System.Windows.Forms.Timer { Interval = 15 };
            _distortBakeTimer.Tick += (_, _) =>
            {
                if (!_paintInProgress && !_offscreenCaptureInProgress) PollBitmapDistortion();
            };
        }
        _distortBakeTimer.Start();
    }

    private void PollBitmapDistortion()
    {
        if (_pendingDistortBake is not { Task.IsCompleted: true } work) return;
        CollectCompletedDistortion(work);
        while (_pendingDistortBake is { Task.IsCompleted: true } next) CollectCompletedDistortion(next);
        if (!_disposingResources && !IsDisposed)
        {
            // Completion invalidates the provisional base. Other finished
            // exposures do not depend on this bake and retain their own
            // geometry, clip, sampling and image-source checks.
            var preserve = CachedDrawingFrame.Key is not null && CachedDrawingFrame.Frame == Frame
                && !UsesReferenceProjection && !RendersReferenceProjection && !PlaybackActive;
            RequestStageFrame(basePresentationChanged: true, preserveReference3DWorkspaceFrameCache: preserve,
                requestPaint: !_paintInProgress);
        }
    }

    // When refilling the queue inside a paint, only commit the result.
    // The timer or the next paint invalidates once for the completed batch.
    private void CollectCompletedDistortion(PendingDistortBake work)
    {
        if (work.Next is null) _distortBakeTimer?.Stop();
        if (work.Task!.IsCompletedSuccessfully)
        {
            var result = work.Task.Result;
            CompleteBitmapDistortion(work, result.Result, result.Completed);
        }
        else
        {
            AppLog.Error("Background bitmap distortion failed", work.Task.Exception!);
            CompleteBitmapDistortion(work, null, completed: true);
        }
    }

    private void CompleteBitmapDistortion(PendingDistortBake work, BitmapDistortRaster? result, bool completed)
    {
        if (!ReferenceEquals(_pendingDistortBake, work)) { work.Cancellation.Dispose(); return; }
        _pendingDistortBake = work.Next;
        work.Next = null;
        var current = completed && !work.Cancellation.IsCancellationRequested && !_disposingResources
            && work.Generation == _distortBakeGeneration;
        work.Cancellation.Dispose();
        var index = work.ObjectIndex;
        if (current && work.Scene.TryGetTarget(out var scene)
            && scene.TryGetObjectDistortionsView(index, out var distortions)
            && GetDistortObjectGeometryState(scene, index, distortions) == work.State.Geometry
            && scene.TryGetBitmapObjectData(index, out var data)
            && TryDecodeBitmapImage(data, out var source) && source.Key == work.State.Image
            && BitmapImageSampling(data.ImageAssetId) == work.State.Sampling)
        {
            if (work.Detached && (result is null || _distortResultCache.Count >= SharedBakeLimit)) return;
            StoreDistortResultCore((scene, index), work.State, result, work.Detached);
            if (result is not null)
            {
                DistortMeshBuildCount++;
                DistortResultBakeCompletedCount++;
            }
        }
    }

    private void DrawBitmapDistortResult(Graphics target, BitmapDistortRaster result, BitmapSampling sampling, float opacity)
    {
        var bounds = result.WorldBounds;
        var destination = new[] { WorldToScreen(bounds.Left, bounds.Top), WorldToScreen(bounds.Right, bounds.Top),
            WorldToScreen(bounds.Left, bounds.Bottom) };
        using var bitmap = result.Raster.AcquireBitmap();
        using var attributes = new ImageAttributes();
        attributes.SetWrapMode(WrapMode.Clamp);
        if (opacity < 0.999f) attributes.SetColorMatrix(new ColorMatrix { Matrix33 = Math.Clamp(opacity, 0, 1) });
        var saved = target.Save();
        try
        {
            target.CompositingMode = CompositingMode.SourceOver;
            target.CompositingQuality = CompositingQuality.HighQuality;
            target.PixelOffsetMode = PixelOffsetMode.HighQuality;
            target.InterpolationMode = sampling == BitmapSampling.Point
                ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            target.DrawImage(bitmap.Bitmap,
                destination,
                new RectangleF(0, 0, result.Raster.PixelWidth, result.Raster.PixelHeight), GraphicsUnit.Pixel, attributes);
        }
        finally { target.Restore(saved); }
    }

    private void StoreDistortResult(
        (VectorScene Scene, int ObjectIndex) key, DistortResultState state, BitmapDistortRaster? result)
        => StoreDistortResultCore(key, state, result, detached: false);

    private void StoreDistortResultCore(
        (VectorScene Scene, int ObjectIndex) key, DistortResultState state, BitmapDistortRaster? result,
        bool detached)
    {
        var bytes = result?.Raster.Pixels.LongLength ?? 0;
        if (bytes > DistortResultCacheBudgetBytes) throw new ArgumentException("Distort result exceeds its cache budget.");
        if (_distortResultCache.Remove(key, out var previous)) _distortResultCacheBytes -= previous.Result?.Raster.Pixels.LongLength ?? 0;
        while (_detachedBakes.Count > 0 && (_distortResultCacheBytes + bytes > DistortResultCacheBudgetBytes
            || _distortResultCache.Count + _detachedBakes.Count >= SharedBakeLimit))
        {
            var oldest = _detachedBakes.MinBy(entry => entry.LastUse)!;
            _detachedBakes.Remove(oldest);
            _distortResultCacheBytes -= oldest.Result!.Raster.Pixels.LongLength;
        }
        while (_distortResultCache.Count > 0
            && (_distortResultCacheBytes + bytes > DistortResultCacheBudgetBytes
                || _distortResultCache.Count >= DistortResultCacheMaximumEntries))
        {
            var oldest = _distortResultCache.MinBy(entry => entry.Value.LastUse);
            _distortResultCache.Remove(oldest.Key);
            _distortResultCacheBytes -= oldest.Value.Result?.Raster.Pixels.LongLength ?? 0;
        }
        var entry = new DistortResultCacheEntry(state, result) { LastUse = ++_distortResultCacheSequence };
        if (detached) _detachedBakes.Add(entry);
        else _distortResultCache[key] = entry;
        _distortResultCacheBytes += bytes;
    }

    private static bool CanDetachBake(DistortResultState state) =>
        state.Geometry.BitmapData is { VisibleContours: null } && state.Geometry.Distortions.Count <= 64;

    private void CancelPendingDistortions()
    {
        for (var work = _pendingDistortBake; work is not null; work = work.Next) work.Cancellation.Cancel();
    }

    private void ClearDistortResultCache(bool retainFinishedBakes)
    {
        // Transitioning to an adjacent GPU exposure must not restart the
        // same unfinished group of warps on every loop. Only the original
        // immutable inputs survive, with a weak owner for final validation.
        bool retain = retainFinishedBakes && !_disposingResources && _distortResultCache.Count <= SharedBakeLimit;
        if (retain)
        {
            for (var work = _pendingDistortBake; work is not null; work = work.Next)
            {
                if (work.Composed && CanDetachBake(work.State)) work.Detached = true;
                else work.Cancellation.Cancel();
            }
        }
        else
        {
            _distortBakeGeneration++;
            CancelPendingDistortions();
        }
        if (_disposingResources)
        {
            _distortBakeTimer?.Dispose();
            _distortBakeTimer = null;
            while (_pendingDistortBake is { } retired)
            {
                _pendingDistortBake = retired.Next;
                retired.Next = null;
                _ = retired.Task!.ContinueWith(task =>
                {
                    _ = task.Exception;
                    retired.Cancellation.Dispose();
                }, TaskScheduler.Default);
            }
        }
        if (!retain)
        {
            _detachedBakes.Clear();
            _distortResultCacheBytes = 0;
        }
        else
        {
            foreach (var entry in _distortResultCache.Values)
            {
                if (entry.Result is null) continue;
                if (CanDetachBake(entry.State))
                    _detachedBakes.Add(entry);
                else _distortResultCacheBytes -= entry.Result.Raster.Pixels.LongLength;
            }
        }
        _distortResultCache.Clear();
        _distortBoundaryCache.Clear();
        _distortBoundaryCacheBytes = 0;
        _bitmapPreviewRasters.Clear();
        _bitmapPreviewRasterBytes = 0;
    }

    private PointF[][] GetCachedDistortedBoundaryContours(
        VectorScene scene, int objectIndex, IReadOnlyList<DistortWarp> distortions)
    {
        var key = (scene, objectIndex);
        var state = GetDistortObjectGeometryState(scene, objectIndex, distortions);
        if (_distortBoundaryCache.TryGetValue(key, out var cached) && cached.State == state)
        {
            cached.LastUse = ++_distortResultCacheSequence;
            return cached.Contours;
        }
        var contours = scene.GetDistortedObjectBoundaryContours(objectIndex, distortions);
        DistortBoundaryBuildCount++;
        var bytes = contours.Sum(contour => (long)contour.Length * 8 + 32) + 128;
        if (bytes > DistortBoundaryCacheBudgetBytes) return contours;
        if (_distortBoundaryCache.Remove(key, out var previous)) _distortBoundaryCacheBytes -= previous.Bytes;
        while (_distortBoundaryCache.Count > 0
            && (_distortBoundaryCache.Count >= DistortBoundaryCacheMaximumEntries
                || _distortBoundaryCacheBytes + bytes > DistortBoundaryCacheBudgetBytes))
        {
            var oldest = _distortBoundaryCache.MinBy(entry => entry.Value.LastUse);
            _distortBoundaryCache.Remove(oldest.Key);
            _distortBoundaryCacheBytes -= oldest.Value.Bytes;
        }
        _distortBoundaryCache[key] = new DistortBoundaryCacheEntry(state, contours, bytes)
        { LastUse = ++_distortResultCacheSequence };
        _distortBoundaryCacheBytes += bytes;
        return contours;
    }
}
