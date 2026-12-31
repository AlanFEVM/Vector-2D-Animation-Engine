using System.Diagnostics;
using System.Numerics;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    static partial void RunMinecraftBlockEditingRegression();

    private static void RunDubbingRegression()
    {
        static byte[] Pcm(params short[] samples)
        {
            var bytes = new byte[samples.Length * 2];
            Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
            return bytes;
        }

        var original = Pcm(1000, -1000, 20000, -20000);
        var timeline = DubbingTimeline.Empty.AddClip(null, "Voice", "take.wav", 1, original, out var first);
        Array.Clear(original);
        timeline = timeline.AddClip(timeline.Tracks[0].Id, "Voice 2", "second.wav", 3,
            Pcm(20000, -20000, 100), out _);
        var mixed = Pcm(0, 1000, -1000, short.MaxValue, short.MinValue, 100);
        AssertTimeline(timeline.Tracks.Length == 2 && timeline.Mix(0, 6).SequenceEqual(mixed),
            "Overlapping takes must have independent tracks, stable source samples and saturated mixing.");
        var voice = timeline.Tracks[0];
        var split = timeline.Split(voice, voice.Clips.Single(), 3);
        AssertTimeline(split.Tracks[0].Clips[0].Id == first && split.Sources.Length == 2 &&
            split.Tracks[0].Clips[1].Offset == 2 && split.Mix(2, 6).SequenceEqual(mixed[4..]),
            "Splitting changed the mixed audio, source ownership or subrange alignment.");
        var solo = timeline.Replace(voice with { Solo = true, Volume = 50 });
        AssertTimeline(solo.Mix(0, 6).SequenceEqual(Pcm(0, 500, -500, 10000, -10000, 0))
            && !solo.Replace(solo.Tracks[0] with { Muted = true }).IsAudible(0, 6),
            "Track volume, mute or solo did not affect the same mix.");
        var clipped = voice.Clips[0] with { Start = 0, Offset = 1, Length = 2 };
        AssertTimeline(timeline.Replace(voice with { Clips = [clipped] }).Mix(0, 3).SequenceEqual(Pcm(-1000, 20000, 0)),
            "Non-destructive trim did not respect the source offset.");
        var moved = timeline.EditClip(voice.Id, clipped, timeline.Tracks[1].Id);
        AssertTimeline(moved.Tracks[0].Clips.IsEmpty && moved.Tracks[1].Clips[0].Id == first
            && moved.Mix(0, 3).SequenceEqual(Pcm(-1000, 20000, 0)) && moved.Sources.Length == 2,
            "Moving an audio clip changed its trim, ID or source.");
        ExpectInvalidData(() => timeline.EditClip(voice.Id, voice.Clips[0], timeline.Tracks[1].Id),
            "Moving a clip onto an occupied range must fail without changing either track.");
        ExpectInvalidData(() => timeline.Replace(voice with { Clips = [clipped with { Offset = int.MaxValue }] }),
            "The audio source range overflowed.");
        ExpectInvalidData(() => DubbingTimeline.Validate(timeline with { Tracks = [voice, voice] }),
            "Duplicate audio track IDs were accepted.");
        AssertTimeline(DubbingTimeline.FrameSample(2997, 23.976m) == 125 * DubbingTimeline.Rate,
            "Fractional frame rate drifted away from audio sample time.");
        var boundary = DubbingTimeline.FrameSample(17, 23.976m);
        AssertTimeline(DubbingTimeline.FrameAtSample(boundary - 1, 23.976m) == 16
            && DubbingTimeline.FrameAtSample(boundary, 23.976m) == 17,
            "Audio preview advanced the animation before the exposure boundary.");

        var root = CreateTemporaryDirectory("dubbing");
        string? packageWorkspace = null;
        try
        {
            var wave = Path.Combine(root, "mix.wav");
            using (var stream = File.Create(wave)) DubbingAudioFile.Write(stream, mixed);
            AssertTimeline(DubbingAudioFile.Read(wave).SequenceEqual(mixed), "WAV mix export changed samples.");
            using (var writer = new BinaryWriter(File.Create(wave)))
            {
                writer.Write("RIFF"u8); writer.Write(36 + 480 * 4); writer.Write("WAVEfmt "u8);
                writer.Write(16); writer.Write((short)1); writer.Write((short)2); writer.Write(48000);
                writer.Write(192000); writer.Write((short)4); writer.Write((short)16);
                writer.Write("data"u8); writer.Write(480 * 4);
                for (var i = 0; i < 480; i++) writer.Write(Pcm(100, 300));
            }
            AssertTimeline(DubbingAudioFile.Read(wave).SequenceEqual(Pcm(Enumerable.Repeat((short)200, 441).ToArray())),
                "48 kHz stereo WAV downmix or resampling failed.");
            File.WriteAllBytes(wave, "RIFF"u8.ToArray());
            ExpectInvalidData(() => DubbingAudioFile.Read(wave), "Truncated RIFF was accepted.");

            var project = VectorProject.CreateEmpty();
            project.Scenes[0].SetDubbing(split);
            project.AddScene("Silent");
            var restarted = VectorProject.RestoreRestartSnapshot(EditorRestartStore.RoundTripProjectSnapshot(project.CreateRestartSnapshot()));
            AssertTimeline(restarted.Scenes[0].Dubbing.Mix(0, 6).SequenceEqual(mixed)
                && restarted.Scenes[1].Dubbing.Tracks.IsEmpty, "Audio crossed scenes on restart.");
            var manifest = ProjectVaultStore.Save(restarted, Path.Combine(root, "Project", "Mix.v2dProject"));
            var restored = ProjectVaultStore.Load(manifest).Scenes[0].Dubbing;
            AssertTimeline(restored.Tracks[0].Id == voice.Id && restored.Tracks[0].Clips[0].Id == first &&
                restored.Mix(0, 6).SequenceEqual(mixed), "Saved audio references or mix were lost.");
            var packagePath = Path.Combine(root, "Mix.v2d");
            packageWorkspace = Path.GetDirectoryName(ProjectPackageStore.SavePackage(restarted, packagePath));
            var (packaged, _) = ProjectPackageStore.OpenPackage(packagePath);
            AssertTimeline(packaged.Scenes[0].Dubbing.Mix(0, 6).SequenceEqual(mixed)
                && packaged.Scenes[1].Dubbing.Tracks.IsEmpty, "Packaged audio was lost or crossed scenes.");
            var pcm = Directory.EnumerateFiles(Path.Combine(root, "Project", ".Vault", "Audio"), "*.pcm",
                SearchOption.AllDirectories).First();
            var corrupt = File.ReadAllBytes(pcm);
            corrupt[0] ^= 1;
            File.WriteAllBytes(pcm, corrupt);
            ExpectInvalidData(() => ProjectVaultStore.Load(manifest), "Corrupt project audio was accepted.");
            Console.WriteLine("dubbing_mix_wave_restart_integrity=ok");
        }
        finally
        {
            if (packageWorkspace is not null) DeleteTemporaryDirectory(packageWorkspace);
            DeleteTemporaryDirectory(root);
        }
    }

    private static void RunEmbeddedAudioTimelineChecks()
    {
        var scene = new SceneDefinition(120);
        var cue = DubbingTimeline.FrameSample(24, 23.976m);
        scene.SetDubbing(DubbingTimeline.Empty.AddClip(null, "Voice", "cue.wav", cue,
            new byte[2 * DubbingTimeline.Rate], out var id));
        using var host = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000), ClientSize = new Size(930, 280) };
        using var strip = new TimelineStrip(scene) { Dock = DockStyle.Fill, PlaybackFps = 23.976m, FrameWidth = 17 };
        host.Controls.Add(strip);
        host.Show();
        Application.DoEvents();
        var rows = strip.Controls.OfType<DubbingTrackView>().Single();
        var wave = strip.Controls.OfType<SvgIconButton>().Single(b => b.Icon == SvgIconKind.AudioWave);
        var header = (int)RequireField(typeof(DubbingTrackView), "_gutter").GetValue(rows)!;
        RequireMethod(typeof(TimelineStrip), "SetFirstVisibleFrame").Invoke(strip, [20, true]);
        var x = (int)RequireMethod(typeof(DubbingTrackView), "X").Invoke(rows, [cue])!;
        AssertTimeline(rows.Visible && x == header + strip.FrameWidth * 4,
            "The waveform no longer follows the frame ruler at fractional FPS.");
        var pointer = new MouseEventArgs(MouseButtons.Left, 1, x + 2 * strip.FrameWidth + 1, rows.Height / 2, 0);
        RequireMethod(typeof(DubbingTrackView), "OnMouseDown").Invoke(rows, [pointer]);
        RequireMethod(typeof(DubbingTrackView), "OnMouseUp").Invoke(rows, [pointer]);
        AssertTimeline(strip.CurrentFrame == 26 && strip.AudioClipId == id, "Waveform clicks must seek the shared playhead.");
        strip.IsPlaying = true;
        strip.PresentPlaybackFrame();
        var paintedFrame = -1;
        strip.Paint += (_, _) => paintedFrame = strip.CurrentFrame;
        strip.CurrentFrame = 30;
        strip.PresentPlaybackFrame();
        AssertTimeline(paintedFrame == 30,
            "Playback left the timeline waiting for an idle message loop to paint the new playhead.");
        strip.IsPlaying = false;
        AssertTimeline((int)RequireField(typeof(DubbingTrackView), "_frame").GetValue(rows)! == 30,
            "The audio playhead did not follow an animation frame change.");

        static DragDropEffects DropFiles(Control target, Point pointer, params string[] paths)
        {
            var data = new DataObject();
            data.SetData(DataFormats.FileDrop, paths.Select(path => Path.GetFullPath(path)).ToArray());
            var screen = target.PointToScreen(pointer);
            var args = new DragEventArgs(data, 0, screen.X, screen.Y, DragDropEffects.Copy, DragDropEffects.None);
            RequireMethod(typeof(Control), "OnDragEnter").Invoke(target, [args]);
            if (args.Effect != DragDropEffects.None) RequireMethod(typeof(Control), "OnDragDrop").Invoke(target, [args]);
            else RequireMethod(typeof(Control), "OnDragLeave").Invoke(target, [EventArgs.Empty]);
            return args.Effect;
        }

        var drops = new List<(int Count, Guid? Track, int At)>();
        strip.AudioFilesDropped += (files, track, at) => drops.Add((files.Length, track, at));
        var free = new Point(header + strip.FrameWidth * 2 - 1, rows.Height / 2);
        var grid = new Point(rows.Left + free.X, rows.Top - 3);
        AssertTimeline(rows.AllowDrop && strip.AllowDrop &&
            DropFiles(rows, free, "voice.WAV", "music.mp3") == DragDropEffects.Copy &&
            drops.Single() == (2, strip.AudioTrackId, DubbingTimeline.FrameSample(21, strip.PlaybackFps)),
            "An audio file drop missed the hovered track or the scrolled animation frame.");
        AssertTimeline(DropFiles(rows, free, "voice.wav", "image.png") == DragDropEffects.None && drops.Count == 1,
            "An unsupported file in a batch must reject the whole audio drop.");
        wave.PerformClick();
        AssertTimeline(!rows.Visible && scene.Dubbing.Tracks.Length == 1, "Hiding audio changed the scene mix.");
        AssertTimeline(DropFiles(strip, grid, "new.flac") == DragDropEffects.Copy &&
            drops.Count == 2 && drops[1].Track is null && drops[1].At == drops[0].At && strip.CurrentFrame == 30,
            "Dropping onto the grid with hidden audio should request a new track without seeking.");
        wave.PerformClick();
        AssertTimeline(rows.Visible && strip.AudioClipId == id, "Reopening audio lost the selected clip.");
        strip.BindSceneDefinition(new SceneDefinition(60));
        AssertTimeline(!rows.Visible && strip.AudioTrackId is null && strip.AudioClipId is null,
            "Audio selection or waveform leaked into a second scene.");
        strip.BindScene(scene.DrawingScene);
        AssertTimeline(!wave.Visible && !rows.Visible, "Audio controls appeared on the drawing timeline.");
        AssertTimeline(DropFiles(strip, grid, "voice.wav") == DragDropEffects.None && drops.Count == 2,
            "The drawing timeline accepted a scene audio drop.");
    }

    public static void RunTimelineRegression()
    {
        RunIndependent("timeline-persistence",
            RunDubbingRegression,
            VerifyCompositeBitmapEditing);
        RunEmbeddedAudioTimelineChecks();
        RunMinecraftBlockEditingRegression();
        RunPanelUsabilityRegression();
        RunSceneCanvasModelRegression();
        RunTimelineParentingRegression();
        RunMotionTrackRegression();
        RunFlashImportRegression();
        RunSymbolFiltersModelRegression();
        if (Math.Abs(TimelineStrip.CursorTimeSeconds(13, 30) - 13d / 30d) > 0.000001
            || TimelineStrip.FormatCursorTimeSeconds(13, 30) != "0.433 s"
            || TimelineStrip.FormatCursorTimeSeconds(0, 24) != "0.000 s"
            || TimelineStrip.FormatCursorTimeSeconds(120, 60) != "2.000 s"
            || Math.Abs(TimelineStrip.CursorTimeSeconds(23976, 23.976m) - 1000d) > 0.000001
            || TimelineStrip.FormatCursorTimeSeconds(24, 23.976m) != "1.001 s"
            || Math.Abs(MainForm.PlaybackFrameStepSeconds(23.976m) - 1d / 23.976d) > 0.000000001)
        {
            throw new InvalidOperationException("Timeline cursor time did not follow the active playback FPS in seconds.");
        }

        if (ModernNumericUpDown.ResolveWheelPlaceValue("23.976", 0, ".", 0.001m) != 10m
            || ModernNumericUpDown.ResolveWheelPlaceValue("23.976", 1, ".", 0.001m) != 1m
            || ModernNumericUpDown.ResolveWheelPlaceValue("23.976", 3, ".", 0.001m) != 0.1m
            || ModernNumericUpDown.ResolveWheelPlaceValue("23.976", 4, ".", 0.001m) != 0.01m
            || ModernNumericUpDown.ResolveWheelPlaceValue("23.976", 5, ".", 0.001m) != 0.001m
            || ModernNumericUpDown.ResolveWheelPlaceValue("-23,976", 2, ",", 0.001m) != 1m
            || ModernNumericUpDown.ResolveWheelPlaceValue("23.976", 2, ".", 0.001m) != 0.001m)
        {
            throw new InvalidOperationException("Numeric mouse-wheel digit targeting did not resolve decimal place values correctly.");
        }

        var selectionBlocks = TimelineStrip.CoalesceFrameSelectionCells(
        [
            new Point(2, 1), new Point(3, 1), new Point(4, 1),
            new Point(2, 2), new Point(3, 2), new Point(4, 2)
        ]);
        if (selectionBlocks.Count != 1 || selectionBlocks[0] != new Rectangle(2, 1, 3, 2))
        {
            throw new InvalidOperationException("Timeline frame selection cells were not coalesced into one rectangular overlay.");
        }
        var disjointSelectionBlocks = TimelineStrip.CoalesceFrameSelectionCells(
            [new Point(1, 0), new Point(2, 0), new Point(4, 0)]);
        if (disjointSelectionBlocks.Count != 2
            || !disjointSelectionBlocks.Contains(new Rectangle(1, 0, 2, 1))
            || !disjointSelectionBlocks.Contains(new Rectangle(4, 0, 1, 1)))
        {
            throw new InvalidOperationException("Timeline frame selection coalescing bridged a gap between disjoint cells.");
        }

        var wheelRemainder = 0;
        var verticalWheel = TimelineStrip.ResolveWheelScrollDeltas(-120, Keys.None, ref wheelRemainder);
        var horizontalWheel = TimelineStrip.ResolveWheelScrollDeltas(-240, Keys.Shift, ref wheelRemainder);
        var shiftedControlWheel = TimelineStrip.ResolveWheelScrollDeltas(120, Keys.Shift | Keys.Control, ref wheelRemainder);
        if (verticalWheel != (1, 0)
            || horizontalWheel != (0, 6)
            || shiftedControlWheel != (0, -3)
            || TimelineStrip.ResolveWheelScrollDeltas(0, Keys.Shift, ref wheelRemainder) != (0, 0))
        {
            throw new InvalidOperationException(
                "Timeline wheel input did not scroll one layer per notch vertically or route Shift to frame scrolling.");
        }
        if (TimelineStrip.ResolveWheelScrollDeltas(-60, Keys.None, ref wheelRemainder) != (0, 0)
            || TimelineStrip.ResolveWheelScrollDeltas(-60, Keys.None, ref wheelRemainder) != (1, 0)
            || TimelineStrip.ResolveWheelScrollDeltas(60, Keys.None, ref wheelRemainder) != (0, 0)
            || TimelineStrip.ResolveWheelScrollDeltas(-60, Keys.None, ref wheelRemainder) != (0, 0)
            || wheelRemainder != 0)
        {
            throw new InvalidOperationException("Timeline wheel input did not accumulate or cancel partial notches.");
        }

        if (!TimelineStrip.ShouldMoveLayerOutOfMaskOnDrag(true, TimelineLayerDropPlacement.Before)
            || !TimelineStrip.ShouldMoveLayerOutOfMaskOnDrag(true, TimelineLayerDropPlacement.Inside)
            || TimelineStrip.ShouldMoveLayerOutOfMaskOnDrag(true, TimelineLayerDropPlacement.Mask)
            || TimelineStrip.ShouldMoveLayerOutOfMaskOnDrag(false, TimelineLayerDropPlacement.After))
        {
            throw new InvalidOperationException(
                "Timeline layer drag did not preserve mask membership at mask targets and detach content at ordinary drop targets.");
        }

        var maskDragScene = new VectorScene();
        maskDragScene.CreateEmpty(layers: 2);
        var maskDragLayer = maskDragScene.AddMaskLayer("Drag mask");
        var maskDragContent = maskDragScene.GetMaskContentLayerIndex(maskDragLayer);
        using (var maskDragTimeline = new TimelineStrip(maskDragScene))
        {
            var maskTrackIndex = maskDragScene.Timeline.Tracks
                .Select((track, index) => (track, index))
                .First(item => string.Equals(
                    item.track.TargetId,
                    maskDragScene.LayerIds[maskDragLayer],
                    StringComparison.Ordinal))
                .index;
            var contentTrackIndex = maskDragScene.Timeline.Tracks
                .Select((track, index) => (track, index))
                .First(item => string.Equals(
                    item.track.TargetId,
                    maskDragScene.LayerIds[maskDragContent],
                    StringComparison.Ordinal))
                .index;
            var maskTrackId = maskDragScene.Timeline.Tracks[maskTrackIndex].Id;
            var contentTrackId = maskDragScene.Timeline.Tracks[contentTrackIndex].Id;
            var contentSourceGroup = maskDragTimeline.ResolveLayerMoveTrackIds(contentTrackIndex);
            var contentTargetGroup = maskDragTimeline.ResolveLayerMoveTrackIds(
                contentTrackIndex,
                includeOwningMask: true);
            var maskSourceGroup = maskDragTimeline.ResolveLayerMoveTrackIds(maskTrackIndex);
            AssertTimeline(
                contentSourceGroup.SetEquals([contentTrackId])
                && contentTargetGroup.SetEquals([maskTrackId, contentTrackId])
                && maskSourceGroup.SetEquals([maskTrackId, contentTrackId]),
                "Timeline mask drag grouping did not distinguish a movable content source from a complete target group.");
        }

        RunFixedStepBatchRegression();
        RunPlaybackSchedulerCoalescingRegression();
        RunPlaybackFrameHandoffRegression();
        RunScenePlaybackLoopRegression();
        RunTimelinePaintClippingRegression();
        RunTimelinePlayheadStripRegression();
        RunTimelineNativeResizeRegression();
        RunTimelineBottomEdgeRegression();
        RunDenseTimelinePlaybackUiRegression();
        RunTimelineEditingHighlightRegression();
        RunNewLayerFrameSelectionRegression();
        RunTimelineFolderLayerHeaderButtonRegression();
        RunTimelineFolderDisclosureDoubleClickRegression();
        RunTimelineExposureRegression();
        RunTimelineTweenRegression();
        RunShortcutProfileExpansionRegression();
        RunTimelineShortcutAdvanceRegression();
        RunTimelineTailKeyframeInsertionRegression();
        RunTimelineUndoPlayheadRegression();
        RunSceneShotTimelineUndoRegression();
        RunSceneShotClipboardRegression();
        RunSymbolDeletionHistoryRegression();
        RunTimelineFrameSelectionContentRegression();
        RunTimelineFrameSelectionDragFeedbackRegression();
        RunTimelineFrameCommandRegression();
        RunTimelineFrameTransformMappingRegression();
        RunTimelineFrameTransformCommandRegression();
        RunTimelineTrackSynchronizationRegression();
        RunTimelineSnapshotRegression();
        RunTimelineTabGroupRegression();
        RunTimelineTabGroupOrderRegression();
        RunSceneShotRegression();
        RunSceneShotTimelineRegression();
        RunV2DPlayerRegression();
        RunShotFramingGizmoRegression();
        RunShotCameraKindRegression();
        RunWorkspaceZoomReadoutRegression();
        RunShotDirectorWorkspaceRegression();
        RunVectorSceneTimelineSnapshotRegression();
        RunVectorSceneSnapshotMemoryEstimateRegression();
        RunEditableTextObjectRegression();
        RunDrawingObjectSvgExportRegression();
        RunSymbolPackageRegression();
        RunVectorSceneCelOwnershipRegression();
        RunRandomFractureTimelineRegression();
        RunIndependent("timeline-layers",
            RunAutoKeyframeMaterializationRegression,
            RunTimelineLayerWorkflowRegression,
            RunTimelineLayerRemovalRegression);
        RunTimelineKeyframePerformanceRegression();
        RunTimelineHeldInsertFrameShortcutRegression();
        RunIndependent("project-model",
            RunVectorSceneKeyframeBoundaryRegression,
            RunProjectDocumentStructureRegression,
            RunSnapPointModelRegression,
            RunProjectAssetFolderRegression);
        RunAssetTagRegression();
        RunAssetLibraryCategoryRegression();
        RunImageDropRegression();
        RunClipboardImagePasteRegression();
        RunIndependent("scene-timeline",
            RunSceneMaskTimelineRegression,
            RunSceneInstanceTimelineRegression,
            RunSceneOnionSkinRegression);
        RunSceneOnionSkinRangeHandleRegression();
        RunLayeredInstanceIndexRegression();
        RunSceneCompositionRegression();
        RunScenePerformanceRegression();
        RunIndependent("scene-optics",
            RunSceneOpticsModelRegression,
            RunSceneOpticsPersistenceRegression);
        RunEditorRestartSnapshotRegression();
        RunProjectTabSessionRegression();
        RunProjectVaultPersistenceRegression();
        RunPackageSaveFailureRecoveryRegression();
        RunFolderSaveAsFailureRecoveryRegression();
        VerifyProjectCompressionRegression();
        Console.WriteLine("timeline_regression=ok");
    }

    private static void RunTimelineTabGroupRegression()
    {
        var project = VectorProject.CreateEmpty();
        var drawing = project.DrawingObjects[0];
        var scene = drawing.Scene;
        scene.CreateEmpty(2, 16);
        scene.AddObject(0, PointF.Empty, new SizeF(120, 80), 0, 0, Color.Coral, 20, ShapeKind.Rectangle);
        scene.AddObject(1, new PointF(200, 0), new SizeF(120, 80), 0, 0, Color.Teal, 20, ShapeKind.Rectangle);
        var firstTerrain = scene.AddCollisionTerrainLayer();
        var secondTerrain = scene.AddCollisionTerrainLayer();
        AssertTimeline(firstTerrain >= 0 && secondTerrain != firstTerrain,
            "Adding collision terrain reused an existing layer.");
        scene.RenameLayer(secondTerrain, "Moving platform");
        AssertTimeline(scene.IsCollisionTerrainLayer(secondTerrain)
            && scene.GetCollisionTerrainLayers().Length == 2,
            "Renaming a terrain layer lost its collision identity.");

        var timeline = scene.Timeline;
        var track = timeline.FindTrackByTargetId(scene.LayerIds[1])!;
        var group = timeline.CreateTabGroup("Character details and secondary animation");
        AssertTimeline(timeline.SetTrackTabGroup(track.Id, group), "A track could not join its tab group.");
        var before = scene.CreateSnapshot();
        var exposure = timeline.EvaluateExposure(track.Id, 8);
        var geometryRevision = scene.GeometryRevision;
        var contentRevision = scene.ActiveContentRevision;
        var modelChanged = 0;
        timeline.Changed += (_, _) => modelChanged++;
        var groupColor = Color.Crimson.ToArgb();
        var terrainColor = Color.SeaGreen.ToArgb();
        AssertTimeline(timeline.SetTabGroupColor(group, groupColor)
            && timeline.SetTabGroupColor(AnimationTimeline.TerrainTabGroupId, terrainColor)
            && !timeline.SetTabGroupColor(group, groupColor)
            && !timeline.SetTabGroupColor(AnimationTimeline.AllTabGroupId, groupColor)
            && !timeline.SetTabGroupColor("missing-group", groupColor),
            "Tab group color editing failed to preserve valid groups or reject unchanged colors.");
        using (var strip = new TimelineStrip(drawing) { Size = new Size(760, 240) })
        {
            var getRows = RequireMethod(typeof(TimelineStrip), "VisibleTrackIndices", Type.EmptyTypes);
            string[] Rows() => ((IEnumerable<int>)getRows.Invoke(strip, null)!)
                .Select(index => timeline.Tracks[index].TargetId).ToArray();

            timeline.SetActiveTabGroup(group);
            AssertTimeline(Rows().SequenceEqual([track.TargetId]), "Tab group filtering displayed unrelated drawing layers.");
            strip.SelectSingleLayerTarget(track.TargetId);
            strip.SelectSingleFrame(track.Id, 3);
            timeline.SetActiveTabGroup(AnimationTimeline.TerrainTabGroupId);
            AssertTimeline(Rows().ToHashSet(StringComparer.Ordinal).SetEquals(
                    [scene.LayerIds[firstTerrain], scene.LayerIds[secondTerrain]])
                && strip.SelectedFrameCells.All(cell => cell.TrackId != track.Id)
                && !strip.SelectedLayerTargetIds.Contains(track.TargetId),
                "Terrain tab filtering retained ordinary layers or hidden frame selections.");
            timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
            AssertTimeline(Rows().Length == scene.LayerCount, "All layers tab did not restore the full timeline list.");
            var getItemColor = RequireMethod(typeof(TimelineStrip), "GetLayerItemColor", [typeof(int)]);
            Color ItemColor(string targetId) => (Color)getItemColor.Invoke(strip, [timeline.Tracks.ToList().FindIndex(item => item.TargetId == targetId)])!;
            AssertTimeline(ItemColor(track.TargetId).ToArgb() == groupColor
                && ItemColor(scene.LayerIds[firstTerrain]).ToArgb() == terrainColor
                && ItemColor(scene.LayerIds[secondTerrain]).ToArgb() == terrainColor,
                "All view did not use consistent custom group colours.");
            timeline.SetActiveTabGroup(AnimationTimeline.TerrainTabGroupId);
            AssertTimeline(ItemColor(scene.LayerIds[firstTerrain]) == scene.GetLayerColor(firstTerrain)
                && ItemColor(scene.LayerIds[secondTerrain]) == scene.GetLayerColor(secondTerrain),
                "Individual group view replaced original layer colours.");
            timeline.SetActiveTabGroup(AnimationTimeline.DefaultTabGroupId);
            AssertTimeline(ItemColor(scene.LayerIds[0]) == scene.GetLayerColor(0), "Layers view changed the layer colour presentation.");
            timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
            timeline.SetTabGroupColor(AnimationTimeline.TerrainTabGroupId, null);
            var fallback = ItemColor(scene.LayerIds[firstTerrain]);
            AssertTimeline(ItemColor(scene.LayerIds[secondTerrain]) == fallback, "Group fallback differed between member layers.");
            timeline.SetTabGroupColor(AnimationTimeline.TerrainTabGroupId, terrainColor);

        }
        AssertTimeline(modelChanged == 0
            && scene.GeometryRevision == geometryRevision && scene.ActiveContentRevision == contentRevision
            && scene.LayerVisible.SequenceEqual(before.LayerVisible)
            && scene.LayerOpacity.SequenceEqual(before.LayerOpacity)
            && scene.ObjectOrder.Take(scene.ObjectCount).SequenceEqual(before.ObjectOrder.Take(before.ObjectCount))
            && timeline.EvaluateExposure(track.Id, 8) == exposure,
            "Switching timeline tab groups changed render data, exposure, or model revisions.");

        timeline.SetActiveTabGroup(group);
        var snapshot = timeline.CreateSnapshot();
        AssertTimeline(timeline.SetTabGroupColor(group, null)
            && timeline.TabGroups.Single(item => item.Id == group).ColorArgb is null,
            "Resetting a tab group color did not restore its theme default.");
        AssertTimeline(timeline.RenameTabGroup(group, "Characters") && timeline.RemoveTabGroup(group)
            && timeline.FindTrack(track.Id)!.TabGroupId == AnimationTimeline.DefaultTabGroupId,
            "Deleting a tab group did not return its layers to the default group.");
        timeline.RestoreSnapshot(snapshot);
        AssertTimeline(timeline.TabGroups.Any(item => item.Id == group && item.ColorArgb == groupColor)
            && timeline.TabGroups.Single(item => item.Id == AnimationTimeline.TerrainTabGroupId).ColorArgb == terrainColor
            && timeline.ActiveTabGroupId == group && timeline.FindTrack(track.Id)!.TabGroupId == group,
            "Timeline snapshots lost group names, active tab, or membership.");
        var temporaryRoot = CreateTemporaryDirectory("timeline-tab-groups");
        try
        {
            var path = Path.Combine(temporaryRoot, "Groups.v2dProject");
            ProjectVaultStore.Save(project, path);
            var loaded = ProjectVaultStore.Load(path).DrawingObjects[0].Scene;
            AssertTimeline(loaded.Timeline.ActiveTabGroupId == group
                && loaded.Timeline.TabGroups.Any(item => item.Id == group && item.ColorArgb == groupColor)
                && loaded.Timeline.TabGroups.Single(item => item.Id == AnimationTimeline.TerrainTabGroupId).ColorArgb == terrainColor
                && loaded.Timeline.FindTrackByTargetId(track.TargetId)?.TabGroupId == group
                && loaded.GetCollisionTerrainLayers().Length == 2,
                "Project Save/Open lost tab groups or renamed terrain layers.");
        }
        finally { DeleteTemporaryDirectory(temporaryRoot); }

        var legacy = new AnimationTimeline();
        legacy.RestoreSnapshot(new AnimationTimelineSnapshot
        {
            Tracks = [new AnimationTimelineTrackSnapshot
            {
                Id = "legacy-track", TargetId = "legacy-layer", Duration = 8,
                Keyframes = [new TimelineKeyframe(0, TimelineKeyframeKind.Populated)]
            }]
        });
        AssertTimeline(legacy.Tracks[0].TabGroupId == AnimationTimeline.DefaultTabGroupId,
            "Legacy timelines without tab metadata did not use the default group.");
        var oldGroupJson = "{\"Tracks\":[],\"TabGroups\":[{\"Id\":\"old-group\",\"Name\":\"Old group\"}]}";
        legacy.RestoreSnapshot(System.Text.Json.JsonSerializer.Deserialize<AnimationTimelineSnapshot>(oldGroupJson)!);
        AssertTimeline(legacy.TabGroups.All(item => item.ColorArgb is null),
            "Legacy tab groups without color metadata did not retain theme defaults.");

        using var form = new MainForm();
        var editorTimeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        RequireMethod(typeof(MainForm), "BeginTimelineTabGroupEdit", Type.EmptyTypes).Invoke(form, null);
        var createdGroup = editorTimeline.Context.Timeline.CreateTabGroup("Undo group");
        RequireMethod(typeof(MainForm), "CompleteTimelineTabGroupEdit", Type.EmptyTypes).Invoke(form, null);
        AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit", Type.EmptyTypes).Invoke(form, null) is true
            && editorTimeline.Context.Timeline.TabGroups.All(item => item.Id != createdGroup),
            "Timeline group editing did not create one reversible editor command.");
        RequireMethod(typeof(MainForm), "BeginTimelineTabGroupEdit", Type.EmptyTypes).Invoke(form, null);
        editorTimeline.Context.Timeline.SetTabGroupColor(AnimationTimeline.DefaultTabGroupId, groupColor);
        RequireMethod(typeof(MainForm), "CompleteTimelineTabGroupEdit", Type.EmptyTypes).Invoke(form, null);
        AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit", Type.EmptyTypes).Invoke(form, null) is true
            && editorTimeline.Context.Timeline.TabGroups.Single(item => item.Id == AnimationTimeline.DefaultTabGroupId).ColorArgb is null,
            "Tab group color editing did not undo independently of group creation.");
        Console.WriteLine("timeline_tab_groups=ok");
    }

    private static void RunTimelineTabGroupOrderRegression()
    {
        var project = VectorProject.CreateEmpty();
        var drawing = project.DrawingObjects[0];
        var scene = drawing.Scene;
        scene.CreateEmpty(4, 8);
        var originalIds = scene.LayerIds.ToArray();
        for (var layer = 0; layer < 4; layer++)
            scene.AddObject(layer, PointF.Empty, new SizeF(60, 60), 0, 0, Color.Coral, 10, ShapeKind.Rectangle);
        var timeline = scene.Timeline;
        var low = timeline.CreateTabGroup("Background");
        var high = timeline.CreateTabGroup("Foreground");
        var stableTrack = timeline.FindTrackByTargetId(originalIds[2])!;
        timeline.InsertKeyframe(stableTrack.Id, 4);
        timeline.SetTrackTabGroup(timeline.Tracks[0].Id, low);
        timeline.SetTrackTabGroup(timeline.Tracks[1].Id, high);
        timeline.SetTrackTabGroup(timeline.Tracks[2].Id, low);
        timeline.SetTrackTabGroup(timeline.Tracks[3].Id, high);
        var order = new[] { AnimationTimeline.DefaultTabGroupId, AnimationTimeline.TerrainTabGroupId, low, high };
        AssertTimeline(!timeline.SetTabGroupOrder([low, low, high, "missing"])
            && timeline.SetTabGroupOrder(order) && !timeline.SetTabGroupOrder(order),
            "Group order did not validate a full ID permutation or reject a no-op.");
        var expected = new[] { originalIds[1], originalIds[3], originalIds[0], originalIds[2] };
        AssertTimeline(scene.LayerIds.SequenceEqual(expected)
            && timeline.FindTrack(stableTrack.Id)?.Keyframes.Any(key => key.Frame == 4) == true,
            "Group sorting lost stable tracks, keys, or within-group layer order.");
        using (var strip = new TimelineStrip(drawing) { Size = new Size(800, 280) })
        {
            timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
            var rows = (IEnumerable<int>)RequireMethod(typeof(TimelineStrip), "VisibleTrackIndices", Type.EmptyTypes).Invoke(strip, null)!;
            AssertTimeline(rows.Select(index => timeline.Tracks[index].TargetId).SequenceEqual(expected),
                "All view did not match the group stacking order.");
            using var dialog = new TimelineTabGroupOrderDialog(timeline, scene.LayerIds.Select((id, index) => (id, index))
                .ToDictionary(item => item.id, item => scene.LayerNames[item.index]));
            AssertTimeline(dialog.OrderedIds.SequenceEqual(order), "The order dialog did not use model order.");
            RequireField(typeof(TimelineTabGroupOrderDialog), "_selectedId").SetValue(dialog, high);
            RequireMethod(typeof(TimelineTabGroupOrderDialog), "MoveSelected", [typeof(int)]).Invoke(dialog, [-1]);
            AssertTimeline(dialog.OrderedIds.SequenceEqual([AnimationTimeline.DefaultTabGroupId, AnimationTimeline.TerrainTabGroupId, high, low])
                && timeline.TabGroups.Select(group => group.Id).SequenceEqual(order),
                "Dialog movement mutated the live timeline before confirmation.");
        }
        var renderOrder = new SceneRenderOrderBuffer();
        renderOrder.Collect(scene, new RectangleF(-100, -100, 200, 200), 0);
        var drawn = new List<string>();
        renderOrder.Draw(scene, int.MaxValue, index => drawn.Add(scene.LayerIds[scene.ObjectLayer[index]]), _ => { });
        AssertTimeline(drawn.SequenceEqual(expected.Reverse()), "Stage paint order did not place larger group ordinals on top.");
        var snapshot = scene.CreateSnapshot();
        timeline.SetTabGroupOrder(order.Reverse().ToArray());
        scene.RestoreSnapshot(snapshot);
        AssertTimeline(scene.LayerIds.SequenceEqual(expected) && timeline.TabGroups.Select(group => group.Id).SequenceEqual(order),
            "Group snapshot restore lost built-in order or layer stacking.");
        var root = CreateTemporaryDirectory("timeline-group-order");
        try
        {
            var path = Path.Combine(root, "Ordered.v2dProject");
            ProjectVaultStore.Save(project, path);
            var loaded = ProjectVaultStore.Load(path).DrawingObjects[0].Scene;
            AssertTimeline(loaded.Timeline.TabGroupOrderingEnabled && loaded.LayerIds.SequenceEqual(expected)
                && loaded.Timeline.TabGroups.Select(group => group.Id).SequenceEqual(order),
                "Save/Open lost group order or stage layer order.");
        }
        finally { DeleteTemporaryDirectory(root); }
        timeline.SetActiveTabGroup(low);
        var added = scene.AddLayer("New background layer");
        AssertTimeline(timeline.FindTrackByTargetId(scene.LayerIds[added])?.TabGroupId == low
            && scene.LayerIds.Take(2).SequenceEqual(expected.Take(2)), "New layers escaped their group ordering.");
        var folder = scene.AddFolderLayer("Background folder");
        var folderId = scene.LayerIds[folder];
        var folderTrack = timeline.FindTrackByTargetId(folderId)!;
        timeline.SetTrackTabGroup(folderTrack.Id, high);
        AssertTimeline(scene.LayerParentIds.Count(id => id == folderId) == 1
            && timeline.Tracks.Where(track => scene.LayerParentIds[Array.IndexOf(scene.LayerIds, track.TargetId)] == folderId)
                .All(track => track.TabGroupId == high), "A folder was split across groups.");
        var mask = scene.AddMaskLayer("Linked mask");
        var maskId = scene.LayerIds[mask];
        var maskTrack = timeline.FindTrackByTargetId(maskId)!;
        timeline.SetTrackTabGroup(maskTrack.Id, low);
        AssertTimeline(scene.LayerMaskIds.Any(id => id == maskId), "Group sorting lost a mask link.");

        var composition = project.Scenes[0];
        var firstSceneId = composition.Layers[0].Id;
        var secondSceneLayer = composition.AddLayer(project, "Upper scene layer");
        var sceneTimeline = composition.Timeline;
        var sceneHigh = sceneTimeline.CreateTabGroup("Scene foreground");
        sceneTimeline.SetTrackTabGroup(sceneTimeline.FindTrackByTargetId(secondSceneLayer.Id)!.Id, sceneHigh);
        AssertTimeline(sceneTimeline.SetTabGroupOrder([
            AnimationTimeline.DefaultTabGroupId, AnimationTimeline.TerrainTabGroupId,
            AnimationTimeline.ShotTabGroupId, sceneHigh]),
            "Scene group sorting rejected a full group permutation including Shots.");
        AssertTimeline(composition.Layers.Select(layer => layer.Id).SequenceEqual([secondSceneLayer.Id, firstSceneId]),
            "Scene Building group sorting did not reorder scene layers.");
        AssertTimeline(project.TryAddSceneInstance(composition.Id, drawing.Id, PointF.Empty, 0, firstSceneId, out var lowerInstance)
            && lowerInstance is not null, "Could not create the lower group composition fixture.");
        AssertTimeline(project.TryAddSceneInstance(composition.Id, drawing.Id, PointF.Empty, 0, secondSceneLayer.Id, out var upperInstance)
            && upperInstance is not null, "Could not create the upper group composition fixture.");
        var flattened = new VectorScene();
        var owners = SceneCompositionBuilder.Build(flattened, composition, project.DrawingObjects, 0);
        var flattenedOrder = new SceneRenderOrderBuffer();
        flattenedOrder.Collect(flattened, new RectangleF(-100, -100, 200, 200), 0);
        var instancePaintOrder = new List<string>();
        flattenedOrder.Draw(flattened, int.MaxValue, index => instancePaintOrder.Add(owners.ObjectOwners[index].RootInstanceId), _ => { });
        AssertTimeline(instancePaintOrder.Count > 0 && instancePaintOrder[^1] == upperInstance!.Id
            && instancePaintOrder[0] == lowerInstance!.Id, "Scene group stacking lost composition paint order or owner provenance.");
        var restarted = VectorProject.RestoreRestartSnapshot(project.CreateRestartSnapshot());
        AssertTimeline(restarted.Scenes[0].Timeline.TabGroupOrderingEnabled
            && restarted.Scenes[0].Layers.Select(layer => layer.Id).SequenceEqual(composition.Layers.Select(layer => layer.Id)),
            "Restart restore lost Scene Building group ordering.");
        composition.AddMaskLayer(project, secondSceneLayer.Id);
        var sceneMask = composition.Layers.First(layer => layer.Kind == SceneLayerKind.Mask);
        sceneTimeline.SetTrackTabGroup(sceneTimeline.FindTrackByTargetId(secondSceneLayer.Id)!.Id, sceneHigh);
        AssertTimeline(sceneTimeline.FindTrackByTargetId(sceneMask.Id)?.TabGroupId == sceneHigh,
            "Scene mask/content assignment did not move together.");

        var limit = new AnimationTimeline();
        for (var index = 0; index < 32; index++) AssertTimeline(limit.CreateTabGroup($"Group {index}").Length > 0, "A permitted group was rejected.");
        AssertTimeline(!limit.CanCreateTabGroup && limit.CreateTabGroup("Overflow").Length == 0 && limit.TabGroups.Count == 34,
            "The 32 custom-group limit was not enforced.");
        limit.RemoveTabGroup(limit.TabGroups[^1].Id);
        AssertTimeline(limit.CanCreateTabGroup && limit.CreateTabGroup("Replacement").Length > 0, "Deleting a group did not release capacity.");

        using var form = new MainForm();
        var editor = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        var editorGroups = editor.Context.Timeline.TabGroups.Select(group => group.Id).ToArray();
        RequireMethod(typeof(MainForm), "BeginTimelineTabGroupEdit", Type.EmptyTypes).Invoke(form, null);
        editor.Context.Timeline.SetTabGroupOrder(editorGroups.Reverse().ToArray());
        RequireMethod(typeof(MainForm), "CompleteTimelineTabGroupEdit", Type.EmptyTypes).Invoke(form, null);
        AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit", Type.EmptyTypes).Invoke(form, null) is true
            && !editor.Context.Timeline.TabGroupOrderingEnabled
            && editor.Context.Timeline.TabGroups.Select(group => group.Id).SequenceEqual(editorGroups),
            "Group ordering did not undo as one editor command.");
        var formProject = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var editorScene = formProject.Scenes[0];
        editorScene.AddLayer(formProject, "Undo second layer");
        var sceneLayerIds = editorScene.Layers.Select(layer => layer.Id).ToArray();
        editor.BindContext(editorScene);
        var editorGroup = editorScene.Timeline.CreateTabGroup("Undo scene order");
        editorScene.Timeline.SetTrackTabGroup(editorScene.Timeline.Tracks[0].Id, editorGroup);
        RequireMethod(typeof(MainForm), "BeginTimelineTabGroupEdit", Type.EmptyTypes).Invoke(form, null);
        editorScene.Timeline.SetTabGroupOrder(editorScene.Timeline.TabGroups.Select(group => group.Id).ToArray());
        RequireMethod(typeof(MainForm), "CompleteTimelineTabGroupEdit", Type.EmptyTypes).Invoke(form, null);
        AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit", Type.EmptyTypes).Invoke(form, null) is true
            && !editorScene.Timeline.TabGroupOrderingEnabled
            && editorScene.Layers.Select(layer => layer.Id).SequenceEqual(sceneLayerIds),
            "Scene group ordering did not restore the scene layer snapshot on undo.");
        RunTimelineTabGroupTransferConfirmationRegression();
        RunTimelineTabGroupBarDragRegression();
        Console.WriteLine("timeline_tab_group_order=ok");
    }

    private static void RunTimelineTabGroupTransferConfirmationRegression()
    {
        using var form = new MainForm();
        var strip = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var drawing = project.DrawingObjects[0];
        drawing.Scene.CreateEmpty(3, 8);
        strip.BindContext(drawing);
        var timeline = drawing.Scene.Timeline;
        var group = timeline.CreateTabGroup("Transfer destination");
        var source = timeline.Tracks[0];
        var target = timeline.Tracks[1];
        timeline.SetTrackTabGroup(target.Id, group);
        timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
        var move = RequireMethod(typeof(MainForm), "MoveTimelineLayer", [typeof(string), typeof(string), typeof(TimelineLayerDropPlacement), typeof(bool)]);
        void Move() => move.Invoke(form, [source.Id, target.Id, TimelineLayerDropPlacement.Before, false]);
        var dialogCount = 0;
        void WithDialog(DialogResult result, Action command, bool escape = false)
        {
            Exception? failure = null;
            using var timer = new System.Windows.Forms.Timer { Interval = 20 };
            var ticks = 0;
            timer.Tick += (_, _) =>
            {
                var dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(candidate => candidate is ModernMessageDialog);
                if (dialog is null)
                {
                    if (++ticks < 100) return;
                    timer.Stop();
                    failure = new InvalidOperationException("Expected cross-group confirmation never appeared.");
                    return;
                }
                timer.Stop();
                dialogCount++;
                if (escape)
                {
                    if (dialog.CancelButton is Button cancel) cancel.PerformClick();
                    else { failure = new InvalidOperationException("Confirmation has no cancel action."); dialog.DialogResult = DialogResult.Cancel; }
                }
                else
                {
                    IEnumerable<Control> Children(Control root) => root.Controls.Cast<Control>()
                        .SelectMany(child => new[] { child }.Concat(Children(child)));
                    var actionText = UiLocalization.T(result == DialogResult.OK ? "OK" : "Cancel");
                    var action = Children(dialog).OfType<Button>().SingleOrDefault(button => button.Text == actionText);
                    if (action is null) { failure = new InvalidOperationException("Confirmation action missing."); dialog.DialogResult = DialogResult.Cancel; }
                    else action.PerformClick();
                }
            };
            timer.Start();
            command();
            timer.Stop();
            if (failure is not null) throw failure;
        }
        var order = drawing.Scene.LayerIds.ToArray();
        WithDialog(DialogResult.Cancel, Move);
        AssertTimeline(dialogCount == 1 && source.TabGroupId == AnimationTimeline.DefaultTabGroupId
            && drawing.Scene.LayerIds.SequenceEqual(order) && !timeline.TabGroupOrderingEnabled,
            "Cancel modified an unsorted project's group or stack.");
        WithDialog(DialogResult.Cancel, Move, escape: true);
        AssertTimeline(dialogCount == 2 && source.TabGroupId == AnimationTimeline.DefaultTabGroupId
            && drawing.Scene.LayerIds.SequenceEqual(order), "Escape/default cancel accepted a group transfer.");
        WithDialog(DialogResult.OK, Move);
        AssertTimeline(dialogCount == 3 && source.TabGroupId == group,
            "Confirming an adjacent no-op layer placement failed to transfer its group.");
        AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit", Type.EmptyTypes).Invoke(form, null) is true
            && timeline.FindTrack(source.Id)!.TabGroupId == AnimationTimeline.DefaultTabGroupId
            && drawing.Scene.LayerIds.SequenceEqual(order), "Group transfer did not undo as one command.");
        strip.SelectSingleLayerTarget(source.TargetId);
        var menuMove = RequireMethod(typeof(TimelineStrip), "MoveSelectedTracksToTabGroup", [typeof(string)]);
        WithDialog(DialogResult.Cancel, () => menuMove.Invoke(strip, [group]));
        AssertTimeline(timeline.FindTrack(source.Id)!.TabGroupId == AnimationTimeline.DefaultTabGroupId,
            "Cancelling the context-menu group transfer changed membership.");
        WithDialog(DialogResult.OK, () => menuMove.Invoke(strip, [group]));
        AssertTimeline(timeline.FindTrack(source.Id)!.TabGroupId == group, "Context-menu confirmation did not transfer membership.");
        var previousDialogCount = dialogCount;
        menuMove.Invoke(strip, [group]);
        AssertTimeline(dialogCount == previousDialogCount, "A same-group move prompted.");
        Console.WriteLine("timeline_tab_group_transfer_confirmation=ok");
    }

    private static void RunTimelineTabGroupBarDragRegression()
    {
        var drawing = VectorProject.CreateEmpty().DrawingObjects[0];
        var scene = drawing.Scene;
        scene.CreateEmpty(2, 8);
        var ids = scene.LayerIds.ToArray();
        var timeline = scene.Timeline;
        var first = timeline.CreateTabGroup("First");
        var second = timeline.CreateTabGroup("Second");
        timeline.SetTrackTabGroup(timeline.Tracks[0].Id, first);
        timeline.SetTrackTabGroup(timeline.Tracks[1].Id, second);
        var original = timeline.TabGroups.Select(group => group.Id).ToArray();
        timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
        using var host = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000), ClientSize = new Size(800, 280) };
        using var strip = new TimelineStrip(drawing) { Dock = DockStyle.Fill };
        host.Controls.Add(strip);
        host.Show();
        Application.DoEvents();
        var starts = 0;
        var completes = 0;
        strip.TabGroupEditStarting += (_, _) => starts++;
        strip.TabGroupEditCompleted += (_, _) => completes++;
        var initialLayout = RequireMethod(typeof(TimelineStrip), "BuildTabGroupLayout", Type.EmptyTypes).Invoke(strip, null)!;
        var initialTabs = (System.Collections.IEnumerable)initialLayout.GetType().GetProperty("VisibleTabs")!.GetValue(initialLayout)!;
        var lastTabRight = initialTabs.Cast<object>().Max(tab => ((Rectangle)tab.GetType().GetProperty("Bounds")!.GetValue(tab)!).Right);
        var addButton = (Control)RequireField(typeof(TimelineStrip), "_tabGroupAddButton").GetValue(strip)!;
        var settingsButton = (SvgIconButton)RequireField(typeof(TimelineStrip), "_tabGroupOrderButton").GetValue(strip)!;
        var expectedAddBounds = (Rectangle)initialLayout.GetType().GetProperty("AddBounds")!.GetValue(initialLayout)!;
        AssertTimeline(addButton.Bounds == expectedAddBounds && addButton.Left > lastTabRight
            && settingsButton.Right <= strip.Width && settingsButton.Left > addButton.Right
            && addButton.Top == settingsButton.Top && addButton.Bottom == settingsButton.Bottom,
            "Group add/settings controls overlapped tabs or lost their shared right-edge alignment.");
        Rectangle Bounds(string id)
        {
            var snapshot = RequireMethod(typeof(TimelineStrip), "BuildTabGroupLayout", Type.EmptyTypes).Invoke(strip, null)!;
            var tabs = (System.Collections.IEnumerable)snapshot.GetType().GetProperty("VisibleTabs")!.GetValue(snapshot)!;
            foreach (var tab in tabs)
                if ((string)tab!.GetType().GetProperty("Id")!.GetValue(tab)! == id)
                {
                    if (id == first || id == second)
                        AssertTimeline((string)tab.GetType().GetProperty("Name")!.GetValue(tab)! == (id == first ? "First" : "Second"),
                            "Group tabs displayed an ordinal instead of the group name.");
                    return (Rectangle)tab.GetType().GetProperty("Bounds")!.GetValue(tab)!;
                }
            throw new InvalidOperationException($"Expected visible group {id}.");
        }
        Point Center(string id) { var b = Bounds(id); return new Point(b.Left + b.Width / 2, b.Top + b.Height / 2); }
        void Mouse(string name, Point point) => RequireMethod(typeof(TimelineStrip), name, [typeof(MouseEventArgs)])
            .Invoke(strip, [new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)]);
        void Begin(string id, Point target) { Mouse("OnMouseDown", Center(id)); Mouse("OnMouseMove", target); }
        var target = new Point(Bounds(second).Right - 1, Center(second).Y);
        Begin(first, target);
        AssertTimeline(timeline.TabGroups.Select(group => group.Id).SequenceEqual(original)
            && scene.LayerIds.SequenceEqual(ids), "Tab drag mutated stacking before release.");
        Mouse("OnMouseUp", target);
        AssertTimeline(timeline.TabGroups.Select(group => group.Id).SequenceEqual([original[0], original[1], second, first])
            && scene.LayerIds.SequenceEqual(ids) && starts == 1 && completes == 1
            && timeline.ActiveTabGroupId == AnimationTimeline.AllTabGroupId,
            "Dragging a timeline tab did not commit one command or preserve the All view.");
        target = new Point(Bounds(second).Left + 1, Center(second).Y);
        Begin(first, target);
        Mouse("OnMouseUp", target);
        AssertTimeline(timeline.TabGroups.Select(group => group.Id).SequenceEqual(original)
            && scene.LayerIds.SequenceEqual(ids.Reverse()), "Dragging left did not lower the group on the stage.");
        var committed = starts;
        Mouse("OnMouseMove", Center(first));
        AssertTimeline(((string)RequireField(typeof(TimelineStrip), "_tabGroupToolTipText").GetValue(strip)!).StartsWith("3 · First", StringComparison.Ordinal),
            "Group ordinal was missing from the hover tip.");
        Begin(first, new Point(Bounds(second).Right - 1, Center(second).Y));
        RequireMethod(typeof(TimelineStrip), "OnKeyDown", [typeof(KeyEventArgs)]).Invoke(strip, [new KeyEventArgs(Keys.Escape)]);
        Mouse("OnMouseUp", target);
        AssertTimeline(starts == committed && timeline.TabGroups.Select(group => group.Id).SequenceEqual(original),
            "Esc did not cancel the timeline tab drag.");
        Begin(first, new Point(Bounds(second).Right - 1, Center(second).Y));
        strip.Capture = false;
        AssertTimeline(starts == committed && RequireField(typeof(TimelineStrip), "_pressedTabGroupId").GetValue(strip) is null,
            "Lost capture left a pending tab drag.");
        Begin(first, new Point(Bounds(second).Right - 1, Center(second).Y));
        Mouse("OnMouseUp", new Point(100, 200));
        AssertTimeline(starts == committed && timeline.TabGroups.Select(group => group.Id).SequenceEqual(original),
            "Releasing outside the tab bar committed a reorder.");
        Mouse("OnMouseDown", Center(second));
        Mouse("OnMouseUp", Center(second));
        AssertTimeline(timeline.ActiveTabGroupId == second && starts == committed, "A tab click no longer selected the filter.");
        Mouse("OnMouseDown", Center(AnimationTimeline.AllTabGroupId));
        Mouse("OnMouseMove", Center(first));
        Mouse("OnMouseUp", Center(first));
        AssertTimeline(timeline.ActiveTabGroupId == AnimationTimeline.AllTabGroupId && starts == committed,
            "All participated in tab ordering.");
        for (var index = 2; index < 32; index++) timeline.CreateTabGroup($"Long group {index}");
        host.ClientSize = new Size(360, 280);
        strip.PerformLayout();
        var beforeOverflowDrag = timeline.TabGroups.Select(group => group.Id).ToArray();
        Begin(AnimationTimeline.DefaultTabGroupId, new Point(260, Center(AnimationTimeline.DefaultTabGroupId).Y));
        var scroll = RequireMethod(typeof(TimelineStrip), "ScrollTabGroupsDuringDrag", Type.EmptyTypes);
        for (var index = 0; index < 40; index++) scroll.Invoke(strip, null);
        Mouse("OnMouseUp", new Point(260, Center(AnimationTimeline.AllTabGroupId).Y));
        AssertTimeline(timeline.TabGroups[^1].Id == AnimationTimeline.DefaultTabGroupId && starts == committed + 1,
            "Tab edge scrolling did not allow moving a group beyond hidden tabs.");
        timeline.SetActiveTabGroup(AnimationTimeline.DefaultTabGroupId);
        var visibleLast = Center(AnimationTimeline.DefaultTabGroupId);
        Begin(AnimationTimeline.DefaultTabGroupId, new Point(Bounds(AnimationTimeline.AllTabGroupId).Right + 1, visibleLast.Y));
        for (var index = 0; index < 40; index++) scroll.Invoke(strip, null);
        Mouse("OnMouseUp", new Point(Bounds(AnimationTimeline.AllTabGroupId).Right + 1, visibleLast.Y));
        AssertTimeline(timeline.TabGroups.Select(group => group.Id).SequenceEqual(beforeOverflowDrag),
            "Tab edge scrolling did not restore the group to the left end.");
        Console.WriteLine("timeline_tab_group_bar_drag=ok");
    }

    private static void RunFixedStepBatchRegression()
    {
        var batcher = new FixedStepBatcher(300);
        var steps = 0;
        for (var tick = 0; tick < 625; tick++) steps += batcher.Consume(0.008);
        if (steps is < 1499 or > 1500)
        {
            throw new InvalidOperationException($"The batched fixed-step scheduler produced {steps} updates instead of approximately 1500.");
        }

        batcher.Reset();
        if (batcher.Consume(0.001) != 0) throw new InvalidOperationException("The fixed-step scheduler did not reset its remainder.");

        var isolatedRender = MainForm.CalculatePerformanceRateSample(1, 0, 1, playing: false);
        var activeRates = MainForm.CalculatePerformanceRateSample(60, 300, 1, playing: true);
        var repeatedPlaybackFrameRates = MainForm.CalculatePerformanceRateSample(120, 300, 1, playing: true);
        var pausedRates = MainForm.CalculatePerformanceRateSample(60, 300, 1, playing: false);
        if (!isolatedRender.HasRenderRate
            || Math.Abs(isolatedRender.RenderFps - 1) > 0.001
            || isolatedRender.HasUpdateRate
            || !activeRates.HasRenderRate
            || Math.Abs(activeRates.RenderFps - 60) > 0.001
            || !activeRates.HasUpdateRate
            || Math.Abs(activeRates.UpdatesPerSecond - 300) > 0.001
            || !repeatedPlaybackFrameRates.HasRenderRate
            || Math.Abs(repeatedPlaybackFrameRates.RenderFps - 120) > 0.001
            || !pausedRates.HasRenderRate
            || pausedRates.HasUpdateRate)
        {
            throw new InvalidOperationException("Render FPS and UPS telemetry did not preserve completed-presentation, active, isolated, and paused rate semantics.");
        }
    }

    private static void RunPlaybackSchedulerCoalescingRegression()
    {
        AssertTimeline(
            MainForm.PlaybackSchedulerIntervalMilliseconds == 8,
            "Playback scheduler cadence can starve WinForms paint and input messages.");

        var gate = new PlaybackUiTickGate();
        AssertTimeline(gate.TryReserve(), "Playback scheduler did not reserve its first UI tick.");
        var nestedReservationAccepted = true;
        gate.ExecuteReserved(() =>
        {
            nestedReservationAccepted = gate.TryReserve();
            AssertTimeline(
                gate.IsReserved && !nestedReservationAccepted,
                "Playback scheduler released its single-flight gate before the UI tick completed.");
        });
        AssertTimeline(
            !gate.IsReserved && gate.TryReserve(),
            "Playback scheduler did not release its UI tick after completion.");

        var releasedAfterFailure = false;
        try
        {
            gate.ExecuteReserved(() => throw new ApplicationException("playback tick probe"));
        }
        catch (ApplicationException)
        {
            releasedAfterFailure = !gate.IsReserved;
        }
        AssertTimeline(
            releasedAfterFailure && gate.TryReserve(),
            "Playback scheduler kept its UI tick reserved after a callback failure.");
        gate.CancelReservation();

        Console.WriteLine($"timeline_playback_scheduler_interval_ms={MainForm.PlaybackSchedulerIntervalMilliseconds}");
        Console.WriteLine("timeline_playback_tick_gate=ok");
    }

    private static void RunPlaybackFrameHandoffRegression()
    {
        var ready = new Dictionary<int, bool> { [5] = true, [7] = true };
        AssertTimeline(MainForm.LatestDuePlaybackFrame(ready, 4, 6, 4, 7, false) == 5
            && MainForm.LatestDuePlaybackFrame(ready, 4, 7, 4, 7, false) == 7,
            "Out-of-order preparation must select the latest due frame without presenting a future frame.");
        AssertTimeline(MainForm.LatestDuePlaybackFrame(ready, 6, 4, 4, 7, true) == 7,
            "A delayed loop start must still allow the last frame of the preceding cycle.");
        ready.Remove(7);
        AssertTimeline(MainForm.LatestDuePlaybackFrame(ready, 6, 4, 4, 7, true) == -1
            && MainForm.LatestDuePlaybackFrame(ready, 5, 4, 4, 5, true) == -1,
            "A loop miss must not consume an early frame or repeat the displayed frame.");
        ready.Add(4, true);
        AssertTimeline(MainForm.LatestDuePlaybackFrame(ready, 5, 4, 4, 5, true) == 4
            && MainForm.PlaybackFrameDistance(6, 4, 4, 7) == 2
            && MainForm.SceneLoopAdvance(2, 2) == 1
            && MainForm.SceneLoopAdvance(5, 4) == 5
            && MainForm.SceneLoopAdvance(1, 1) == 1,
            "Loop wrap did not advance to the prepared first frame.");

        var step = MainForm.PlaybackFrameStepSeconds(30m);
        var late = MainForm.RemainingPlaybackTime(0.002, step, 1);
        AssertTimeline(late >= step && Math.Abs(late - step - 0.002) < 1e-9
            && Math.Abs(MainForm.RemainingPlaybackTime(0.002, step, 0) - 0.002) < 1e-9
            && MainForm.RemainingPlaybackTime(0, step, 100) <= 0.1
            && MainForm.RemainingPlaybackTime(0, 1, 1) == 1,
            "A deferred frame must retry on the next tick with bounded catch-up, including at low FPS.");
        Console.WriteLine("timeline_playback_frame_handoff=ok");
    }

    private static void RunScenePlaybackLoopRegression()
    {
        using var form = new MainForm { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000), Size = new Size(1280, 900) };
        var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        var strip = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var settings = (PlaybackSettingsPanel)RequireField(typeof(MainForm), "_playbackSettings").GetValue(form)!;
        var simulate = RequireMethod(typeof(MainForm), "UpdateSimulation");
        form.Show();
        tabs.SelectedView = WorkspaceView.SceneEditor;
        Application.DoEvents();
        var timeline = strip.Context.Timeline;
        timeline.SetTrackDuration(timeline.Tracks[0].Id, 2);
        strip.RefreshTimeline();
        settings.Fps = 30m;
        settings.LoopPlayback = true;
        settings.SetFrameRange(0, 1);
        strip.CurrentFrame = 0;
        var painted = -1;
        strip.Paint += (_, _) => painted = strip.CurrentFrame;
        RequireMethod(typeof(MainForm), "TogglePlayback").Invoke(form, null);
        try
        {
            // Drive the real scene tick without pumping queued paints or
            // scheduler messages. Each wrap needs a new worker handoff.
            var preload = form.PlaybackCompositionPreloadActive;
            AssertTimeline(preload || form.PlaybackCompositionPreloadStatus == "disabled_by_environment",
                $"Scene loop prefetch failed to start: {form.PlaybackCompositionPreloadStatus}.");
            foreach (var expected in new[] { 1, 0, 1, 0 })
            {
                if (preload)
                    AssertTimeline(SpinWait.SpinUntil(() => form.PlaybackCompositionMetrics.ReadyFrames > 0,
                        TimeSpan.FromSeconds(5)), $"Scene loop stalled before frame {expected}.");
                painted = -1;
                simulate.Invoke(form, [20, 1d / 300]);
                AssertTimeline(painted == expected && strip.CurrentFrame == expected && stage.Frame == expected,
                    $"Scene playback did not paint frame {expected} together with the stage and playhead.");
            }
        }
        finally
        {
            RequireMethod(typeof(MainForm), "StopPlayback").Invoke(form, null);
        }
        Console.WriteLine("timeline_scene_loop_playhead=ok");
    }

    private static void RunTimelinePlayheadStripRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty(7, 120);
        using var host = new Form
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000), ClientSize = new Size(960, 240)
        };
        using var strip = new TimelineStrip(scene) { Dock = DockStyle.Fill };
        host.Controls.Add(strip);
        host.Show();
        Application.DoEvents();
        var layout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(strip, null)!;
        var grid = (Rectangle)layout.GetType().GetProperty("GridBounds")!.GetValue(layout)!;
        var ruler = (Rectangle)layout.GetType().GetProperty("RulerBounds")!.GetValue(layout)!;
        var dirty = Rectangle.FromLTRB(grid.Left, ruler.Top - 2, Math.Min(grid.Right, grid.Left + 150), grid.Bottom);
        var paint = RequireMethod(typeof(TimelineStrip), "PaintTimeline");
        var cached = RequireMethod(typeof(TimelineStrip), "TryPaintPlayheadStrip");
        var phase = RequireField(typeof(TimelineStrip), "_editingHighlightPhase");
        var pixels = new int[strip.Width * strip.Height];
        using var window = strip.CreateGraphics();
        int[] Paint(bool retain, bool expectHitPath = true)
        {
            using var image = new Bitmap(strip.Width, strip.Height);
            using (var graphics = Graphics.FromImage(image))
            {
                var retained = retain && (bool)cached.Invoke(strip, [window, graphics, dirty])!;
                if (retain) AssertTimeline(retained == expectHitPath, "Unexpected timeline strip rendering path.");
                if (!retained)
                {
                    using var buffer = BufferedGraphicsManager.Current.Allocate(window, dirty);
                    buffer.Graphics.SetClip(dirty);
                    paint.Invoke(strip, [buffer.Graphics, dirty, strip.ClientRectangle, false]);
                    buffer.Render(graphics);
                }
            }
            CopyBitmapPixels(image, pixels);
            return (int[])pixels.Clone();
        }

        if (SystemInformation.HighContrast)
        {
            AssertTimeline(Paint(true, false).SequenceEqual(Paint(false)), "High contrast timeline fallback changed pixels.");
            return;
        }
        var seekBounds = dirty;
        foreach (float pulse in new[] { 0f, .45f })
        foreach (int frame in new[] { 0, 1, 2, 3, 5 })
        {
            strip.CurrentFrame = frame;
            phase.SetValue(strip, pulse);
            dirty = seekBounds;
            var actual = Paint(true);
            var expected = Paint(false);
            AssertTimeline(actual.SequenceEqual(expected), $"Timeline strip pixels changed at frame {frame}.");
            var left = grid.Left + frame * strip.FrameWidth;
            dirty = Rectangle.FromLTRB(left, ruler.Top, Math.Min(grid.Right, left + 24), grid.Bottom);
            AssertTimeline(Paint(true).SequenceEqual(Paint(false)), $"Playhead pulse changed pixels at frame {frame}.");
        }
        dirty = seekBounds;
        AssertTimeline(strip.PlayheadStripHits >= 10, "Playhead pulses evicted the ruler and track pixels.");
        AssertTimeline(Paint(true).SequenceEqual(Paint(false)), "Repeating the same pulse changed the playhead pixels.");
        dirty = Rectangle.FromLTRB(grid.Left, ruler.Top - 2, Math.Min(grid.Right, grid.Left + 451), grid.Bottom);
        AssertTimeline(Paint(true).SequenceEqual(Paint(false)), "A wide playhead jump changed the grid.");
        var hits = strip.PlayheadStripHits;
        phase.SetValue(strip, .9f);
        AssertTimeline(Paint(true).SequenceEqual(Paint(false)) && strip.PlayheadStripHits == hits + 1,
            "The wide seek did not retain the exact ruler or repaint its pulse.");
        dirty = seekBounds;
        hits = strip.PlayheadStripHits;
        strip.Invalidate(grid);
        AssertTimeline(Paint(true).SequenceEqual(Paint(false)) && strip.PlayheadStripHits == hits,
            "A grid edit reused stale playhead pixels.");
        strip.CurrentFrame = 119;
        AssertTimeline(Paint(true).SequenceEqual(Paint(false)) && strip.PlayheadStripHits == hits,
            "A viewport change reused stale ruler pixels.");
        dirty = Rectangle.FromLTRB(grid.Left, ruler.Top, strip.Width, strip.Height);
        foreach (float pulse in new[] { .12f, .73f })
        foreach (int frame in new[] { 0, 119 })
        {
            strip.CurrentFrame = frame;
            phase.SetValue(strip, pulse);
            AssertTimeline(Paint(true).SequenceEqual(Paint(false)),
                $"Horizontal timeline jump changed the grid, pulse or scrollbar at {frame}.");
        }
        AssertTimeline(strip.PlayheadStripHits == hits + 2, "Repeated horizontal seeks repainted their entire grid.");
        var pixelCount = RequireField(typeof(TimelineStrip), "_playheadStripPixels");
        // Exercise both optional pulse eviction and static background eviction.
        foreach (var frame in new[] { 0, 119, 90, 75, 58, 42, 24, 0, 119, 90, 75, 58 })
        {
            strip.CurrentFrame = frame;
            phase.SetValue(strip, frame / 120f);
            AssertTimeline(Paint(true).SequenceEqual(Paint(false))
                && (int)pixelCount.GetValue(strip)! is > 0 and <= 1024 * 1024,
                $"Revisiting frame {frame} changed pixels or exceeded the timeline budget.");
        }
        hits = strip.PlayheadStripHits;
        strip.Invalidate(grid);
        AssertTimeline(Paint(true).SequenceEqual(Paint(false)) && strip.PlayheadStripHits == hits,
            "The scrolled viewport survived a timeline edit.");
        dirty = seekBounds;
        strip.SelectFrameCells([new(scene.Timeline.Tracks[0].Id, 119)]);
        AssertTimeline(Paint(true, false).SequenceEqual(Paint(false)) && strip.PlayheadStripHits == hits,
            "An animated selection used a cached playhead strip.");

        var shortScene = new VectorScene();
        shortScene.CreateEmpty(7, 5);
        strip.BindScene(shortScene);
        strip.CurrentFrame = 1;
        strip.Update();
        layout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(strip, null)!;
        grid = (Rectangle)layout.GetType().GetProperty("GridBounds")!.GetValue(layout)!;
        ruler = (Rectangle)layout.GetType().GetProperty("RulerBounds")!.GetValue(layout)!;
        var bounds = RequireMethod(typeof(TimelineStrip), "RulerFrameBounds");
        Rectangle Column(int frame) => (Rectangle)bounds.Invoke(strip, [layout, frame])!;
        dirty = Rectangle.FromLTRB(grid.Left, ruler.Top, grid.Left + 24, grid.Bottom);
        using (var pulse = new PaintEventArgs(window, dirty))
        using (var scratch = new Bitmap(strip.Width, strip.Height))
        using (var target = Graphics.FromImage(scratch))
        {
            for (int i = 0; i < 13; i++)
                AssertTimeline((bool)cached.Invoke(strip, [pulse, target, dirty])! && strip.CurrentFrame == 1,
                    "Preparing the short timeline moved the playhead.");
        }
        bool prepared = (int)RequireField(typeof(TimelineStrip), "_nextPreparedTransition").GetValue(strip)! > 0;
        foreach (int frame in new[] { 2, 3, 4, 0, 1, 0, 4, 3, 2, 1 })
        {
            var from = Column(strip.CurrentFrame);
            var to = Column(frame);
            dirty = Rectangle.Union(from, to);
            dirty.Height = grid.Bottom - dirty.Top;
            hits = strip.PlayheadStripHits;
            strip.CurrentFrame = frame;
            AssertTimeline(Paint(true).SequenceEqual(Paint(false)),
                $"Short timeline pixels changed at frame {frame}.");
            if (prepared && from.IntersectsWith(to))
                AssertTimeline(strip.PlayheadStripHits > hits, $"Missing prepared strip at frame {frame}.");
        }
    }

    private static void RunTimelinePaintClippingRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty(16, 120);
        using var strip = new TimelineStrip(scene);
        var onPaint = RequireMethod(typeof(TimelineStrip), "OnPaint");
        var sentinel = Color.Magenta.ToArgb();
        foreach (var size in new[] { new Size(1280, 192), new Size(1280, 460), new Size(760, 222), new Size(360, 340), new Size(1280, 192) })
        {
            strip.Size = size;
            strip.RefreshTimelineForHeightResize();
            strip.PerformLayout();
            using var complete = new Bitmap(size.Width, size.Height);
            using (var graphics = Graphics.FromImage(complete))
            {
                using var paint = new PaintEventArgs(graphics, strip.ClientRectangle);
                onPaint.Invoke(strip, [paint]);
            }
            var clips = new[]
            {
                new Rectangle(12, 12, 7, 9),
                new Rectangle(size.Width / 2, 0, 3, size.Height),
                new Rectangle(0, size.Height - 23, size.Width, 5),
                new Rectangle(0, 100, 19, 3)
            };
            var completePixels = new int[checked(size.Width * size.Height)];
            var partialPixels = new int[completePixels.Length];
            CopyBitmapPixels(complete, completePixels);
            foreach (var clip in clips)
            {
                using var partial = new Bitmap(size.Width, size.Height);
                using (var graphics = Graphics.FromImage(partial))
                {
                    graphics.Clear(Color.Magenta);
                    graphics.SetClip(clip);
                    using var paint = new PaintEventArgs(graphics, clip);
                    onPaint.Invoke(strip, [paint]);
                }
                CopyBitmapPixels(partial, partialPixels);
                for (var pixelY = 0; pixelY < size.Height; pixelY++)
                {
                    for (var pixelX = 0; pixelX < size.Width; pixelX++)
                    {
                        var pixelIndex = pixelY * size.Width + pixelX;
                        var expected = clip.Contains(pixelX, pixelY) ? completePixels[pixelIndex] : sentinel;
                        var actual = partialPixels[pixelIndex];
                        if (actual == expected) continue;
                        AssertTimeline(false,
                            $"Timeline partial painting corrupted pixels: size={size}, clip={clip}, x={pixelX}, y={pixelY}, expected={expected:X8}, actual={actual:X8}.");
                    }
                }
            }
        }
        Console.WriteLine("timeline_resize_paint_clipping=ok");
    }

    private static void RunTimelineBottomEdgeRegression()
    {
        var previousTheme = Theme.ColorTheme;
        var previousHue = Theme.ThemeHueDegrees;
        var previousSaturation = Theme.ThemeSaturationPercent;
        var previousBrightness = Theme.ThemeBrightnessPercent;
        var previousAccentHue = Theme.AccentHueDegrees;
        var previousAccentSaturation = Theme.AccentSaturationPercent;
        var previousAccentBrightness = Theme.AccentBrightnessPercent;
        try
        {
            foreach (var colorTheme in new[] { ApplicationColorTheme.White, ApplicationColorTheme.Dark })
            {
                Theme.Configure(colorTheme, 0, 0);
                var scene = new VectorScene();
                scene.CreateEmpty(1, 120);
                using var strip = new TimelineStrip(scene) { Size = new Size(760, 280) };
                var onPaint = RequireMethod(typeof(TimelineStrip), "OnPaint");
                using var bitmap = new Bitmap(strip.Width, strip.Height);
                using var graphics = Graphics.FromImage(bitmap);
                using (var paint = new PaintEventArgs(graphics, strip.ClientRectangle))
                    onPaint.Invoke(strip, [paint]);
                for (var pixelX = 4; pixelX < 100; pixelX++)
                    AssertTimeline(bitmap.GetPixel(pixelX, strip.Height - 1).ToArgb() == strip.BackColor.ToArgb(),
                        "Timeline gutter bottom painted a duplicate divider above the status bar.");
                var expectedPixels = new int[checked(strip.Width * strip.Height)];
                var actualPixels = new int[expectedPixels.Length];
                CopyBitmapPixels(bitmap, expectedPixels);
                var bottomBand = new Rectangle(0, strip.Height - 16, strip.Width, 16);
                graphics.SetClip(bottomBand);
                for (var repaint = 0; repaint < 8; repaint++)
                {
                    using var paint = new PaintEventArgs(graphics, bottomBand);
                    onPaint.Invoke(strip, [paint]);
                }
                CopyBitmapPixels(bitmap, actualPixels);
                AssertTimeline(expectedPixels.SequenceEqual(actualPixels),
                    "Repeated timeline bottom-band paints accumulated dark edge pixels.");
            }
        }
        finally
        {
            Theme.ConfigureColorAdjustments(previousTheme, previousHue, previousSaturation, previousBrightness,
                previousAccentHue, previousAccentSaturation, previousAccentBrightness);
        }
        Console.WriteLine("timeline_bottom_edge_single_divider=ok,light_dark=ok,repeated_paint=ok");
    }

    private sealed class TimelineResizeMessageObserver : NativeWindow, IDisposable
    {
        private readonly Control _control;
        internal List<int> ResizeFlags { get; } = [];
        internal List<Rectangle> NativeBounds { get; } = [];

        internal TimelineResizeMessageObserver(Control control)
        {
            _control = control;
            AssignHandle(control.Handle);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0047 && message.LParam != IntPtr.Zero)
            {
                var positionOffset = IntPtr.Size * 2;
                var positionFlags = System.Runtime.InteropServices.Marshal.ReadInt32(message.LParam, positionOffset + sizeof(int) * 4);
                var left = (positionFlags & 0x0002) != 0 ? _control.Left
                    : System.Runtime.InteropServices.Marshal.ReadInt32(message.LParam, positionOffset);
                var top = (positionFlags & 0x0002) != 0 ? _control.Top
                    : System.Runtime.InteropServices.Marshal.ReadInt32(message.LParam, positionOffset + sizeof(int));
                var width = (positionFlags & 0x0001) != 0 ? _control.Width
                    : System.Runtime.InteropServices.Marshal.ReadInt32(message.LParam, positionOffset + sizeof(int) * 2);
                var height = (positionFlags & 0x0001) != 0 ? _control.Height
                    : System.Runtime.InteropServices.Marshal.ReadInt32(message.LParam, positionOffset + sizeof(int) * 3);
                NativeBounds.Add(new Rectangle(left, top, width, height));
            }
            base.WndProc(ref message);
            if (message.Msg != 0x0046 || message.LParam == IntPtr.Zero) return;
            var flags = System.Runtime.InteropServices.Marshal.ReadInt32(message.LParam, IntPtr.Size * 2 + sizeof(int) * 4);
            if ((flags & 0x0001) == 0) ResizeFlags.Add(flags);
        }

        public void Dispose() => ReleaseHandle();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowRect")]
    private static extern bool GetResizePreviewBounds(IntPtr handle, out Rectangle edges);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
    private static extern bool IsResizePreviewVisible(IntPtr handle);

    private static void RunTimelineNativeResizeRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty(128, 120);
        var resizeTrack = scene.Timeline.Tracks[0];
        scene.Timeline.InsertKeyframe(resizeTrack.Id, 0);
        scene.Timeline.InsertKeyframe(resizeTrack.Id, 8);
        AssertTimeline(scene.Timeline.TryCreateTween(resizeTrack.Id, 0, 8, TimelineTweenKind.Classic, out _),
            "Timeline resize regression could not create its selected tween.");
        using var form = new Form
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = (Screen.PrimaryScreen?.WorkingArea.Location ?? Point.Empty) + new Size(24, 24),
            ClientSize = new Size(960, 720)
        };
        using var strip = new TimelineStrip(scene);
        strip.DockToWorkbench();
        strip.SetContentHeight(192);
        using var status = new Panel { Dock = DockStyle.Bottom, Height = 28 };
        using var stageHost = new Panel { Dock = DockStyle.Fill };
        using var stageSurface = new Panel { Dock = DockStyle.Fill, BackColor = Color.CornflowerBlue };
        var stagePaints = 0;
        var timelinePaints = 0;
        var paintingDuringResize = false;
        var applyingHeight = false;
        stageSurface.Paint += (_, _) =>
        {
            paintingDuringResize |= applyingHeight;
            stagePaints++;
        };
        stageSurface.Resize += (_, _) => stageSurface.Invalidate();
        strip.Paint += (_, _) =>
        {
            paintingDuringResize |= applyingHeight;
            timelinePaints++;
        };
        stageHost.Controls.Add(stageSurface);
        form.Controls.Add(stageHost);
        form.Controls.Add(strip);
        form.Controls.Add(status);
        form.Show();
        Application.DoEvents();
        // Establish the pointer baseline after WinForms has scaled the host.
        strip.SetContentHeight(192);
        strip.RefreshTimelineForHeightResize();
        form.Update();
        strip.SelectSingleFrame(resizeTrack.Id, 4);
        AssertTimeline(strip.SelectedTween is not null, "Timeline resize regression did not select its tween.");
        RequireMethod(typeof(TimelineStrip), "SetFirstVisibleTrack").Invoke(strip, [20, false]);
        var selectedCells = strip.SelectedFrameCells.ToArray();
        var selectedTween = strip.SelectedTween;
        var trackPositionsField = RequireField(typeof(TimelineStrip), "_visibleTrackPositionsCache");
        var trackPositions = trackPositionsField.GetValue(strip);
        var knownStructureField = RequireField(typeof(TimelineStrip), "_knownTrackStructureIds");
        var knownStructure = knownStructureField.GetValue(strip);
        var headerKeyField = RequireField(typeof(TimelineStrip), "_headerLayoutKey");
        var headerKey = headerKeyField.GetValue(strip);
        var tweenNotifications = 0;
        var selectionNotifications = 0;
        var timelineNotifications = 0;
        strip.SelectedTweenChanged += (_, _) => tweenNotifications++;
        strip.FrameSelectionChanged += (_, _) => selectionNotifications++;
        scene.Timeline.Changed += (_, _) => timelineNotifications++;
        var bottom = strip.Bottom;
        using var observer = new TimelineResizeMessageObserver(strip);
        var previewField = RequireField(typeof(TimelineStrip), "_resizePreview");
        // Capture can post a real WM_MOUSEMOVE as the strip changes bounds. Keep
        // desktop cursor coordinates from overwriting the simulated grip position.
        using var inputScope = new ShotScrubInputScope(strip);
        const int startY = 600;
        strip.BeginHeightResize(startY);
        void MoveGripToHeight(int height, int startHeight) => strip.UpdateHeightResize(startY + startHeight - height);
        foreach (var height in new[] { 224, 360, 460, 300, 192 })
        {
            var previousStagePaints = stagePaints;
            var previousTimelinePaints = timelinePaints;
            applyingHeight = true;
            MoveGripToHeight(height, 192);
            applyingHeight = false;
            Application.DoEvents();
            AssertTimeline(!paintingDuringResize,
                "Timeline height drag painted before the workspace layout was complete.");
            stageSurface.Update();
            strip.Update();
            // The layered resize preview owns the pixels while the strip is clipped.
            // UpdateLayeredWindow publishes its new bounds and pixels atomically.
            var presented = timelinePaints > previousTimelinePaints;
            if (previewField.GetValue(strip) is NativeWindow preview)
            {
                presented = IsResizePreviewVisible(preview.Handle) && GetResizePreviewBounds(preview.Handle, out var edges)
                    && Rectangle.FromLTRB(edges.X, edges.Y, edges.Width, edges.Height) == strip.RectangleToScreen(strip.ClientRectangle);
            }
            AssertTimeline(stagePaints > previousStagePaints && presented
                && stageHost.Bottom == strip.Top,
                $"Timeline resize did not repaint its nested stage surface and timeline: height={height}, "
                + $"stagePaints={stagePaints - previousStagePaints}, timelinePaints={timelinePaints - previousTimelinePaints}, "
                + $"stageBottom={stageHost.Bottom}, timelineTop={strip.Top}.");
            AssertTimeline(strip.ContentHeight == height,
                $"Timeline height drag requested {height}, got {strip.ContentHeight}, minimum={strip.MinimumSize.Height}.");
            AssertTimeline(strip.Bottom == bottom && strip.Bottom <= status.Top,
                "Native timeline resize moved its bottom edge into the status bar.");
            AssertTimeline((int)RequireField(typeof(TimelineStrip), "_firstVisibleTrack").GetValue(strip)! == 20,
                "Timeline height resize snapped the scrolled viewport back to the active track.");
        }
        MoveGripToHeight(460, 192);
        Application.DoEvents();
        var stagePaintsBeforeCancel = stagePaints;
        AssertTimeline(strip.EndHeightResize(canceled: true) && strip.ContentHeight == 192
            && strip.Bottom == bottom && !strip.HeightResizeActive,
            "Canceling timeline height drag did not restore its anchored bounds.");
        stageSurface.Update();
        AssertTimeline(stagePaints > stagePaintsBeforeCancel && stageHost.Bottom == strip.Top,
            "Canceling timeline height drag did not repaint the newly exposed stage strip.");
        AssertTimeline(observer.ResizeFlags.Count >= 5 && observer.ResizeFlags.All(flags => (flags & 0x0100) != 0),
            "Native timeline resize copied stale bottom-scrollbar pixels before repainting: "
            + string.Join(",", observer.ResizeFlags.Select(flags => flags.ToString("X4"))));
        AssertTimeline(observer.NativeBounds.Count >= 5 && observer.NativeBounds.All(bounds => bounds.Bottom == bottom),
            "The timeline window resized and moved in separate steps.");
        strip.BeginHeightResize(startY);
        MoveGripToHeight(300, 192);
        MoveGripToHeight(224, 192);
        AssertTimeline(strip.ContentHeight == 192, "Timeline resize laid out before the queued update.");
        strip.EndHeightResize(canceled: false);
        AssertTimeline(strip.ContentHeight == 224 && !strip.Capture && !strip.HeightResizeActive,
            "Completing timeline height resize did not flush the latest size and release capture.");
        strip.BeginHeightResize(startY);
        MoveGripToHeight(300, 224);
        strip.Capture = false;
        AssertTimeline(strip.ContentHeight == 300 && !strip.HeightResizeActive,
            "Losing capture during timeline height resize left the gesture active.");
        AssertTimeline(ReferenceEquals(trackPositions, trackPositionsField.GetValue(strip))
            && ReferenceEquals(knownStructure, knownStructureField.GetValue(strip))
            && Equals(headerKey, headerKeyField.GetValue(strip)),
            "Timeline height resize rebuilt track structure or the fixed-width header layout.");
        AssertTimeline(tweenNotifications == 0 && selectionNotifications == 0 && timelineNotifications == 0
            && strip.SelectedFrameCells.SequenceEqual(selectedCells) && strip.SelectedTween == selectedTween,
            "Timeline height resize refreshed model data or notified selection/tween inspectors.");
        Console.WriteLine("timeline_native_resize_no_stale_pixel_copy=ok,bottom_anchor=ok,cancel=ok,layout_only=ok,completion=ok,stage_repaint=ok");
        RunTimelineHeightResizeViewRegression();
        RunTimelineHeightResizeToolPaletteRegression();
    }

    private static void RunTimelineHeightResizeViewRegression()
    {
        using var form = new MainForm
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-30_000, -30_000), WindowState = FormWindowState.Normal,
            ClientSize = new Size(1480, 920)
        };
        ConfigureExperimental3DForRegression(form);
        form.Show();
        Application.DoEvents();
        var strip = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        using var inputScope = new ShotScrubInputScope(strip);
        var startY = strip.PointToScreen(Point.Empty).Y;
        var startHeight = stage.ClientSize.Height;
        stage.RestoreViewState(stage.CaptureViewState() with
        {
            Zoom = 6.58f, CameraX = 315.5f, CameraY = -204.75f, CanvasRotation = 0.37f
        });
        var original = stage.CaptureViewState();
        strip.BeginHeightResize(startY);
        var updates = 0;
        var presentedHeight = 0;
        var presentedOnMove = 0;
        stage.FrameRendered += (_, _) => presentedHeight = stage.Height;
        strip.HeightResizeApplied += () =>
        {
            updates++;
            presentedOnMove = presentedHeight;
        };
        foreach (var delta in new[] { 81, 133, 0, 57 })
        {
            var before = updates;
            strip.UpdateHeightResize(startY - delta - 1);
            strip.UpdateHeightResize(startY - delta);
            Application.DoEvents();
            var expected = original.Zoom * (startHeight - delta) / startHeight;
            AssertTimeline(updates == before + 1 && presentedOnMove == startHeight - delta,
                "A burst of timeline moves did not present the latest size before the next input.");
            AssertTimeline(stage.ClientSize.Height == startHeight - delta
                && Math.Abs(stage.Zoom - expected) < 0.00001f
                && (stage.CaptureViewState() with { Zoom = original.Zoom }) == original,
                $"Timeline drag changed the drawing view center or scale at {delta}px: {stage.Zoom} vs {expected}.");
        }
        strip.EndHeightResize(canceled: true);
        AssertTimeline(stage.ClientSize.Height == startHeight && stage.CaptureViewState() == original,
            "Canceling a timeline drag did not restore the exact drawing view.");

        strip.BeginHeightResize(startY);
        strip.UpdateHeightResize(startY - 103);
        strip.EndHeightResize(canceled: false);
        var committed = stage.Zoom;
        AssertTimeline(Math.Abs(committed - original.Zoom * (startHeight - 103) / startHeight) < 0.00001f,
            "Releasing the timeline grip lost the last zoom change.");
        strip.SetContentHeight(strip.ContentHeight - 103);
        AssertTimeline(stage.ClientSize.Height == startHeight && stage.Zoom == committed,
            "Timeline height scaling leaked into ordinary workbench layout.");

        stage.ConfigureReferenceView(null, SceneDimension.ThreeD, ReferenceCameraMotion.Immediate);
        var reference = stage.CaptureViewState();
        strip.BeginHeightResize(startY);
        strip.UpdateHeightResize(startY - 71);
        strip.Capture = false;
        var resized = stage.CaptureViewState();
        AssertTimeline(!strip.HeightResizeActive && stage.UsesReferenceProjection
            && Math.Abs(resized.ReferenceZoomScale - reference.ReferenceZoomScale * (startHeight - 71) / startHeight) < 0.00001f
            && (resized with { ReferenceZoomScale = reference.ReferenceZoomScale }) == reference,
            "Timeline capture loss changed the scene camera pose or scaled the inactive drawing view.");
        Console.WriteLine("timeline_height_resize_view=ok,center=ok,cancel=ok,release=ok,reference=ok");
    }

    private static void RunTimelineHeightResizeToolPaletteRegression()
    {
        using var form = new MainForm { ShowInTaskbar = false };
        form.WindowState = FormWindowState.Normal;
        form.Size = new Size(1280, 1000);
        form.Show();
        Application.DoEvents();
        var strip = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        var tools = (FlowLayoutPanel)RequireField(typeof(MainForm), "_toolPalette").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var vault = (SvgIconButton)RequireField(typeof(MainForm), "_vaultButton").GetValue(form)!;
        var drawer = (Control)RequireField(typeof(MainForm), "_vaultDrawer").GetValue(form)!;
        var initialOrder = tools.Controls.Cast<Control>().Where(control => control.Visible).ToArray();
        var layout = RequireMethod(typeof(MainForm), "LayoutToolPalette");
        var group = RequireField(typeof(MainForm), "_selectionToolGroup").GetValue(form)!;
        var flyout = (FlowLayoutPanel)group.GetType().GetProperty("Flyout")!.GetValue(group)!;
        var showFlyout = RequireMethod(typeof(MainForm), "ShowToolPairFlyout");
        var hideFlyouts = RequireMethod(typeof(MainForm), "HideToolFlyouts");
        var maximumHeight = strip.MaximumContentHeight!.Invoke();
        foreach (var requestedHeight in new[] { 192, 550, 650, 750, maximumHeight, 192 })
        {
            var timelineHeight = Math.Min(requestedHeight, maximumHeight);
            strip.SetContentHeight(timelineHeight);
            layout.Invoke(form, null);
            AssertToolPaletteOrder();
            showFlyout.Invoke(form, [group]);
            AssertToolFlyoutOutsidePalette();
            layout.Invoke(form, null);
            AssertToolPaletteOrder();
            AssertToolFlyoutOutsidePalette();
            hideFlyouts.Invoke(form, null);
        }
        AssertVacatedToolPaletteRepaint();
        showFlyout.Invoke(form, [group]);
        var buttons = tools.Controls.OfType<SvgIconButton>().ToArray();
        AssertTimeline(buttons.Length > 0, "Timeline resize tool-palette regression has no tool buttons.");
        var invalidations = 0;
        foreach (var button in buttons) button.Invalidated += (_, _) => invalidations++;
        var gripY = strip.PointToScreen(Point.Empty).Y;
        strip.BeginHeightResize(gripY);
        AssertTimeline(strip.HeightResizeActive, "Timeline resize did not expose its active layout gesture.");
        layout.Invoke(form, null);
        AssertTimeline(!flyout.Visible, "Timeline height dragging retained a stale tool flyout.");
        AssertTimeline(invalidations == 0,
            "A height-only timeline gesture restyled or invalidated unchanged tool buttons.");
        // Check before the message loop can service an idle WM_PAINT and hide a stale frame.
        var applyHeight = RequireMethod(typeof(TimelineStrip), "ApplyPendingHeight");
        var initialStageHeight = stage.Height;
        foreach (var offset in new[] { -120, 0 })
        {
            var frames = stage.RenderedFrameCount;
            strip.UpdateHeightResize(gripY + offset);
            applyHeight.Invoke(strip, null);
            AssertTimeline(stage.Height == initialStageHeight + offset && stage.RenderedFrameCount > frames,
                "The workbench resized the Stage without presenting the new viewport during the timeline drag.");
        }
        strip.EndHeightResize(canceled: false);
        AssertTimeline(!strip.HeightResizeActive, "Timeline resize retained its layout gesture after release.");
        showFlyout.Invoke(form, [group]);
        AssertToolFlyoutOutsidePalette();
        hideFlyouts.Invoke(form, null);
        form.Size = form.MinimumSize;
        Application.DoEvents();
        AssertToolPaletteOrder();
        var beforeVault = tools.Bounds;
        vault.PerformClick();
        RequireMethod(typeof(MainForm), "CompleteVaultDrawerAnimation").Invoke(form, null);
        var drawerBounds = drawer.RectangleToScreen(drawer.ClientRectangle);
        AssertTimeline(drawer.Visible && drawerBounds.Left == stage.PointToScreen(Point.Empty).X
            && !drawerBounds.IntersectsWith(tools.RectangleToScreen(tools.ClientRectangle)) && tools.Bounds == beforeVault,
            "Opening Vault covered or moved the bottom palette, or lost the Stage's left edge.");
        var vaultScroll = drawer.Controls.OfType<ThemedScrollPanel>().Single();
        var assets = (LibraryVaultPanel)RequireField(typeof(MainForm), "_libraryVaultPanel").GetValue(form)!;
        var tree = (TreeView)RequireField(typeof(LibraryVaultPanel), "_projectObjects").GetValue(assets)!;
        vaultScroll.RestoreScrollPosition(int.MaxValue);
        var treeBounds = tree.RectangleToScreen(tree.ClientRectangle);
        AssertTimeline(tree.Height >= tree.ItemHeight && drawerBounds.Contains(treeBounds.Location),
            "The short Vault drawer could not scroll to the project asset tree.");
        showFlyout.Invoke(form, [group]);
        AssertToolFlyoutOutsidePalette();
        RequireMethod(typeof(MainForm), "ToggleTimelinePanel").Invoke(form, null);
        RequireMethod(typeof(MainForm), "CompleteWorkspacePanelAnimation").Invoke(form, null);
        AssertTimeline(!strip.Visible, "The timeline was not collapsed.");
        AssertToolPaletteOrder();
        Console.WriteLine("timeline_height_resize_tool_palette_redundant_invalidations=0");
        Console.WriteLine("timeline_height_resize_tool_flyout_above_vault=true");
        Console.WriteLine("timeline_height_resize_tool_palette_bottom_row=true");
        Console.WriteLine("timeline_height_resize_tool_palette_vacated_pixels_repainted=true");

        void AssertVacatedToolPaletteRepaint()
        {
            tools.Top -= tools.Height;
            tools.Width /= 2;
            tools.Refresh();
            stage.Update();
            var stagePaints = 0;
            var palettePaints = 0;
            EventHandler stagePaint = (_, _) => stagePaints++;
            PaintEventHandler palettePaint = (_, _) => palettePaints++;
            stage.FrameRendered += stagePaint;
            tools.Paint += palettePaint;
            try
            {
                layout.Invoke(form, null);
                AssertTimeline(stagePaints > 0 && palettePaints > 0,
                    "Tool palette reflow left its vacated Stage pixels or relocated tool icons waiting for a later paint.");
                AssertToolPaletteOrder();
                var paintsAfterReflow = stagePaints + palettePaints;
                layout.Invoke(form, null);
                AssertTimeline(stagePaints + palettePaints == paintsAfterReflow,
                    "An unchanged tool-palette layout forced another synchronous repaint.");
            }
            finally
            {
                stage.FrameRendered -= stagePaint;
                tools.Paint -= palettePaint;
            }
        }

        void AssertToolPaletteOrder()
        {
            var visibleButtons = tools.Controls.Cast<Control>().Where(control => control.Visible).ToArray();
            AssertTimeline(tools.Visible && vault.Visible && tools.FlowDirection == FlowDirection.LeftToRight
                && !tools.WrapContents && !tools.VerticalScroll.Visible && !tools.HorizontalScroll.Visible
                && visibleButtons.SequenceEqual(initialOrder)
                && visibleButtons.All(button => tools.ClientRectangle.Contains(button.Bounds) && button.Top == tools.Padding.Top)
                && visibleButtons.Zip(visibleButtons.Skip(1), (first, second) => first.Right <= second.Left).All(fits => fits),
                "Resizing hid, reordered, clipped or wrapped a bottom tool button.");
            var palette = tools.RectangleToScreen(tools.ClientRectangle);
            var surface = stage.RectangleToScreen(stage.ClientRectangle);
            AssertTimeline(surface.Contains(palette) && form.RectangleToScreen(form.ClientRectangle).Contains(palette)
                && Math.Abs(palette.Left - surface.Left - (surface.Right - palette.Right)) <= 1
                && palette.Bottom == surface.Bottom && (!strip.Visible || palette.Bottom == strip.PointToScreen(Point.Empty).Y),
                $"The tool palette lost its bottom center anchor: palette={palette}, Stage={surface}.");
        }

        void AssertToolFlyoutOutsidePalette()
        {
            AssertTimeline(flyout.Visible, "The tool flyout was not visible during layout verification.");
            var paletteBounds = tools.RectangleToScreen(tools.ClientRectangle);
            var flyoutBounds = flyout.RectangleToScreen(flyout.ClientRectangle);
            AssertTimeline(flyoutBounds.Bottom <= paletteBounds.Top
                && flyout.Controls.Cast<Control>().Where(item => item.Visible).All(item => flyout.ClientRectangle.Contains(item.Bounds)),
                "A tool flyout overlapped the bottom palette or clipped its items.");
            var host = flyout.Parent!;
            AssertTimeline(host.ClientRectangle.Contains(flyout.Bounds),
                "A tool flyout extended outside its workspace host.");
            AssertTimeline(ReferenceEquals(host, drawer.Parent) && host.Controls.GetChildIndex(flyout) == 0,
                "A tool palette layout placed the visible flyout behind the workspace.");
        }
    }

    private static void RunDenseTimelinePlaybackUiRegression()
    {
        const int layerCount = 256;
        const int visibleFrameCapacity = 60;
        const int lastPlaybackFrame = 179;
        var firstVisibleFrame = 0;
        var viewportShiftCount = 0;
        for (var frame = 1; frame <= lastPlaybackFrame; frame++)
        {
            var nextFirstVisibleFrame = TimelineStrip.ResolveCurrentFrameViewportStart(
                frame,
                firstVisibleFrame,
                visibleFrameCapacity,
                startFrame: 0,
                maximumFirstVisibleFrame: 180,
                playing: true);
            if (nextFirstVisibleFrame != firstVisibleFrame) viewportShiftCount++;
            firstVisibleFrame = nextFirstVisibleFrame;
            AssertTimeline(
                frame >= firstVisibleFrame && frame < firstVisibleFrame + visibleFrameCapacity,
                "Dense timeline playback scrolled the current frame outside the visible viewport.");
        }

        AssertTimeline(
            viewportShiftCount == 3
            && TimelineStrip.ResolveCurrentFrameViewportStart(
                currentFrame: 60,
                firstVisibleFrame: 0,
                visibleFrameCapacity,
                startFrame: 0,
                maximumFirstVisibleFrame: 180,
                playing: false) == 1
            && TimelineStrip.ResolveCurrentFrameViewportStart(
                currentFrame: 0,
                firstVisibleFrame: 135,
                visibleFrameCapacity,
                startFrame: 0,
                maximumFirstVisibleFrame: 180,
                playing: true) == 0,
            "Timeline playback viewport following did not page forward or preserve manual reveal behavior.");

        var scene = new VectorScene();
        scene.CreateEmpty(layers: layerCount);
        _ = scene.GetLayerDepth(0);
        _ = scene.IsLayerEffectivelyVisible(0);
        _ = scene.IsLayerEffectivelyLocked(0);
        _ = scene.IsLayerEffectivelyOutlined(0);
        var allocationStart = GC.GetAllocatedBytesForCurrentThread();
        var hierarchyStateChecksum = 0;
        for (var pass = 0; pass < 4; pass++)
        {
            for (var layer = 0; layer < scene.LayerCount; layer++)
            {
                hierarchyStateChecksum += scene.GetLayerDepth(layer);
                if (scene.IsLayerEffectivelyVisible(layer)) hierarchyStateChecksum++;
                if (scene.IsLayerEffectivelyLocked(layer)) hierarchyStateChecksum++;
                if (scene.IsLayerEffectivelyOutlined(layer)) hierarchyStateChecksum++;
            }
        }
        var hierarchyQueryAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocationStart;
        GC.KeepAlive(hierarchyStateChecksum);
        AssertTimeline(
            hierarchyQueryAllocatedBytes <= 4096,
            $"Dense timeline layer hierarchy queries allocated {hierarchyQueryAllocatedBytes} bytes during playback-state lookup.");
        Console.WriteLine($"timeline_dense_layer_query_allocated_bytes={hierarchyQueryAllocatedBytes}");

        _ = scene.GetLayerDisplayOrder();
        var beforeOrder = GC.GetAllocatedBytesForCurrentThread();
        var flatOrder = scene.GetLayerDisplayOrder();
        var orderBytes = GC.GetAllocatedBytesForCurrentThread() - beforeOrder;
        AssertTimeline(flatOrder.SequenceEqual(Enumerable.Range(0, layerCount))
            && orderBytes <= layerCount * sizeof(int) + 512,
            $"Flat layer order changed or allocated a hierarchy index ({orderBytes} bytes).");
        Console.WriteLine($"timeline_flat_layer_order_allocated_bytes={orderBytes}");

        using var timelineStrip = new TimelineStrip(scene)
        {
            Size = new Size(1280, 420),
            IsPlaying = true
        };
        _ = timelineStrip.Handle;
        var selectedFrameCells = scene.Timeline.Tracks
            .Select(track => new TimelineFrameCell(track.Id, 44))
            .ToArray();
        timelineStrip.RestoreSelectionSnapshot(new TimelineSelectionSnapshot(
            selectedFrameCells,
            selectedFrameCells[0],
            scene.Timeline.Tracks[0].Id,
            [],
            null));
        AssertTimeline(
            timelineStrip.SelectedFrameCells.Count == layerCount,
            "Dense timeline setup did not retain the selected frame across all layers.");
        AssertDenseTimelineIncrementalPaint(timelineStrip);
        timelineStrip.CurrentFrame = 0;

        var fullSurfaceInvalidations = 0;
        timelineStrip.Invalidated += (_, args) =>
        {
            if (args.InvalidRect.Width >= timelineStrip.ClientSize.Width
                && args.InvalidRect.Height >= timelineStrip.ClientSize.Height)
            {
                fullSurfaceInvalidations++;
            }
        };

        for (var frame = 1; frame <= lastPlaybackFrame; frame++) timelineStrip.CurrentFrame = frame;

        AssertTimeline(
            fullSurfaceInvalidations <= 3
            && timelineStrip.SelectedFrameCells.Count == layerCount,
            "A dense timeline requested a full-surface repaint for each playback frame after auto-scroll: "
            + $"layers={layerCount}, fullInvalidations={fullSurfaceInvalidations}.");
        Console.WriteLine($"timeline_dense_playback_layers={layerCount}");
        Console.WriteLine($"timeline_dense_playback_selected_cells={timelineStrip.SelectedFrameCells.Count}");
        Console.WriteLine($"timeline_dense_playback_viewport_shifts={viewportShiftCount}");
        Console.WriteLine($"timeline_dense_playback_full_invalidations={fullSurfaceInvalidations}");
    }

    private static void RunNewLayerFrameSelectionRegression()
    {
        foreach (var command in new[] { "AddTimelineLayer", "AddTimelineFolderLayer", "AddTimelineMaskLayer",
            "AddRandomFractureCollisionTerrain" })
        {
            Verify(command, sceneWorkspace: false);
        }
        Verify("AddTimelineLayer", sceneWorkspace: true);
        Verify("AddTimelineMaskLayer", sceneWorkspace: true);
        Console.WriteLine("new_layer_frame_selection=ok,drawing_folder_mask_terrain=ok,scene_layer_mask=ok,undo_selection=ok");

        static void Verify(string command, bool sceneWorkspace)
        {
            using var form = new MainForm { ShowInTaskbar = false, Location = new Point(-32000, -32000) };
            if (sceneWorkspace)
            {
                var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
                tabs.SelectedView = WorkspaceView.SceneEditor;
                Application.DoEvents();
            }
            var strip = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
            var context = strip.Context;
            var oldTrack = context.Timeline.Tracks[0];
            context.Timeline.SetTrackDuration(oldTrack.Id, 12);
            strip.RefreshTimeline();
            RequireMethod(typeof(MainForm), "ApplyProjectPlaybackSettingsToCurrentContext", Type.EmptyTypes).Invoke(form, null);
            RequireMethod(typeof(MainForm), "SyncTimelineFrameRange", Type.EmptyTypes).Invoke(form, null);
            var cells = new[] { new TimelineFrameCell(oldTrack.Id, 4), new TimelineFrameCell(oldTrack.Id, 5) };
            strip.SelectFrameCells(cells, cells[0]);
            strip.CurrentFrame = 5;
            var oldSelection = strip.CaptureSelectionSnapshot();
            var oldTrackIds = context.Timeline.Tracks.Select(track => track.Id).ToHashSet();
            RequireMethod(typeof(MainForm), command, Type.EmptyTypes).Invoke(form, null);
            AssertTimeline(!strip.HasFrameSelection && strip.SelectedFrameCells.Count == 0,
                $"{command} retained the previous layer's highlighted frame selection (scene={sceneWorkspace}).");
            var addedTrackIds = strip.Context.Timeline.Tracks.Where(track => !oldTrackIds.Contains(track.Id))
                .Select(track => track.Id).ToHashSet();
            var expectedActive = command == "AddTimelineFolderLayer"
                ? strip.ActiveTrackId == oldTrack.Id
                : strip.ActiveTrackId is { } activeTrackId && addedTrackIds.Contains(activeTrackId);
            AssertTimeline(strip.CurrentFrame == 5 && expectedActive && addedTrackIds.Count > 0,
                $"{command} failed to focus the new layer or moved the playhead (scene={sceneWorkspace}, "
                + $"frame={strip.CurrentFrame}, old={oldTrack.Id}, active={strip.ActiveTrackId}, "
                + $"added={string.Join(',', strip.Context.Timeline.Tracks.Where(track => !oldTrackIds.Contains(track.Id)).Select(track => track.Id))}).");
            AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null) is true,
                $"{command} did not create an undo entry.");
            AssertTimeline(strip.CurrentFrame == 5 && strip.ActiveTrackId == oldSelection.ActiveTrackId
                && strip.SelectedFrameCells.ToHashSet().SetEquals(oldSelection.FrameCells)
                && strip.Context.Timeline.Tracks.Select(track => track.Id).ToHashSet().SetEquals(oldTrackIds),
                $"Undoing {command} did not restore the original frame selection and layers (scene={sceneWorkspace}).");
        }
    }

    private static void RunTimelineFolderLayerHeaderButtonRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        using var strip = new TimelineStrip(scene) { Size = new Size(760, 240) };
        _ = strip.Handle;

        var layout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(strip, null)!;
        var bounds = (Rectangle)RequireMethod(typeof(TimelineStrip), "AddFolderLayerButtonBounds")
            .Invoke(strip, [layout])!;
        var folderRequests = 0;
        var drawingRequests = 0;
        strip.AddFolderLayerRequested += (_, _) => folderRequests++;
        strip.AddLayerRequested += (_, _) => drawingRequests++;
        RequireMethod(typeof(TimelineStrip), "OnMouseDown").Invoke(
            strip,
            [new MouseEventArgs(MouseButtons.Left, 1, bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2, 0)]);

        AssertTimeline(folderRequests == 1 && drawingRequests == 0,
            "The timeline header folder button did not request exactly one folder layer.");
        Console.WriteLine("timeline_folder_layer_header_button=ok");
    }

    private static void RunTimelineFolderDisclosureDoubleClickRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        var folderLayer = scene.AddFolderLayer("Folder");
        using var strip = new TimelineStrip(scene) { Size = new Size(760, 240) };
        _ = strip.Handle;

        var layout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(strip, null)!;
        var rowTop = (int)layout.GetType().GetProperty("RowTop")!.GetValue(layout)!;
        var folderTrack = scene.Timeline.Tracks
            .Select((track, index) => (track, index))
            .Single(item => string.Equals(item.track.TargetId, scene.LayerIds[folderLayer], StringComparison.Ordinal)).index;
        var disclosure = (Rectangle)RequireMethod(typeof(TimelineStrip), "LayerGroupDisclosureBounds")
            .Invoke(strip, [folderTrack, rowTop])!;
        var center = new Point(disclosure.Left + disclosure.Width / 2, disclosure.Top + disclosure.Height / 2);
        var renameRequests = 0;
        strip.LayerRenameRequested += (_, _) => renameRequests++;
        RequireMethod(typeof(TimelineStrip), "OnMouseDown").Invoke(strip, [new MouseEventArgs(MouseButtons.Left, 1, center.X, center.Y, 0)]);
        RequireMethod(typeof(TimelineStrip), "OnMouseDoubleClick").Invoke(strip, [new MouseEventArgs(MouseButtons.Left, 2, center.X, center.Y, 0)]);

        AssertTimeline(renameRequests == 0,
            "Repeated clicks on a folder disclosure entered layer rename after the rows were reflowed.");
        Console.WriteLine("timeline_folder_disclosure_double_click_no_rename=ok");
    }

    private static void RunTimelineEditingHighlightRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty(3, 40);
        using var host = new Form
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000), ClientSize = new Size(760, 260)
        };
        using var strip = new TimelineStrip(scene) { Dock = DockStyle.Fill };
        host.Controls.Add(strip);
        host.Show();
        Application.DoEvents();
        var cells = scene.Timeline.Tracks.Take(2)
            .SelectMany(track => Enumerable.Range(2, 7).Select(frame => new TimelineFrameCell(track.Id, frame)))
            .ToArray();
        strip.RestoreSelectionSnapshot(new TimelineSelectionSnapshot(
            cells, cells[0], scene.Timeline.Tracks[0].Id, [], null));
        strip.CurrentFrame = 5;
        var timer = (System.Windows.Forms.Timer)RequireField(typeof(TimelineStrip), "_editingHighlightTimer").GetValue(strip)!;
        AssertTimeline(timer.Enabled == UiMotion.AnimationsEnabled,
            "Editing highlight did not respect the system animation preference.");
        var phase = RequireField(typeof(TimelineStrip), "_editingHighlightPhase");
        phase.SetValue(strip, 0f);
        var layout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(strip, null)!;
        var grid = (Rectangle)layout.GetType().GetProperty("GridBounds")!.GetValue(layout)!;
        var ruler = (Rectangle)layout.GetType().GetProperty("RulerBounds")!.GetValue(layout)!;
        void PaintSurface(Bitmap bitmap, Region region)
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.SetClip(region, System.Drawing.Drawing2D.CombineMode.Replace);
            using var paint = new PaintEventArgs(graphics, Rectangle.Ceiling(region.GetBounds(graphics)));
            RequireMethod(typeof(TimelineStrip), "OnPaint").Invoke(strip, [paint]);
        }
        using var initial = new Bitmap(strip.Width, strip.Height);
        using (var full = new Region(strip.ClientRectangle)) PaintSurface(initial, full);
        var orangePixels = 0;
        for (var y = grid.Top; y < Math.Min(grid.Bottom, initial.Height); y++)
        for (var x = grid.Left + 2 * strip.FrameWidth; x < Math.Min(grid.Right, grid.Left + 9 * strip.FrameWidth); x++)
        {
            var pixel = initial.GetPixel(x, y);
            if (pixel.R > pixel.B + 24 && pixel.R > pixel.G + 12) orangePixels++;
        }
        AssertTimeline(SystemInformation.HighContrast || orangePixels > 12,
            "Selected timeline frames did not receive an orange edge.");
        var modelChanges = 0;
        var selectionChanges = 0;
        scene.Timeline.Changed += (_, _) => modelChanges++;
        strip.FrameSelectionChanged += (_, _) => selectionChanges++;
        strip.CurrentFrameChanged += (_, _) => selectionChanges++;

        if (UiMotion.AnimationsEnabled)
        {
            var invalidated = new List<Rectangle>();
            InvalidateEventHandler capture = (_, args) => invalidated.Add(args.InvalidRect);
            strip.Invalidated += capture;
            RequireField(typeof(TimelineStrip), "_editingHighlightTimestamp").SetValue(strip,
                Stopwatch.GetTimestamp() - Stopwatch.Frequency / 5);
            RequireMethod(typeof(TimelineStrip), "TickEditingHighlight").Invoke(strip, null);
            strip.Invalidated -= capture;
            AssertTimeline((float)phase.GetValue(strip)! > 0 && invalidated.Count > 0
                && invalidated.All(bounds => bounds.Left >= grid.Left - 8 && bounds.Top >= ruler.Top
                    && bounds.Width < strip.Width),
                "Continuous editing feedback failed to advance or repainted unrelated workbench controls.");
            using var incremental = (Bitmap)initial.Clone();
            using (var region = new Region(invalidated[0]))
            {
                foreach (var bounds in invalidated.Skip(1)) region.Union(bounds);
                PaintSurface(incremental, region);
            }
            using var complete = new Bitmap(strip.Width, strip.Height);
            using (var full = new Region(strip.ClientRectangle)) PaintSurface(complete, full);
            var count = checked(strip.Width * strip.Height);
            var beforePixels = new int[count];
            var incrementalPixels = new int[count];
            var completePixels = new int[count];
            CopyBitmapPixels(initial, beforePixels);
            CopyBitmapPixels(incremental, incrementalPixels);
            CopyBitmapPixels(complete, completePixels);
            AssertTimeline(!beforePixels.SequenceEqual(completePixels),
                "Editing highlight advanced time without any visible animation.");
            var differingPixel = -1;
            for (var index = 0; index < count; index++)
            {
                if (incrementalPixels[index] == completePixels[index]) continue;
                differingPixel = index;
                break;
            }
            AssertTimeline(differingPixel < 0,
                "Editing animation left stale pixels: "
                + $"x={differingPixel % strip.Width}, y={differingPixel / strip.Width}, "
                + $"incremental={(differingPixel < 0 ? 0 : incrementalPixels[differingPixel]):X8}, "
                + $"complete={(differingPixel < 0 ? 0 : completePixels[differingPixel]):X8}, "
                + $"invalidated={string.Join(';', invalidated)}.");
        }

        AssertTimeline(modelChanges == 0 && selectionChanges == 0 && strip.CurrentFrame == 5
            && strip.SelectedFrameCells.ToHashSet().SetEquals(cells),
            "Editing highlight animation mutated the document, playhead, or selected frames.");
        strip.Enabled = false;
        AssertTimeline(!timer.Enabled, "Disabled timeline retained a continuous animation timer.");
        strip.Enabled = true;
        strip.Visible = false;
        AssertTimeline(!timer.Enabled, "Hidden timeline retained a continuous animation timer.");
        strip.Visible = true;
        using var resumed = new Bitmap(strip.Width, strip.Height);
        strip.DrawToBitmap(resumed, strip.ClientRectangle);
        AssertTimeline(timer.Enabled == UiMotion.AnimationsEnabled,
            "Showing the timeline failed to resume editing feedback.");
        strip.Dispose();
        AssertTimeline(!timer.Enabled, "Disposed timeline retained its editing timer.");
        Console.WriteLine("timeline_editing_highlight=ok,orange=ok,animation_pixels=ok,local_invalidation=ok,lifecycle=ok,model_unchanged=ok");
    }

    private static void RunTimelineFrameSelectionDragFeedbackRegression()
    {
        foreach (var width in new[] { 760, 480 })
        {
            var scene = new VectorScene();
            scene.CreateEmpty(5, 40);
            using var host = new Form
            {
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
                ClientSize = new Size(width, 240)
            };
            using var strip = new TimelineStrip(scene) { Dock = DockStyle.Fill };
            host.Controls.Add(strip);
            host.Show();
            Application.DoEvents();
            var layout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(strip, null)!;
            var grid = (Rectangle)layout.GetType().GetProperty("GridBounds")!.GetValue(layout)!;
            Point Cell(int frame, int row) => new(
                grid.Left + frame * strip.FrameWidth + strip.FrameWidth / 2,
                grid.Top + row * strip.FrameHeight + strip.FrameHeight / 2);
            void Mouse(string method, Point point) => RequireMethod(typeof(TimelineStrip), method).Invoke(
                strip, [new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)]);
            using var before = new Bitmap(width, 240);
            strip.DrawToBitmap(before, strip.ClientRectangle);
            Mouse("OnMouseDown", Cell(2, 0));
            var events = new List<string>();
            strip.CurrentFrameChanged += (_, _) => events.Add("frame");
            strip.FrameSelectionChanged += (_, _) => events.Add("selection");
            var invalidations = 0;
            strip.Invalidated += (_, _) => invalidations++;
            for (var frame = 3; frame <= 6; frame++) Mouse("OnMouseMove", Cell(frame, 2));
            AssertTimeline(strip.CurrentFrame == 6 && strip.SelectedFrameCells.Count == 15
                && events.Count == 0 && invalidations > 0,
                $"Marquee drag must invalidate its live range without rebuilding the document for each pointer move: frame={strip.CurrentFrame}, cells={strip.SelectedFrameCells.Count}, events={string.Join(',', events)}, invalidations={invalidations}.");
            invalidations = 0;
            for (var repeat = 0; repeat < 100; repeat++) strip.UpdateFrameSelectionFromPointer(Cell(6, 2));
            AssertTimeline(invalidations == 0 && events.Count == 0,
                "Moving within the same timeline cell repeated selection work or repaint requests.");
            using var during = new Bitmap(width, 240);
            strip.DrawToBitmap(during, strip.ClientRectangle);
            var sample = Cell(4, 1);
            AssertTimeline(before.GetPixel(sample.X, sample.Y) != during.GetPixel(sample.X, sample.Y),
                "The selection fill did not become visible before mouse release.");
            // Mouse-up may carry a newer endpoint than the last mouse-move message.
            Mouse("OnMouseUp", Cell(8, 2));
            AssertTimeline(strip.CurrentFrame == 8 && strip.SelectedFrameCells.Count == 21
                && events.SequenceEqual(new[] { "frame", "selection" }) && !strip.Capture,
                "Marquee release lost its final pointer or did not publish frame then selection exactly once.");
            using var after = new Bitmap(width, 240);
            strip.DrawToBitmap(after, strip.ClientRectangle);
            var captureDirectory = Environment.GetEnvironmentVariable("VECTOR_BENCH_TIMELINE_CAPTURE_DIRECTORY");
            if (!string.IsNullOrWhiteSpace(captureDirectory))
            {
                Directory.CreateDirectory(captureDirectory);
                during.Save(Path.Combine(captureDirectory, $"timeline-drag-{width}.png"));
                after.Save(Path.Combine(captureDirectory, $"timeline-release-{width}.png"));
            }
            strip.ClearSelectionFromEmptyArea();
            RequireMethod(typeof(TimelineStrip), "SetFirstVisibleFrame").Invoke(strip, [0, true]);
            Mouse("OnMouseDown", Cell(1, 0));
            events.Clear();
            Mouse("OnMouseMove", Cell(5, 1));
            strip.Capture = false;
            AssertTimeline(events.SequenceEqual(new[] { "frame", "selection" })
                && strip.CurrentFrame == 5 && strip.SelectedFrameCells.Count == 10,
                "Capture loss left the document out of sync with the retained marquee preview.");
            events.Clear();
            strip.SelectSingleFrame(scene.Timeline.Tracks[0].Id, 3);
            AssertTimeline(events.Contains("frame") && events.Contains("selection"),
                "A completed marquee left ordinary selection notifications deferred.");
            var trackId = scene.Timeline.Tracks[0].Id;
            strip.SelectFrameCells([new(trackId, 1), new(trackId, 5)]);
            RequireMethod(typeof(TimelineStrip), "SetFirstVisibleFrame").Invoke(strip, [0, true]);
            Mouse("OnMouseDown", Cell(3, 0));
            Mouse("OnMouseUp", Cell(3, 0));
            AssertTimeline(strip.SelectedFrameCells.SequenceEqual(new[] { new TimelineFrameCell(trackId, 3) }),
                "Clicking a gap in a disjoint selection grabbed unrelated frames.");

            var transforms = new List<TimelineFrameTransformRequestedEventArgs>();
            strip.FrameTransformRequested += (_, request) => transforms.Add(request);
            Mouse("OnMouseDown", Cell(3, 0));
            Mouse("OnMouseMove", Cell(4, 0));
            invalidations = 0;
            Mouse("OnMouseMove", Cell(4, 0) + new Size(1, 0));
            AssertTimeline(invalidations == 0, "Moving within a transform target repainted the preview.");
            Mouse("OnMouseUp", Cell(5, 0));
            AssertTimeline(transforms.Count == 1 && transforms[0].Cells.Count == 1
                && transforms[0].Cells[0].Destination == new TimelineFrameCell(trackId, 5),
                "The transform lost its final mouse-up position or committed more than once.");

            strip.MotionParentingAvailable = strip.MotionParentingVisible = true;
            var parentLayout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(strip, null)!;
            var parentBounds = (Rectangle)RequireMethod(typeof(TimelineStrip), "MotionParentColumnBounds")
                .Invoke(strip, [parentLayout])!;
            var point = new Point(parentBounds.Left + 8, Cell(1, 0).Y);
            Mouse("OnMouseMove", point);
            invalidations = 0;
            Mouse("OnMouseMove", point + new Size(1, 1));
            AssertTimeline(invalidations == 0, "Hovering the same parent row repainted the timeline.");
            Console.WriteLine($"timeline_drag_feedback_{width}=ok");
        }
    }

    private static void AssertDenseTimelineIncrementalPaint(TimelineStrip timelineStrip)
    {
        timelineStrip.CurrentFrame = 44;
        timelineStrip.PerformLayout();
        var onPaint = RequireMethod(
            typeof(TimelineStrip),
            "OnPaint",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        void PaintTimelineSurface(Bitmap target, Region clip)
        {
            using var graphics = Graphics.FromImage(target);
            var clipBounds = Rectangle.Ceiling(clip.GetBounds(graphics));
            graphics.SetClip(clip, System.Drawing.Drawing2D.CombineMode.Replace);
            using var paintArgs = new PaintEventArgs(graphics, clipBounds);
            onPaint.Invoke(timelineStrip, [paintArgs]);
        }

        using var initialFrame = new Bitmap(timelineStrip.ClientSize.Width, timelineStrip.ClientSize.Height);
        using (var initialBackground = Graphics.FromImage(initialFrame))
        {
            initialBackground.Clear(timelineStrip.BackColor);
        }
        using (var fullRegion = new Region(timelineStrip.ClientRectangle))
        {
            PaintTimelineSurface(initialFrame, fullRegion);
        }

        var invalidatedBounds = new List<Rectangle>();
        InvalidateEventHandler captureInvalidation = (_, args) => invalidatedBounds.Add(args.InvalidRect);
        timelineStrip.Invalidated += captureInvalidation;
        timelineStrip.CurrentFrame = 45;
        timelineStrip.Invalidated -= captureInvalidation;
        AssertTimeline(invalidatedBounds.Count > 0, "Dense timeline frame advance did not invalidate its changed pixels.");

        using var incrementalFrame = (Bitmap)initialFrame.Clone();
        using (var invalidRegion = new Region(invalidatedBounds[0]))
        {
            for (var index = 1; index < invalidatedBounds.Count; index++)
            {
                invalidRegion.Union(invalidatedBounds[index]);
            }
            PaintTimelineSurface(incrementalFrame, invalidRegion);
        }

        using var completeFrame = new Bitmap(timelineStrip.ClientSize.Width, timelineStrip.ClientSize.Height);
        using (var completeBackground = Graphics.FromImage(completeFrame))
        {
            completeBackground.Clear(timelineStrip.BackColor);
        }
        using (var fullRegion = new Region(timelineStrip.ClientRectangle))
        {
            PaintTimelineSurface(completeFrame, fullRegion);
        }
        var pixelCount = checked(completeFrame.Width * completeFrame.Height);
        var incrementalPixels = System.Buffers.ArrayPool<int>.Shared.Rent(pixelCount);
        var completePixels = System.Buffers.ArrayPool<int>.Shared.Rent(pixelCount);
        try
        {
            CopyBitmapPixels(incrementalFrame, incrementalPixels);
            CopyBitmapPixels(completeFrame, completePixels);
            for (var index = 0; index < pixelCount; index++)
            {
                if (incrementalPixels[index] == completePixels[index]) continue;
                var x = index % completeFrame.Width;
                var y = index / completeFrame.Width;
                throw new InvalidOperationException(
                    "Dense timeline incremental painting left stale pixels after a selected-frame advance: "
                    + $"x={x}, y={y}, incremental={incrementalPixels[index]:X8}, "
                    + $"complete={completePixels[index]:X8}, invalidated="
                    + string.Join(";", invalidatedBounds.Select(bounds => bounds.ToString()))
                    + ".");
            }
        }
        finally
        {
            System.Buffers.ArrayPool<int>.Shared.Return(incrementalPixels);
            System.Buffers.ArrayPool<int>.Shared.Return(completePixels);
        }

        Console.WriteLine("timeline_dense_playback_incremental_pixels=ok");
    }

    private static void CopyBitmapPixels(Bitmap bitmap, int[] destination)
    {
        var bounds = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(
            bounds,
            System.Drawing.Imaging.ImageLockMode.ReadOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < bitmap.Height; y++)
            {
                var sourceRow = data.Stride >= 0
                    ? IntPtr.Add(data.Scan0, y * data.Stride)
                    : IntPtr.Add(data.Scan0, (bitmap.Height - 1 - y) * -data.Stride);
                System.Runtime.InteropServices.Marshal.Copy(
                    sourceRow,
                    destination,
                    y * bitmap.Width,
                    bitmap.Width);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static void RunTimelineExposureRegression()
    {
        var timeline = new AnimationTimeline();
        timeline.SynchronizeTracks(["layer-a"], defaultDuration: 12);
        var track = timeline.FindTrackByTargetId("layer-a")
            ?? throw new InvalidOperationException("Timeline did not create the requested track.");

        var first = timeline.EvaluateExposure(track.Id, 0);
        var held = timeline.EvaluateTargetExposure("layer-a", 5);
        AssertTimeline(
            first.IsKeyframe
            && first.HasContent
            && first.SourceKind == TimelineKeyframeKind.Populated
            && first.SourceKeyframeFrame == 0
            && held.HasContent
            && !held.IsKeyframe
            && held.SourceKeyframeFrame == 0
            && held.EndFrame == 11,
            "Populated keyframe content was not held through the track duration.");

        AssertTimeline(timeline.InsertBlankKeyframe(track.Id, 6), "F7 did not insert a blank keyframe.");
        var beforeBlank = timeline.EvaluateExposure(track.Id, 5);
        var blank = timeline.EvaluateExposure(track.Id, 6);
        var heldBlank = timeline.EvaluateExposure(track.Id, 8);
        AssertTimeline(
            beforeBlank.HasContent
            && beforeBlank.EndFrame == 5
            && blank.IsKeyframe
            && !blank.HasContent
            && blank.SourceKind == TimelineKeyframeKind.Blank
            && heldBlank.SourceKeyframeFrame == 6
            && !heldBlank.HasContent,
            "Blank keyframe exposure did not replace and hold over populated content.");

        AssertTimeline(timeline.InsertKeyframe(track.Id, 9), "F6 did not insert a populated keyframe.");
        var populated = timeline.EvaluateExposure(track.Id, 9);
        AssertTimeline(
            populated.IsKeyframe
            && populated.HasContent
            && populated.SourceKind == TimelineKeyframeKind.Populated,
            "F6 keyframe did not evaluate as populated content.");

        AssertTimeline(timeline.InsertKeyframe(track.Id, 6), "F6 did not replace a blank keyframe.");
        AssertTimeline(timeline.EvaluateExposure(track.Id, 6).HasContent, "F6 replacement remained blank.");
        AssertTimeline(timeline.InsertBlankKeyframe(track.Id, 6), "F7 did not replace a populated keyframe.");
        AssertTimeline(!timeline.EvaluateExposure(track.Id, 6).HasContent, "F7 replacement remained populated.");

        AssertTimeline(timeline.ClearKeyframe(track.Id, 6), "Shift+F6 did not clear the keyframe marker.");
        var cleared = timeline.EvaluateExposure(track.Id, 6);
        AssertTimeline(
            cleared.HasContent
            && !cleared.IsKeyframe
            && cleared.SourceKeyframeFrame == 0
            && cleared.EndFrame == 8,
            "Clearing a keyframe did not restore the preceding held exposure.");
        AssertTimeline(!timeline.ClearKeyframe(track.Id, 6), "Clearing a missing keyframe reported a change.");

        var extendedScene = new VectorScene();
        extendedScene.CreateEmpty(2, 8);
        var extendedTracks = extendedScene.Timeline.Tracks;
        extendedScene.Timeline.InsertKeyframe(extendedTracks[0].Id, 0);
        using var extendedStrip = new TimelineStrip(extendedScene) { Size = new Size(760, 240), EndFrame = 3 };
        extendedStrip.SelectSingleFrame(extendedTracks[0].Id, 40);
        foreach (var extendedTrack in extendedTracks)
        {
            var keyframes = extendedTrack.Keyframes.ToArray();
            var layer = Array.IndexOf(extendedScene.LayerIds, extendedTrack.TargetId);
            AssertTimeline(extendedScene.InsertTimelineFrame(layer, 40)
                && extendedTrack.Duration == 41
                && extendedTrack.Keyframes.SequenceEqual(keyframes)
                && extendedTrack.EvaluateExposure(40).SourceKeyframeFrame == 0,
                "A distant ordinary-frame insertion did not extend the existing exposure without adding a keyframe.");
        }
        AssertTimeline(extendedStrip.EndFrame == 3
            && extendedStrip.SelectedFrameCells.SequenceEqual([new TimelineFrameCell(extendedTracks[0].Id, 40)]),
            "A distant ordinary-frame insertion changed the custom playback range or lost its target selection.");
        var layout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(extendedStrip, null)!;
        var maximumFirstFrame = (int)RequireMethod(typeof(TimelineStrip), "MaximumFirstVisibleFrame")
            .Invoke(extendedStrip, [layout])!;
        AssertTimeline(maximumFirstFrame >= 40,
            "The timeline could not scroll to an extended exposure beyond the playback end.");
        var trackLeft = (int)layout.GetType().GetProperty("TrackLeft")!.GetValue(layout)!;
        var rowTop = (int)layout.GetType().GetProperty("RowTop")!.GetValue(layout)!;
        var cellWidth = (int)RequireField(typeof(TimelineStrip), "_frameCellWidth").GetValue(extendedStrip)!;
        var rowHeight = (int)RequireField(typeof(TimelineStrip), "_rowHeight").GetValue(extendedStrip)!;
        var sampleX = trackLeft + 10 * cellWidth + cellWidth / 2;
        var bandTop = Math.Max((int)RequireMethod(typeof(TimelineStrip), "ScaleTimelineMetric")
            .Invoke(extendedStrip, [3])!, rowHeight / 4);
        using var shortenedPlayback = new Bitmap(extendedStrip.Width, extendedStrip.Height);
        using (var graphics = Graphics.FromImage(shortenedPlayback))
        using (var paint = new PaintEventArgs(graphics, extendedStrip.ClientRectangle))
            RequireMethod(typeof(TimelineStrip), "OnPaint").Invoke(extendedStrip, [paint]);
        extendedStrip.EndFrame = 40;
        using var fullPlayback = new Bitmap(extendedStrip.Width, extendedStrip.Height);
        using (var graphics = Graphics.FromImage(fullPlayback))
        using (var paint = new PaintEventArgs(graphics, extendedStrip.ClientRectangle))
            RequireMethod(typeof(TimelineStrip), "OnPaint").Invoke(extendedStrip, [paint]);
        for (var row = 0; row < extendedTracks.Count; row++)
        {
            var sampleY = rowTop + row * rowHeight + bandTop;
            AssertTimeline(shortenedPlayback.GetPixel(sampleX, sampleY).ToArgb()
                == fullPlayback.GetPixel(sampleX, sampleY).ToArgb()
                && shortenedPlayback.GetPixel(sampleX, sampleY).ToArgb()
                    != shortenedPlayback.GetPixel(sampleX, sampleY - 2).ToArgb(),
                "A custom playback end hid the populated or blank exposure extended by a distant ordinary-frame insertion.");
        }
    }

    private static void RunTimelineShortcutAdvanceRegression()
    {
        var timeline = new AnimationTimeline();
        timeline.SynchronizeTracks(["layer-a"], defaultDuration: 20);
        var track = timeline.FindTrackByTargetId("layer-a")
            ?? throw new InvalidOperationException("Timeline shortcut advance setup lost its track.");
        timeline.InsertBlankKeyframe(track.Id, 8);
        var source = new TimelineFrameCell("layer-a", 12);
        var target = MainForm.AdvanceTimelineKeyframeShortcutCell(source);
        AssertTimeline(
            target.TrackId == source.TrackId && target.Frame == 13,
            "Timeline keyframe insertion could not advance the playhead cell.");
        AssertTimeline(
            MainForm.AdvanceTimelineKeyframeShortcutCell(new TimelineFrameCell("layer-a", int.MaxValue - 1))
                == new TimelineFrameCell("layer-a", int.MaxValue - 1),
            "F6/F7 shortcut frame advance overflowed at the maximum supported frame.");
        AssertTimeline(
            MainForm.TimelineKeyframeInsertionShouldAdvance(timeline, new TimelineFrameCell(track.Id, 0))
            && !MainForm.TimelineKeyframeInsertionShouldAdvance(timeline, new TimelineFrameCell(track.Id, 4))
            && MainForm.TimelineKeyframeInsertionShouldAdvance(timeline, new TimelineFrameCell(track.Id, 8))
            && !MainForm.TimelineKeyframeInsertionShouldAdvance(timeline, new TimelineFrameCell(track.Id, 20))
            && MainForm.TimelineCellIsBeyondTrackEnd(timeline, new TimelineFrameCell(track.Id, 20))
            && !MainForm.TimelineKeyframeInsertionShouldAdvance(timeline, new TimelineFrameCell("missing", 0)),
            "F6/F7 did not distinguish keyframes, held exposure, and space beyond the track end before moving the playhead.");
        AssertTimeline(
            MainForm.TimelineCellIsAtTrackEnd(timeline, new TimelineFrameCell(track.Id, 19))
            && !MainForm.TimelineCellIsAtTrackEnd(timeline, new TimelineFrameCell(track.Id, 18))
            && !MainForm.TimelineCellIsAtTrackEnd(timeline, new TimelineFrameCell(track.Id, 20)),
            "F6/F7 did not identify the existing final timeline frame independently from frames beyond the track.");
        AssertTimeline(
            MainForm.ResolveTimelineKeyframeInsertionCell(
                timeline,
                track.Id,
                19,
                new TimelineFrameCell(track.Id, 53)) == new TimelineFrameCell(track.Id, 53)
            && MainForm.ResolveTimelineKeyframeInsertionCell(
                timeline,
                track.Id,
                4,
                new TimelineFrameCell(track.Id, 12)) == new TimelineFrameCell(track.Id, 4)
            && MainForm.ResolveTimelineKeyframeInsertionCell(
                timeline,
                track.Id,
                7,
                new TimelineFrameCell("other-track", 53)) == new TimelineFrameCell(track.Id, 7),
            "F6/F7 did not preserve an intentional active-layer selection beyond the track end or reject a stale selection.");

        var independentTimeline = new AnimationTimeline();
        independentTimeline.SynchronizeTracks(["edited", "selected", "untouched"], defaultDuration: 4);
        var editedTrack = independentTimeline.FindTrackByTargetId("edited")
            ?? throw new InvalidOperationException("Independent keyframe duration setup lost its edited track.");
        var selectedTrack = independentTimeline.FindTrackByTargetId("selected")
            ?? throw new InvalidOperationException("Independent keyframe duration setup lost its second selected track.");
        var untouchedTrack = independentTimeline.FindTrackByTargetId("untouched")
            ?? throw new InvalidOperationException("Independent keyframe duration setup lost its untouched track.");
        MainForm.EnsureTimelineCellFramesExist(
            independentTimeline,
            [new TimelineFrameCell(editedTrack.Id, 8)]);
        AssertTimeline(
            editedTrack.Duration == 9
            && selectedTrack.Duration == 4
            && untouchedTrack.Duration == 4,
            "Single-layer keyframe insertion forced unrelated timeline tracks to the same duration.");
        MainForm.EnsureTimelineCellFramesExist(
            independentTimeline,
            [new TimelineFrameCell(editedTrack.Id, 10), new TimelineFrameCell(selectedTrack.Id, 6)],
            trailingFrames: 1);
        AssertTimeline(
            editedTrack.Duration == 12
            && selectedTrack.Duration == 8
            && untouchedTrack.Duration == 4,
            "Multi-layer keyframe insertion extended an unselected timeline track.");
        var feedbackStyles = Enum.GetValues<TimelineCommand>()
            .Where(command => command is not (TimelineCommand.ConvertToKeyframes
                or TimelineCommand.ConvertToBlankKeyframes or TimelineCommand.ClearFrames))
            .Select(TimelineStrip.ResolveCommandFeedbackStyle)
            .ToArray();
        AssertTimeline(
            feedbackStyles.Select(style => style.Motion).Distinct().Count() == feedbackStyles.Length
            && feedbackStyles.All(style => style.DurationMilliseconds is >= 180 and <= 500)
            && feedbackStyles.All(style => style.Color.A == 255),
            "Timeline commands did not retain distinct, bounded UI feedback motions.");
        AssertTimeline(
            TimelineStrip.ResolveCommandFeedbackStyle(TimelineCommand.ConvertToKeyframes)
                == TimelineStrip.ResolveCommandFeedbackStyle(TimelineCommand.InsertKeyframes)
            && TimelineStrip.ResolveCommandFeedbackStyle(TimelineCommand.ConvertToBlankKeyframes)
                == TimelineStrip.ResolveCommandFeedbackStyle(TimelineCommand.InsertBlankKeyframes)
            && TimelineStrip.ResolveCommandFeedbackStyle(TimelineCommand.ClearFrames)
                == TimelineStrip.ResolveCommandFeedbackStyle(TimelineCommand.ClearKeyframes),
            "Timeline conversions and clears did not retain the feedback of the matching edit.");

        var reverseCells = new[]
        {
            new TimelineFrameCell("track-a", 2),
            new TimelineFrameCell("track-a", 3),
            new TimelineFrameCell("track-a", 4),
            new TimelineFrameCell("track-b", 6),
            new TimelineFrameCell("track-b", 7)
        };
        var reverseClipboard = reverseCells
            .Select((cell, index) => new TimelineClipboardCell(
                index,
                cell.Frame - 2,
                -1,
                cell.Frame,
                index == 2 ? TimelineKeyframeKind.Populated : TimelineKeyframeKind.Blank,
                new Dictionary<string, InstanceFrameState>()))
            .ToArray();
        var reversedClipboard = MainForm.ReverseTimelineClipboardCells(reverseCells, reverseClipboard);
        AssertTimeline(
            TimelineStrip.CanReverseFrameSelection(reverseCells)
            && !TimelineStrip.CanReverseFrameSelection(
                [new TimelineFrameCell("track-a", 2), new TimelineFrameCell("track-b", 2)])
            && reversedClipboard.Length == reverseClipboard.Length
            && reversedClipboard.Select(cell => cell.FrameOffset).SequenceEqual([2, 1, 0, 5, 4])
            && reversedClipboard[2].Kind == TimelineKeyframeKind.Populated
            && reversedClipboard[3].SourceFrame == reverseClipboard[3].SourceFrame,
            "Reverse Frames did not mirror each track's selected range while preserving source cell data.");

        var addedLayerFeedback = TimelineStrip.ResolveLayerFeedbackStyle(TimelineLayerFeedbackKind.Add);
        var removedLayerFeedback = TimelineStrip.ResolveLayerFeedbackStyle(TimelineLayerFeedbackKind.Remove);
        AssertTimeline(
            addedLayerFeedback.Color != removedLayerFeedback.Color
            && addedLayerFeedback.DurationMilliseconds is >= 250 and <= 500
            && removedLayerFeedback.DurationMilliseconds is >= 250 and <= 500,
            "Timeline layer addition and removal did not retain distinct, bounded UI feedback styles.");

        var blankRangePlans = MainForm.ResolveTimelineBlankKeyframeRangePlans([0, 1, 2, 5, 7, 8]);
        AssertTimeline(
            blankRangePlans.Count == 3
            && blankRangePlans[0].ExtensionFrames.SequenceEqual([1])
            && blankRangePlans[0].BlankFrame == 2
            && blankRangePlans[1].ExtensionFrames.Length == 0
            && blankRangePlans[1].BlankFrame == 5
            && blankRangePlans[2].ExtensionFrames.SequenceEqual([7])
            && blankRangePlans[2].BlankFrame == 8,
            "Multi-frame F7 selection did not reserve only the final frame of each range for a blank keyframe.");

        var firstInstance = new DrawingObjectInstanceDefinition { Id = "instance-a" };
        var primaryInstance = new DrawingObjectInstanceDefinition { Id = "instance-b" };
        var restoredSelection = MainForm.ResolveTimelineInstanceSelection(
            [firstInstance, primaryInstance],
            ["missing-instance", primaryInstance.Id, firstInstance.Id],
            primaryInstance.Id);
        AssertTimeline(
            restoredSelection.Instances.SequenceEqual([firstInstance, primaryInstance])
            && ReferenceEquals(restoredSelection.Primary, primaryInstance),
            "F6 did not restore the selected drawing-object instances by stable ID after advancing the frame.");
    }

    private static void RunTimelineUndoPlayheadRegression()
    {
        var shortcut = RequireMethod(typeof(MainForm), "HandleTimelineShortcut");
        var undo = RequireMethod(typeof(MainForm), "UndoLastEdit");
        var frameField = RequireField(typeof(MainForm), "_frame");
        var timelineField = RequireField(typeof(MainForm), "_timeline");

        using var form = new MainForm();
        var timelineStrip = timelineField.GetValue(form) as TimelineStrip
            ?? throw new InvalidOperationException("Timeline undo regression did not find the timeline control.");
        var trackId = timelineStrip.Context.Timeline.Tracks[0].Id;
        timelineStrip.SelectSingleFrame(trackId, 0);
        var initialFrame = (int)(frameField.GetValue(form) ?? -1);
        var initialSelection = timelineStrip.SelectedFrameCells.ToArray();
        var initialKeyframeCount = timelineStrip.Context.Timeline.Tracks[0].Keyframes.Count;
        var inserted = shortcut.Invoke(form, new object[] { Keys.F6 }) is true;
        var insertedFrame = (int)(frameField.GetValue(form) ?? -1);
        var insertedSelection = timelineStrip.SelectedFrameCells.ToArray();
        var insertedKeyframeCount = timelineStrip.Context.Timeline.Tracks[0].Keyframes.Count;
        var undone = undo.Invoke(form, null) is true;
        var restoredFrame = (int)(frameField.GetValue(form) ?? -1);
        var restoredSelection = timelineStrip.SelectedFrameCells.ToArray();
        var restoredKeyframeCount = timelineStrip.Context.Timeline.Tracks[0].Keyframes.Count;

        AssertTimeline(
            inserted
            && insertedFrame == initialFrame + 1
            && insertedSelection.SequenceEqual([new TimelineFrameCell(trackId, initialFrame + 1)])
            && insertedKeyframeCount == initialKeyframeCount + 1,
            "F6 undo regression did not insert a keyframe and advance the playhead selection.");
        AssertTimeline(
            undone
            && restoredFrame == initialFrame
            && restoredSelection.SequenceEqual(initialSelection)
            && restoredKeyframeCount == initialKeyframeCount,
            "Undoing F6 did not restore the inserted keyframe, playhead, and frame selection.");

        var blankInserted = shortcut.Invoke(form, new object[] { Keys.F7 }) is true;
        var blankInsertedFrame = (int)(frameField.GetValue(form) ?? -1);
        var blankInsertedSelection = timelineStrip.SelectedFrameCells.ToArray();
        var blankInsertedKeyframeCount = timelineStrip.Context.Timeline.Tracks[0].Keyframes.Count;
        var blankUndone = undo.Invoke(form, null) is true;
        var blankRestoredFrame = (int)(frameField.GetValue(form) ?? -1);
        var blankRestoredSelection = timelineStrip.SelectedFrameCells.ToArray();
        var blankRestoredKeyframeCount = timelineStrip.Context.Timeline.Tracks[0].Keyframes.Count;
        AssertTimeline(
            blankInserted
            && blankInsertedFrame == initialFrame + 1
            && blankInsertedSelection.SequenceEqual([new TimelineFrameCell(trackId, initialFrame + 1)])
            && blankInsertedKeyframeCount == initialKeyframeCount + 1,
            "F7 undo regression did not insert a blank keyframe and advance the playhead selection.");
        AssertTimeline(
            blankUndone
            && blankRestoredFrame == initialFrame
            && blankRestoredSelection.SequenceEqual(initialSelection)
            && blankRestoredKeyframeCount == initialKeyframeCount,
            "Undoing F7 did not restore the blank keyframe, playhead, and frame selection.");

        RunSceneTweenCurveDeferredCommitRegression(form, timelineStrip, undo);
    }

    private static void RunTimelineTailKeyframeInsertionRegression()
    {
        var projectField = RequireField(typeof(MainForm), "_project");
        var shortcut = RequireMethod(typeof(MainForm), "HandleTimelineShortcut");
        var timelineField = RequireField(typeof(MainForm), "_timeline");
        var frameField = RequireField(typeof(MainForm), "_frame");
        var applyPlaybackSettings = RequireMethod(
            typeof(MainForm),
            "ApplyProjectPlaybackSettingsToCurrentContext",
            Type.EmptyTypes);
        var syncTimelineFrameRange = RequireMethod(
            typeof(MainForm),
            "SyncTimelineFrameRange",
            Type.EmptyTypes);

        using var form = new MainForm();
        var project = projectField.GetValue(form) as VectorProject
            ?? throw new InvalidOperationException("Timeline tail keyframe regression did not find the project.");
        var timelineStrip = timelineField.GetValue(form) as TimelineStrip
            ?? throw new InvalidOperationException("Timeline tail keyframe regression did not find the timeline control.");
        var drawingObject = timelineStrip.Context as DrawingObjectDefinition
            ?? throw new InvalidOperationException("Timeline tail keyframe regression did not find the drawing context.");
        drawingObject.Scene.EditFrame = 0;
        drawingObject.Scene.AddObject(
            0,
            new PointF(20, 20),
            new SizeF(40, 40),
            0,
            0,
            Color.Teal,
            4,
            ShapeKind.Rectangle);
        var track = timelineStrip.Context.Timeline.Tracks[0];
        var shortened = false;
        foreach (var item in timelineStrip.Context.Timeline.Tracks.ToArray())
        {
            shortened |= timelineStrip.Context.Timeline.SetTrackDuration(item.Id, 4);
        }
        AssertTimeline(
            shortened && track.Duration == 4,
            "Timeline tail keyframe regression could not shorten its fixture track.");
        project.TrySetPlaybackRange(0, 3);
        applyPlaybackSettings.Invoke(form, null);
        syncTimelineFrameRange.Invoke(form, null);
        timelineStrip.RefreshTimeline();
        timelineStrip.SelectSingleFrame(track.Id, 3);

        var durationBeforeTailInsert = track.Duration;
        var insertedAtHeldTail = shortcut.Invoke(form, new object[] { Keys.F6 }) is true;
        var heldTail = track.EvaluateExposure(3);
        AssertTimeline(
            insertedAtHeldTail
            && durationBeforeTailInsert == 4
            && track.Duration == durationBeforeTailInsert
            && heldTail.IsKeyframe
            && heldTail.HasContent
            && (int)(frameField.GetValue(form) ?? -1) == 3,
            $"F6 at a held tail frame extended the timeline instead of using the existing final frame: "
            + $"before={durationBeforeTailInsert}, after={track.Duration}, key={heldTail.IsKeyframe}, "
            + $"content={heldTail.HasContent}, frame={(int)(frameField.GetValue(form) ?? -1)}.");

        timelineStrip.SelectSingleFrame(track.Id, 3);
        var insertedAfterTailKey = shortcut.Invoke(form, new object[] { Keys.F6 }) is true;
        var nextFrame = track.EvaluateExposure(4);
        AssertTimeline(
            insertedAfterTailKey
            && track.Duration == durationBeforeTailInsert + 1
            && nextFrame.IsKeyframe
            && nextFrame.HasContent
            && (int)(frameField.GetValue(form) ?? -1) == 4,
            "F6 at an existing tail keyframe did not extend one frame and insert the next keyframe.");

        Console.WriteLine("timeline_tail_keyframe_insertion=ok");
    }

    private static void RunSceneShotClipboardRegression()
    {
        using var form = new MainForm();
        ConfigureExperimental3DForRegression(form);
        var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var scene = project.Scenes[0];
        var shot = scene.AddShot("Clipboard camera", 20, "", null);
        AssertTimeline(scene.TryEvaluateShotSettings(shot.Id, 0, out var firstFraming),
            "Camera frame move fixture has no preceding framing.");
        scene.InsertShotTimelineKeyframe(shot.Id, 4);
        var settings = shot.Settings with { X = 431, Y = -82, FocalLength = 91 };
        scene.UpdateShotAtFrame(shot.Id, 4, settings);
        var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        tabs.SelectedView = WorkspaceView.SceneEditor;
        Application.DoEvents();
        tabs.SelectedView = WorkspaceView.ShotDirector;
        Application.DoEvents();
        var strip = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
        var track = scene.Timeline.FindTrackByTargetId(shot.Id)!;
        var copy = RequireMethod(typeof(MainForm), "CopyTimelineFrames");
        var paste = RequireMethod(typeof(MainForm), "PasteTimelineFrames");
        var undo = RequireMethod(typeof(MainForm), "UndoLastEdit");
        var redo = RequireMethod(typeof(MainForm), "RedoLastEdit");
        AssertTimeline(copy.Invoke(form, [new[] { new TimelineFrameCell(track.Id, 4) }, false]) is true
            && paste.Invoke(form, [new[] { new TimelineFrameCell(track.Id, 8) }, TimelineCommand.PasteFrames, null]) is true
            && scene.TryEvaluateShotSettings(shot.Id, 8, out var pasted) && pasted == settings,
            "Camera frame paste lost its framing settings.");
        AssertTimeline(undo.Invoke(form, null) is true && !scene.FindShotTrack(shot.Id)!.EvaluateExposure(8).IsKeyframe
            && redo.Invoke(form, null) is true
            && scene.TryEvaluateShotSettings(shot.Id, 8, out var redone) && redone == settings,
            "Camera frame paste did not undo and redo its framing settings.");
        var moved = RequireMethod(typeof(MainForm), "TransformTimelineFrames").Invoke(form,
            [new TimelineFrameTransformRequestedEventArgs(TimelineFrameTransformMode.Move,
                [new(new(track.Id, 4), new(track.Id, 12))])]) is true;
        var gap = scene.FindShotTrack(shot.Id)!.EvaluateExposure(4);
        AssertTimeline(moved && !gap.IsKeyframe && gap.SourceKeyframeFrame == 0
            && scene.TryEvaluateShotSettings(shot.Id, 4, out var held) && held == firstFraming,
            "Moving a camera keyframe did not extend the preceding camera exposure through the gap.");
        AssertTimeline(scene.FindShotTrack(shot.Id)!.EvaluateExposure(12).IsKeyframe
            && scene.TryEvaluateShotSettings(shot.Id, 12, out var destination) && destination == settings,
            "Moving a camera keyframe did not preserve its framing at the destination.");
        AssertTimeline(undo.Invoke(form, null) is true
            && scene.TryEvaluateShotSettings(shot.Id, 4, out var restored) && restored == settings
            && !scene.FindShotTrack(shot.Id)!.EvaluateExposure(12).IsKeyframe,
            "Undoing a camera frame move did not restore its source framing.");
        AssertTimeline(redo.Invoke(form, null) is true
            && !scene.FindShotTrack(shot.Id)!.EvaluateExposure(4).IsKeyframe
            && scene.TryEvaluateShotSettings(shot.Id, 4, out var heldAgain) && heldAgain == firstFraming
            && scene.TryEvaluateShotSettings(shot.Id, 12, out var movedAgain) && movedAgain == settings,
            "Redoing a camera frame move lost its framing.");
        Console.WriteLine("camera_frame_clipboard_history=ok");
    }

    private static void RunSymbolDeletionHistoryRegression()
    {
        using var form = new MainForm();
        var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        tabs.SelectedView = WorkspaceView.BasicDrawing;
        Application.DoEvents();
        var symbol = project.DrawingObjects[0];
        var keeper = project.AddDrawingObject("Deletion keeper");
        project.TryAddDrawingObjectInstance(keeper.Id, symbol.Id, new PointF(15, 25), out var nested);
        project.TryAddSceneInstance(project.Scenes[0].Id, symbol.Id, new PointF(30, 40), 0, out var placed);
        var before = symbol.Scene.CreateSnapshot();
        RequireMethod(typeof(MainForm), "PushUndoSnapshot").Invoke(form,
            [before, symbol, null, null, null, null, null, null, null]);
        symbol.Scene.AddObject(0, PointF.Empty, new SizeF(20, 20), 0, 0, Color.Coral, 0, ShapeKind.Rectangle);
        var delete = RequireMethod(typeof(MainForm), "CommitDrawingObjectDeletion");
        var undo = RequireMethod(typeof(MainForm), "UndoLastEdit");
        var redo = RequireMethod(typeof(MainForm), "RedoLastEdit");
        AssertTimeline(delete.Invoke(form, [symbol.Id]) is true
            && !project.DrawingObjects.Contains(symbol) && keeper.Instances.Count == 0,
            "Deleting a symbol did not remove its placements.");
        var keeperBefore = keeper.Scene.CreateSnapshot();
        RequireMethod(typeof(MainForm), "PushUndoSnapshot").Invoke(form,
            [keeperBefore, keeper, null, null, null, null, null, null, null]);
        keeper.Scene.AddObject(0, PointF.Empty, new SizeF(25, 25), 0, 0, Color.Teal, 0, ShapeKind.Rectangle);
        AssertTimeline(undo.Invoke(form, null) is true && keeper.Scene.ObjectCount == keeperBefore.ObjectCount,
            "Undo after deleting the active symbol targeted the wrong replacement symbol.");
        AssertTimeline(undo.Invoke(form, null) is true && project.DrawingObjects.Contains(symbol)
            && keeper.Instances.Any(instance => instance.Id == nested!.Id)
            && project.Scenes[0].Instances.Any(instance => instance.Id == placed!.Id),
            "Undoing symbol deletion did not restore the same symbol and reference identities.");
        AssertTimeline(redo.Invoke(form, null) is true && !project.DrawingObjects.Contains(symbol)
            && undo.Invoke(form, null) is true && undo.Invoke(form, null) is true
            && symbol.Scene.ObjectCount == before.ObjectCount,
            "Symbol deletion lost redo support or discarded earlier drawing undo history.");
        Console.WriteLine("symbol_deletion_history=ok");
    }

    private static void RunSceneShotTimelineUndoRegression()
    {
        var projectField = RequireField(typeof(MainForm), "_project");
        var workspaceTabsField = RequireField(typeof(MainForm), "_workspaceTabs");
        var timelineField = RequireField(typeof(MainForm), "_timeline");
        var shortcut = RequireMethod(typeof(MainForm), "HandleTimelineShortcut");
        var undo = RequireMethod(typeof(MainForm), "UndoLastEdit");

        using var form = new MainForm();
        ConfigureExperimental3DForRegression(form);
        var project = projectField.GetValue(form) as VectorProject
            ?? throw new InvalidOperationException("Camera timeline undo regression did not find the project.");
        var scene = project.Scenes[0];
        var sceneLayerTrack = scene.Timeline.FindTrackByTargetId(scene.Layers[0].Id)
            ?? throw new InvalidOperationException("Camera timeline undo regression lost the scene layer track.");
        scene.Timeline.SetTrackDuration(sceneLayerTrack.Id, 12);
        var shot = scene.AddShot("Undo camera", 12, "", null);
        scene.SynchronizeTimelineTracks();

        var start = new SceneShotSettings(
            CameraProjection.Perspective,
            new Vector3(-80f, 35f, -900f),
            new Vector3(8f, -12f, 4f),
            70f,
            28_000f);
        var end = new SceneShotSettings(
            CameraProjection.Perspective,
            new Vector3(140f, -65f, -520f),
            new Vector3(22f, 18f, 46f),
            155f,
            18_000f);
        AssertTimeline(
            scene.UpdateShotAtFrame(shot.Id, 0, start)
            && scene.InsertShotTimelineKeyframe(shot.Id, 4)
            && scene.UpdateShotAtFrame(shot.Id, 4, end),
            "Camera timeline undo regression could not prepare a populated Transform keyframe.");

        var workspaceTabs = workspaceTabsField.GetValue(form) as WorkspaceTabs
            ?? throw new InvalidOperationException("Camera timeline undo regression did not find workspace tabs.");
        workspaceTabs.SelectedView = WorkspaceView.SceneEditor;
        Application.DoEvents();
        workspaceTabs.SelectedView = WorkspaceView.ShotDirector;
        Application.DoEvents();

        var timeline = timelineField.GetValue(form) as TimelineStrip
            ?? throw new InvalidOperationException("Camera timeline undo regression did not find the timeline control.");
        var track = timeline.Context.Timeline.FindTrackByTargetId(shot.Id)
            ?? throw new InvalidOperationException("Camera timeline undo regression lost the camera track after binding.");
        timeline.SelectSingleFrame(track.Id, 4);

        var layersBeforeDirectorCommands = scene.CreateLayerSnapshot();
        var layerOrderBeforeDirectorCommands = scene.Layers.Select(layer => layer.Id).ToArray();
        var timelineTracksBeforeDirectorCommands = scene.Timeline.Tracks
            .Select(item => (item.Id, item.TargetId, item.Duration, Keys: item.Keyframes.ToArray(), Tweens: item.Tweens.ToArray()))
            .ToArray();
        void InvokeNoArgs(string name) => RequireMethod(typeof(MainForm), name, Type.EmptyTypes).Invoke(form, null);
        InvokeNoArgs("AddTimelineFolderLayer");
        InvokeNoArgs("AddTimelineMaskLayer");
        InvokeNoArgs("MoveTimelineLayerOutOfMask");
        InvokeNoArgs("RenameTimelineLayer");
        InvokeNoArgs("ToggleTimelineLayerLock");
        InvokeNoArgs("ToggleAllTimelineLayerVisibility");
        InvokeNoArgs("ToggleAllTimelineLayerLocks");
        InvokeNoArgs("ToggleTimelineLayerOutline");
        InvokeNoArgs("ToggleAllTimelineLayerOutlines");
        InvokeNoArgs("ChooseTimelineLayerColor");
        RequireMethod(typeof(MainForm), "MoveTimelineLayer", [
            typeof(string), typeof(string), typeof(TimelineLayerDropPlacement), typeof(bool)
        ]).Invoke(form, [
            sceneLayerTrack.Id,
            track.Id,
            TimelineLayerDropPlacement.Before,
            false
        ]);
        RequireMethod(typeof(MainForm), "ApplySelectedLayerBlendMode", [typeof(LayerBlendMode)])
            .Invoke(form, [LayerBlendMode.Multiply]);
        var layersUnchanged = scene.CreateLayerSnapshot().Layers.SequenceEqual(layersBeforeDirectorCommands.Layers)
            && scene.Layers.Select(layer => layer.Id).SequenceEqual(layerOrderBeforeDirectorCommands);
        var currentTimelineTracks = scene.Timeline.Tracks;
        var timelineUnchanged = currentTimelineTracks.Count == timelineTracksBeforeDirectorCommands.Length
            && currentTimelineTracks.Select((item, index) => (item, index)).All(pair =>
            {
                var before = timelineTracksBeforeDirectorCommands[pair.index];
                return pair.item.Id == before.Id
                    && pair.item.TargetId == before.TargetId
                    && pair.item.Duration == before.Duration
                    && pair.item.Keyframes.SequenceEqual(before.Keys)
                    && pair.item.Tweens.SequenceEqual(before.Tweens);
            });
        AssertTimeline(
            layersUnchanged && timelineUnchanged,
            "Director mode exposed a path that modified ordinary scene layers or their timeline tracks.");

        var cleared = shortcut.Invoke(form, new object[] { Keys.Shift | Keys.F6 }) is true;
        var clearEvaluated = scene.TryEvaluateShotSettings(shot.Id, 4, out var clearSettings);
        var undone = undo.Invoke(form, null) is true;
        var restored = scene.TryEvaluateShotSettings(shot.Id, 4, out var restoredSettings);
        AssertTimeline(
            cleared
            && clearEvaluated
            && clearSettings == start
            && undone
            && restored
            && restoredSettings == end,
            "Undoing a camera keyframe clear did not restore the camera Transform and lens state.");

        // Invoke the keyboard route, not just the history implementation.
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-30000, -30000);
        form.Show();
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var director = (ShotDirectorPanel)RequireField(typeof(MainForm), "_shotDirectorPanel").GetValue(form)!;
        var button = (Button)RequireField(typeof(ShotDirectorPanel), "_addShotButton").GetValue(director)!;
        var nameEditor = (ModernTextInput)RequireField(typeof(ShotDirectorPanel), "_nameEditor").GetValue(director)!;
        var editor = nameEditor.Controls.OfType<TextBox>().Single();
        var command = RequireMethod(typeof(MainForm), "ProcessCmdKey", [typeof(Message).MakeByRefType(), typeof(Keys)]);
        foreach (Control focus in new Control[] { stage, button, timeline })
        {
            timeline.SelectSingleFrame(track.Id, 4);
            AssertTimeline(shortcut.Invoke(form, [Keys.Shift | Keys.F6]) is true, "Camera key clear was not handled.");
            AssertTimeline(focus.Focus(), "Director undo fixture could not focus the requested control.");
            Application.DoEvents();
            object[] args = [default(Message), Keys.Control | Keys.Z];
            AssertTimeline(command.Invoke(form, args) is true
                && scene.TryEvaluateShotSettings(shot.Id, 4, out var actual) && actual == end,
                $"Director Ctrl+Z did not restore camera keys with {focus.GetType().Name} focused.");
        }
        timeline.SelectSingleFrame(track.Id, 4);
        shortcut.Invoke(form, [Keys.Shift | Keys.F6]);
        AssertTimeline(editor.Focus(), "Director undo fixture could not focus the name editor.");
        command.Invoke(form, [default(Message), Keys.Control | Keys.Z]);
        AssertTimeline(scene.TryEvaluateShotSettings(shot.Id, 4, out var editorState) && editorState == start,
            "Director global undo consumed Ctrl+Z belonging to a text editor.");
        stage.Focus();
        AssertTimeline(command.Invoke(form, [default(Message), Keys.Control | Keys.Z]) is true
            && scene.TryEvaluateShotSettings(shot.Id, 4, out var finalState) && finalState == end,
            "Editor focus consumed the scene undo history.");
        Console.WriteLine("shot_director_keyboard_undo=ok,focus=stage/button/timeline/editor");
    }

    private static void RunTimelineFrameSelectionContentRegression()
    {
        var timelineField = RequireField(typeof(MainForm), "_timeline");
        var selectedObjectsField = RequireField(typeof(MainForm), "_selectedObjects");
        var stageField = RequireField(typeof(MainForm), "_stage");
        var frameField = RequireField(typeof(MainForm), "_frame");
        var projectDirtyField = RequireField(typeof(MainForm), "_projectDirty");
        var setProjectDirty = RequireMethod(typeof(MainForm), "SetProjectDirty");
        var undoStackField = RequireField(typeof(MainForm), "_undoStack");
        var playbackSettingsField = RequireField(typeof(MainForm), "_playbackSettings");

        using (var form = new MainForm())
        {
            ConfigureExperimental3DForRegression(form);
            var timeline = timelineField.GetValue(form) as TimelineStrip
                ?? throw new InvalidOperationException("Frame-content selection regression lost the timeline control.");
            var playbackSettings = playbackSettingsField.GetValue(form) as PlaybackSettingsPanel
                ?? throw new InvalidOperationException("Frame-content selection regression lost playback settings.");
            var drawingObject = timeline.Context as DrawingObjectDefinition
                ?? throw new InvalidOperationException("Frame-content selection regression lost its drawing context.");
            var scene = drawingObject.Scene;
            scene.CreateEmpty(layers: 4);
            scene.EditFrame = 0;
            var firstCelObject = scene.AddObject(
                0,
                new PointF(20, 20),
                new SizeF(40, 40),
                0,
                0,
                Color.Teal,
                4,
                ShapeKind.Rectangle);
            var heldObject = scene.AddObject(
                1,
                new PointF(80, 20),
                new SizeF(40, 40),
                0,
                0,
                Color.CornflowerBlue,
                4,
                ShapeKind.Ellipse);
            scene.AddObject(
                2,
                new PointF(140, 20),
                new SizeF(40, 40),
                0,
                0,
                Color.Orange,
                4,
                ShapeKind.Rectangle);
            scene.AddObject(
                3,
                new PointF(200, 20),
                new SizeF(40, 40),
                0,
                0,
                Color.MediumPurple,
                4,
                ShapeKind.Rectangle);
            AssertTimeline(
                scene.InsertTimelineKeyframe(0, 4)
                && scene.InsertTimelineBlankKeyframe(0, 8)
                && scene.SetLayerVisible(2, false)
                && scene.SetLayerLocked(3, true),
                "Frame-content selection regression could not establish its drawing Cels and layer filters.");
            var secondCelObject = Enumerable.Range(0, scene.ObjectCount)
                .Single(index => scene.ObjectLayer[index] == 0 && scene.ObjectKeyframeFrame[index] == 4);

            timeline.RefreshTimeline();
            playbackSettings.SetFrameRange(0, 8, notifyChanged: false);
            timeline.StartFrame = 0;
            timeline.EndFrame = 8;
            var tracks = scene.LayerIds
                .Select(layerId => scene.Timeline.FindTrackByTargetId(layerId)
                    ?? throw new InvalidOperationException("Frame-content selection regression lost a drawing track."))
                .ToArray();
            var selectedCells = new[]
            {
                new TimelineFrameCell(tracks[0].Id, 0),
                new TimelineFrameCell(tracks[0].Id, 4),
                new TimelineFrameCell(tracks[1].Id, 0),
                new TimelineFrameCell(tracks[1].Id, 3),
                new TimelineFrameCell(tracks[2].Id, 0),
                new TimelineFrameCell(tracks[3].Id, 0),
                new TimelineFrameCell(tracks[0].Id, 8),
                new TimelineFrameCell(tracks[0].Id, tracks[0].Duration + 1)
            };
            var expectedObjects = new[] { firstCelObject, heldObject, secondCelObject };
            var resolved = MainForm.ResolveTimelineFrameContentSelection(drawingObject, scene, selectedCells);
            AssertTimeline(
                resolved.ObjectIndices.ToHashSet().SetEquals(expectedObjects)
                && resolved.ObjectIndices.Length == expectedObjects.Length
                && resolved.Instances.Length == 0
                && !resolved.IncludesLightTrack,
                "Selected drawing frames did not merge independent Cels, deduplicate held exposure, or filter blank, hidden, locked, and out-of-range content.");

            timeline.SelectSingleLayerTarget(scene.LayerIds[0], notifyActiveLayerChanged: false);
            setProjectDirty.Invoke(form, new object[] { false });
            var undoStack = (System.Collections.ICollection)(undoStackField.GetValue(form)
                ?? throw new InvalidOperationException("Frame-content selection regression lost the undo stack."));
            var undoCount = undoStack.Count;
            timeline.SelectFrameCells(selectedCells, selectedCells[0]);
            var selectedObjects = selectedObjectsField.GetValue(form) as List<int>
                ?? throw new InvalidOperationException("Frame-content selection regression lost MainForm selection state.");
            var stage = stageField.GetValue(form) as StageControl
                ?? throw new InvalidOperationException("Frame-content selection regression lost Stage selection state.");
            AssertTimeline(
                selectedObjects.ToHashSet().SetEquals(expectedObjects)
                && stage.SelectedObjects.ToHashSet().SetEquals(expectedObjects)
                && undoStack.Count == undoCount
                && projectDirtyField.GetValue(form) is false,
                "Multi-frame selection did not synchronize MainForm and Stage without creating undo or dirty state.");

            timeline.SelectSingleFrame(tracks[0].Id, 4);
            AssertTimeline(
                frameField.GetValue(form) is 4
                && selectedObjects.SequenceEqual([secondCelObject])
                && stage.SelectedObjects.SequenceEqual([secondCelObject]),
                $"Selecting a frame away from the old playhead did not retain its Cel selection after SetFrame "
                + $"(frame={frameField.GetValue(form)}, expected={secondCelObject}, "
                + $"main=[{string.Join(',', selectedObjects)}], stage=[{string.Join(',', stage.SelectedObjects)}]).");

            timeline.SelectSingleFrame(tracks[0].Id, 8);
            AssertTimeline(
                selectedObjects.Count == 0 && stage.SelectedObjects.Count == 0,
                "Selecting a blank exposure did not clear the drawing selection.");

            var firstCell = new TimelineFrameCell(tracks[0].Id, 0);
            timeline.SelectFrameCells([firstCell], firstCell);
            AssertTimeline(
                selectedObjects.SequenceEqual([firstCelObject]),
                "A selected frame away from the playhead was not retained in the cross-frame selection set.");
            timeline.ClearSelectionFromEmptyArea();
            AssertTimeline(
                selectedObjects.Count == 0 && stage.SelectedObjects.Count == 0,
                "Clearing the timeline frame selection did not clear the Stage selection.");
        }

        var nestedProject = VectorProject.CreateEmpty();
        var container = nestedProject.DrawingObjects[0];
        var child = nestedProject.AddDrawingObject("Frame selection child");
        var nestedLayerId = container.Scene.LayerIds[0];
        AssertTimeline(
            nestedProject.TryAddDrawingObjectInstance(
                container.Id,
                child.Id,
                PointF.Empty,
                nestedLayerId,
                out var nestedInstance)
            && nestedInstance is not null,
            "Frame-content selection regression could not create a nested instance.");
        var nestedTrack = container.Timeline.FindTrackByTargetId(nestedLayerId)
            ?? throw new InvalidOperationException("Frame-content selection regression lost the nested-instance track.");
        var nestedSelection = MainForm.ResolveTimelineFrameContentSelection(
            container,
            container.Scene,
            [new TimelineFrameCell(nestedTrack.Id, 0)]);
        var hiddenNestedState = nestedInstance!.EvaluateState(3) with { Visible = false };
        nestedInstance.SetStateAtFrame(3, hiddenNestedState);
        var hiddenNestedSelection = MainForm.ResolveTimelineFrameContentSelection(
            container,
            container.Scene,
            [new TimelineFrameCell(nestedTrack.Id, 3)]);
        AssertTimeline(
            nestedSelection.Instances.SequenceEqual([nestedInstance])
            && hiddenNestedSelection.Instances.Length == 0,
            "Drawing-frame selection did not include visible nested instances or exclude hidden ones.");

        var sceneProject = VectorProject.CreateEmpty();
        var sceneDefinition = sceneProject.Scenes[0];
        var sourceObject = sceneProject.DrawingObjects[0];
        var sceneLayer = sceneDefinition.Layers[0];
        AssertTimeline(
            sceneProject.TryAddSceneInstance(
                sceneDefinition.Id,
                sourceObject.Id,
                PointF.Empty,
                0,
                sceneLayer.Id,
                out var sceneInstance)
            && sceneInstance is not null,
            "Frame-content selection regression could not create a Scene Building instance.");
        var sceneTrack = sceneDefinition.Timeline.FindTrackByTargetId(sceneLayer.Id)
            ?? throw new InvalidOperationException("Frame-content selection regression lost the scene-layer track.");
        var sceneSelection = MainForm.ResolveTimelineFrameContentSelection(
            sceneDefinition,
            new VectorScene(),
            [new TimelineFrameCell(sceneTrack.Id, 0)]);
        sceneInstance!.SetStateAtFrame(3, sceneInstance.EvaluateState(3) with { Visible = false });
        var hiddenSceneSelection = MainForm.ResolveTimelineFrameContentSelection(
            sceneDefinition,
            new VectorScene(),
            [new TimelineFrameCell(sceneTrack.Id, 3)]);
        sceneDefinition.Timeline.InsertBlankKeyframe(sceneTrack.Id, 5);
        var blankSceneSelection = MainForm.ResolveTimelineFrameContentSelection(
            sceneDefinition,
            new VectorScene(),
            [new TimelineFrameCell(sceneTrack.Id, 5)]);
        AssertTimeline(
            sceneSelection.Instances.SequenceEqual([sceneInstance])
            && hiddenSceneSelection.Instances.Length == 0
            && blankSceneSelection.Instances.Length == 0,
            "Scene-frame selection did not honor exposure and per-frame instance visibility.");

        AssertTimeline(
            sceneProject.TryAddSceneLight(sceneDefinition.Id, SceneLightKind.Point, out var sceneLight)
            && sceneLight is not null,
            "Frame-content selection regression could not create a scene light.");
        var lightTrack = sceneDefinition.Timeline.FindTrackByTargetId(sceneLight!.Id)
            ?? throw new InvalidOperationException("Frame-content selection regression lost the light track.");
        var lightSelection = MainForm.ResolveTimelineFrameContentSelection(
            sceneDefinition,
            new VectorScene(),
            [new TimelineFrameCell(lightTrack.Id, 0)]);
        AssertTimeline(
            lightSelection.IncludesLightTrack
            && lightSelection.ObjectIndices.Length == 0
            && lightSelection.Instances.Length == 0,
            "Light-frame selection was incorrectly converted into drawing or instance selection.");

        var maskProject = VectorProject.CreateEmpty();
        var maskDefinition = maskProject.Scenes[0];
        var maskedContentLayer = maskDefinition.Layers[0];
        AssertTimeline(
            maskProject.TryAddSceneMaskLayer(
                maskDefinition.Id,
                maskedContentLayer.Id,
                out var maskLayer,
                "Frame selection mask")
            && maskLayer is not null,
            "Frame-content selection regression could not create a Scene Mask.");
        var maskScene = maskDefinition.FindMaskScene(maskLayer!.Id)
            ?? throw new InvalidOperationException("Frame-content selection regression lost the mask drawing scene.");
        maskScene.EditFrame = 0;
        var maskObject = maskScene.AddObject(
            0,
            PointF.Empty,
            new SizeF(120, 80),
            0,
            0,
            Color.White,
            0,
            ShapeKind.Rectangle);
        maskDefinition.SynchronizeMaskTimelineContent(maskLayer.Id, 0);
        maskDefinition.SetActiveLayer(maskLayer.Id);
        var maskTrack = maskDefinition.Timeline.FindTrackByTargetId(maskLayer.Id)
            ?? throw new InvalidOperationException("Frame-content selection regression lost the outer mask track.");
        var maskSelection = MainForm.ResolveTimelineFrameContentSelection(
            maskDefinition,
            maskScene,
            [new TimelineFrameCell(maskTrack.Id, 0)]);
        AssertTimeline(
            maskSelection.ObjectIndices.SequenceEqual([maskObject])
            && maskSelection.Instances.Length == 0,
            "Selecting a Scene Mask frame did not resolve its editable inner drawing content.");
    }

    private static void RunSceneTweenCurveDeferredCommitRegression(
        MainForm form,
        TimelineStrip timelineStrip,
        System.Reflection.MethodInfo undo)
    {
        var project = RequireField(typeof(MainForm), "_project").GetValue(form) as VectorProject
            ?? throw new InvalidOperationException("Tween curve gesture regression could not inspect the project.");
        var workspaceTabs = RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form) as WorkspaceTabs
            ?? throw new InvalidOperationException("Tween curve gesture regression could not inspect the workspace tabs.");
        var panel = RequireField(typeof(MainForm), "_tweenCurveEditorPanel").GetValue(form) as TweenCurveEditorPanel
            ?? throw new InvalidOperationException("Tween curve gesture regression could not inspect the curve panel.");
        var basicPage = RequireField(typeof(MainForm), "_basicInspectorPage").GetValue(form) as ThemedScrollPanel
            ?? throw new InvalidOperationException("Tween curve gesture regression could not inspect the Basic Drawing page.");
        var sceneUndoStack = RequireField(typeof(MainForm), "_sceneTimelineUndoStack").GetValue(form)
            ?? throw new InvalidOperationException("Tween curve gesture regression could not inspect the scene undo stack.");
        var editor = RequireField(typeof(TweenCurveEditorPanel), "_editor").GetValue(panel) as TweenCurveEditor
            ?? throw new InvalidOperationException("Tween curve gesture regression could not inspect the curve editor.");
        var chartBounds = RequireMethod(typeof(TweenCurveEditor), "ChartBounds");
        var displayAnchors = RequireMethod(typeof(TweenCurveEditor), "DisplayAnchors");
        var mouseDown = RequireMethod(typeof(TweenCurveEditor), "OnMouseDown");
        var mouseMove = RequireMethod(typeof(TweenCurveEditor), "OnMouseMove");
        var mouseUp = RequireMethod(typeof(TweenCurveEditor), "OnMouseUp");
        var keyDown = RequireMethod(typeof(TweenCurveEditor), "OnKeyDown");

        var sourceObject = project.DrawingObjects[0];
        sourceObject.Scene.CreateEmpty(1, 9);
        sourceObject.Scene.AddObject(
            0,
            PointF.Empty,
            new SizeF(80, 60),
            0,
            0,
            Color.White,
            Color.Transparent,
            8,
            ShapeKind.Rectangle);
        var scene = project.Scenes[0];
        var layerId = scene.Layers[0].Id;
        var track = scene.Timeline.FindTrackByTargetId(layerId)
            ?? throw new InvalidOperationException("Tween curve gesture regression lost the Scene Building track.");
        scene.Timeline.SetTrackDuration(track.Id, 9);
        AssertTimeline(
            project.TryAddSceneInstance(scene.Id, sourceObject.Id, PointF.Empty, 0, layerId, out var instance)
            && instance is not null,
            "Tween curve gesture regression could not create a Scene Building instance.");
        var sceneInstance = instance
            ?? throw new InvalidOperationException("Tween curve gesture regression lost its Scene Building instance.");
        var source = sceneInstance.EvaluateState(0) with { X = 100 };
        var target = source with { X = 900 };
        var setupReady = sceneInstance.SetStateAtFrame(0, source)
            && scene.Timeline.InsertKeyframe(track.Id, 8)
            && sceneInstance.SetStateAtFrame(8, target);
        var createError = string.Empty;
        var created = setupReady
            && scene.TryCreateTimelineTween(layerId, 0, 8, TimelineTweenKind.Classic, out createError);
        AssertTimeline(
            created,
            $"Tween curve gesture regression could not create its classic tween: {createError}");
        TweenCurveAnchor[] initialAnchors = [new(0, 0), new(0.5f, 0.5f), new(1, 1)];
        AssertTimeline(
            scene.ReplaceTimelineTweenCurve(layerId, 0, 8, initialAnchors),
            "Tween curve gesture regression could not install its editable anchor.");

        if (!form.Visible) form.Show();
        workspaceTabs.SelectedView = WorkspaceView.SceneEditor;
        Application.DoEvents();
        RequireMethod(typeof(MainForm), "HandleInspectorCategoryShortcut").Invoke(form, [Keys.Control | Keys.Alt | Keys.D5]);
        timelineStrip.RefreshTimeline();
        timelineStrip.SelectSingleFrame(track.Id, 4);
        Application.DoEvents();
        AssertTimeline(
            ReferenceEquals(timelineStrip.Context, scene)
            && panel.Enabled
            && panel.Visible
            && ReferenceEquals(panel.Parent, basicPage.Content),
            "Selecting a Scene Building tween did not show its curve panel in Properties.");

        editor.Size = new Size(320, 160);
        _ = editor.Handle;
        var events = new List<string>();
        TweenCurveAnchor[]? committedAnchors = null;
        panel.InteractionStarted += (_, _) => events.Add("started");
        panel.CurveCommitted += (_, e) =>
        {
            committedAnchors = e.Anchors;
            events.Add("committed");
        };
        panel.InteractionCompleted += (_, _) => events.Add("completed");
        panel.InteractionCanceled += (_, _) => events.Add("canceled");
        var timelineChangedCount = 0;
        scene.Timeline.Changed += (_, _) => timelineChangedCount++;

        var initialMiddleX = sceneInstance.EvaluateState(4).X;
        var initialUndoCount = CollectionCount(sceneUndoStack);
        var initialPoint = CurrentAnchorPoint(1);
        mouseDown.Invoke(
            editor,
            [new MouseEventArgs(MouseButtons.Left, 1, initialPoint.X, initialPoint.Y, 0)]);
        foreach (var requested in new[]
                 {
                     new TweenCurveAnchor(0.56f, 0.42f),
                     new TweenCurveAnchor(0.63f, 0.31f),
                     new TweenCurveAnchor(0.70f, 0.20f)
                 })
        {
            var point = CurvePoint(requested);
            mouseMove.Invoke(
                editor,
                [new MouseEventArgs(MouseButtons.Left, 0, point.X, point.Y, 0)]);
            var modelAnchors = scene.Timeline.EvaluateTween(track.Id, 4)?.CurveAnchors ?? [];
            AssertTimeline(
                editor.SelectedAnchor is { } previewAnchor
                && !initialAnchors.Contains(previewAnchor)
                && modelAnchors.SequenceEqual(initialAnchors)
                && Math.Abs(sceneInstance.EvaluateState(4).X - initialMiddleX) <= 0.001f
                && timelineChangedCount == 0
                && CollectionCount(sceneUndoStack) == initialUndoCount
                && events.SequenceEqual(["started"]),
                "Dragging a tween curve anchor recalculated or committed the Scene Building tween before pointer release.");
        }

        var committedPoint = CurvePoint(new TweenCurveAnchor(0.70f, 0.20f));
        mouseUp.Invoke(
            editor,
            [new MouseEventArgs(MouseButtons.Left, 1, committedPoint.X, committedPoint.Y, 0)]);
        var committedTween = scene.Timeline.EvaluateTween(track.Id, 4)
            ?? throw new InvalidOperationException("Tween curve gesture regression lost the committed tween.");
        var committedMiddleX = sceneInstance.EvaluateState(4).X;
        AssertTimeline(
            committedAnchors is not null
            && events.SequenceEqual(["started", "committed", "completed"])
            && committedTween.CurveAnchors.SequenceEqual(committedAnchors)
            && !committedTween.CurveAnchors.SequenceEqual(initialAnchors)
            && Math.Abs(committedMiddleX - initialMiddleX) > 1
            && Math.Abs(committedMiddleX - (source.X + (target.X - source.X) * committedTween.ProgressAt(4))) <= 0.01f
            && timelineChangedCount == 1
            && CollectionCount(sceneUndoStack) == initialUndoCount + 1,
            "Pointer release did not commit and recalculate the Scene Building tween exactly once.");

        events.Clear();
        committedAnchors = null;
        var committedModelAnchors = committedTween.CurveAnchors;
        var cancelStart = CurrentAnchorPoint(1);
        mouseDown.Invoke(
            editor,
            [new MouseEventArgs(MouseButtons.Left, 1, cancelStart.X, cancelStart.Y, 0)]);
        foreach (var requested in new[]
                 {
                     new TweenCurveAnchor(0.58f, 0.45f),
                     new TweenCurveAnchor(0.52f, 0.60f)
                 })
        {
            var point = CurvePoint(requested);
            mouseMove.Invoke(
                editor,
                [new MouseEventArgs(MouseButtons.Left, 0, point.X, point.Y, 0)]);
        }
        keyDown.Invoke(editor, [new KeyEventArgs(Keys.Escape)]);
        AssertTimeline(
            committedAnchors is null
            && events.SequenceEqual(["started", "canceled"])
            && editor.SelectedAnchor is { } restoredAnchor
            && restoredAnchor == committedModelAnchors[1]
            && scene.Timeline.EvaluateTween(track.Id, 4)?.CurveAnchors.SequenceEqual(committedModelAnchors) == true
            && Math.Abs(sceneInstance.EvaluateState(4).X - committedMiddleX) <= 0.001f
            && timelineChangedCount == 1
            && CollectionCount(sceneUndoStack) == initialUndoCount + 1,
            "Canceling a tween curve gesture committed model changes or failed to restore the editor preview.");

        AssertTimeline(
            undo.Invoke(form, null) is true
            && scene.Timeline.EvaluateTween(track.Id, 4)?.CurveAnchors.SequenceEqual(initialAnchors) == true
            && Math.Abs(scene.Instances.Single(item => item.Id == sceneInstance.Id).EvaluateState(4).X - initialMiddleX) <= 0.001f
            && CollectionCount(sceneUndoStack) == initialUndoCount,
            "Undoing a tween curve gesture did not restore its curve and materialized Scene Building state as one unit.");
        timelineStrip.ClearSelectionFromEmptyArea();
        Application.DoEvents();
        AssertTimeline(!panel.Visible, "Clearing the tween selection did not hide the Scene Building curve panel.");

        AssertTimeline(
            sourceObject.Scene.InsertTimelineKeyframe(0, 8),
            "Tween curve gesture regression could not create a Basic Drawing endpoint.");
        var drawingTarget = Enumerable.Range(0, sourceObject.Scene.ObjectCount)
            .Single(index => sourceObject.Scene.ObjectKeyframeFrame[index] == 8);
        sourceObject.Scene.X[drawingTarget] = 200;
        AssertTimeline(
            sourceObject.TryCreateTimelineTween(0, 0, 8, TimelineTweenKind.Classic, out var drawingTweenError)
            && sourceObject.ReplaceTimelineTweenCurve(0, 0, 8, initialAnchors),
            $"Tween curve gesture regression could not create its Basic Drawing tween: {drawingTweenError}");
        workspaceTabs.SelectedView = WorkspaceView.BasicDrawing;
        Application.DoEvents();
        var drawingTrack = sourceObject.Timeline.FindTrackByTargetId(sourceObject.Scene.LayerIds[0])
            ?? throw new InvalidOperationException("Tween curve gesture regression lost the Basic Drawing track.");
        timelineStrip.RefreshTimeline();
        timelineStrip.SelectSingleFrame(drawingTrack.Id, 4);
        Application.DoEvents();
        AssertTimeline(
            ReferenceEquals(timelineStrip.Context, sourceObject)
            && panel.Enabled
            && panel.Visible
            && ReferenceEquals(panel.Parent, basicPage.Content),
            "Returning to Basic Drawing did not reattach the shared tween curve panel to its original inspector.");

        RunSceneLightTweenCurveDeferredCommitRegression(form, timelineStrip, undo);

        int CollectionCount(object collection) =>
            (int)(collection.GetType().GetProperty("Count")?.GetValue(collection) ?? -1);

        Point CurrentAnchorPoint(int index)
        {
            var anchors = displayAnchors.Invoke(editor, null) as TweenCurveAnchor[]
                ?? throw new InvalidOperationException("Tween curve gesture regression could not read display anchors.");
            return CurvePoint(anchors[index]);
        }

        Point CurvePoint(TweenCurveAnchor anchor)
        {
            var chart = (Rectangle)(chartBounds.Invoke(editor, null)
                ?? throw new InvalidOperationException("Tween curve gesture regression could not read chart bounds."));
            return new Point(
                (int)Math.Round(chart.Left + anchor.Time * chart.Width),
                (int)Math.Round(chart.Bottom - anchor.Value * chart.Height));
        }
    }

    private static void RunSceneLightTweenCurveDeferredCommitRegression(
        MainForm form,
        TimelineStrip timelineStrip,
        System.Reflection.MethodInfo undo)
    {
        ConfigureExperimental3DForRegression(form);
        var project = RequireField(typeof(MainForm), "_project").GetValue(form) as VectorProject
            ?? throw new InvalidOperationException("Light tween curve regression could not inspect the project.");
        var workspaceTabs = RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form) as WorkspaceTabs
            ?? throw new InvalidOperationException("Light tween curve regression could not inspect the workspace tabs.");
        var panel = RequireField(typeof(MainForm), "_tweenCurveEditorPanel").GetValue(form) as TweenCurveEditorPanel
            ?? throw new InvalidOperationException("Light tween curve regression could not inspect the curve panel.");
        var sceneUndoStack = RequireField(typeof(MainForm), "_sceneTimelineUndoStack").GetValue(form)
            ?? throw new InvalidOperationException("Light tween curve regression could not inspect the scene undo stack.");
        var editor = RequireField(typeof(TweenCurveEditorPanel), "_editor").GetValue(panel) as TweenCurveEditor
            ?? throw new InvalidOperationException("Light tween curve regression could not inspect the curve editor.");
        var chartBounds = RequireMethod(typeof(TweenCurveEditor), "ChartBounds");
        var displayAnchors = RequireMethod(typeof(TweenCurveEditor), "DisplayAnchors");
        var mouseDown = RequireMethod(typeof(TweenCurveEditor), "OnMouseDown");
        var mouseMove = RequireMethod(typeof(TweenCurveEditor), "OnMouseMove");
        var mouseUp = RequireMethod(typeof(TweenCurveEditor), "OnMouseUp");
        var keyDown = RequireMethod(typeof(TweenCurveEditor), "OnKeyDown");
        var beginOpticsEdit = RequireMethod(typeof(MainForm), "BeginSceneOpticsEdit");
        var applyResolvedLightEdit = RequireMethod(typeof(MainForm), "ApplyResolvedSceneLightEdit");
        var cancelOpticsEdit = RequireMethod(typeof(MainForm), "CancelSceneOpticsEdit");
        var completeOpticsEdit = RequireMethod(typeof(MainForm), "CompleteSceneOpticsEdit");
        var saveProjectTo = RequireMethod(typeof(MainForm), "SaveProjectTo");
        var manifestPathField = RequireField(typeof(MainForm), "_projectManifestPath");
        var projectDirtyField = RequireField(typeof(MainForm), "_projectDirty");
        var opticsSnapshotField = RequireField(typeof(MainForm), "_sceneOpticsEditSnapshot");
        var opticsSavedSnapshotField = RequireField(typeof(MainForm), "_sceneOpticsSavedSnapshot");
        var pendingMaterializationsField = RequireField(
            typeof(MainForm),
            "_pendingSceneLightTweenMaterializations");

        var scene = project.Scenes[0];
        AssertTimeline(
            scene.Dimension == SceneDimension.ThreeD
            || project.TrySetSceneDimension(scene.Id, SceneDimension.ThreeD),
            "Light tween curve regression could not enable the 3D scene.");
        AssertTimeline(
            project.TryAddSceneLight(scene.Id, SceneLightKind.Point, out var addedLight)
            && addedLight is not null,
            "Light tween curve regression could not create a point light.");
        var light = addedLight
            ?? throw new InvalidOperationException("Light tween curve regression lost its point light.");
        var start = light.Settings with
        {
            Intensity = 1.25f,
            Range = 5000,
            Position = new Vector3(120, -60, 240)
        };
        var end = start with
        {
            Intensity = 5.75f,
            Range = 15000,
            Position = new Vector3(900, 420, -180),
            RotationDegrees = new Vector3(15, 210, -20)
        };
        const int endFrame = 8;
        TweenCurveAnchor[] initialAnchors = [new(0, 0), new(0.5f, 0.5f), new(1, 1)];
        var setupError = string.Empty;
        AssertTimeline(
            project.TryUpdateSceneLightAtFrame(scene.Id, light.Id, light.Name, start, 0)
            && scene.InsertLightTimelineKeyframe(light.Id, endFrame)
            && project.TryUpdateSceneLightAtFrame(scene.Id, light.Id, light.Name, end, endFrame)
            && scene.TryCreateTimelineTween(
                light.Id,
                0,
                endFrame,
                TimelineTweenKind.Classic,
                out setupError)
            && scene.ReplaceTimelineTweenCurve(light.Id, 0, endFrame, initialAnchors),
            $"Light tween curve regression could not create its Classic tween: {setupError}");
        var track = scene.Timeline.FindTrackByTargetId(light.Id)
            ?? throw new InvalidOperationException("Light tween curve regression lost the light track.");

        workspaceTabs.SelectedView = WorkspaceView.SceneEditor;
        Application.DoEvents();
        RequireMethod(typeof(MainForm), "HandleInspectorCategoryShortcut").Invoke(form, [Keys.Control | Keys.Alt | Keys.D5]);
        timelineStrip.RefreshTimeline();
        timelineStrip.SelectSingleFrame(track.Id, 4);
        Application.DoEvents();
        AssertTimeline(
            ReferenceEquals(timelineStrip.Context, scene)
            && panel.Enabled
            && panel.Visible,
            $"Selecting a light tween did not expose the Scene Building curve editor: context={ReferenceEquals(timelineStrip.Context, scene)}, enabled={panel.Enabled}, visible={panel.Visible}, parentVisible={panel.Parent?.Visible}, tween={timelineStrip.SelectedTween}, category={RequireField(typeof(MainForm), "_inspectorCategory").GetValue(form)}, shotContext={RequireMethod(typeof(MainForm), "IsShotDirectorContext").Invoke(form, null)}.");

        editor.Size = new Size(320, 160);
        _ = editor.Handle;
        var events = new List<string>();
        TweenCurveAnchor[]? committedAnchors = null;
        panel.InteractionStarted += (_, _) => events.Add("started");
        panel.CurveCommitted += (_, e) =>
        {
            committedAnchors = e.Anchors;
            events.Add("committed");
        };
        panel.InteractionCompleted += (_, _) => events.Add("completed");
        panel.InteractionCanceled += (_, _) => events.Add("canceled");
        var timelineChangedCount = 0;
        scene.Timeline.Changed += (_, _) => timelineChangedCount++;
        var initialMaterialized = light.EvaluateSettings(4);
        var initialUndoCount = CollectionCount(sceneUndoStack);

        var cancelStart = CurrentAnchorPoint(1);
        mouseDown.Invoke(
            editor,
            [new MouseEventArgs(MouseButtons.Left, 1, cancelStart.X, cancelStart.Y, 0)]);
        foreach (var requested in new[]
                 {
                     new TweenCurveAnchor(0.58f, 0.42f),
                     new TweenCurveAnchor(0.66f, 0.28f)
                 })
        {
            var point = CurvePoint(requested);
            mouseMove.Invoke(
                editor,
                [new MouseEventArgs(MouseButtons.Left, 0, point.X, point.Y, 0)]);
            AssertTimeline(
                scene.Timeline.EvaluateTween(track.Id, 4)?.CurveAnchors.SequenceEqual(initialAnchors) == true
                && light.EvaluateSettings(4) == initialMaterialized
                && timelineChangedCount == 0
                && CollectionCount(sceneUndoStack) == initialUndoCount,
                "Dragging a light tween curve eagerly committed or materialized the span.");
        }
        keyDown.Invoke(editor, [new KeyEventArgs(Keys.Escape)]);
        AssertTimeline(
            committedAnchors is null
            && events.SequenceEqual(["started", "canceled"])
            && scene.Timeline.EvaluateTween(track.Id, 4)?.CurveAnchors.SequenceEqual(initialAnchors) == true
            && light.EvaluateSettings(4) == initialMaterialized
            && timelineChangedCount == 0
            && CollectionCount(sceneUndoStack) == initialUndoCount,
            "Canceling a light tween curve gesture changed the model or materialized light frames.");

        events.Clear();
        var commitStart = CurrentAnchorPoint(1);
        var requestedCommit = new TweenCurveAnchor(0.72f, 0.18f);
        var commitPoint = CurvePoint(requestedCommit);
        mouseDown.Invoke(
            editor,
            [new MouseEventArgs(MouseButtons.Left, 1, commitStart.X, commitStart.Y, 0)]);
        mouseMove.Invoke(
            editor,
            [new MouseEventArgs(MouseButtons.Left, 0, commitPoint.X, commitPoint.Y, 0)]);
        AssertTimeline(
            scene.Timeline.EvaluateTween(track.Id, 4)?.CurveAnchors.SequenceEqual(initialAnchors) == true
            && light.EvaluateSettings(4) == initialMaterialized,
            "A light tween curve changed before pointer release.");
        mouseUp.Invoke(
            editor,
            [new MouseEventArgs(MouseButtons.Left, 1, commitPoint.X, commitPoint.Y, 0)]);
        var committedTween = scene.Timeline.EvaluateTween(track.Id, 4)
            ?? throw new InvalidOperationException("Light tween curve regression lost the committed tween.");
        var committedMaterialized = light.EvaluateSettings(4);
        AssertTimeline(
            committedAnchors is not null
            && events.SequenceEqual(["started", "committed", "completed"])
            && committedTween.CurveAnchors.SequenceEqual(committedAnchors)
            && !committedTween.CurveAnchors.SequenceEqual(initialAnchors)
            && committedMaterialized == SceneLightSettings.Interpolate(
                light.Kind,
                start,
                end,
                committedTween.ProgressAt(4))
            && committedMaterialized != initialMaterialized
            && timelineChangedCount == 1
            && CollectionCount(sceneUndoStack) == initialUndoCount + 1,
            "Pointer release did not commit and materialize the light tween exactly once.");
        AssertTimeline(
            undo.Invoke(form, null) is true
            && scene.Timeline.EvaluateTween(track.Id, 4)?.CurveAnchors.SequenceEqual(initialAnchors) == true
            && scene.FindLight(light.Id)?.EvaluateSettings(4) == initialMaterialized
            && CollectionCount(sceneUndoStack) == initialUndoCount,
            "Undoing a light tween curve did not restore its curve and materialized settings as one unit.");
        light = scene.FindLight(light.Id)
            ?? throw new InvalidOperationException("Light tween curve undo lost the point light.");

        var temporaryRoot = Path.Combine(
            Path.GetTempPath(),
            "Vector2DAnimationEngine",
            $"active-light-save-regression-{Guid.NewGuid():N}");
        var manifestPath = Path.Combine(temporaryRoot, "ActiveLightSave.v2dProject");
        var originalManifestPath = (string?)manifestPathField.GetValue(form) ?? string.Empty;
        try
        {
            var editedStart = start with
            {
                Intensity = start.Intensity + 2.25f,
                Position = start.Position + new Vector3(360, -140, 90)
            };
            var tween = scene.Timeline.FindTrackByTargetId(light.Id)?.EvaluateTween(4)
                ?? throw new InvalidOperationException("Light save regression lost the easing curve.");
            var expectedSavedIntermediate = SceneLightSettings.Interpolate(
                light.Kind,
                editedStart,
                end,
                tween.ProgressAt(4));
            var materializedBeforePreview = light.EvaluateSettings(4);

            beginOpticsEdit.Invoke(form, null);
            AssertTimeline(
                applyResolvedLightEdit.Invoke(
                    form,
                    [scene, light, light.Name, editedStart, 0, start]) is true
                && scene.TryEvaluateLightSettings(light.Id, 4, out var previewed)
                && previewed == expectedSavedIntermediate
                && light.EvaluateSettings(4) == materializedBeforePreview,
                "An active light endpoint edit did not remain deferred before Save Project.");

            AssertTimeline(
                SaveWithoutPrompt()
                && opticsSnapshotField.GetValue(form) is not null
                && opticsSavedSnapshotField.GetValue(form) is not null
                && projectDirtyField.GetValue(form) is false
                && CollectionCount(pendingMaterializationsField.GetValue(form)!) == 0
                && light.EvaluateSettings(4) == expectedSavedIntermediate,
                "Save Project did not flush the active deferred light tween without ending its edit session.");

            var restored = ProjectVaultStore.Load(manifestPath);
            var restoredScene = restored.Scenes.Single(candidate => candidate.Id == scene.Id);
            var restoredLight = restoredScene.FindLight(light.Id)
                ?? throw new InvalidOperationException("The saved project lost the edited light.");
            var restoredLightTrack = restoredScene.Timeline.FindTrackByTargetId(light.Id)
                ?? throw new InvalidOperationException("The saved project lost the edited light track.");
            AssertTimeline(
                restoredScene.RemoveTimelineTween(light.Id, 0, endFrame)
                && restoredLightTrack.Keyframes.All(keyframe =>
                    keyframe.Frame == 0 || keyframe.Frame == endFrame)
                && restoredLight.StateKeyframes.All(keyframe =>
                    keyframe.Frame == 0 || keyframe.Frame == endFrame)
                && restoredLight.EvaluateSettings(4) == editedStart,
                "Reloading and removing the saved light tween did not restore its endpoint-only state.");

            var undoCountBeforeCompletion = CollectionCount(sceneUndoStack);
            completeOpticsEdit.Invoke(form, null);
            AssertTimeline(
                opticsSnapshotField.GetValue(form) is null
                && opticsSavedSnapshotField.GetValue(form) is null
                && projectDirtyField.GetValue(form) is false
                && CollectionCount(sceneUndoStack) == undoCountBeforeCompletion + 1,
                "Completing an edit immediately after Save Project lost its undo or marked the saved state dirty.");

            light = scene.FindLight(light.Id)
                ?? throw new InvalidOperationException("The saved light disappeared before cancel validation.");
            var canceledStart = editedStart with
            {
                Intensity = editedStart.Intensity + 1.5f,
                Position = editedStart.Position + new Vector3(-220, 180, 60)
            };
            beginOpticsEdit.Invoke(form, null);
            AssertTimeline(
                applyResolvedLightEdit.Invoke(
                    form,
                    [scene, light, light.Name, canceledStart, 0, editedStart]) is true
                && SaveWithoutPrompt()
                && projectDirtyField.GetValue(form) is false,
                "The light cancel-after-save regression could not save its second endpoint state.");
            cancelOpticsEdit.Invoke(form, null);
            light = scene.FindLight(light.Id)
                ?? throw new InvalidOperationException("Canceling the saved light edit lost the point light.");
            var canceledDiskProject = ProjectVaultStore.Load(manifestPath);
            var canceledDiskScene = canceledDiskProject.Scenes.Single(candidate => candidate.Id == scene.Id);
            var canceledDiskLight = canceledDiskScene.FindLight(light.Id)
                ?? throw new InvalidOperationException("The cancel-after-save project lost the point light.");
            var canceledDiskLightTrack = canceledDiskScene.Timeline.FindTrackByTargetId(light.Id)
                ?? throw new InvalidOperationException("The cancel-after-save project lost the point-light track.");
            AssertTimeline(
                opticsSnapshotField.GetValue(form) is null
                && opticsSavedSnapshotField.GetValue(form) is null
                && projectDirtyField.GetValue(form) is true
                && light.EvaluateSettings(0) == editedStart
                && canceledDiskLight.EvaluateSettings(0) == canceledStart
                && canceledDiskScene.RemoveTimelineTween(light.Id, 0, endFrame)
                && canceledDiskLightTrack.Keyframes.All(keyframe =>
                    keyframe.Frame == 0 || keyframe.Frame == endFrame)
                && canceledDiskLight.StateKeyframes.All(keyframe =>
                    keyframe.Frame == 0 || keyframe.Frame == endFrame)
                && canceledDiskLight.EvaluateSettings(4) == canceledStart,
                "Canceling after Save Project failed to mark the disk-divergent restored state dirty.");
            Console.WriteLine("scene_light_tween_curve_deferred_commit=ok");
            Console.WriteLine("scene_light_active_edit_save_materialization=ok");
            Console.WriteLine("scene_light_active_edit_save_checkpoint=ok");
        }
        finally
        {
            if (opticsSnapshotField.GetValue(form) is not null) cancelOpticsEdit.Invoke(form, null);
            manifestPathField.SetValue(form, originalManifestPath);
            try
            {
                if (Directory.Exists(temporaryRoot)) Directory.Delete(temporaryRoot, recursive: true);
            }
            catch
            {
                // Each regression run uses an isolated temporary directory.
            }
        }

        bool SaveWithoutPrompt()
        {
            var prompted = false;
            using var timer = new System.Windows.Forms.Timer { Interval = 20 };
            timer.Tick += (_, _) =>
            {
                var dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(candidate =>
                    candidate is ModernMessageDialog && candidate.Owner == form);
                if (dialog is null) return;
                timer.Stop();
                prompted = true;
                dialog.DialogResult = DialogResult.Cancel;
                dialog.Close();
            };
            timer.Start();
            var saved = saveProjectTo.Invoke(form, [manifestPath]) is true;
            AssertTimeline(!prompted && saved && File.Exists(manifestPath),
                "Saving an existing project prompted unnecessarily or failed to write its manifest.");
            return saved;
        }

        int CollectionCount(object collection) =>
            (int)(collection.GetType().GetProperty("Count")?.GetValue(collection) ?? -1);

        Point CurrentAnchorPoint(int index)
        {
            var anchors = displayAnchors.Invoke(editor, null) as TweenCurveAnchor[]
                ?? throw new InvalidOperationException("Light tween curve regression could not read display anchors.");
            return CurvePoint(anchors[index]);
        }

        Point CurvePoint(TweenCurveAnchor anchor)
        {
            var chart = (Rectangle)(chartBounds.Invoke(editor, null)
                ?? throw new InvalidOperationException("Light tween curve regression could not read chart bounds."));
            return new Point(
                (int)Math.Round(chart.Left + anchor.Time * chart.Width),
                (int)Math.Round(chart.Bottom - anchor.Value * chart.Height));
        }
    }

    private static void RunTimelineFrameCommandRegression()
    {
        AssertTimeline(
            !MainForm.TimelineInsertRequiresCompositionRefresh(12, 12)
            && !MainForm.TimelineInsertRequiresCompositionRefresh(12, 18)
            && MainForm.TimelineInsertRequiresCompositionRefresh(12, 6),
            "F5 composition refresh routing did not preserve the unchanged current-frame fast path.");

        var cursorTimeline = new AnimationTimeline();
        cursorTimeline.SynchronizeTracks(["cursor-layer"], defaultDuration: 25);
        var cursorTrack = cursorTimeline.FindTrackByTargetId("cursor-layer")
            ?? throw new InvalidOperationException("F5 playhead regression setup lost its track.");
        var cursorCell = new TimelineFrameCell(cursorTrack.Id, 0);
        AssertTimeline(cursorTimeline.InsertFrame(cursorTrack.Id, cursorCell.Frame), "F5 playhead regression did not insert its frame.");
        // Adobe Animate parity: inserting frames must not drag the playhead to the new exposure end.
        // The inserted range extended the layer to frame 25, but the cursor stays where it was.
        AssertTimeline(
            MainForm.ResolveTimelinePlayheadAfterInsert(currentFrame: 0, exposureEndFrame: 25) == 0,
            "F5 moved the playhead instead of leaving it on its original frame.");
        AssertTimeline(
            MainForm.ResolveTimelinePlayheadAfterInsert(currentFrame: 12, exposureEndFrame: 25) == 12
            && MainForm.ResolveTimelinePlayheadAfterInsert(currentFrame: 12, exposureEndFrame: 12) == 12,
            "F5 did not hold the playhead across an insert at or beyond the cursor.");

        var timeline = new AnimationTimeline();
        timeline.SynchronizeTracks(["layer-a"], defaultDuration: 10);
        var track = timeline.FindTrackByTargetId("layer-a")
            ?? throw new InvalidOperationException("Timeline frame command setup failed.");
        timeline.InsertBlankKeyframe(track.Id, 4);
        timeline.InsertKeyframe(track.Id, 7);

        AssertTimeline(timeline.InsertFrame(track.Id, 4, 2), "F5 did not insert frames.");
        AssertTimeline(track.Duration == 12, "F5 did not grow the track duration.");
        AssertTimeline(
            track.Keyframes.Select(item => (item.Frame, item.Kind)).SequenceEqual(new[]
            {
                (0, TimelineKeyframeKind.Populated),
                (4, TimelineKeyframeKind.Blank),
                (9, TimelineKeyframeKind.Populated)
            }),
            "F5 moved the selected key instead of extending its exposure and shifting later keys.");
        AssertTimeline(
            !timeline.EvaluateExposure(track.Id, 4).HasContent
            && !timeline.EvaluateExposure(track.Id, 5).HasContent,
            "Inserted frames did not extend the selected blank exposure.");

        AssertTimeline(timeline.RemoveFrame(track.Id, 3, 4), "Shift+F5 did not remove frames.");
        AssertTimeline(track.Duration == 8, "Shift+F5 did not shrink the track duration.");
        AssertTimeline(
            track.Keyframes.Select(item => (item.Frame, item.Kind)).SequenceEqual(new[]
            {
                (0, TimelineKeyframeKind.Populated),
                (3, TimelineKeyframeKind.Blank),
                (5, TimelineKeyframeKind.Populated)
            }),
            "Shift+F5 did not preserve the surviving blank exposure while shifting later keys left.");
        AssertTimeline(
            timeline.EvaluateExposure(track.Id, 4).SourceKeyframeFrame == 3
            && !timeline.EvaluateExposure(track.Id, 4).HasContent
            && timeline.EvaluateExposure(track.Id, 5).IsKeyframe,
            "Frame removal replaced surviving blank frames with preceding content.");

        var emptyScene = new VectorScene();
        emptyScene.CreateEmpty();
        var emptyTrack = emptyScene.Timeline.FindTrackByTargetId(emptyScene.LayerIds[0])
            ?? throw new InvalidOperationException("Empty timeline cell setup failed.");
        emptyScene.Timeline.SetTrackDuration(emptyTrack.Id, 6);
        using var timelineStrip = new TimelineStrip(emptyScene) { Size = new Size(760, 192) };
        timelineStrip.FrameWidth = 4;
        AssertTimeline(timelineStrip.FrameWidth == 8, "Timeline frame width did not clamp to its compact minimum.");
        timelineStrip.FrameWidth = 64;
        AssertTimeline(timelineStrip.FrameWidth == 32, "Timeline frame width did not clamp to its readable maximum.");
        timelineStrip.FrameWidth = 14;
        timelineStrip.FrameHeightPreset = TimelineFrameHeightPreset.Low;
        AssertTimeline(timelineStrip.FrameHeight == 22, "Low timeline frame height did not use the compact row metric.");
        timelineStrip.FrameHeightPreset = TimelineFrameHeightPreset.High;
        AssertTimeline(timelineStrip.FrameHeight == 34, "High timeline frame height did not use the expanded row metric.");
        timelineStrip.FrameHeightPreset = TimelineFrameHeightPreset.Medium;
        AssertTimeline(
            timelineStrip.FrameHeight == 28
            && TimelineStrip.RowHeightFor(TimelineFrameHeightPreset.Medium) == 28,
            "Medium timeline frame height did not retain the default row metric.");

        var frameContextMenu = RequireField(typeof(TimelineStrip), "_frameContextMenu").GetValue(timelineStrip)
            as ContextMenuStrip
            ?? throw new InvalidOperationException("Timeline frame command regression could not find the frame context menu.");
        var frameContextOpening = RequireMethod(typeof(TimelineStrip), "HandleFrameContextMenuOpening");
        var setFrameSelection = RequireMethod(typeof(TimelineStrip), "SetFrameSelection");
        var reverseMenuItem = frameContextMenu.Items
            .Cast<ToolStripItem>()
            .SingleOrDefault(item => item.Text is "Reverse Frames" or "翻转帧")
            ?? throw new InvalidOperationException("Timeline frame context menu did not expose Reverse Frames.");
        var originalLanguage = UiLocalization.CurrentLanguage;
        try
        {
            UiLocalization.SetLanguage(UiLanguage.English);
            timelineStrip.SelectSingleFrame(emptyTrack.Id, 2);
            frameContextOpening.Invoke(
                timelineStrip,
                new object?[] { frameContextMenu, new System.ComponentModel.CancelEventArgs() });
            var singleFrameEnabled = reverseMenuItem.Enabled;

            setFrameSelection.Invoke(
                timelineStrip,
                new object?[]
                {
                    new[]
                    {
                        new TimelineFrameCell(emptyTrack.Id, 2),
                        new TimelineFrameCell(emptyTrack.Id, 3)
                    },
                    new TimelineFrameCell(emptyTrack.Id, 2)
                });
            frameContextOpening.Invoke(
                timelineStrip,
                new object?[] { frameContextMenu, new System.ComponentModel.CancelEventArgs() });
            var multipleFramesEnabled = reverseMenuItem.Enabled;

            UiLocalization.SetLanguage(UiLanguage.SimplifiedChinese);
            AssertTimeline(
                !singleFrameEnabled
                && multipleFramesEnabled
                && reverseMenuItem.Text == "翻转帧"
                && UiLocalization.T("Reverse Frames") == "翻转帧",
                "Timeline frame context menu did not gate Reverse Frames by selection size or localize it to Simplified Chinese.");
        }
        finally
        {
            UiLocalization.SetLanguage(originalLanguage);
        }

        var dragGrid = new Rectangle(10, 20, 100, 60);
        AssertTimeline(
            TimelineStrip.ResolveFrameSelectionDragOffset(
                new Point(-200, -200),
                dragGrid,
                rowHeight: 20,
                frameCellWidth: 10,
                visibleTrackCount: 3) == (0, 0)
            && TimelineStrip.ResolveFrameSelectionDragOffset(
                new Point(1000, 1000),
                dragGrid,
                rowHeight: 20,
                frameCellWidth: 10,
                visibleTrackCount: 3) == (2, 9)
            && TimelineStrip.ResolveFrameSelectionDragOffset(
                new Point(35, 45),
                dragGrid,
                rowHeight: 20,
                frameCellWidth: 10,
                visibleTrackCount: 3) == (1, 2),
            "Timeline frame marquee drag did not clamp pointers outside the frame grid to an updateable endpoint.");
        const int emptyFrame = 8;
        timelineStrip.SelectSingleFrame(emptyTrack.Id, emptyFrame);
        AssertTimeline(
            timelineStrip.SelectedFrameCells.SequenceEqual([new TimelineFrameCell(emptyTrack.Id, emptyFrame)]),
            "The timeline did not retain a selection beyond the current last frame.");
        AssertTimeline(
            emptyScene.InsertTimelineFrame(0, emptyFrame)
            && emptyTrack.Duration == emptyFrame + 1,
            "Inserting an empty timeline cell did not extend the target track through the selected frame.");
        AssertTimeline(
            timelineStrip.SelectedFrameCells.SequenceEqual([new TimelineFrameCell(emptyTrack.Id, emptyFrame)]),
            "Extending the timeline discarded the selected empty frame cell.");
        var emptyAreaSelectionChanges = 0;
        timelineStrip.FrameSelectionChanged += (_, _) => emptyAreaSelectionChanges++;
        timelineStrip.ClearSelectionFromEmptyArea();
        AssertTimeline(
            !timelineStrip.HasFrameSelection
            && timelineStrip.SelectedFrameCells.Count == 0
            && emptyAreaSelectionChanges == 1,
            "Clicking empty timeline space did not clear the active frame selection.");

        var layeredScene = new VectorScene();
        layeredScene.CreateEmpty(5, 20);
        using var layeredTimelineStrip = new TimelineStrip(layeredScene) { Size = new Size(760, 320) };
        var targetTrack = layeredScene.Timeline.Tracks[3];
        layeredTimelineStrip.SelectSingleFrame(targetTrack.Id, 9);
        AssertTimeline(
            layeredTimelineStrip.ActiveTrackIndex == 3
            && layeredTimelineStrip.SelectedLayerCount == 1
            && layeredTimelineStrip.SelectedLayerTargetIds.SequenceEqual([targetTrack.TargetId])
            && layeredTimelineStrip.SelectedFrameCells.SequenceEqual([new TimelineFrameCell(targetTrack.Id, 9)]),
            "Selecting a frame left the previous layer highlighted beside the newly active layer.");
        layeredTimelineStrip.UpdateFrameSelectionFromPointer(new Point(-200, -200));
        AssertTimeline(
            layeredTimelineStrip.SelectedFrameCells.Contains(new TimelineFrameCell(layeredScene.Timeline.Tracks[0].Id, 0))
            && layeredTimelineStrip.SelectedFrameCells.Contains(new TimelineFrameCell(targetTrack.Id, 9)),
            "Dragging outside the timeline's upper-left corner did not extend the frame selection to the nearest grid cell.");
        layeredTimelineStrip.UpdateFrameSelectionFromPointer(new Point(2000, 2000));
        AssertTimeline(
            layeredTimelineStrip.SelectedFrameCells.Any(cell =>
                cell.TrackId == layeredScene.Timeline.Tracks[^1].Id
                && cell.Frame > 9)
            && layeredTimelineStrip.SelectedFrameCells.Contains(new TimelineFrameCell(targetTrack.Id, 9)),
            "Dragging outside the timeline's lower-right corner did not extend the frame selection to the nearest grid cell.");

        var scrollScene = new VectorScene();
        scrollScene.CreateEmpty(12, 20);
        using var scrollTimelineStrip = new TimelineStrip(scrollScene) { Size = new Size(760, 192) };
        var scrollAnchor = scrollScene.Timeline.Tracks[0];
        scrollTimelineStrip.SelectSingleFrame(scrollAnchor.Id, 4);
        var scrollLayout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(scrollTimelineStrip, null)!;
        var scrollTrackLeft = (int)scrollLayout.GetType().GetProperty("TrackLeft")!.GetValue(scrollLayout)!;
        var scrollPointerX = scrollTrackLeft + 4 * scrollTimelineStrip.FrameWidth + scrollTimelineStrip.FrameWidth / 2;
        AssertTimeline(
            TimelineStrip.ResolveFrameSelectionVerticalScrollDelta(-100, dragGrid) == -1
            && TimelineStrip.ResolveFrameSelectionVerticalScrollDelta(45, dragGrid) == 0
            && TimelineStrip.ResolveFrameSelectionVerticalScrollDelta(1000, dragGrid) == 1,
            "Timeline frame marquee vertical auto-scroll did not preserve its viewport-edge activation zones.");
        for (var index = 0; index < 12; index++)
        {
            scrollTimelineStrip.AutoScrollFrameSelection(new Point(scrollPointerX, 1000));
        }
        AssertTimeline(
            scrollTimelineStrip.SelectedFrameCells.Any(cell =>
                cell.TrackId == scrollScene.Timeline.Tracks[^1].Id
                && cell.Frame == 4),
            "Timeline frame marquee auto-scroll did not extend the selection through layers below the viewport.");
        for (var index = 0; index < 12; index++)
        {
            scrollTimelineStrip.AutoScrollFrameSelection(new Point(scrollPointerX, -1000));
        }
        AssertTimeline(
            scrollTimelineStrip.SelectedFrameCells.SequenceEqual([new TimelineFrameCell(scrollAnchor.Id, 4)]),
            "Timeline frame marquee auto-scroll did not return the selection endpoint to the first layer.");

        var resizeScene = new VectorScene();
        resizeScene.CreateEmpty(3, 20);
        using var resizeTimelineStrip = new TimelineStrip(resizeScene) { Size = new Size(760, 192) };
        resizeScene.Timeline.Clear();
        resizeTimelineStrip.RefreshTimelineForHeightResize();
        AssertTimeline(resizeScene.Timeline.Tracks.Count == 0,
            "A timeline height-only refresh unexpectedly synchronized model tracks.");
        resizeTimelineStrip.RefreshTimeline();
        var latestResizeTrack = resizeScene.Timeline.FindTrackByTargetId(resizeScene.LayerIds[^1]);
        if (latestResizeTrack is not null) resizeTimelineStrip.SelectSingleFrame(latestResizeTrack.Id, 6);
        AssertTimeline(
            resizeScene.Timeline.Tracks.Select(track => track.TargetId).SequenceEqual(resizeScene.LayerIds)
            && latestResizeTrack is not null
            && resizeTimelineStrip.ActiveTrackId == latestResizeTrack.Id
            && resizeTimelineStrip.SelectedFrameCells.SequenceEqual([new TimelineFrameCell(latestResizeTrack.Id, 6)]),
            "Explicitly refreshing the timeline did not restore the latest layer tracks and selection state.");
    }

    private static void RunTimelineFrameTransformMappingRegression()
    {
        var original = new TimelineFrameSelectionBounds(2, 4, 1, 2);
        var moved = TimelineStrip.ResolveFrameTransformTargetBounds(
            original,
            TimelineFrameTransformMode.Move,
            pointerFrame: 8,
            pointerTrackPosition: 4,
            moveStartFrame: 2,
            moveStartTrackPosition: 1,
            minimumFrame: 0,
            maximumFrame: 20,
            minimumTrackPosition: 0,
            maximumTrackPosition: 6);
        var clampedToStart = TimelineStrip.ResolveFrameTransformTargetBounds(
            original,
            TimelineFrameTransformMode.Move,
            pointerFrame: -100,
            pointerTrackPosition: -100,
            moveStartFrame: 2,
            moveStartTrackPosition: 1,
            minimumFrame: 0,
            maximumFrame: 20,
            minimumTrackPosition: 0,
            maximumTrackPosition: 6);
        var clampedToEnd = TimelineStrip.ResolveFrameTransformTargetBounds(
            original,
            TimelineFrameTransformMode.Move,
            pointerFrame: 100,
            pointerTrackPosition: 100,
            moveStartFrame: 2,
            moveStartTrackPosition: 1,
            minimumFrame: 0,
            maximumFrame: 20,
            minimumTrackPosition: 0,
            maximumTrackPosition: 6);
        AssertTimeline(
            moved == new TimelineFrameSelectionBounds(8, 10, 4, 5)
            && clampedToStart == new TimelineFrameSelectionBounds(0, 2, 0, 1)
            && clampedToEnd == new TimelineFrameSelectionBounds(18, 20, 5, 6),
            "Timeline frame transform movement did not preserve selection size or clamp to the available grid bounds.");

        var horizontalScale = TimelineStrip.ResolveFrameTransformTargetBounds(
            original,
            TimelineFrameTransformMode.ScaleLeft,
            pointerFrame: 0,
            pointerTrackPosition: 1,
            moveStartFrame: 0,
            moveStartTrackPosition: 0,
            minimumFrame: 0,
            maximumFrame: 20,
            minimumTrackPosition: 0,
            maximumTrackPosition: 6);
        var verticalScale = TimelineStrip.ResolveFrameTransformTargetBounds(
            original,
            TimelineFrameTransformMode.ScaleBottom,
            pointerFrame: 4,
            pointerTrackPosition: 5,
            moveStartFrame: 0,
            moveStartTrackPosition: 0,
            minimumFrame: 0,
            maximumFrame: 20,
            minimumTrackPosition: 0,
            maximumTrackPosition: 6);
        var cornerScale = TimelineStrip.ResolveFrameTransformTargetBounds(
            original,
            TimelineFrameTransformMode.ScaleTopLeft,
            pointerFrame: 0,
            pointerTrackPosition: 0,
            moveStartFrame: 0,
            moveStartTrackPosition: 0,
            minimumFrame: 0,
            maximumFrame: 20,
            minimumTrackPosition: 0,
            maximumTrackPosition: 6);
        AssertTimeline(
            horizontalScale == new TimelineFrameSelectionBounds(0, 4, 1, 2)
            && verticalScale == new TimelineFrameSelectionBounds(2, 4, 1, 5)
            && cornerScale == new TimelineFrameSelectionBounds(0, 4, 0, 2),
            "Timeline frame transform edge and corner scaling did not resize the expected axes.");

        var visibleTrackIds = new[] { "track-a", "track-b", "track-c" };
        var moveOriginal = new TimelineFrameSelectionBounds(2, 4, 0, 1);
        var sourceCells = Enumerable.Range(moveOriginal.FirstTrackPosition, moveOriginal.TrackCount)
            .SelectMany(trackPosition => Enumerable.Range(moveOriginal.FirstFrame, moveOriginal.FrameCount)
                .Select(frame => new TimelineFrameCell(visibleTrackIds[trackPosition], frame)))
            .ToArray();
        var movePairs = TimelineStrip.ResolveFrameTransformCells(
            sourceCells,
            visibleTrackIds,
            moveOriginal,
            new TimelineFrameSelectionBounds(5, 7, 1, 2),
            TimelineFrameTransformMode.Move);
        var expectedMovedCells = new HashSet<TimelineFrameCell>(
        [
            new("track-b", 5), new("track-b", 6), new("track-b", 7),
            new("track-c", 5), new("track-c", 6), new("track-c", 7)
        ]);
        AssertTimeline(
            movePairs.Count == sourceCells.Length
            && movePairs.Select(pair => pair.Destination).ToHashSet().SetEquals(expectedMovedCells)
            && movePairs.All(pair => pair.Destination.Frame == pair.Source.Frame + 3),
            "Timeline frame transform movement did not preserve every source cell's relative offset.");

        var expandedTarget = new TimelineFrameSelectionBounds(2, 8, 0, 2);
        var expandedPairs = TimelineStrip.ResolveFrameTransformCells(
            sourceCells,
            visibleTrackIds,
            moveOriginal,
            expandedTarget,
            TimelineFrameTransformMode.ScaleBottomRight);
        var expandedDestinations = expandedPairs.Select(pair => pair.Destination).ToHashSet();
        var expectedExpandedDestinations = Enumerable.Range(expandedTarget.FirstTrackPosition, expandedTarget.TrackCount)
            .SelectMany(trackPosition => Enumerable.Range(expandedTarget.FirstFrame, expandedTarget.FrameCount)
                .Select(frame => new TimelineFrameCell(visibleTrackIds[trackPosition], frame)))
            .ToHashSet();
        AssertTimeline(
            expandedPairs.Count == expectedExpandedDestinations.Count
            && expandedDestinations.SetEquals(expectedExpandedDestinations)
            && expandedPairs.Select(pair => pair.Source).ToHashSet().SetEquals(sourceCells),
            "Timeline frame transform enlargement did not fill the target rectangle from the selected source cells.");

        var compressedOriginal = new TimelineFrameSelectionBounds(2, 8, 0, 2);
        var compressedSourceCells = Enumerable.Range(compressedOriginal.FirstTrackPosition, compressedOriginal.TrackCount)
            .SelectMany(trackPosition => Enumerable.Range(compressedOriginal.FirstFrame, compressedOriginal.FrameCount)
                .Select(frame => new TimelineFrameCell(visibleTrackIds[trackPosition], frame)))
            .ToArray();
        var compressedTarget = new TimelineFrameSelectionBounds(2, 4, 0, 1);
        var compressedPairs = TimelineStrip.ResolveFrameTransformCells(
            compressedSourceCells,
            visibleTrackIds,
            compressedOriginal,
            compressedTarget,
            TimelineFrameTransformMode.ScaleBottomRight);
        var compressedDestinations = compressedPairs.Select(pair => pair.Destination).ToHashSet();
        AssertTimeline(
            compressedPairs.Count == compressedTarget.FrameCount * compressedTarget.TrackCount
            && compressedDestinations.Count == compressedPairs.Count
            && compressedDestinations.All(cell => cell.Frame is >= 2 and <= 4)
            && compressedDestinations.All(cell => cell.TrackId is "track-a" or "track-b"),
            "Timeline frame transform compression did not resolve source collisions to unique target cells.");
    }

    private static void RunTimelineFrameTransformCommandRegression()
    {
        var transform = RequireMethod(typeof(MainForm), "TransformTimelineFrames");
        var undo = RequireMethod(typeof(MainForm), "UndoLastEdit");
        var timelineField = RequireField(typeof(MainForm), "_timeline");
        var workspaceTabsField = RequireField(typeof(MainForm), "_workspaceTabs");
        var undoStackField = RequireField(typeof(MainForm), "_undoStack");

        using var form = new MainForm();
        var workspaceTabs = workspaceTabsField.GetValue(form) as WorkspaceTabs
            ?? throw new InvalidOperationException("Timeline transform regression did not find the workspace tabs.");
        workspaceTabs.SelectedView = WorkspaceView.BasicDrawing;
        Application.DoEvents();
        var timelineStrip = timelineField.GetValue(form) as TimelineStrip
            ?? throw new InvalidOperationException("Timeline transform regression did not find the timeline control.");
        var scene = timelineStrip.Context switch
        {
            VectorScene vectorScene => vectorScene,
            DrawingObjectDefinition objectDefinition => objectDefinition.Scene,
            _ => null
        } ?? throw new InvalidOperationException("Timeline transform regression did not bind a drawing scene.");
        scene.CreateEmpty(layers: 1);
        scene.EditFrame = 0;
        var objectIndex = scene.AddObject(
            0,
            PointF.Empty,
            new SizeF(20, 20),
            0,
            0,
            Color.Teal,
            6,
            ShapeKind.Rectangle);
        var track = scene.Timeline.FindTrackByTargetId(scene.LayerIds[0])
            ?? throw new InvalidOperationException("Timeline transform regression lost its drawing track.");
        scene.Timeline.SetTrackDuration(track.Id, 8);
        timelineStrip.RefreshTimeline();
        var sourceCell = new TimelineFrameCell(track.Id, 0);
        var destinationCell = new TimelineFrameCell(track.Id, 2);
        timelineStrip.SelectFrameCells([sourceCell], sourceCell);
        var initialUndoCount = ((System.Collections.ICollection)(undoStackField.GetValue(form)
            ?? throw new InvalidOperationException("Timeline transform regression lost the undo stack."))).Count;
        var timelineChangedCount = 0;
        scene.Timeline.Changed += (_, _) => timelineChangedCount++;

        var transformed = transform.Invoke(
            form,
            [new TimelineFrameTransformRequestedEventArgs(
                TimelineFrameTransformMode.Move,
                [new TimelineFrameTransformCell(sourceCell, destinationCell)])]) is true;
        var movedObject = objectIndex < scene.ObjectCount && scene.IsObjectActive(objectIndex, 2);
        var sourceIsBlank = !scene.Timeline.EvaluateExposure(track.Id, 0).HasContent;
        var destinationHasContent = scene.Timeline.EvaluateExposure(track.Id, 2).HasContent;
        var movedSelection = timelineStrip.SelectedFrameCells.SequenceEqual([destinationCell]);
        var undoCountAfterTransform = ((System.Collections.ICollection)undoStackField.GetValue(form)!).Count;
        AssertTimeline(
            transformed
            && movedObject
            && sourceIsBlank
            && destinationHasContent
            && movedSelection
            && timelineChangedCount == 1
            && undoCountAfterTransform == initialUndoCount + 1,
            "Timeline frame transform did not commit its drawing Cel, selection, notification, and undo state as one operation.");

        var undone = undo.Invoke(form, null) is true;
        var restoredObject = objectIndex < scene.ObjectCount && scene.IsObjectActive(objectIndex, 0);
        var restoredSource = scene.Timeline.EvaluateExposure(track.Id, 0).HasContent;
        var restoredDestination = !scene.Timeline.EvaluateExposure(track.Id, 2).IsKeyframe;
        AssertTimeline(
            undone
            && restoredObject
            && restoredSource
            && restoredDestination
            && timelineStrip.SelectedFrameCells.SequenceEqual([sourceCell]),
            "Undoing a timeline frame transform did not restore the source Cel, remove the destination, and recover selection.");

        var heldSourceCells = Enumerable.Range(0, 4)
            .Select(frame => new TimelineFrameCell(track.Id, frame))
            .ToArray();
        var heldDestinationCells = heldSourceCells
            .Select(cell => new TimelineFrameCell(cell.TrackId, cell.Frame + 2))
            .ToArray();
        timelineStrip.SelectFrameCells(heldSourceCells, heldSourceCells[0]);
        var heldExposureMoved = transform.Invoke(
            form,
            [new TimelineFrameTransformRequestedEventArgs(
                TimelineFrameTransformMode.Move,
                heldSourceCells.Select((cell, index) => new TimelineFrameTransformCell(cell, heldDestinationCells[index])).ToArray())]) is true;
        var heldTrack = scene.Timeline.FindTrack(track.Id)!;
        AssertTimeline(
            heldExposureMoved
            && heldTrack.Keyframes.Select(key => (key.Frame, key.Kind)).SequenceEqual(new[]
            {
                (0, TimelineKeyframeKind.Blank),
                (2, TimelineKeyframeKind.Populated)
            })
            && Enumerable.Range(3, 4).All(frame =>
                heldTrack.EvaluateExposure(frame) is { HasContent: true, IsKeyframe: false, SourceKeyframeFrame: 2 }
                && Enumerable.Range(0, scene.ObjectCount).Count(index => scene.IsObjectActive(index, frame)) == 1)
            && timelineStrip.SelectedFrameCells.ToHashSet().SetEquals(heldDestinationCells),
            "Moving a selected held exposure converted every frame to a keyframe instead of preserving the Cel exposure.");

        var scalePairs = TimelineStrip.ResolveFrameTransformCells(
            heldSourceCells,
            [track.Id],
            new TimelineFrameSelectionBounds(0, 3, 0, 0),
            new TimelineFrameSelectionBounds(0, 9, 0, 0),
            TimelineFrameTransformMode.ScaleRight);
        timelineStrip.SelectFrameCells(heldSourceCells, heldSourceCells[0]);
        var heldExposureScaled = transform.Invoke(
            form,
            [new TimelineFrameTransformRequestedEventArgs(TimelineFrameTransformMode.ScaleRight, scalePairs)]) is true;
        var scaledTrack = scene.Timeline.FindTrack(track.Id)!;
        AssertTimeline(
            heldExposureScaled
            && scaledTrack.Duration == 10
            && scaledTrack.Keyframes.Select(key => (key.Frame, key.Kind)).SequenceEqual(new[]
            {
                (0, TimelineKeyframeKind.Blank),
                (5, TimelineKeyframeKind.Populated)
            })
            && scaledTrack.EvaluateExposure(9) is { HasContent: true, SourceKeyframeFrame: 5 }
            && timelineStrip.SelectedFrameCells.ToHashSet().SetEquals(scalePairs.Select(pair => pair.Destination)),
            "Scaling a selected exposure did not preserve its keyframe boundaries and extend the held tail to the destination.");

        foreach (var frameOffset in new[] { 5, 1 })
        {
            scene.CreateEmpty(layers: 1);
            scene.EditFrame = 0;
            scene.AddObject(0, PointF.Empty, new SizeF(20, 20), 0, 0, Color.Teal, 6, ShapeKind.Rectangle);
            var consecutiveTrack = scene.Timeline.FindTrackByTargetId(scene.LayerIds[0])
                ?? throw new InvalidOperationException("Consecutive-key movement regression lost its drawing track.");
            scene.Timeline.SetTrackDuration(consecutiveTrack.Id, 12);
            for (var frame = 1; frame < 5; frame++)
            {
                AssertTimeline(scene.InsertTimelineKeyframe(0, frame),
                    "Consecutive-key movement regression could not create five populated keys.");
            }
            timelineStrip.RefreshTimeline();
            var movedSources = Enumerable.Range(2, 3)
                .Select(frame => new TimelineFrameCell(consecutiveTrack.Id, frame)).ToArray();
            var movedPairs = movedSources.Select(cell => new TimelineFrameTransformCell(cell,
                new TimelineFrameCell(cell.TrackId, cell.Frame + frameOffset))).ToArray();
            timelineStrip.SelectFrameCells(movedSources, movedSources[0]);
            var undoCountBeforeMove = ((System.Collections.ICollection)undoStackField.GetValue(form)!).Count;
            var changedCountBeforeMove = timelineChangedCount;
            var keysMoved = transform.Invoke(form,
                [new TimelineFrameTransformRequestedEventArgs(TimelineFrameTransformMode.Move, movedPairs)]) is true;
            var remainingTrack = scene.Timeline.FindTrack(consecutiveTrack.Id)!;
            AssertTimeline(keysMoved
                && remainingTrack.Keyframes.Select(key => key.Frame)
                    .SequenceEqual(new[] { 0, 1, 2 + frameOffset, 3 + frameOffset, 4 + frameOffset })
                && Enumerable.Range(2, frameOffset).All(frame =>
                    remainingTrack.EvaluateExposure(frame) is { HasContent: true, IsKeyframe: false, SourceKeyframeFrame: 1 }
                    && Enumerable.Range(0, scene.ObjectCount).Count(index => scene.IsObjectActive(index, frame)) == 1)
                && movedPairs.All(pair => remainingTrack.EvaluateExposure(pair.Destination.Frame)
                    is { HasContent: true, IsKeyframe: true })
                && timelineStrip.SelectedFrameCells.ToHashSet().SetEquals(movedPairs.Select(pair => pair.Destination))
                && timelineChangedCount == changedCountBeforeMove + 1
                && ((System.Collections.ICollection)undoStackField.GetValue(form)!).Count == undoCountBeforeMove + 1,
                "Moving consecutive keys inserted blank keys into the held gap or broke overlap, selection, notification, or undo grouping.");
            AssertTimeline(undo.Invoke(form, null) is true
                && scene.Timeline.FindTrack(consecutiveTrack.Id)!.Keyframes.Select(key => key.Frame)
                    .SequenceEqual(Enumerable.Range(0, 5))
                && Enumerable.Range(0, scene.ObjectCount).All(index => scene.ObjectKeyframeFrame[index] is >= 0 and < 5)
                && timelineStrip.SelectedFrameCells.ToHashSet().SetEquals(movedSources),
                "Undoing consecutive-key movement did not restore the original keys, Cels, and selection.");
        }

        var drawingObject = timelineStrip.Context as DrawingObjectDefinition
            ?? throw new InvalidOperationException("Timeline transform regression did not bind the drawing-object timeline context.");
        var projectField = RequireField(typeof(MainForm), "_project");
        var project = projectField.GetValue(form) as VectorProject
            ?? throw new InvalidOperationException("Timeline transform regression did not find the project.");
        scene.CreateEmpty(layers: 2);
        drawingObject.SynchronizeTimelineTracks();
        var sourceLayerId = scene.LayerIds[0];
        var targetLayerId = scene.LayerIds[1];
        var sourceTrack = scene.Timeline.FindTrackByTargetId(sourceLayerId)
            ?? throw new InvalidOperationException("Timeline cross-layer transform regression lost its source track.");
        var targetTrack = scene.Timeline.FindTrackByTargetId(targetLayerId)
            ?? throw new InvalidOperationException("Timeline cross-layer transform regression lost its target track.");
        scene.Timeline.SetTrackDuration(sourceTrack.Id, 4);
        scene.Timeline.SetTrackDuration(targetTrack.Id, 4);
        scene.EditFrame = 0;
        scene.AddObject(
            0,
            PointF.Empty,
            new SizeF(20, 20),
            0,
            0,
            Color.Teal,
            6,
            ShapeKind.Rectangle);
        scene.AddObject(
            1,
            new PointF(320, 0),
            new SizeF(20, 20),
            0,
            0,
            Color.Coral,
            6,
            ShapeKind.Ellipse);
        AssertTimeline(
            scene.InsertTimelineKeyframe(1, 2),
            "Timeline cross-layer transform regression could not establish the destination Cel.");
        timelineStrip.RefreshTimeline();
        var celSourceCell = new TimelineFrameCell(sourceTrack.Id, 0);
        var celDestinationCell = new TimelineFrameCell(targetTrack.Id, 2);
        timelineStrip.SelectFrameCells([celSourceCell], celSourceCell);
        var celTransformed = transform.Invoke(
            form,
            [new TimelineFrameTransformRequestedEventArgs(
                TimelineFrameTransformMode.Move,
                [new TimelineFrameTransformCell(celSourceCell, celDestinationCell)])]) is true;
        var activeDestinationObjects = Enumerable.Range(0, scene.ObjectCount)
            .Where(index => scene.IsObjectActive(index, 2))
            .ToArray();
        AssertTimeline(
            celTransformed
            && !scene.Timeline.EvaluateExposure(sourceTrack.Id, 0).HasContent
            && activeDestinationObjects.Length == 1
            && scene.Argb[activeDestinationObjects[0]] == Color.Teal.ToArgb()
            && scene.TimelineObjectCountForKeyframe(1, 2) == 1,
            "Cross-layer timeline frame movement did not overwrite the destination drawing Cel.");

        var child = project.AddDrawingObject("Timeline transform child");
        DrawingObjectInstanceDefinition? sourceInstance = null;
        DrawingObjectInstanceDefinition? targetInstance = null;
        var instancesAdded = project.TryAddDrawingObjectInstance(
                drawingObject.Id,
                child.Id,
                PointF.Empty,
                sourceLayerId,
                out sourceInstance)
            && sourceInstance is not null
            && project.TryAddDrawingObjectInstance(
                drawingObject.Id,
                child.Id,
                PointF.Empty,
                targetLayerId,
                out targetInstance)
            && targetInstance is not null;
        AssertTimeline(
            instancesAdded,
            "Timeline cross-layer transform regression could not create source and target instances.");
        var sourceInstanceState = sourceInstance!.EvaluateState(0) with { X = 120, Y = 30 };
        var targetInstanceState = targetInstance!.EvaluateState(0) with { X = 820, Y = 40 };
        var targetFrameState = targetInstanceState with { X = 920, Y = 50 };
        AssertTimeline(
            sourceInstance.SetStateAtFrame(0, sourceInstanceState)
            && targetInstance.SetStateAtFrame(0, targetInstanceState)
            && targetTrack.EvaluateExposure(2).IsKeyframe
            && targetTrack.EvaluateExposure(2).HasContent
            && targetInstance.SetStateAtFrame(2, targetFrameState),
            "Timeline cross-layer transform regression could not establish distinct instance states.");
        timelineStrip.RefreshTimeline();
        var crossLayerSourceCell = new TimelineFrameCell(sourceTrack.Id, 0);
        var crossLayerDestinationCell = new TimelineFrameCell(targetTrack.Id, 2);
        timelineStrip.SelectFrameCells([crossLayerSourceCell], crossLayerSourceCell);
        var crossLayerTransformed = transform.Invoke(
            form,
            [new TimelineFrameTransformRequestedEventArgs(
                TimelineFrameTransformMode.Move,
                [new TimelineFrameTransformCell(crossLayerSourceCell, crossLayerDestinationCell)])]) is true;
        var movedTargetState = targetInstance.EvaluateState(2);
        AssertTimeline(
            crossLayerTransformed
            && !scene.Timeline.EvaluateExposure(sourceTrack.Id, 0).HasContent
            && scene.Timeline.EvaluateExposure(targetTrack.Id, 2).HasContent
            && NearlyEqual(movedTargetState.X, sourceInstanceState.X)
            && NearlyEqual(movedTargetState.Y, sourceInstanceState.Y),
            "Cross-layer timeline frame movement did not overwrite the target instance state with the source frame.");
    }

    private static void RunTimelineTrackSynchronizationRegression()
    {
        var timeline = new AnimationTimeline();
        timeline.SynchronizeTracks(["layer-a", "layer-b"], defaultDuration: 12);
        var trackA = timeline.FindTrackByTargetId("layer-a")
            ?? throw new InvalidOperationException("Timeline synchronization did not create layer-a.");
        var trackB = timeline.FindTrackByTargetId("layer-b")
            ?? throw new InvalidOperationException("Timeline synchronization did not create layer-b.");
        timeline.InsertBlankKeyframe(trackA.Id, 4);
        timeline.SetTrackDuration(trackB.Id, 6);

        timeline.SynchronizeTracks(["layer-b", "layer-c", "layer-a", "layer-b"], defaultDuration: 30);
        var synchronizedA = timeline.FindTrackByTargetId("layer-a");
        var synchronizedB = timeline.FindTrackByTargetId("layer-b");
        var synchronizedC = timeline.FindTrackByTargetId("layer-c");
        AssertTimeline(
            timeline.Tracks.Select(item => item.TargetId).SequenceEqual(new[] { "layer-b", "layer-c", "layer-a" }),
            "Track synchronization did not follow target order or remove duplicate target IDs.");
        AssertTimeline(
            ReferenceEquals(trackA, synchronizedA)
            && ReferenceEquals(trackB, synchronizedB)
            && synchronizedA?.Id == trackA.Id
            && synchronizedB?.Id == trackB.Id,
            "Track synchronization replaced existing tracks instead of preserving stable IDs and data.");
        AssertTimeline(
            synchronizedA is not null
            && synchronizedB is not null
            && synchronizedA.Duration == 12
            && synchronizedB.Duration == 6
            && synchronizedA.Keyframes.Any(item => item.Frame == 4 && item.Kind == TimelineKeyframeKind.Blank),
            "Track synchronization discarded existing duration or keyframe data.");
        AssertTimeline(
            synchronizedC is not null
            && synchronizedC.Duration == 30
            && synchronizedC.Keyframes.Count == 1
            && synchronizedC.Keyframes[0] == new TimelineKeyframe(0, TimelineKeyframeKind.Populated),
            "New synchronized track did not receive the requested populated default exposure.");
    }

    private static void RunTimelineSnapshotRegression()
    {
        var timeline = new AnimationTimeline();
        timeline.SynchronizeTracks(["layer-a", "layer-b"], defaultDuration: 10);
        var trackA = timeline.FindTrackByTargetId("layer-a")
            ?? throw new InvalidOperationException("Timeline snapshot setup did not create layer-a.");
        var trackB = timeline.FindTrackByTargetId("layer-b")
            ?? throw new InvalidOperationException("Timeline snapshot setup did not create layer-b.");
        timeline.InsertBlankKeyframe(trackA.Id, 3);
        timeline.SetTrackDuration(trackB.Id, 7);
        timeline.InsertKeyframe(trackB.Id, 5);
        var expectedAId = trackA.Id;
        var expectedBId = trackB.Id;
        var snapshot = timeline.CreateSnapshot();

        timeline.ClearKeyframe(trackA.Id, 3);
        timeline.InsertFrame(trackB.Id, 2, 4);
        timeline.SynchronizeTracks(["replacement"], defaultDuration: 2);
        timeline.RestoreSnapshot(snapshot);

        var restoredA = timeline.FindTrackByTargetId("layer-a");
        var restoredB = timeline.FindTrackByTargetId("layer-b");
        AssertTimeline(
            timeline.Tracks.Select(item => item.TargetId).SequenceEqual(new[] { "layer-a", "layer-b" })
            && restoredA?.Id == expectedAId
            && restoredB?.Id == expectedBId,
            "Timeline snapshot restore did not recover track order and stable IDs.");
        AssertTimeline(
            restoredA is not null
            && restoredB is not null
            && restoredA.Duration == 10
            && restoredA.Keyframes.SequenceEqual(new[]
            {
                new TimelineKeyframe(0, TimelineKeyframeKind.Populated),
                new TimelineKeyframe(3, TimelineKeyframeKind.Blank)
            })
            && restoredB.Duration == 7
            && restoredB.Keyframes.SequenceEqual(new[]
            {
                new TimelineKeyframe(0, TimelineKeyframeKind.Populated),
                new TimelineKeyframe(5, TimelineKeyframeKind.Populated)
            }),
            "Timeline snapshot restore did not recover durations and keyframes.");
    }

    private static void RunVectorSceneTimelineSnapshotRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty(layers: 2);
        scene.EditFrame = 0;
        scene.AddObject(0, PointF.Empty, new SizeF(20, 20), 0, 0, Color.Teal, 6, ShapeKind.Rectangle);
        var firstLayerId = scene.LayerIds[0];
        var secondLayerId = scene.LayerIds[1];
        var firstTrack = scene.Timeline.FindTrackByTargetId(firstLayerId)
            ?? throw new InvalidOperationException("Vector scene did not create a timeline track for its first layer.");
        var secondTrack = scene.Timeline.FindTrackByTargetId(secondLayerId)
            ?? throw new InvalidOperationException("Vector scene did not create a timeline track for its second layer.");
        scene.Timeline.InsertBlankKeyframe(firstTrack.Id, 4);
        scene.Timeline.InsertBlankKeyframe(firstTrack.Id, 8);
        scene.EditFrame = 8;
        scene.AddObject(0, new PointF(40, 0), new SizeF(20, 20), 0, 0, Color.Coral, 6, ShapeKind.Ellipse);
        scene.Timeline.SetTrackDuration(secondTrack.Id, 16);
        var expectedFirstTrackId = firstTrack.Id;
        var expectedSecondTrackId = secondTrack.Id;
        var snapshot = scene.CreateSnapshot();

        scene.Timeline.ClearKeyframe(firstTrack.Id, 4);
        scene.Timeline.InsertFrame(secondTrack.Id, 2, 5);
        scene.RestoreSnapshot(snapshot);

        var restoredFirst = scene.Timeline.FindTrackByTargetId(firstLayerId);
        var restoredSecond = scene.Timeline.FindTrackByTargetId(secondLayerId);
        AssertTimeline(
            scene.LayerIds.SequenceEqual(new[] { firstLayerId, secondLayerId })
            && restoredFirst?.Id == expectedFirstTrackId
            && restoredSecond?.Id == expectedSecondTrackId,
            "Vector scene snapshot did not restore stable layer and timeline track IDs.");
        AssertTimeline(
            scene.IsLayerActive(0, 3)
            && !scene.IsLayerActive(0, 4)
            && !scene.IsLayerActive(0, 7)
            && scene.IsLayerActive(0, 8)
            && restoredSecond?.Duration == 16,
            "Vector scene snapshot did not restore timeline-backed layer exposure.");
    }

    private static void RunVectorSceneSnapshotMemoryEstimateRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        var baseline = scene.CreateSnapshot().EstimateMemoryBytes();
        for (var index = 0; index < 32; index++)
        {
            var offset = index * 24f;
            var path = scene.AddPathObjectContours(
                0,
                [[
                    new PointF(offset, 0),
                    new PointF(offset + 16, 0),
                    new PointF(offset + 8, 16),
                    new PointF(offset, 0)
                ]],
                0,
                Color.Teal,
                Color.Transparent,
                8);
            scene.SetLinearGradient(path, Color.Teal, Color.Coral);
            scene.AddFreehandStroke(
                0,
                [
                    new PointF(offset, 32),
                    new PointF(offset + 8, 48),
                    new PointF(offset + 16, 32)
                ],
                6,
                Color.White,
                brushStroke: false,
                8);
        }

        var estimate = scene.CreateSnapshot().EstimateMemoryBytes();
        AssertTimeline(
            estimate > baseline + 16_000,
            "Vector scene snapshot memory estimation did not include geometry, gradients, and freehand point buffers.");
    }

    private static void RunEditableTextObjectRegression()
    {
        static TextObjectData CreateTextData(
            string content,
            TextFontStyle style = TextFontStyle.Regular,
            TextHorizontalAlignment alignment = TextHorizontalAlignment.Left,
            string familyName = TextGeometry.FallbackFontFamilyName)
        {
            return TextGeometry.NormalizeForAuthoring(new TextObjectData(
                content,
                familyName,
                36,
                style,
                alignment,
                new SizeF(9_000, 5_000)));
        }

        static RectangleF BoundsOf(IReadOnlyList<PointF[]> contours)
        {
            var points = contours.SelectMany(contour => contour).ToArray();
            if (points.Length == 0) return RectangleF.Empty;
            var left = points.Min(point => point.X);
            var top = points.Min(point => point.Y);
            return RectangleF.FromLTRB(
                left,
                top,
                points.Max(point => point.X),
                points.Max(point => point.Y));
        }

        var alignmentBounds = new Dictionary<TextHorizontalAlignment, RectangleF>();
        foreach (var alignment in Enum.GetValues<TextHorizontalAlignment>())
        {
            var data = CreateTextData("Align", alignment: alignment);
            AssertTimeline(
                TextGeometry.TryCreateWorldContours(data, PointF.Empty, data.LayoutSize, 0, out var contours)
                && contours.Length > 0,
                $"Text geometry did not create {alignment} aligned outlines.");
            alignmentBounds[alignment] = BoundsOf(contours);
        }
        AssertTimeline(
            alignmentBounds[TextHorizontalAlignment.Left].Left
                < alignmentBounds[TextHorizontalAlignment.Center].Left
            && alignmentBounds[TextHorizontalAlignment.Center].Left
                < alignmentBounds[TextHorizontalAlignment.Right].Left,
            "Text alignment did not move glyph outlines across the fixed layout width.");

        foreach (var style in Enum.GetValues<TextFontStyle>())
        {
            var data = CreateTextData("Vector \u6587\u672c\n\u7b2c\u4e8c\u884c", style);
            AssertTimeline(
                TextGeometry.TryCreateWorldContours(data, new PointF(120, -80), data.LayoutSize, 0.2f, out var contours)
                && contours.Length > 0
                && contours.All(contour => contour.Length >= 3),
                $"Multiline CJK text did not create valid {style} outline contours.");
        }

        var cachedTextData = CreateTextData(
            "Cached vector text \u6587\u672c",
            TextFontStyle.Bold,
            TextHorizontalAlignment.Center);
        var cacheBuildsBefore = TextGeometry.CanonicalContourBuildCount;
        AssertTimeline(
            TextGeometry.TryCreateWorldContours(
                cachedTextData,
                new PointF(240, -160),
                cachedTextData.LayoutSize,
                0.15f,
                out var firstCachedContours)
            && firstCachedContours.Length > 0,
            "Text canonical contour cache regression could not create its initial geometry.");
        var expectedFirstPoint = firstCachedContours[0][0];
        firstCachedContours[0][0] = new PointF(123_456, -654_321);

        const int warmTextGeometrySamples = 32;
        var warmAllocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var warmTextGeometryWatch = Stopwatch.StartNew();
        PointF[][] warmCachedContours = [];
        for (var sample = 0; sample < warmTextGeometrySamples; sample++)
        {
            if (!TextGeometry.TryCreateWorldContours(
                    cachedTextData,
                    new PointF(240, -160),
                    cachedTextData.LayoutSize,
                    0.15f,
                    out warmCachedContours))
            {
                throw new InvalidOperationException("Warm text geometry cache lookup failed.");
            }
        }
        warmTextGeometryWatch.Stop();
        var warmAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - warmAllocatedBefore;
        var warmAverageMilliseconds = warmTextGeometryWatch.Elapsed.TotalMilliseconds / warmTextGeometrySamples;
        var cacheBuildsAfterWarm = TextGeometry.CanonicalContourBuildCount;
        var editedCachedTextData = cachedTextData with { Content = cachedTextData.Content + " edited" };
        AssertTimeline(
            TextGeometry.TryCreateWorldContours(
                editedCachedTextData,
                PointF.Empty,
                editedCachedTextData.LayoutSize,
                0,
                out var editedCachedContours)
            && editedCachedContours.Length > 0
            && cacheBuildsAfterWarm == cacheBuildsBefore + 1
            && TextGeometry.CanonicalContourBuildCount == cacheBuildsBefore + 2
            && warmCachedContours.Length > 0
            && warmCachedContours[0][0] == expectedFirstPoint
            && !ReferenceEquals(firstCachedContours, warmCachedContours)
            && !ReferenceEquals(firstCachedContours[0], warmCachedContours[0]),
            "Text canonical contours were rebuilt on a warm lookup, reused mutable world arrays, or ignored an edited payload.");
        var warmTextGeometryBudgetMet = warmAverageMilliseconds <= RenderCollectBudgetMilliseconds;
        Console.WriteLine($"text_geometry_warm_avg_ms={warmAverageMilliseconds:0.000}");
        Console.WriteLine($"text_geometry_warm_allocated_bytes={warmAllocatedBytes}");
        Console.WriteLine($"text_geometry_warm_canonical_rebuilds={cacheBuildsAfterWarm - cacheBuildsBefore - 1}");
        Console.WriteLine($"text_geometry_warm_budget_ms={RenderCollectBudgetMilliseconds:0.000}");
        Console.WriteLine($"text_geometry_warm_budget_met={warmTextGeometryBudgetMet.ToString().ToLowerInvariant()}");

        var missingFontData = CreateTextData(
            "Fallback",
            familyName: "V2D Missing Font Family 9E737EA7");
        AssertTimeline(
            TextGeometry.TryCreateWorldContours(
                missingFontData,
                PointF.Empty,
                missingFontData.LayoutSize,
                0,
                out var fallbackContours)
            && fallbackContours.Length > 0,
            "A missing text font did not fall back to an installed family.");

        var scene = new VectorScene();
        scene.CreateEmpty();
        var leading = scene.AddObject(
            0,
            new PointF(-12_000, 0),
            new SizeF(400, 400),
            0,
            0,
            Color.Teal,
            3,
            ShapeKind.Rectangle);
        var firstText = scene.AddTextObject(0, PointF.Empty, CreateTextData("First"), Color.Coral);
        scene.AddObject(
            0,
            new PointF(12_000, 0),
            new SizeF(400, 400),
            0,
            0,
            Color.Gold,
            3,
            ShapeKind.Ellipse);
        var secondText = scene.AddTextObject(
            0,
            new PointF(0, 5_000),
            CreateTextData("Second", TextFontStyle.Bold, TextHorizontalAlignment.Right),
            Color.RoyalBlue);
        var hasStoredFirst = scene.TryGetTextObjectData(firstText, out var storedFirst);
        var hasStoredSecond = scene.TryGetTextObjectData(secondText, out var storedSecond);
        AssertTimeline(
            hasStoredFirst && hasStoredSecond,
            "Editable text payloads were not stored with their objects.");
        var snapshot = scene.CreateSnapshot();
        AssertTimeline(
            snapshot.TextObjects.Count == 2
            && snapshot.TextObjects[firstText] == storedFirst
            && snapshot.TextObjects[secondText] == storedSecond,
            "Vector scene snapshots did not capture editable text payloads.");

        AssertTimeline(
            scene.UpdateTextObjectData(firstText, storedFirst with { Content = "First edited" })
            && scene.RemoveObjectAt(leading)
            && scene.TryGetTextObjectData(0, out var swappedSecond)
            && swappedSecond == storedSecond
            && scene.TryGetTextObjectData(1, out var retainedFirst)
            && retainedFirst.Content == "First edited",
            "Sparse editable text payloads were not remapped after swap removal.");
        scene.RestoreSnapshot(snapshot);
        AssertTimeline(
            scene.UpdateTextObjectData(firstText, storedFirst with { Content = "First edited" })
            && scene.RemoveObjects([leading]) == 1
            && scene.TryGetTextObjectData(0, out var remappedFirst)
            && remappedFirst.Content == "First edited"
            && scene.TryGetTextObjectData(2, out var remappedSecond)
            && remappedSecond == storedSecond,
            "Sparse editable text payloads were not remapped after stable compaction.");
        scene.RestoreSnapshot(snapshot);
        AssertTimeline(
            scene.TryGetTextObjectData(firstText, out var restoredFirst)
            && restoredFirst == storedFirst
            && scene.TryGetTextObjectData(secondText, out var restoredSecond)
            && restoredSecond == storedSecond,
            "Snapshot restore did not recover editable text payloads and sparse indices.");

        var celScene = new VectorScene();
        celScene.CreateEmpty();
        var originalText = celScene.AddTextObject(0, PointF.Empty, CreateTextData("Frame 0"), Color.White);
        AssertTimeline(celScene.InsertTimelineKeyframe(0, 10), "Text regression could not clone its held cel.");
        var clonedText = Enumerable.Range(0, celScene.ObjectCount)
            .Single(index => celScene.ObjectKeyframeFrame[index] == 10);
        AssertTimeline(
            celScene.TryGetTextObjectData(clonedText, out var clonedData)
            && celScene.UpdateTextObjectData(clonedText, clonedData with { Content = "Frame 10" })
            && celScene.TryGetTextObjectData(originalText, out var originalData)
            && originalData.Content == "Frame 0"
            && celScene.TryGetTextObjectData(clonedText, out var editedClone)
            && editedClone.Content == "Frame 10",
            "Editing an F6 text clone changed the source cel payload.");

        var duplicateProject = VectorProject.CreateEmpty();
        var duplicateSource = duplicateProject.DrawingObjects[0];
        duplicateSource.Scene.CreateEmpty();
        duplicateSource.Scene.AddTextObject(0, PointF.Empty, CreateTextData("Source"), Color.LimeGreen);
        AssertTimeline(
            duplicateProject.TryDuplicateDrawingObject(duplicateSource.Id, out var duplicate)
            && duplicate is not null
            && duplicate.Scene.TryGetTextObjectData(0, out var duplicateData)
            && duplicate.Scene.UpdateTextObjectData(0, duplicateData with { Content = "Duplicate" })
            && duplicateSource.Scene.TryGetTextObjectData(0, out var unchangedSource)
            && unchangedSource.Content == "Source",
            "Duplicated drawing objects did not isolate editable text payloads.");

        var selectionScene = new VectorScene();
        selectionScene.CreateEmpty();
        var selectedText = selectionScene.AddTextObject(
            0,
            new PointF(500, -300),
            CreateTextData("Select me", TextFontStyle.Italic, TextHorizontalAlignment.Center),
            Color.White);
        var selectionBounds = selectionScene.GetObjectWorldBounds(selectedText);
        selectionBounds.Inflate(20, 20);
        var marqueeMaterialization = selectionScene.MaterializeMarqueeSelectionParts(selectionBounds, 0);
        var marqueeElements = selectionScene.QueryDrawingElementsInsideBounds(selectionBounds, 0);
        var partialSelectionBounds = RectangleF.FromLTRB(
            selectionBounds.Left + selectionBounds.Width * 0.5f,
            selectionBounds.Top,
            selectionBounds.Right,
            selectionBounds.Bottom);
        var partialMarqueeMaterialization = selectionScene.MaterializeMarqueeSelectionParts(partialSelectionBounds, 0);
        var partialMarqueeElements = selectionScene.QueryDrawingElementsInsideBounds(partialSelectionBounds, 0);
        var crossingTextSelection = selectionScene.MaterializeMarqueeSelectionParts(
            partialSelectionBounds, 0, selectWholeObjectsOnContact: true);
        AssertTimeline(
            selectionScene.HitTest(new PointF(500, -300), 0) == selectedText
            && selectionScene.QueryDrawingObjects(selectionBounds, 0).SequenceEqual([selectedText])
            && selectionScene.IsObjectGeometryInsideBounds(selectedText, selectionBounds)
            && marqueeMaterialization.Success
            && !marqueeMaterialization.Changed
            && marqueeElements.Length == 1
            && marqueeElements[0].Key.ObjectIndex == selectedText
            && marqueeElements[0].Key.Kind == DrawingElementKind.Fill,
            "Editable text did not participate in whole-object hit testing and marquee selection.");
        AssertTimeline(
            selectionScene.QueryDrawingObjects(partialSelectionBounds, 0).SequenceEqual([selectedText])
            && !selectionScene.IsObjectGeometryInsideBounds(selectedText, partialSelectionBounds)
            && partialMarqueeMaterialization.Success
            && !partialMarqueeMaterialization.Changed
            && partialMarqueeMaterialization.SelectedObjects.Length == 0
            && partialMarqueeElements.Length == 0
            && crossingTextSelection.Success
            && !crossingTextSelection.Changed
            && crossingTextSelection.SelectedObjects.SequenceEqual([selectedText])
            && selectionScene.ObjectCount == 1
            && selectionScene.ShapeKind[selectedText] == ShapeKind.Text
            && selectionScene.TryGetTextObjectData(selectedText, out var partialSelectionText)
            && partialSelectionText.Content == "Select me",
            "A partially overlapping marquee split or partially selected an editable text object.");

        var resizeData = CreateTextData(
            "Resize this editable text area across several wrapped words and CJK \u6587\u672c",
            TextFontStyle.Bold,
            TextHorizontalAlignment.Left);
        var resizeCenter = new PointF(1_400, -900);
        var resizeDisplaySize = new SizeF(
            resizeData.LayoutSize.Width * 1.25f,
            resizeData.LayoutSize.Height * 0.8f);
        const float resizeAngle = 0.37f;
        PointF ResizeLocalToWorld(PointF center, PointF local)
        {
            var cosine = MathF.Cos(resizeAngle);
            var sine = MathF.Sin(resizeAngle);
            return new PointF(
                center.X + local.X * cosine - local.Y * sine,
                center.Y + local.X * sine + local.Y * cosine);
        }

        var narrowedDisplayWidth = resizeDisplaySize.Width * 0.52f;
        var narrowedPointer = ResizeLocalToWorld(
            resizeCenter,
            new PointF(-resizeDisplaySize.Width * 0.5f + narrowedDisplayWidth, 0));
        var narrowed = TextGeometry.ResizeLayoutWidth(
            resizeData,
            resizeCenter,
            resizeDisplaySize,
            resizeAngle,
            resizeLeftEdge: false,
            pointerWorld: narrowedPointer,
            minimumDisplayWidth: 100);
        var fixedTopLeft = ResizeLocalToWorld(
            resizeCenter,
            new PointF(-resizeDisplaySize.Width * 0.5f, -resizeDisplaySize.Height * 0.5f));
        var narrowedTopLeft = ResizeLocalToWorld(
            narrowed.Center,
            new PointF(-narrowed.DisplaySize.Width * 0.5f, -narrowed.DisplaySize.Height * 0.5f));
        AssertTimeline(
            Math.Abs(narrowed.Data.LayoutSize.Width - narrowedDisplayWidth / 1.25f) < 0.1f
            && Math.Abs(narrowed.DisplaySize.Width / narrowed.Data.LayoutSize.Width - 1.25f) < 0.001f
            && Math.Abs(narrowed.DisplaySize.Height / narrowed.Data.LayoutSize.Height - 0.8f) < 0.001f
            && PointsNear(fixedTopLeft, narrowedTopLeft)
            && narrowed.Data.LayoutSize.Height >= resizeData.LayoutSize.Height,
            "Right-edge text area resizing changed text scale, moved its fixed top-left corner, or failed to reflow content.");

        var widenedDisplayWidth = resizeDisplaySize.Width * 1.4f;
        var widenedPointer = ResizeLocalToWorld(
            resizeCenter,
            new PointF(resizeDisplaySize.Width * 0.5f - widenedDisplayWidth, 0));
        var widened = TextGeometry.ResizeLayoutWidth(
            resizeData,
            resizeCenter,
            resizeDisplaySize,
            resizeAngle,
            resizeLeftEdge: true,
            pointerWorld: widenedPointer,
            minimumDisplayWidth: 100);
        var fixedTopRight = ResizeLocalToWorld(
            resizeCenter,
            new PointF(resizeDisplaySize.Width * 0.5f, -resizeDisplaySize.Height * 0.5f));
        var widenedTopRight = ResizeLocalToWorld(
            widened.Center,
            new PointF(widened.DisplaySize.Width * 0.5f, -widened.DisplaySize.Height * 0.5f));
        AssertTimeline(
            PointsNear(fixedTopRight, widenedTopRight),
            "Left-edge text area resizing moved its fixed top-right corner.");

        var resizeScene = new VectorScene();
        resizeScene.CreateEmpty();
        var resizeText = resizeScene.AddTextObject(0, resizeCenter, resizeData, Color.MediumSeaGreen);
        resizeScene.Width[resizeText] = resizeDisplaySize.Width;
        resizeScene.Height[resizeText] = resizeDisplaySize.Height;
        resizeScene.Angle[resizeText] = resizeAngle;
        resizeScene.CompleteDeferredBuild();
        var resizeSnapshot = resizeScene.CreateSnapshot();
        AssertTimeline(
            resizeScene.UpdateTextObjectData(resizeText, narrowed.Data),
            "Text area resize regression could not apply the reflowed text payload.");
        resizeScene.X[resizeText] = narrowed.Center.X;
        resizeScene.Y[resizeText] = narrowed.Center.Y;
        resizeScene.Width[resizeText] = narrowed.DisplaySize.Width;
        resizeScene.Height[resizeText] = narrowed.DisplaySize.Height;
        resizeScene.CompleteDeferredBuild();
        AssertTimeline(
            resizeScene.TryGetTextObjectData(resizeText, out var resizedStoredData)
            && resizedStoredData == narrowed.Data
            && Math.Abs(resizeScene.Width[resizeText] - narrowed.DisplaySize.Width) < 0.1f,
            "Text area resize did not preserve its editable payload and display width.");
        resizeScene.RestoreSnapshot(resizeSnapshot);

        using (var textAreaStage = new StageControl(resizeScene) { Size = new Size(640, 420) })
        {
            textAreaStage.SetSelection([resizeText], resizeText);
            var rightHandle = textAreaStage.GetTextAreaHandleWorldPoint(resizeText, EditHandleKind.TextAreaRight);
            var rightHandleScreen = Point.Round(textAreaStage.WorldToScreen(rightHandle.X, rightHandle.Y));
            AssertTimeline(
                textAreaStage.TextAreaOverlayVisible(resizeText)
                && textAreaStage.TextAreaResizeHandlesVisible(resizeText)
                && textAreaStage.HitTestHandle(rightHandleScreen, resizeText) == EditHandleKind.TextAreaRight,
                "A selected text object did not expose its green text-area resize handles.");
            textAreaStage.SetEditingTextObject(resizeText);
            AssertTimeline(
                !textAreaStage.TextAreaOverlayVisible(resizeText)
                && textAreaStage.HitTestHandle(rightHandleScreen, resizeText) == EditHandleKind.None,
                "Text area handles remained active while the in-place text editor was open.");
            textAreaStage.ClearEditingTextObject();
        }

        var compositionProject = VectorProject.CreateEmpty();
        var compositionSource = compositionProject.DrawingObjects[0];
        compositionSource.Scene.CreateEmpty();
        compositionSource.Scene.AddTextObject(
            0,
            PointF.Empty,
            CreateTextData("Composed", TextFontStyle.BoldItalic, TextHorizontalAlignment.Center),
            Color.CornflowerBlue);
        var compositionScene = compositionProject.Scenes[0];
        AssertTimeline(
            compositionProject.TryAddSceneInstance(
                compositionScene.Id,
                compositionSource.Id,
                new PointF(600, 400),
                0,
                out var textInstance)
            && textInstance is not null,
            "Text composition regression could not create its source instance.");
        textInstance!.RotationZ = 25;
        textInstance.ScaleX = 1.4f;
        textInstance.ScaleY = 0.8f;
        var compositionDestination = new VectorScene();
        SceneCompositionBuilder.Build(
            compositionDestination,
            compositionScene,
            compositionProject.DrawingObjects,
            0);
        AssertTimeline(
            compositionDestination.ObjectCount == 1
            && compositionDestination.ShapeKind[0] == ShapeKind.Text
            && compositionDestination.TryGetTextObjectData(0, out var composedData)
            && composedData.Content == "Composed",
            "Orthogonal composition did not preserve editable text and its payload.");

        textInstance.SkewX = 20;
        SceneCompositionBuilder.Build(
            compositionDestination,
            compositionScene,
            compositionProject.DrawingObjects,
            0);
        AssertTimeline(
            compositionDestination.ObjectCount == 1
            && compositionDestination.ShapeKind[0] == ShapeKind.Path
            && compositionDestination.TryGetPathWorldContours(0, out var skewedContours)
            && skewedContours.Length > 0
            && !compositionDestination.TryGetTextObjectData(0, out _),
            "Skewed composition did not materialize text as outline path geometry.");

        textInstance.SkewX = 0;
        textInstance.ScaleX = -1;
        SceneCompositionBuilder.Build(
            compositionDestination,
            compositionScene,
            compositionProject.DrawingObjects,
            0);
        AssertTimeline(
            compositionDestination.ObjectCount == 1
            && compositionDestination.ShapeKind[0] == ShapeKind.Path
            && compositionDestination.TryGetPathWorldContours(0, out var reflectedContours)
            && reflectedContours.Length > 0,
            "Reflected composition did not materialize text as outline path geometry.");

        var breakApartScene = new VectorScene();
        breakApartScene.CreateEmpty();
        breakApartScene.AddObject(
            0,
            new PointF(-10_000, 0),
            new SizeF(300, 300),
            0,
            0,
            Color.Teal,
            3,
            ShapeKind.Rectangle);
        var breakApartText = breakApartScene.AddTextObject(
            0,
            PointF.Empty,
            CreateTextData("Break \u62c6\u6563", TextFontStyle.Bold),
            Color.FromArgb(210, Color.Coral));
        var breakApartSnapshot = breakApartScene.CreateSnapshot();
        var expectedOrder = breakApartScene.ObjectOrder[breakApartText];
        var brokenObjects = breakApartScene.BreakApartTextObjects([breakApartText]);
        AssertTimeline(
            brokenObjects.Length == 1
            && breakApartScene.ObjectCount == 2
            && breakApartScene.ShapeKind[brokenObjects[0]] == ShapeKind.Path
            && breakApartScene.ObjectOrder[brokenObjects[0]] == expectedOrder
            && breakApartScene.Argb[brokenObjects[0]] == Color.FromArgb(210, Color.Coral).ToArgb()
            && breakApartScene.TryGetPathWorldContours(brokenObjects[0], out var brokenContours)
            && brokenContours.Length > 0
            && !breakApartScene.TryGetTextObjectData(brokenObjects[0], out _),
            "Break Apart did not replace editable text with one compound path while preserving material and order.");
        var outlineBounds = breakApartScene.GetObjectWorldBounds(brokenObjects[0]);
        var outlineMarquee = RectangleF.FromLTRB(
            VectorUnits.Quantize(outlineBounds.Left + outlineBounds.Width * 0.5f),
            outlineBounds.Top - 20,
            outlineBounds.Right + 20,
            outlineBounds.Bottom + 20);
        var selectedOutline = breakApartScene.MaterializeMarqueeSelectionParts(
            outlineMarquee, 0, selectWholeObjectsOnContact: true);
        AssertTimeline(
            selectedOutline.Success
            && selectedOutline.Changed
            && selectedOutline.SelectedObjects.Length == 1
            && breakApartScene.ObjectCount == 3
            && breakApartScene.IsObjectGeometryInsideBounds(selectedOutline.SelectedObjects[0], outlineMarquee),
            "A crossing marquee did not split the broken-apart text outline and select only its inside portion.");
        breakApartScene.RestoreSnapshot(breakApartSnapshot);
        AssertTimeline(
            breakApartScene.ShapeKind[breakApartText] == ShapeKind.Text
            && breakApartScene.TryGetTextObjectData(breakApartText, out var restoredBreakApart)
            && restoredBreakApart.Content == "Break \u62c6\u6563",
            "Undo snapshot did not restore editable text after Break Apart.");

        var formatted = CreateTextData("First\nSecond\nThird")
            .AlignSelection(7, 2, TextHorizontalAlignment.Right)
            .ColorSelection(7, 2, Color.Red.ToArgb() & 0xFFFFFF);
        AssertTimeline(
            formatted.AlignmentAt(0) == TextHorizontalAlignment.Left
            && formatted.AlignmentAt(6) == TextHorizontalAlignment.Right
            && formatted.AlignmentAt(13) == TextHorizontalAlignment.Left,
            "Partial paragraph selection changed the alignment of untouched paragraphs.");
        AssertTimeline(breakApartScene.UpdateTextObjectData(breakApartText, formatted)
            && breakApartScene.GetTextWorldPaintContours(breakApartText).Any(part => part.Rgb == 0xFF0000),
            "Selected text color did not produce a distinct painted outline.");

        var temporaryRoot = Path.Combine(
            Path.GetTempPath(),
            "Vector2DAnimationEngine",
            $"text-svg-regression-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporaryRoot);
        try
        {
            const string drawingObjectId = "text-regression";
            var svgPath = Path.Combine(temporaryRoot, "Text.svg");
            DrawingObjectSvgCodec.Write(svgPath, drawingObjectId, breakApartSnapshot);
            var restoredSvg = DrawingObjectSvgCodec.Read(svgPath, drawingObjectId);
            AssertTimeline(
                restoredSvg.TextObjects.TryGetValue(breakApartText, out var restoredSvgText)
                && restoredSvgText.Content == "Break \u62c6\u6563"
                && File.ReadAllText(svgPath).Contains("fill-rule=\"evenodd\"", StringComparison.Ordinal),
                "Drawing-object SVG persistence did not preserve editable text metadata and outline preview.");
            DrawingObjectSvgCodec.Write(svgPath, drawingObjectId, breakApartScene.CreateSnapshot());
            var restoredFormatting = DrawingObjectSvgCodec.Read(svgPath, drawingObjectId).TextObjects[breakApartText];
            AssertTimeline(
                restoredFormatting.AlignmentAt(6) == TextHorizontalAlignment.Right
                && restoredFormatting.ColorRanges?.SequenceEqual(formatted.ColorRanges!) == true,
                "Drawing-object SVG persistence did not preserve paragraph alignment and selected text color.");
        }
        finally
        {
            Directory.Delete(temporaryRoot, recursive: true);
        }
    }

    private static void RunTimelineLayerWorkflowRegression()
    {
        static string[] ResolveSceneLayerOrder(
            int sourceIndex,
            int targetIndex,
            TimelineLayerDropPlacement placement)
        {
            var layers = new List<string> { "top", "middle", "bottom" };
            var destinationIndex = MainForm.ResolveSceneLayerDestinationIndex(
                sourceIndex,
                targetIndex,
                placement,
                layers.Count);
            var layer = layers[sourceIndex];
            layers.RemoveAt(sourceIndex);
            layers.Insert(destinationIndex, layer);
            return layers.ToArray();
        }

        AssertTimeline(
            ResolveSceneLayerOrder(1, 0, TimelineLayerDropPlacement.Before)
                .SequenceEqual(["middle", "top", "bottom"])
            && ResolveSceneLayerOrder(1, 2, TimelineLayerDropPlacement.After)
                .SequenceEqual(["top", "bottom", "middle"])
            && ResolveSceneLayerOrder(0, 2, TimelineLayerDropPlacement.Before)
                .SequenceEqual(["middle", "top", "bottom"])
            && ResolveSceneLayerOrder(0, 2, TimelineLayerDropPlacement.After)
                .SequenceEqual(["middle", "bottom", "top"])
            && ResolveSceneLayerOrder(2, 0, TimelineLayerDropPlacement.Before)
                .SequenceEqual(["bottom", "top", "middle"])
            && ResolveSceneLayerOrder(2, 0, TimelineLayerDropPlacement.After)
                .SequenceEqual(["top", "bottom", "middle"]),
            "Scene-layer moves skipped a row or landed on the wrong side of their target after source removal.");

        var scene = new VectorScene();
        scene.CreateEmpty(layers: 2);
        scene.EditFrame = 0;
        scene.AddObject(0, PointF.Empty, new SizeF(40, 40), 0, 0, Color.Teal, 6, ShapeKind.Rectangle);
        scene.SetLinearGradient(0, Color.Black, Color.White);
        AssertTimeline(scene.InsertTimelineKeyframe(0, 2), "Timeline layer workflow could not create a neighboring drawing cel.");

        var clipboardSource = new VectorScene();
        clipboardSource.RestoreSnapshot(scene.CreateSnapshot());
        AssertTimeline(
            scene.CopyTimelineFrameFrom(clipboardSource, 0, 2, 1, 4),
            "Timeline layer workflow could not copy a drawing cel between layers.");
        AssertTimeline(
            scene.Timeline.EvaluateTargetExposure(scene.LayerIds[1], 4).HasContent
            && Enumerable.Range(0, scene.ObjectCount).Any(index => scene.ObjectLayer[index] == 1 && scene.ObjectKeyframeFrame[index] == 4),
            "Timeline cel copy did not materialize independent destination content.");

        AssertTimeline(scene.SetLayerColor(1, Color.Orange), "Timeline layer workflow could not set a layer color.");
        AssertTimeline(
            scene.SetLayerColor(0, Color.DeepSkyBlue)
            && scene.SetLayerOutline(0, true)
            && scene.HasLayerOutline
            && scene.HasDisplayLayerEffects
            && !scene.HasLayerEffects,
            "Timeline layer workflow could not enable the non-destructive layer Outline display state.");
        var blendModes = Enum.GetValues<LayerBlendMode>();
        var blendScene = new VectorScene();
        blendScene.CreateEmpty(blendModes.Length);
        var expectedBlendModes = new Dictionary<string, LayerBlendMode>(StringComparer.Ordinal);
        for (var layer = 0; layer < blendModes.Length; layer++)
        {
            AssertTimeline(
                blendScene.SetLayerBlendMode(layer, blendModes[layer]) == (blendModes[layer] != LayerBlendMode.Normal),
                $"Layer blend mode {blendModes[layer]} did not apply with the expected change result.");
            expectedBlendModes[blendScene.LayerIds[layer]] = blendModes[layer];
        }
        var removedBlendIds = new[] { blendScene.LayerIds[3], blendScene.LayerIds[17] };
        AssertTimeline(
            blendModes.Length == 29
            && blendModes.Distinct().Count() == blendModes.Length
            && blendScene.MoveLayer(0, blendScene.LayerCount - 1)
            && blendScene.RemoveLayers(removedBlendIds),
            "Layer blend modes could not survive layer reordering and removal setup.");
        var blendSnapshot = blendScene.CreateSnapshot();
        var restoredBlendScene = new VectorScene();
        restoredBlendScene.RestoreSnapshot(blendSnapshot);
        AssertTimeline(
            restoredBlendScene.LayerBlendModes.Length == restoredBlendScene.LayerCount
            && Enumerable.Range(0, restoredBlendScene.LayerCount).All(layer =>
                expectedBlendModes[restoredBlendScene.LayerIds[layer]] == restoredBlendScene.LayerBlendModes[layer]),
            "Layer blend modes lost stable layer-ID alignment during reorder, remove, or snapshot restore.");
        AssertTimeline(
            Enumerable.Range(0, scene.LayerCount).All(layer => scene.SetLayerVisible(layer, false))
            && scene.LayerVisible.All(visible => !visible)
            && Enumerable.Range(0, scene.LayerCount).All(layer => scene.SetLayerLocked(layer, true))
            && scene.LayerLocked.All(locked => locked)
            && Enumerable.Range(0, scene.LayerCount).All(layer => scene.SetLayerVisible(layer, true))
            && Enumerable.Range(0, scene.LayerCount).All(layer => scene.SetLayerLocked(layer, false)),
            "Layer batch visibility or locking state did not apply consistently.");
        AssertTimeline(scene.ToggleOnionSkin(), "Timeline workflow could not globally enable onion skin.");
        AssertTimeline(scene.SetOnionSkinRange(0, 0), "Timeline layer workflow could not disable both onion-skin ranges.");
        var emptyOnionPreview = new VectorScene();
        scene.BuildOnionSkinPreview(emptyOnionPreview, 1);
        AssertTimeline(
            !scene.HasOnionSkinPreviewEnabled
            && emptyOnionPreview.ObjectCount == 0,
            "A zero onion-skin range still rendered neighboring cels.");
        AssertTimeline(scene.SetOnionSkinRange(3, 1), "Timeline layer workflow could not set the onion-skin frame range.");
        var onionPreview = new VectorScene();
        scene.BuildOnionSkinPreview(onionPreview, 1);
        AssertTimeline(scene.SetLayerLocked(0, true), "Timeline workflow could not lock the onion-skin source layer.");
        var lockedOnionPreview = new VectorScene();
        scene.BuildOnionSkinPreview(lockedOnionPreview, 1);
        AssertTimeline(
            scene.OnionSkinEnabled
            && lockedOnionPreview.ObjectCount == 0,
            "A locked drawing layer still produced onion-skin content or disabled the global toggle.");
        AssertTimeline(scene.SetLayerLocked(0, false), "Timeline workflow could not unlock the onion-skin source layer.");
        var previousOnionPreview = new VectorScene();
        scene.BuildOnionSkinPreview(previousOnionPreview, 2);
        AssertTimeline(
            scene.HasOnionSkinPreviewEnabled
            && onionPreview.ObjectCount > 0
            && scene.ObjectCount > onionPreview.ObjectCount
            && onionPreview.IsObjectActive(0, 1)
            && onionPreview.GetGradientStops(0).All(stop => ((stop.Argb >>> 24) & 0xff) is > 0 and < 160)
            && onionPreview.GetGradientStops(0).All(stop => (stop.Argb & 0x00ffffff) == 0x006fc3da)
            && onionPreview.LayerOutline.Any(outlined => outlined)
            && onionPreview.LayerColorArgb.All(argb => (argb & 0x00ffffff) == 0x006fc3da)
            && previousOnionPreview.ObjectCount > 0
            && previousOnionPreview.GetGradientStops(0).All(stop => (stop.Argb & 0x00ffffff) == 0x00e0867e)
            && previousOnionPreview.LayerOutline.Any(outlined => outlined)
            && previousOnionPreview.LayerColorArgb.All(argb => (argb & 0x00ffffff) == 0x00e0867e),
            "Onion skin preview did not build a visible non-destructive neighboring-frame scene.");

        var sourceLayerId = scene.LayerIds[0];
        var sourceTrackId = scene.Timeline.FindTrackByTargetId(sourceLayerId)?.Id;
        AssertTimeline(scene.MoveLayer(0, 1), "Timeline layer workflow could not reorder drawing layers.");
        AssertTimeline(
            scene.LayerIds[1] == sourceLayerId
            && scene.Timeline.FindTrackByTargetId(sourceLayerId)?.Id == sourceTrackId
            && Enumerable.Range(0, scene.ObjectCount).Any(index => scene.ObjectLayer[index] == 1),
            "Drawing-layer reorder changed stable track identity or object ownership.");

        var snapshot = scene.CreateSnapshot();
        scene.SetLayerColor(0, Color.Black);
        scene.SetLayerOutline(1, false);
        scene.ToggleOnionSkin();
        scene.SetOnionSkinRange(0, 0);
        scene.RestoreSnapshot(snapshot);
        AssertTimeline(
            scene.GetLayerColor(0).ToArgb() == Color.Orange.ToArgb()
            && scene.LayerOutline[1]
            && scene.OnionSkinEnabled
            && scene.CreateSnapshot().LayerOnionSkin.All(enabled => enabled)
            && scene.OnionSkinPreviousFrames == 3
            && scene.OnionSkinNextFrames == 1,
            "Layer color or global onion-skin state did not survive a scene snapshot round trip.");

        var groupedScene = new VectorScene();
        groupedScene.CreateEmpty();
        groupedScene.EditFrame = 0;
        var contentObject = groupedScene.AddObject(
            0,
            PointF.Empty,
            new SizeF(80, 80),
            0,
            0,
            Color.Teal,
            8,
            ShapeKind.Rectangle);
        var contentId = groupedScene.LayerIds[groupedScene.ObjectLayer[contentObject]];
        var folderLayer = groupedScene.AddFolderLayer();
        var contentLayer = Array.IndexOf(groupedScene.LayerIds, contentId);
        var maskLayer = groupedScene.AddMaskLayer();
        contentLayer = Array.IndexOf(groupedScene.LayerIds, contentId);
        var maskObject = groupedScene.AddObject(
            maskLayer,
            PointF.Empty,
            new SizeF(40, 40),
            0,
            0,
            Color.White,
            8,
            ShapeKind.Rectangle);
        var folderId = groupedScene.LayerIds[folderLayer];
        var maskId = groupedScene.LayerIds[maskLayer];
        AssertTimeline(
            groupedScene.GetLayerKind(folderLayer) == DrawingLayerKind.Folder
            && groupedScene.GetLayerKind(maskLayer) == DrawingLayerKind.Mask
            && groupedScene.GetLayerKind(contentLayer) == DrawingLayerKind.Drawing
            && groupedScene.LayerParentIds[maskLayer] == folderId
            && groupedScene.LayerParentIds[contentLayer] == folderId
            && groupedScene.TryGetMaskLayerIndex(contentLayer, out var linkedMaskLayer)
            && linkedMaskLayer == maskLayer
            && groupedScene.IsObjectActive(maskObject, 0),
            "Folder or mask creation did not retain layer kind, parent, or mask ownership.");

        AssertTimeline(
            groupedScene.SetLayerOutline(folderLayer, true)
            && groupedScene.IsLayerEffectivelyOutlined(contentLayer)
            && groupedScene.GetEffectiveLayerOutlineColor(contentLayer).ToArgb() == groupedScene.GetLayerColor(contentLayer).ToArgb(),
            "Folder Outline did not propagate while retaining the concrete content layer color.");

        AssertTimeline(
            groupedScene.InsertTimelineKeyframe(contentLayer, 2)
            && groupedScene.SetOnionSkinEnabled(true)
            && groupedScene.SetOnionSkinRange(0, 1),
            "Folder onion-skin regression could not create a neighboring cel.");
        var unlockedFolderOnionPreview = new VectorScene();
        groupedScene.BuildOnionSkinPreview(unlockedFolderOnionPreview, 1);
        AssertTimeline(
            unlockedFolderOnionPreview.ObjectCount > 0
            && groupedScene.SetLayerLocked(folderLayer, true),
            "An unlocked folder descendant did not participate in the global onion skin.");
        var lockedFolderOnionPreview = new VectorScene();
        groupedScene.BuildOnionSkinPreview(lockedFolderOnionPreview, 1);
        AssertTimeline(
            groupedScene.OnionSkinEnabled
            && !groupedScene.HasOnionSkinPreviewEnabled
            && lockedFolderOnionPreview.ObjectCount == 0
            && groupedScene.SetLayerLocked(folderLayer, false),
            "Locking a folder did not exclude its descendants from the global onion skin.");

        groupedScene.ToggleLayer(folderLayer);
        AssertTimeline(!groupedScene.IsObjectActive(contentObject, 0), "Hiding a folder did not hide its child drawing layer.");
        groupedScene.ToggleLayer(folderLayer);
        AssertTimeline(groupedScene.MoveLayer(maskLayer, 0), "Mask-layer reorder was rejected.");
        var movedContentLayer = Array.IndexOf(groupedScene.LayerIds, contentId);
        var movedMaskLayer = Array.IndexOf(groupedScene.LayerIds, maskId);
        var groupedSnapshot = groupedScene.CreateSnapshot();
        var restoredGroupedScene = new VectorScene();
        restoredGroupedScene.RestoreSnapshot(groupedSnapshot);
        AssertTimeline(
            movedContentLayer >= 0
            && movedMaskLayer >= 0
            && groupedScene.LayerParentIds[movedContentLayer] == folderId
            && groupedScene.LayerMaskIds[movedContentLayer] == maskId
            && restoredGroupedScene.GetLayerKind(Array.IndexOf(restoredGroupedScene.LayerIds, folderId)) == DrawingLayerKind.Folder
            && restoredGroupedScene.TryGetMaskLayerIndex(Array.IndexOf(restoredGroupedScene.LayerIds, contentId), out var restoredLinkedMaskLayer)
            && restoredGroupedScene.LayerIds[restoredLinkedMaskLayer] == maskId,
            "Folder or mask ID relationships did not survive layer reordering and snapshot restore.");

        folderLayer = Array.IndexOf(groupedScene.LayerIds, folderId);
        AssertTimeline(
            groupedScene.RenameLayer(movedContentLayer, "Masked Content")
            && groupedScene.ToggleLayerLocked(folderLayer)
            && groupedScene.IsLayerEffectivelyLocked(movedContentLayer)
            && !groupedScene.IsObjectSelectable(contentObject, 0),
            "Renaming or locking a folder did not update descendant selection state.");
        groupedScene.ToggleLayerLocked(folderLayer);
        AssertTimeline(
            groupedScene.ClearMaskLayerLinks(movedMaskLayer)
            && !groupedScene.TryGetMaskLayerIndex(movedContentLayer, out _),
            "A mask layer could not be detached from its content layer.");
        AssertTimeline(
            groupedScene.MoveLayerAfter(movedMaskLayer, movedContentLayer),
            "A detached mask layer could not be repositioned after its content layer.");
        movedContentLayer = Array.IndexOf(groupedScene.LayerIds, contentId);
        movedMaskLayer = Array.IndexOf(groupedScene.LayerIds, maskId);
        AssertTimeline(
            groupedScene.MoveLayerBefore(movedMaskLayer, movedContentLayer),
            "A detached mask layer could not be repositioned before its content layer.");
        movedContentLayer = Array.IndexOf(groupedScene.LayerIds, contentId);
        movedMaskLayer = Array.IndexOf(groupedScene.LayerIds, maskId);
        AssertTimeline(
            groupedScene.SetLayerMask(movedContentLayer, movedMaskLayer)
            && groupedScene.ToggleLayerLocked(movedMaskLayer)
            && !groupedScene.IsObjectSelectable(maskObject, 0)
            && !groupedScene.ShouldRenderLayerContent(movedMaskLayer),
            "A repositioned mask layer could not be rebound and locked.");
        var lockedSnapshot = groupedScene.CreateSnapshot();
        var restoredLockedScene = new VectorScene();
        restoredLockedScene.RestoreSnapshot(lockedSnapshot);
        var restoredMaskLayer = Array.IndexOf(restoredLockedScene.LayerIds, maskId);
        var restoredContentLayer = Array.IndexOf(restoredLockedScene.LayerIds, contentId);
        AssertTimeline(
            restoredMaskLayer >= 0
            && restoredContentLayer >= 0
            && restoredLockedScene.LayerNames[restoredContentLayer] == "Masked Content"
            && restoredLockedScene.LayerLocked[restoredMaskLayer]
            && restoredLockedScene.ToggleLayerLocked(restoredMaskLayer)
            && restoredLockedScene.ShouldRenderLayerContent(restoredMaskLayer)
            && restoredLockedScene.TryGetMaskLayerIndex(restoredContentLayer, out var restoredLinkedMask)
            && restoredLinkedMask == restoredMaskLayer,
            "Layer rename, lock, or rebinding did not survive a scene snapshot round trip.");

        var hierarchyScene = new VectorScene();
        hierarchyScene.CreateEmpty(layers: 2);
        var hierarchyFolder = hierarchyScene.AddFolderLayer();
        var hierarchyChild = hierarchyScene.ActiveLayer;
        var hierarchySibling = Array.IndexOf(hierarchyScene.LayerIds, hierarchyScene.LayerIds[^1]);
        AssertTimeline(
            hierarchyScene.SetLayerParent(hierarchySibling, hierarchyFolder)
            && hierarchyScene.GetLayerParentIndex(hierarchySibling) == hierarchyFolder
            && hierarchyScene.GetLayerDepth(hierarchySibling) == 1
            && !hierarchyScene.CanSetLayerParent(hierarchyFolder, hierarchySibling)
            && hierarchyScene.SetLayerParent(hierarchySibling, -1)
            && hierarchyScene.GetLayerParentIndex(hierarchySibling) < 0
            && hierarchyScene.GetLayerParentIndex(hierarchyChild) == hierarchyFolder,
            "Folder parenting did not support child assignment, removal, or cycle rejection.");

        var maskOrderingScene = new VectorScene();
        maskOrderingScene.CreateEmpty(layers: 2);
        var orderingMask = maskOrderingScene.AddMaskLayer("Ordering Mask");
        var orderingContent = maskOrderingScene.GetMaskContentLayerIndex(orderingMask);
        var orderingSibling = Enumerable.Range(0, maskOrderingScene.LayerCount)
            .First(layer => layer != orderingMask && layer != orderingContent);
        var orderingMaskId = maskOrderingScene.LayerIds[orderingMask];
        var orderingContentId = maskOrderingScene.LayerIds[orderingContent];
        var orderingSiblingId = maskOrderingScene.LayerIds[orderingSibling];
        AssertTimeline(
            maskOrderingScene.MoveLayerBefore(orderingSibling, orderingContent)
            && maskOrderingScene.LayerIds.SequenceEqual([orderingSiblingId, orderingMaskId, orderingContentId]),
            "Moving a layer before masked content split the mask group.");

        orderingMask = Array.IndexOf(maskOrderingScene.LayerIds, orderingMaskId);
        orderingSibling = Array.IndexOf(maskOrderingScene.LayerIds, orderingSiblingId);
        AssertTimeline(
            maskOrderingScene.MoveLayerAfter(orderingSibling, orderingMask)
            && maskOrderingScene.LayerIds.SequenceEqual([orderingMaskId, orderingContentId, orderingSiblingId])
            && maskOrderingScene.GetLayerDisplayOrder()
                .Select(layer => maskOrderingScene.LayerIds[layer])
                .SequenceEqual([orderingMaskId, orderingContentId, orderingSiblingId]),
            "Moving a layer after a mask did not preserve the mask-content group boundary.");

        var duplicateMaskSnapshot = maskOrderingScene.CreateSnapshot();
        duplicateMaskSnapshot.LayerMaskIds[Array.IndexOf(duplicateMaskSnapshot.LayerIds, orderingSiblingId)] = orderingMaskId;
        var normalizedMaskScene = new VectorScene();
        normalizedMaskScene.RestoreSnapshot(duplicateMaskSnapshot);
        AssertTimeline(
            normalizedMaskScene.LayerMaskIds.Count(maskId => string.Equals(maskId, orderingMaskId, StringComparison.Ordinal)) == 2
            && normalizedMaskScene.GetLayerDisplayOrder()
                .Select(layer => normalizedMaskScene.LayerIds[layer])
                .SequenceEqual([orderingMaskId, orderingContentId, orderingSiblingId]),
            "Snapshot restore did not preserve shared mask content or its display order.");

        orderingContent = Array.IndexOf(maskOrderingScene.LayerIds, orderingContentId);
        orderingSibling = Array.IndexOf(maskOrderingScene.LayerIds, orderingSiblingId);
        AssertTimeline(
            maskOrderingScene.MoveLayer(orderingSibling, orderingContent)
            && maskOrderingScene.LayerIds.SequenceEqual([orderingMaskId, orderingSiblingId, orderingContentId])
            && maskOrderingScene.GetLayerDisplayOrder()
                .Select(layer => maskOrderingScene.LayerIds[layer])
                .SequenceEqual([orderingMaskId, orderingContentId, orderingSiblingId]),
            "Layer display order did not keep masked content adjacent to its mask after raw layer reordering.");

        orderingContent = Array.IndexOf(maskOrderingScene.LayerIds, orderingContentId);
        AssertTimeline(
            maskOrderingScene.MoveLayerOutOfMask(orderingContent)
            && !maskOrderingScene.TryGetMaskLayerIndex(
                Array.IndexOf(maskOrderingScene.LayerIds, orderingContentId),
                out _)
            && maskOrderingScene.LayerIds.SequenceEqual([orderingMaskId, orderingContentId, orderingSiblingId])
            && maskOrderingScene.GetLayerDisplayOrder()
                .Select(layer => maskOrderingScene.LayerIds[layer])
                .SequenceEqual([orderingMaskId, orderingContentId, orderingSiblingId]),
            "Moving content out of a mask did not detach it or preserve its visible position after the mask.");

        var project = VectorProject.CreateEmpty();
        var sceneDefinition = project.Scenes[0];
        AssertTimeline(project.TryAddSceneLayer(sceneDefinition.Id, out var addedLayer) && addedLayer is not null, "Scene-layer workflow could not add a layer.");
        AssertTimeline(
            project.TrySetSceneLayerColor(sceneDefinition.Id, addedLayer!.Id, Color.Coral)
            && project.TryMoveSceneLayer(sceneDefinition.Id, addedLayer.Id, 0)
            && project.TryRenameSceneLayer(sceneDefinition.Id, addedLayer.Id, "Foreground")
            && sceneDefinition.Layers[0].Id == addedLayer.Id
            && sceneDefinition.Layers[0].ColorArgb == Color.Coral.ToArgb()
            && sceneDefinition.Layers[0].Name == "Foreground",
            "Scene-layer color, rename, or reordering did not route through the project model.");
        var projectChanged = 0;
        project.Changed += (_, _) => projectChanged++;
        var sceneLayerSnapshot = sceneDefinition.CreateLayerSnapshot();
        AssertTimeline(
            project.TrySetSceneLayerBlendMode(sceneDefinition.Id, addedLayer.Id, LayerBlendMode.Overlay)
            && projectChanged == 1
            && sceneDefinition.FindLayer(addedLayer.Id)?.BlendMode == LayerBlendMode.Overlay,
            "Scene-layer blend mode did not route through the project model with one change notification.");
        sceneDefinition.RestoreLayerSnapshot(sceneLayerSnapshot);
        AssertTimeline(
            sceneDefinition.FindLayer(addedLayer.Id)?.BlendMode == LayerBlendMode.Normal,
            "Scene-layer blend mode did not restore through a scene-layer snapshot.");
    }

    private static void RunTimelineLayerRemovalRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty(layers: 4);
        for (var layer = 0; layer < scene.LayerCount; layer++)
        {
            scene.AddObject(
                layer,
                new PointF(layer * 32, 0),
                new SizeF(24, 24),
                0,
                0,
                Color.Teal,
                4,
                ShapeKind.Rectangle);
        }

        var survivingLayerIds = new[] { scene.LayerIds[0], scene.LayerIds[2] };
        var removedLayerIds = new[] { scene.LayerIds[1], scene.LayerIds[3] };
        AssertTimeline(
            scene.RemoveLayers(removedLayerIds)
            && scene.LayerCount == 2
            && scene.LayerIds.SequenceEqual(survivingLayerIds)
            && scene.ObjectCount == 2
            && scene.ObjectLayer.AsSpan(0, scene.ObjectCount).SequenceEqual(new ushort[] { 0, 1 })
            && scene.Timeline.Tracks.Select(track => track.TargetId).SequenceEqual(survivingLayerIds),
            "Batch drawing-layer deletion did not remove content or compact surviving layer ownership and tracks.");
        AssertTimeline(
            !scene.RemoveLayers(scene.LayerIds.ToArray()) && scene.LayerCount == 2,
            "Drawing-layer deletion allowed the final layer set to be removed.");

        var groupedScene = new VectorScene();
        groupedScene.CreateEmpty(layers: 2);
        var untouchedLayerId = groupedScene.LayerIds[1];
        var folderLayer = groupedScene.AddFolderLayer("Delete Group");
        var contentLayer = groupedScene.ActiveLayer;
        var maskLayer = groupedScene.AddMaskLayer("Delete Mask");
        var folderRemoval = groupedScene.ResolveLayerRemovalIndices([groupedScene.LayerIds[folderLayer]]);
        AssertTimeline(
            folderRemoval.Length == 3
            && folderRemoval.Contains(contentLayer)
            && folderRemoval.Contains(maskLayer)
            && groupedScene.RemoveLayers([groupedScene.LayerIds[folderLayer]])
            && groupedScene.LayerIds.SequenceEqual([untouchedLayerId]),
            "Folder deletion did not expand through child and linked mask layers.");

        var nestedProject = VectorProject.CreateEmpty();
        var container = nestedProject.DrawingObjects[0];
        var child = nestedProject.AddDrawingObject("Layer Removal Child");
        var nestedLayer = container.Scene.AddLayer("Nested Layer");
        var nestedLayerId = container.Scene.LayerIds[nestedLayer];
        AssertTimeline(
            nestedProject.TryAddDrawingObjectInstance(
                container.Id,
                child.Id,
                PointF.Empty,
                nestedLayerId,
                out var nestedInstance)
            && nestedInstance is not null,
            "Drawing-layer deletion regression could not create its nested instance.");
        var drawingSnapshot = container.Scene.CreateSnapshot();
        var nestedSnapshot = container.CreateInstanceSnapshot();
        AssertTimeline(
            nestedProject.TryRemoveDrawingObjectLayers(container.Id, [nestedLayerId])
            && container.Scene.LayerCount == 1
            && container.Instances.Count == 0,
            "Drawing-layer deletion left nested instances owned by a deleted layer.");
        container.Scene.RestoreSnapshot(drawingSnapshot);
        container.RestoreInstanceSnapshot(nestedSnapshot);
        AssertTimeline(
            container.Scene.LayerCount == 2
            && container.Instances.Count == 1
            && container.Instances[0].Id == nestedInstance!.Id
            && container.Instances[0].SceneLayerId == nestedLayerId,
            "Drawing-layer deletion snapshots did not restore nested instance ownership.");

        var composition = nestedProject.Scenes[0];
        DrawingObjectInstanceDefinition? sceneInstance = null;
        AssertTimeline(
            nestedProject.TryAddSceneLayer(composition.Id, out var compositionLayer)
            && compositionLayer is not null
            && nestedProject.TryAddSceneInstance(
                composition.Id,
                child.Id,
                PointF.Empty,
                0,
                compositionLayer.Id,
                out sceneInstance)
            && sceneInstance is not null,
            "Scene-layer deletion regression could not create its scene instance.");
        var sceneLayerSnapshot = composition.CreateLayerSnapshot();
        var sceneInstanceSnapshot = composition.CreateInstanceSnapshot();
        AssertTimeline(
            nestedProject.TryRemoveSceneLayers(composition.Id, [compositionLayer!.Id])
            && composition.Layers.Count == 1
            && composition.Instances.Count == 0,
            "Scene-layer deletion left instances owned by a deleted layer.");
        composition.RestoreLayerSnapshot(sceneLayerSnapshot);
        composition.RestoreInstanceSnapshot(sceneInstanceSnapshot);
        AssertTimeline(
            composition.Layers.Count == 2
            && composition.Instances.Count == 1
            && composition.Instances[0].Id == sceneInstance!.Id
            && composition.Instances[0].SceneLayerId == compositionLayer.Id,
            "Scene-layer deletion snapshots did not restore instance ownership.");
    }

    // A held F6/F7 used to open a fresh undo unit and run a full timeline/shot/inspector refresh for
    // every Windows key auto-repeat, because IsRepeatableTimelineEdit only recognized F5/Shift+F5.
    // The per-repeat deep snapshot clone was the dominant cost, so the timeline panel stuttered while
    // the key was held. These commands now coalesce exactly like F5: the model still advances on every
    // repeat, but one hold records one undo unit and defers the presentation rebuild to key release.
    private static void RunTimelineHeldKeyframeShortcutRegression()
    {
        var shortcut = RequireMethod(typeof(MainForm), "HandleTimelineShortcut");
        var timelineField = RequireField(typeof(MainForm), "_timeline");
        var undoStackField = RequireField(typeof(MainForm), "_undoStack");

        const int repeatCount = 8;

        // Each key is held on its own form so the previous hold cannot leak a gesture into this one.
        (int UndoUnits, int Duration, int Frame) HoldKey(Keys key)
        {
            using var form = new MainForm();
            var strip = timelineField.GetValue(form) as TimelineStrip
                ?? throw new InvalidOperationException("Held keyframe regression did not find the timeline control.");
            var trackId = strip.Context.Timeline.Tracks[0].Id;
            strip.SelectSingleFrame(trackId, 0);
            var undosBefore = ((System.Collections.ICollection)(undoStackField.GetValue(form)
                ?? throw new InvalidOperationException("Held keyframe regression lost the undo stack."))).Count;
            for (var repeat = 0; repeat < repeatCount; repeat++) shortcut.Invoke(form, [key]);
            var undosAfter = ((System.Collections.ICollection)undoStackField.GetValue(form)!).Count;
            var duration = strip.Context.Timeline.FindTrack(trackId)?.Duration ?? -1;
            return (undosAfter - undosBefore, duration, strip.CurrentFrame);
        }

        var f6 = HoldKey(Keys.F6);
        var f7 = HoldKey(Keys.F7);

        // Every repeat must still advance the model: the hold is coalesced, never collapsed into a
        // single edit that silently drops the other repeats.
        if (f6.Duration != repeatCount + 1 || f7.Duration != repeatCount + 1)
        {
            throw new InvalidOperationException(
                $"A held F6/F7 did not insert one frame per repeat: F6={f6.Duration}, F7={f7.Duration}, "
                + $"expected={repeatCount + 1}.");
        }

        if (f6.UndoUnits != 1 || f7.UndoUnits != 1)
        {
            throw new InvalidOperationException(
                $"A held F6/F7 did not coalesce into a single undo unit: F6={f6.UndoUnits}, "
                + $"F7={f7.UndoUnits}, repeats={repeatCount}.");
        }

        // The keyframe shortcuts advance the playhead per insert, so the hold must end on the last
        // inserted frame rather than snapping back.
        if (f6.Frame != repeatCount || f7.Frame != repeatCount)
        {
            throw new InvalidOperationException(
                $"A held F6/F7 did not leave the playhead on the last inserted keyframe: "
                + $"F6={f6.Frame}, F7={f7.Frame}, expected={repeatCount}.");
        }

        Console.WriteLine($"held_keyframe_shortcut_regression=ok F6_undo={f6.UndoUnits} F7_undo={f7.UndoUnits}");
    }

    private static void RunTimelineHeldInsertFrameShortcutRegression()
    {
        RunTimelineHeldKeyframeShortcutRegression();
        var shortcut = RequireMethod(typeof(MainForm), "HandleTimelineShortcut");
        var undo = RequireMethod(typeof(MainForm), "UndoLastEdit");
        var timelineField = RequireField(typeof(MainForm), "_timeline");
        var undoStackField = RequireField(typeof(MainForm), "_undoStack");
        var frameField = RequireField(typeof(MainForm), "_frame");
        var gestureField = RequireField(typeof(MainForm), "_timelineRepeatGesture");

        // Track identity and the active layer are the contract: a held F5 must extend one gesture
        // instead of opening a fresh undo unit for every Windows key repeat.
        using var form = new MainForm();
        var timelineStrip = timelineField.GetValue(form) as TimelineStrip
            ?? throw new InvalidOperationException("Held F5 regression did not find the timeline control.");
        var track = timelineStrip.Context.Timeline.Tracks[0];
        var trackId = track.Id;
        // Undo restores a timeline snapshot, which can replace track instances, so read the duration
        // through the live timeline by stable track ID rather than a captured reference.
        int CurrentDuration() => timelineStrip.Context.Timeline.FindTrack(trackId)?.Duration ?? -1;
        timelineStrip.SelectSingleFrame(trackId, 0);

        // The continuation predicate is the guard that keeps an unrelated selection from being merged
        // into a gesture, and it must be independent of which frame the repeats advanced to.
        AssertTimeline(
            MainForm.TimelineRepeatGestureContinues([track.Id], [new TimelineFrameCell(track.Id, 3)])
            && MainForm.TimelineRepeatGestureContinues([track.Id], [new TimelineFrameCell(track.Id, 7)])
            && !MainForm.TimelineRepeatGestureContinues([track.Id], [new TimelineFrameCell("other", 3)])
            && !MainForm.TimelineRepeatGestureContinues(
                [track.Id],
                [new TimelineFrameCell(track.Id, 3), new TimelineFrameCell("other", 3)])
            && !MainForm.TimelineRepeatGestureContinues([], [new TimelineFrameCell(track.Id, 3)])
            && !MainForm.TimelineRepeatGestureContinues([track.Id], []),
            "The held-F5 gesture predicate merged a different track selection or accepted an empty repeat.");

        var initialUndoCount = ((System.Collections.ICollection)(undoStackField.GetValue(form)
            ?? throw new InvalidOperationException("Held F5 regression lost the undo stack."))).Count;
        var initialDuration = CurrentDuration();

        const int repeatCount = 6;
        var succeeded = true;
        for (var repeat = 0; repeat < repeatCount; repeat++)
        {
            succeeded &= shortcut.Invoke(form, [Keys.F5]) is true;
        }

        var gestureOpenAfterRepeats = gestureField.GetValue(form) is not null;
        var undoCountAfterRepeats = ((System.Collections.ICollection)undoStackField.GetValue(form)!).Count;
        var durationAfterRepeats = CurrentDuration();
        // Every repeat must still extend the track; coalescing may only merge history and refresh work.
        var expectedDuration = initialDuration + repeatCount;
        AssertTimeline(
            succeeded
            && durationAfterRepeats == expectedDuration
            && undoCountAfterRepeats == initialUndoCount + 1
            && gestureOpenAfterRepeats,
            "A held F5 did not insert every repeat's frame while recording a single undo unit: "
            + $"succeeded={succeeded}, duration={initialDuration}->{durationAfterRepeats}, "
            + $"expected={expectedDuration}, undo={initialUndoCount}->{undoCountAfterRepeats}, "
            + $"gestureOpen={gestureOpenAfterRepeats}.");

        // Releasing the key settles the gesture; the next press must open a fresh undo unit.
        var finishGesture = RequireMethod(typeof(MainForm), "FinishTimelineRepeatGesture");
        finishGesture.Invoke(form, null);
        var gestureClosedAfterRelease = gestureField.GetValue(form) is null;
        var singleInsert = shortcut.Invoke(form, [Keys.F5]) is true;
        var undoCountAfterSecondGesture = ((System.Collections.ICollection)undoStackField.GetValue(form)!).Count;
        AssertTimeline(
            gestureClosedAfterRelease
            && singleInsert
            && CurrentDuration() == expectedDuration + 1
            && undoCountAfterSecondGesture == undoCountAfterRepeats + 1,
            "Releasing the held shortcut did not settle the gesture into a separate undo unit: "
            + $"closed={gestureClosedAfterRelease}, inserted={singleInsert}, "
            + $"duration={CurrentDuration()}, undo={undoCountAfterRepeats}->{undoCountAfterSecondGesture}.");

        // One undo must revert the whole hold's six repeats as a single unit, then the second undo
        // must revert the separate single press that followed it.
        var undoneSecondGesture = undo.Invoke(form, null) is true;
        var durationAfterSecondUndo = CurrentDuration();
        var undoneGesture = undo.Invoke(form, null) is true;
        var durationAfterUndo = CurrentDuration();
        var frameAfterUndo = (int)(frameField.GetValue(form) ?? -1);
        AssertTimeline(
            undoneSecondGesture
            && durationAfterSecondUndo == expectedDuration
            && undoneGesture
            && durationAfterUndo == initialDuration
            && frameAfterUndo <= durationAfterUndo,
            "Undoing a held F5 did not treat the whole hold as one undo unit: "
            + $"undoneSecond={undoneSecondGesture}, duration={durationAfterRepeats}->{durationAfterSecondUndo}, "
            + $"expectedAfterSecond={expectedDuration}, undoneHold={undoneGesture}, "
            + $"durationAfterHold={durationAfterUndo}, initial={initialDuration}, frame={frameAfterUndo}.");
    }

    private static void RunTimelineKeyframePerformanceRegression()
    {
        const int layerCount = 120;
        const int objectCount = 30_000;
        const double budgetMilliseconds = 45;
        var scene = new VectorScene();
        scene.Generate(layerCount, objectCount, objectCount * 120L);
        var sourceObjectCount = Enumerable.Range(0, scene.ObjectCount)
            .Count(index => scene.ObjectLayer[index] == 0);
        var initialSnapshot = scene.CreateSnapshot();
        var queryBounds = new RectangleF(
            -scene.StageWidth * 0.5f,
            -scene.StageHeight * 0.5f,
            scene.StageWidth,
            scene.StageHeight);
        var visibleObjectCountBefore = scene.QueryObjects(queryBounds, 100).Length;
        var geometryRevisionBefore = scene.GeometryRevision;

        var watch = Stopwatch.StartNew();
        var changed = scene.InsertTimelineKeyframe(0, 100);
        watch.Stop();
        var clonedObjectCount = Enumerable.Range(0, scene.ObjectCount)
            .Count(index => scene.ObjectLayer[index] == 0 && scene.ObjectKeyframeFrame[index] == 100);
        var visibleObjects = scene.QueryObjects(queryBounds, 100);
        var rebuiltReference = new VectorScene();
        rebuiltReference.RestoreSnapshot(initialSnapshot);
        rebuiltReference.InsertTimelineKeyframe(0, 100);
        rebuiltReference.CompleteDeferredBuild();
        var budgetMet = watch.Elapsed.TotalMilliseconds <= budgetMilliseconds;

        AssertTimeline(
            changed
            && sourceObjectCount == objectCount / layerCount
            && clonedObjectCount == sourceObjectCount
            && visibleObjects.Length == visibleObjectCountBefore
            && scene.TileCount.SequenceEqual(rebuiltReference.TileCount)
            && scene.TileAtoms.SequenceEqual(rebuiltReference.TileAtoms)
            && scene.OverviewCount.SequenceEqual(rebuiltReference.OverviewCount)
            && scene.OverviewAtoms.SequenceEqual(rebuiltReference.OverviewAtoms)
            && scene.GeometryRevision <= geometryRevisionBefore + 2,
            "Incremental keyframe cloning lost cel objects, spatial-query visibility, summaries, or bounded index revisions: "
            + $"changed={changed}, source={sourceObjectCount}, cloned={clonedObjectCount}, visible={visibleObjects.Length}, "
            + $"visibleBefore={visibleObjectCountBefore}, "
            + $"geometry={geometryRevisionBefore}->{scene.GeometryRevision}.");
        Console.WriteLine($"timeline_keyframe_model_ms={watch.Elapsed.TotalMilliseconds:0.000}");
        Console.WriteLine($"timeline_keyframe_model_budget_ms={budgetMilliseconds:0.000}");
        Console.WriteLine($"timeline_keyframe_model_budget_met={budgetMet.ToString().ToLowerInvariant()}");
    }

    private static void RunVectorSceneCelOwnershipRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        var initialTrack = scene.Timeline.FindTrackByTargetId(scene.LayerIds[0])
            ?? throw new InvalidOperationException("Drawing cel regression lost its initial track.");
        AssertTimeline(
            initialTrack.Keyframes.SequenceEqual(new[] { new TimelineKeyframe(0, TimelineKeyframeKind.Blank) })
            && !scene.IsLayerActive(0, 0),
            "A new empty drawing layer did not start with a hollow blank keyframe.");
        scene.EditFrame = 0;
        var original = scene.AddObject(
            0,
            new PointF(40, 60),
            new SizeF(120, 80),
            0,
            0,
            Color.Teal,
            12,
            ShapeKind.Rectangle);
        var originalX = scene.X[original];
        AssertTimeline(
            scene.ObjectKeyframeFrame[original] == 0
            && scene.IsObjectActive(original, 0)
            && scene.IsObjectActive(original, 9)
            && initialTrack.EvaluateExposure(0).SourceKind == TimelineKeyframeKind.Populated,
            "Frame-zero drawing was not owned by and held from the initial populated cel.");

        AssertTimeline(scene.InsertTimelineKeyframe(0, 10), "F6 did not create an independent drawing cel.");
        var clone = Enumerable.Range(0, scene.ObjectCount)
            .Single(index => scene.ObjectKeyframeFrame[index] == 10);
        AssertTimeline(
            scene.ObjectCount == 2
            && scene.ObjectKeyframeFrame[original] == 0
            && scene.IsObjectActive(original, 0)
            && !scene.IsObjectActive(original, 10)
            && !scene.IsObjectActive(clone, 0)
            && scene.IsObjectActive(clone, 10),
            "F6 did not clone held content into a separately owned frame-ten cel.");

        scene.X[clone] = originalX + 320;
        scene.RebuildGeometryIndex();
        AssertTimeline(
            NearlyEqual(scene.X[original], originalX)
            && NearlyEqual(scene.X[clone], originalX + 320),
            "Editing the F6 clone changed the frame-zero source cel.");

        AssertTimeline(scene.InsertTimelineBlankKeyframe(0, 15), "F7 did not create a blank drawing cel.");
        var track = scene.Timeline.FindTrackByTargetId(scene.LayerIds[0])
            ?? throw new InvalidOperationException("Drawing cel regression lost its layer track.");
        AssertTimeline(
            scene.IsObjectActive(clone, 14)
            && !scene.IsObjectActive(clone, 15)
            && track.EvaluateExposure(15).SourceKind == TimelineKeyframeKind.Blank,
            "F7 blank exposure did not hide the previously held cel.");
        var countBeforeBlankF6 = scene.ObjectCount;
        AssertTimeline(
            !scene.InsertTimelineKeyframe(0, 15)
            && scene.ObjectCount == countBeforeBlankF6
            && track.EvaluateExposure(15).SourceKind == TimelineKeyframeKind.Blank,
            "F6 on an existing blank keyframe resurrected preceding artwork.");

        scene.EditFrame = 15;
        var promoted = scene.AddObject(
            0,
            new PointF(-180, 25),
            new SizeF(70, 70),
            0,
            0,
            Color.Coral,
            9,
            ShapeKind.Ellipse);
        AssertTimeline(
            scene.ObjectKeyframeFrame[promoted] == 15
            && scene.IsObjectActive(promoted, 15)
            && track.EvaluateExposure(15).SourceKind == TimelineKeyframeKind.Populated,
            "Drawing on a blank exposure did not promote it to a populated owned cel.");

        AssertTimeline(scene.RemoveObjectAt(clone), "Removing the independent F6 clone failed.");
        promoted = Enumerable.Range(0, scene.ObjectCount)
            .Single(index => scene.ObjectKeyframeFrame[index] == 15);
        AssertTimeline(
            scene.ObjectCount == 2
            && NearlyEqual(scene.X[original], originalX)
            && scene.IsObjectActive(original, 0)
            && scene.IsObjectActive(promoted, 15),
            "Removing the frame-ten clone damaged frame-zero or later cel content.");

        AssertTimeline(scene.InsertTimelineFrame(0, 5, 2), "F5 did not shift drawing cel ownership.");
        AssertTimeline(
            scene.ObjectKeyframeFrame[original] == 0
            && scene.ObjectKeyframeFrame[promoted] == 17,
            "F5 did not shift object ownership with its keyframe.");
        var snapshot = scene.CreateSnapshot();
        AssertTimeline(
            snapshot.ObjectKeyframeFrame.SequenceEqual(new[] { 0, 17 }),
            "Vector scene snapshot did not capture drawing cel ownership.");

        AssertTimeline(scene.RemoveTimelineFrame(0, 5, 2), "Shift+F5 did not shift drawing cel ownership left.");
        AssertTimeline(
            scene.ObjectKeyframeFrame[original] == 0
            && scene.ObjectKeyframeFrame[promoted] == 15,
            "Shift+F5 did not move surviving object ownership with its keyframe.");

        scene.RestoreSnapshot(snapshot);
        AssertTimeline(
            scene.ObjectKeyframeFrame.SequenceEqual(new[] { 0, 17 })
            && scene.IsObjectActive(0, 0)
            && scene.IsObjectActive(1, 17),
            "Vector scene snapshot restore did not recover independent cel ownership.");
    }

    private static void RunAutoKeyframeMaterializationRegression()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        scene.EditFrame = 0;
        var editedObject = scene.AddObject(
            0,
            new PointF(24, 36),
            new SizeF(80, 48),
            0,
            0,
            Color.Teal,
            6,
            ShapeKind.Rectangle);
        var originalX = scene.X[editedObject];
        var originalOrder = scene.ObjectOrder[editedObject];
        var track = scene.Timeline.FindTrackByTargetId(scene.LayerIds[0])
            ?? throw new InvalidOperationException("Auto-key regression lost its drawing track.");
        var trackId = track.Id;
        var undoSnapshot = scene.CreateSnapshot();

        AssertTimeline(
            scene.MaterializeAutoKeyframeInPlace(0, 8)
            && scene.ObjectCount == 2
            && scene.ObjectKeyframeFrame[editedObject] == 8
            && scene.ObjectKeyframeFrame[1] == 0
            && scene.ObjectOrder[editedObject] == originalOrder
            && scene.ObjectOrder[1] == originalOrder
            && track.EvaluateExposure(8) is
            {
                IsKeyframe: true,
                HasContent: true,
                SourceKeyframeFrame: 8
            },
            "Auto Key did not preserve the live object index while isolating the held source cel at the playhead.");

        scene.X[editedObject] = originalX + 200;
        scene.RebuildGeometryIndex();
        AssertTimeline(
            NearlyEqual(scene.X[1], originalX)
            && NearlyEqual(scene.X[editedObject], originalX + 200)
            && !scene.MaterializeAutoKeyframeInPlace(0, 8)
            && scene.ObjectCount == 2
            && scene.Timeline.FindTrack(trackId) is not null,
            "Auto Key changed the historical cel, duplicated an existing playhead key, or replaced stable track identity.");

        scene.RestoreSnapshot(undoSnapshot);
        track = scene.Timeline.FindTrack(trackId)
            ?? throw new InvalidOperationException("Auto-key snapshot restore replaced stable track identity.");
        AssertTimeline(
            scene.ObjectCount == 1
            && scene.ObjectKeyframeFrame[editedObject] == 0
            && NearlyEqual(scene.X[editedObject], originalX)
            && !track.EvaluateExposure(8).IsKeyframe,
            "One snapshot restore did not remove both the auto-generated cel and its canvas edit.");

        var blankScene = new VectorScene();
        blankScene.CreateEmpty();
        AssertTimeline(
            blankScene.MaterializeAutoKeyframeInPlace(0, 7),
            "Auto Key did not place an explicit blank key at the playhead before drawing on a blank hold.");
        var blankTrack = blankScene.Timeline.FindTrackByTargetId(blankScene.LayerIds[0])
            ?? throw new InvalidOperationException("Blank auto-key regression lost its drawing track.");
        blankScene.EditFrame = 7;
        var drawnObject = blankScene.AddObject(
            0,
            PointF.Empty,
            new SizeF(24, 24),
            0,
            0,
            Color.Coral,
            6,
            ShapeKind.Ellipse);
        AssertTimeline(
            blankScene.ObjectKeyframeFrame[drawnObject] == 7
            && blankTrack.EvaluateExposure(7) is
            {
                IsKeyframe: true,
                HasContent: true,
                SourceKeyframeFrame: 7
            },
            "Drawing after Auto Key wrote into the held blank source instead of the playhead cel.");
    }

    private static void RunVectorSceneKeyframeBoundaryRegression()
    {
        var heldBlankScene = new VectorScene();
        heldBlankScene.CreateEmpty();
        heldBlankScene.EditFrame = 0;
        heldBlankScene.AddObject(0, PointF.Empty, new SizeF(20, 20), 0, 0, Color.Teal, 6, ShapeKind.Rectangle);
        AssertTimeline(heldBlankScene.InsertTimelineBlankKeyframe(0, 5), "Held-blank setup failed.");
        heldBlankScene.EditFrame = 7;
        var blankDrawing = heldBlankScene.AddObject(0, new PointF(40, 0), new SizeF(20, 20), 0, 0, Color.Coral, 6, ShapeKind.Ellipse);
        var heldBlankTrack = heldBlankScene.Timeline.FindTrackByTargetId(heldBlankScene.LayerIds[0])
            ?? throw new InvalidOperationException("Held-blank regression lost its track.");
        AssertTimeline(
            heldBlankScene.ObjectKeyframeFrame[blankDrawing] == 5
            && heldBlankTrack.Keyframes.All(keyframe => keyframe.Frame != 7)
            && heldBlankScene.IsObjectActive(blankDrawing, 5),
            "Drawing inside a held blank exposure created a hidden playhead key instead of populating its source cel.");

        var deletionScene = new VectorScene();
        deletionScene.CreateEmpty();
        deletionScene.EditFrame = 0;
        var onlyObject = deletionScene.AddObject(0, PointF.Empty, new SizeF(20, 20), 0, 0, Color.Teal, 6, ShapeKind.Rectangle);
        AssertTimeline(deletionScene.RemoveObjectAt(onlyObject), "Last-cel-object deletion failed.");
        var deletionTrack = deletionScene.Timeline.FindTrackByTargetId(deletionScene.LayerIds[0])
            ?? throw new InvalidOperationException("Deletion regression lost its track.");
        AssertTimeline(
            deletionTrack.EvaluateExposure(0).SourceKind == TimelineKeyframeKind.Blank
            && !deletionScene.IsLayerActive(0, 0),
            "Deleting the last object left a solid populated keyframe marker.");

        var removeScene = new VectorScene();
        removeScene.CreateEmpty();
        removeScene.EditFrame = 0;
        removeScene.AddObject(0, PointF.Empty, new SizeF(20, 20), 0, 0, Color.Teal, 6, ShapeKind.Rectangle);
        AssertTimeline(removeScene.InsertTimelineKeyframe(0, 10), "Removal carry setup did not create frame-ten cel.");
        var frameTenObject = Enumerable.Range(0, removeScene.ObjectCount)
            .Single(index => removeScene.ObjectKeyframeFrame[index] == 10);
        removeScene.X[frameTenObject] = 240;
        AssertTimeline(removeScene.InsertTimelineBlankKeyframe(0, 20), "Removal carry setup did not create its ending key.");
        AssertTimeline(removeScene.RemoveTimelineFrame(0, 10), "Shift+F5 did not remove the first frame of a held cel.");
        var carriedObject = Enumerable.Range(0, removeScene.ObjectCount)
            .Single(index => Math.Abs(removeScene.X[index] - 240) < 0.001f);
        AssertTimeline(
            removeScene.ObjectKeyframeFrame[carriedObject] == 10
            && removeScene.IsObjectActive(carriedObject, 10),
            "Shift+F5 deleted a cel whose later held frames should have survived.");

        var frameZeroScene = new VectorScene();
        frameZeroScene.CreateEmpty();
        frameZeroScene.EditFrame = 0;
        var frameZeroObject = frameZeroScene.AddObject(0, PointF.Empty, new SizeF(20, 20), 0, 0, Color.Teal, 6, ShapeKind.Rectangle);
        AssertTimeline(frameZeroScene.InsertTimelineFrame(0, 0), "F5 at frame zero failed.");
        AssertTimeline(
            frameZeroScene.ObjectKeyframeFrame[frameZeroObject] == 0
            && frameZeroScene.IsObjectActive(frameZeroObject, 0),
            "F5 at frame zero shifted away the mandatory first keyframe.");
        AssertTimeline(frameZeroScene.RemoveTimelineFrame(0, 0), "Shift+F5 at frame zero failed.");
        AssertTimeline(
            frameZeroScene.ObjectKeyframeFrame[frameZeroObject] == 0
            && frameZeroScene.IsObjectActive(frameZeroObject, 0),
            "Shift+F5 at frame zero deleted content whose held exposure survived.");
        AssertTimeline(frameZeroScene.ClearTimelineKeyframe(0, 0), "Shift+F6 at frame zero failed.");
        var frameZeroTrack = frameZeroScene.Timeline.FindTrackByTargetId(frameZeroScene.LayerIds[0])
            ?? throw new InvalidOperationException("Frame-zero regression lost its track.");
        AssertTimeline(
            frameZeroTrack.Keyframes[0] == new TimelineKeyframe(0, TimelineKeyframeKind.Blank)
            && frameZeroScene.ObjectCount == 0,
            "Clearing frame zero removed the mandatory blank keyframe marker.");

        var shortTrackScene = new VectorScene();
        shortTrackScene.CreateEmpty();
        var shortTrack = shortTrackScene.Timeline.FindTrackByTargetId(shortTrackScene.LayerIds[0])
            ?? throw new InvalidOperationException("Short-track regression lost its track.");
        shortTrackScene.Timeline.SetTrackDuration(shortTrack.Id, 5);
        shortTrackScene.EditFrame = 20;
        var lateObject = shortTrackScene.AddObject(0, PointF.Empty, new SizeF(20, 20), 0, 0, Color.Teal, 6, ShapeKind.Rectangle);
        AssertTimeline(
            shortTrack.Duration == 21
            && shortTrackScene.ObjectKeyframeFrame[lateObject] == 20
            && shortTrackScene.IsObjectActive(lateObject, 20),
            "Drawing beyond a shorter track silently wrote into an earlier cel.");

        var shortF6Scene = new VectorScene();
        shortF6Scene.CreateEmpty();
        shortF6Scene.EditFrame = 0;
        shortF6Scene.AddObject(0, PointF.Empty, new SizeF(20, 20), 0, 0, Color.Teal, 6, ShapeKind.Rectangle);
        var shortF6Track = shortF6Scene.Timeline.FindTrackByTargetId(shortF6Scene.LayerIds[0])
            ?? throw new InvalidOperationException("Short F6 regression lost its track.");
        shortF6Scene.Timeline.SetTrackDuration(shortF6Track.Id, 5);
        AssertTimeline(
            shortF6Scene.InsertTimelineKeyframe(0, 4),
            "Short F6 regression did not create a populated key at the old track end.");
        AssertTimeline(shortF6Scene.InsertTimelineKeyframe(0, 20), "F6 beyond a shorter track failed.");
        var lateClone = Enumerable.Range(0, shortF6Scene.ObjectCount)
            .Single(index => shortF6Scene.ObjectKeyframeFrame[index] == 20);
        AssertTimeline(
            shortF6Track.Duration == 21 && shortF6Scene.IsObjectActive(lateClone, 20),
            "F6 beyond a shorter track did not extend the track and clone its terminal cel at the visible playhead.");

        shortF6Scene.Timeline.SetTrackDuration(shortF6Track.Id, 5);
        AssertTimeline(shortF6Scene.InsertTimelineFrame(0, 20), "F5 beyond a shorter track failed.");
        AssertTimeline(shortF6Track.Duration == 21, "F5 beyond a shorter track acted at its old end instead of the visible playhead.");

        var mergeScene = new VectorScene();
        mergeScene.CreateEmpty();
        mergeScene.EditFrame = 0;
        var originalFill = mergeScene.AddObject(
            0,
            PointF.Empty,
            new SizeF(80, 80),
            0,
            0,
            Color.Teal,
            6,
            ShapeKind.Rectangle);
        AssertTimeline(mergeScene.InsertTimelineKeyframe(0, 10), "Cross-cel merge setup did not create frame ten.");
        mergeScene.EditFrame = 10;
        var overlappingFill = mergeScene.AddObject(
            0,
            new PointF(20, 0),
            new SizeF(80, 80),
            0,
            0,
            Color.Teal,
            6,
            ShapeKind.Rectangle);
        var mergedFill = mergeScene.MergeSameColorFillsAround(overlappingFill, connectNearby: false, frame: 10);
        var mergeTrack = mergeScene.Timeline.FindTrackByTargetId(mergeScene.LayerIds[0])
            ?? throw new InvalidOperationException("Cross-cel merge regression lost its track.");
        AssertTimeline(
            mergeScene.IsObjectActive(originalFill, 0)
            && !mergeScene.IsObjectActive(originalFill, 10)
            && mergeScene.IsObjectActive(mergedFill, 10)
            && mergeTrack.EvaluateExposure(0).SourceKind == TimelineKeyframeKind.Populated
            && Enumerable.Range(0, mergeScene.ObjectCount).Count(index => mergeScene.ObjectKeyframeFrame[index] == 0) == 1,
            "Merging fills in one cel deleted content or desynchronized the marker in another cel.");
    }

    private static void RunSceneMaskTimelineRegression()
    {
        const int populatedFrame = 8;
        const int blankFrame = 12;
        const int insertionFrame = 5;
        const int insertedFrameCount = 2;

        var project = VectorProject.CreateEmpty();
        var scene = project.Scenes[0];
        var contentLayer = scene.Layers.First(layer => layer.Kind == SceneLayerKind.Content);
        AssertTimeline(
            project.TryAddSceneMaskLayer(scene.Id, contentLayer.Id, out var maskLayer, "Timeline mask")
            && maskLayer is not null,
            "Scene mask timeline regression could not create a mask layer.");

        var maskLayerId = maskLayer!.Id;
        var maskScene = scene.FindMaskScene(maskLayerId)
            ?? throw new InvalidOperationException("Scene mask timeline regression lost its editable mask scene.");
        var secondInnerLayer = maskScene.AddLayer("Second mask plane");
        scene.SynchronizeTimelineTracks();
        var innerLayerIds = maskScene.LayerIds.ToArray();

        AnimationTimelineTrack OuterTrack()
        {
            return scene.Timeline.FindTrackByTargetId(maskLayerId)
                ?? throw new InvalidOperationException("Scene mask timeline regression lost the outer mask track.");
        }

        AnimationTimelineTrack[] InnerTracks()
        {
            return innerLayerIds.Select(layerId =>
                    maskScene.Timeline.FindTrackByTargetId(layerId)
                    ?? throw new InvalidOperationException("Scene mask timeline regression lost an inner mask track."))
                .ToArray();
        }

        static TimelineKeyframe[] ShiftedKeyframes(
            IEnumerable<TimelineKeyframe> keyframes,
            int insertionPoint,
            int delta)
        {
            return keyframes
                .Select(keyframe => keyframe.Frame > insertionPoint
                    ? keyframe with { Frame = keyframe.Frame + delta }
                    : keyframe)
                .ToArray();
        }

        AssertTimeline(
            maskScene.LayerCount == 2
            && secondInnerLayer == 1
            && InnerTracks().Length == 2,
            "Scene mask timeline regression did not establish two independent inner layers.");

        project.TryInsertSceneMaskTimelineBlankKeyframe(scene.Id, maskLayerId, 0);
        maskScene.EditFrame = 0;
        var firstMaskObject = maskScene.AddObject(
            0,
            new PointF(-20, 0),
            new SizeF(24, 24),
            0,
            0,
            Color.White,
            4,
            ShapeKind.Rectangle);
        var secondMaskObject = maskScene.AddObject(
            secondInnerLayer,
            new PointF(20, 0),
            new SizeF(24, 24),
            0,
            0,
            Color.White,
            4,
            ShapeKind.Ellipse);
        AssertTimeline(
            firstMaskObject >= 0
            && secondMaskObject >= 0
            && project.TrySynchronizeSceneMaskTimelineContent(scene.Id, maskLayerId, 0),
            "Drawing into a scene mask did not synchronize its outer populated exposure.");
        AssertTimeline(
            project.TryInsertSceneMaskTimelineKeyframe(scene.Id, maskLayerId, populatedFrame)
            && project.TryInsertSceneMaskTimelineBlankKeyframe(scene.Id, maskLayerId, blankFrame),
            "Scene mask keyframe setup could not create populated and blank cross-frame exposures.");

        var populatedExposure = OuterTrack().EvaluateExposure(populatedFrame + 2);
        var blankExposure = OuterTrack().EvaluateExposure(blankFrame);
        AssertTimeline(
            populatedExposure.HasContent
            && populatedExposure.SourceKeyframeFrame == populatedFrame
            && blankExposure.IsKeyframe
            && blankExposure.SourceKind == TimelineKeyframeKind.Blank
            && InnerTracks().All(track => track.EvaluateExposure(populatedFrame + 2).HasContent)
            && InnerTracks().All(track => !track.EvaluateExposure(blankFrame).HasContent)
            && scene.ResolveKeyframeKindForLayerContent(
                maskLayerId,
                TimelineKeyframeKind.Blank,
                populatedFrame + 2) == TimelineKeyframeKind.Populated
            && scene.ResolveKeyframeKindForLayerContent(
                maskLayerId,
                TimelineKeyframeKind.Populated,
                blankFrame) == TimelineKeyframeKind.Blank
            && scene.IsMaskLayerActive(maskLayerId, populatedFrame + 2)
            && !scene.IsMaskLayerActive(maskLayerId, blankFrame),
            "Scene mask populated, blank, or held cross-frame semantics diverged between outer and inner tracks.");

        AssertTimeline(
            maskScene.SetLayerVisible(secondInnerLayer, false)
            && scene.IsMaskLayerActive(maskLayerId, populatedFrame + 2)
            && maskScene.SetLayerVisible(secondInnerLayer, true),
            "Hiding one populated inner mask layer incorrectly blanked another visible mask layer.");
        AssertTimeline(
            scene.SetLayerVisible(maskLayerId, false)
            && !scene.IsMaskLayerActive(maskLayerId, populatedFrame + 2)
            && OuterTrack().EvaluateExposure(populatedFrame + 2).SourceKind == TimelineKeyframeKind.Populated
            && scene.ResolveKeyframeKindForLayerContent(
                maskLayerId,
                TimelineKeyframeKind.Populated,
                populatedFrame + 2) == TimelineKeyframeKind.Populated
            && scene.SetLayerVisible(maskLayerId, true)
            && scene.IsMaskLayerActive(maskLayerId, populatedFrame + 2),
            "Scene mask visibility changed stored keyframe content instead of only disabling mask activity.");

        var outerBefore = OuterTrack();
        var innerBefore = InnerTracks();
        var baselineDuration = outerBefore.Duration;
        var outerTrackId = outerBefore.Id;
        var innerTrackIds = innerBefore.Select(track => track.Id).ToArray();
        var outerKeyframesBefore = outerBefore.Keyframes.ToArray();
        var innerKeyframesBefore = innerBefore.Select(track => track.Keyframes.ToArray()).ToArray();
        var objectKeyframesBefore = maskScene.ObjectKeyframeFrame.Take(maskScene.ObjectCount).ToArray();
        AssertTimeline(
            innerBefore.All(track => track.Duration == baselineDuration),
            "Scene mask tracks did not begin the frame insertion regression at one shared duration.");

        AssertTimeline(
            project.TryInsertSceneMaskTimelineFrame(
                scene.Id,
                maskLayerId,
                insertionFrame,
                insertedFrameCount),
            "Scene mask F5-equivalent frame insertion was rejected.");
        var outerAfterInsert = OuterTrack();
        var innerAfterInsert = InnerTracks();
        var shiftedObjectKeyframes = objectKeyframesBefore
            .Select(frame => frame > insertionFrame ? frame + insertedFrameCount : frame)
            .ToArray();
        AssertTimeline(
            outerAfterInsert.Id == outerTrackId
            && innerAfterInsert.Select(track => track.Id).SequenceEqual(innerTrackIds)
            && outerAfterInsert.Duration == baselineDuration + insertedFrameCount
            && innerAfterInsert.All(track => track.Duration == baselineDuration + insertedFrameCount)
            && scene.FrameCount == baselineDuration + insertedFrameCount
            && maskScene.FrameCount == baselineDuration + insertedFrameCount
            && outerAfterInsert.Keyframes.SequenceEqual(ShiftedKeyframes(
                outerKeyframesBefore,
                insertionFrame,
                insertedFrameCount))
            && innerAfterInsert.Select((track, index) => track.Keyframes.SequenceEqual(ShiftedKeyframes(
                    innerKeyframesBefore[index],
                    insertionFrame,
                    insertedFrameCount)))
                .All(matches => matches)
            && maskScene.ObjectKeyframeFrame.Take(maskScene.ObjectCount).SequenceEqual(shiftedObjectKeyframes),
            "Scene mask F5-equivalent insertion changed an inner duration or keyframe more than once.");

        AssertTimeline(
            project.TryRemoveSceneMaskTimelineFrame(
                scene.Id,
                maskLayerId,
                insertionFrame,
                insertedFrameCount),
            "Scene mask Shift+F5-equivalent frame removal was rejected.");
        var outerAfterRemove = OuterTrack();
        var innerAfterRemove = InnerTracks();
        AssertTimeline(
            outerAfterRemove.Id == outerTrackId
            && innerAfterRemove.Select(track => track.Id).SequenceEqual(innerTrackIds)
            && outerAfterRemove.Duration == baselineDuration
            && innerAfterRemove.All(track => track.Duration == baselineDuration)
            && scene.FrameCount == baselineDuration
            && maskScene.FrameCount == baselineDuration
            && outerAfterRemove.Keyframes.SequenceEqual(outerKeyframesBefore)
            && innerAfterRemove.Select((track, index) => track.Keyframes.SequenceEqual(innerKeyframesBefore[index]))
                .All(matches => matches)
            && maskScene.ObjectKeyframeFrame.Take(maskScene.ObjectCount).SequenceEqual(objectKeyframesBefore)
            && scene.ResolveKeyframeKindForLayerContent(
                maskLayerId,
                TimelineKeyframeKind.Blank,
                populatedFrame + 2) == TimelineKeyframeKind.Populated
            && scene.ResolveKeyframeKindForLayerContent(
                maskLayerId,
                TimelineKeyframeKind.Populated,
                blankFrame) == TimelineKeyframeKind.Blank,
            "Scene mask Shift+F5-equivalent removal did not exactly restore both inner timelines.");

        var moveOutProject = VectorProject.CreateEmpty();
        var moveOutScene = moveOutProject.Scenes[0];
        var moveOutContent = moveOutScene.Layers[0];
        AssertTimeline(
            moveOutProject.TryAddSceneLayer(moveOutScene.Id, out var moveOutSibling)
            && moveOutSibling is not null
            && moveOutProject.TryAddSceneMaskLayer(
                moveOutScene.Id,
                moveOutContent.Id,
                out var moveOutMask,
                "Move-out mask")
            && moveOutMask is not null
            && moveOutProject.TryMoveSceneLayer(moveOutScene.Id, moveOutContent.Id, 2)
            && moveOutProject.TryMoveSceneLayerOutOfMask(moveOutScene.Id, moveOutContent.Id)
            && string.IsNullOrWhiteSpace(moveOutContent.MaskLayerId)
            && moveOutScene.Layers.Select(layer => layer.Id).SequenceEqual(
                [moveOutMask.Id, moveOutContent.Id, moveOutSibling.Id]),
            "Moving a scene layer out of its mask did not detach it or restore adjacent layer order.");
    }

    private static void RunSceneOnionSkinRegression()
    {
        var project = new VectorProject();
        var scene = project.Scenes[0];
        var drawingObject = project.DrawingObjects[0];
        drawingObject.Scene.AppendObject(
            0,
            PointF.Empty,
            new SizeF(20f, 20f),
            angle: 0,
            stroke: 0,
            color: Color.White,
            strokeColor: Color.Transparent,
            atoms: 4,
            shapeKind: ShapeKind.Rectangle);
        var layer = scene.Layers[0];
        var track = scene.Timeline.FindTrackByTargetId(layer.Id)
            ?? throw new InvalidOperationException("Scene timeline did not create a track for its first layer.");

        AssertTimeline(
            !scene.OnionSkinEnabled
            && scene.OnionSkinPreviousFrames == VectorScene.DefaultOnionSkinPreviousFrames
            && scene.OnionSkinNextFrames == VectorScene.DefaultOnionSkinNextFrames
            && !scene.HasOnionSkinPreviewEnabled,
            "A new scene did not start with onion skin disabled at the default range.");

        AssertTimeline(
            project.TryAddSceneInstance(scene.Id, drawingObject.Id, PointF.Empty, 0, out _)
            && scene.Timeline.InsertKeyframe(track.Id, 4),
            "The scene onion-skin fixture could not populate two keyframes.");

        var previewStage = new VectorScene();
        SceneCompositionBuilder.BuildSceneOnionSkin(
            previewStage,
            scene,
            project.DrawingObjects,
            frame: 4,
            parentFps: 30m);
        AssertTimeline(
            !scene.HasOnionSkinPreviewEnabled && previewStage.ObjectCount == 0,
            "A disabled scene onion skin still produced preview objects.");

        AssertTimeline(
            scene.SetOnionSkinRange(previousFrames: 1, nextFrames: 1) && scene.SetOnionSkinEnabled(true),
            "The scene onion-skin range or toggle rejected a valid update.");

        SceneCompositionBuilder.BuildSceneOnionSkin(
            previewStage,
            scene,
            project.DrawingObjects,
            frame: 4,
            parentFps: 30m);
        var tintedLayers = 0;
        for (var layerIndex = 0; layerIndex < previewStage.LayerCount; layerIndex++)
        {
            if (previewStage.LayerColorArgb[layerIndex] != layer.ColorArgb) tintedLayers++;
        }

        AssertTimeline(
            previewStage.LayerCount == 1 && previewStage.ObjectCount > 0 && tintedLayers == 1,
            "The scene onion skin did not build exactly one tinted previous-frame preview.");

        // Frame 0 holds the same exposure as frame 1, so nothing may preview there.
        SceneCompositionBuilder.BuildSceneOnionSkin(
            previewStage,
            scene,
            project.DrawingObjects,
            frame: 0,
            parentFps: 30m);
        AssertTimeline(
            previewStage.ObjectCount == 0,
            "A held scene exposure was drawn as an onion-skin neighbour.");

        var previousState = scene.CreateOnionSkinState();
        AssertTimeline(
            scene.ToggleOnionSkin() && !scene.OnionSkinEnabled,
            "Toggling the scene onion skin did not disable it.");
        scene.RestoreOnionSkinState(previousState);
        AssertTimeline(
            scene.OnionSkinEnabled
            && scene.OnionSkinPreviousFrames == 1
            && scene.OnionSkinNextFrames == 1,
            "Restoring the captured scene onion-skin state did not restore the toggle and range.");

        var restoredScene = VectorProject.RestoreRestartSnapshot(project.CreateRestartSnapshot()).Scenes[0];
        AssertTimeline(
            restoredScene.OnionSkinEnabled
            && restoredScene.OnionSkinPreviousFrames == 1
            && restoredScene.OnionSkinNextFrames == 1,
            "The editor restart snapshot lost the scene onion-skin settings.");

        Console.WriteLine("scene_onion_skin_regression=ok");
    }

    private static void RunSceneOnionSkinRangeHandleRegression()
    {
        var project = new VectorProject();
        var scene = project.Scenes[0];
        AssertTimeline(
            scene.SetOnionSkinRange(previousFrames: 3, nextFrames: 1) && scene.SetOnionSkinEnabled(true),
            "The scene onion-skin range fixture could not enable its range.");

        using var strip = new TimelineStrip(new VectorScene());
        strip.BindSceneDefinition(scene);
        var rangeMethod = typeof(TimelineStrip).GetMethod(
                "TryGetOnionSkinRange",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("TimelineStrip.TryGetOnionSkinRange is missing.");
        object?[] arguments = [0, 0, false];
        var resolved = (bool)rangeMethod.Invoke(strip, arguments)!;
        AssertTimeline(
            resolved
            && (bool)arguments[2]!
            && (int)arguments[0]! == 3
            && (int)arguments[1]! == 1,
            "The scene timeline did not expose its onion-skin range to the ruler handles.");

        var drawingScene = new VectorScene();
        drawingScene.CreateEmpty();
        drawingScene.SetOnionSkinRange(previousFrames: 2, nextFrames: 4);
        drawingScene.SetOnionSkinEnabled(true);
        strip.BindScene(drawingScene);
        arguments = [0, 0, false];
        resolved = (bool)rangeMethod.Invoke(strip, arguments)!;
        AssertTimeline(
            resolved && (int)arguments[0]! == 2 && (int)arguments[1]! == 4,
            "The drawing timeline lost its onion-skin range after binding a scene definition.");

        Console.WriteLine("scene_onion_skin_range_handle_regression=ok");
    }

    private static void RunSceneInstanceTimelineRegression()
    {
        var project = new VectorProject();
        var scene = project.Scenes[0];
        var firstDrawingObject = project.DrawingObjects[0];
        var secondDrawingObject = project.AddDrawingObject("Second source");
        var thirdDrawingObject = project.AddDrawingObject("Third source");

        var firstLayer = scene.Layers[0];
        var timeline = scene.Timeline;
        var firstTrack = timeline.FindTrackByTargetId(firstLayer.Id)
            ?? throw new InvalidOperationException("Scene timeline did not create a track for its first layer.");
        TimelineKeyframeKind ResolveSceneKeyframeKind(int frame)
        {
            var requestedKind = firstTrack.EvaluateExposure(frame).SourceKind
                ?? TimelineKeyframeKind.Blank;
            return scene.ResolveKeyframeKindForLayerContent(firstTrack.TargetId, requestedKind, frame);
        }

        bool InsertResolvedSceneKeyframe(int frame)
        {
            return ResolveSceneKeyframeKind(frame) == TimelineKeyframeKind.Populated
                ? timeline.InsertKeyframe(firstTrack.Id, frame)
                : timeline.InsertBlankKeyframe(firstTrack.Id, frame);
        }

        AssertTimeline(
            firstTrack.Keyframes.Count == 1
            && firstTrack.Keyframes[0] == new TimelineKeyframe(0, TimelineKeyframeKind.Blank)
            && Enumerable.Range(0, 6).All(frame => !firstTrack.EvaluateExposure(frame).HasContent),
            "A new empty scene layer did not start with a blank held exposure.");

        var emptySceneKeyframeChanges = Enumerable.Range(0, 6).Count(InsertResolvedSceneKeyframe);
        AssertTimeline(
            emptySceneKeyframeChanges == 5
            && Enumerable.Range(0, 6).All(frame => firstTrack.Keyframes.Any(
                keyframe => keyframe.Frame == frame && keyframe.Kind == TimelineKeyframeKind.Blank)),
            "Resolved scene keyframe insertion rendered an empty layer as populated keyframes.");
        foreach (var frame in Enumerable.Range(1, 5)) timeline.ClearKeyframe(firstTrack.Id, frame);

        timeline.InsertKeyframe(firstTrack.Id, 6);
        AssertTimeline(
            TimelineStrip.ResolveDisplayedKeyframeKind(
                scene,
                firstLayer.Id,
                firstTrack.EvaluateExposure(6).SourceKind!.Value) == TimelineKeyframeKind.Blank,
            "An empty scene layer used the populated keyframe appearance before timeline normalization.");
        scene.SynchronizeTimelineTracks();
        AssertTimeline(
            firstTrack.Keyframes.Any(item => item.Frame == 6 && item.Kind == TimelineKeyframeKind.Blank)
            && !firstTrack.EvaluateExposure(6).HasContent,
            "Timeline synchronization retained a populated keyframe on an empty scene layer.");

        var addedFirst = project.TryAddSceneInstance(scene.Id, firstDrawingObject.Id, PointF.Empty, 0, out var first);
        AssertTimeline(
            addedFirst
            && first is not null
            && firstTrack.EvaluateExposure(0).SourceKind == TimelineKeyframeKind.Populated
            && TimelineStrip.ResolveDisplayedKeyframeKind(
                scene,
                firstLayer.Id,
                TimelineKeyframeKind.Populated) == TimelineKeyframeKind.Populated
            && TimelineStrip.ResolveDisplayedKeyframeKind(
                scene,
                firstLayer.Id,
                TimelineKeyframeKind.Blank) == TimelineKeyframeKind.Blank,
            "Adding the first scene instance did not populate its layer's frame-zero keyframe.");

        AssertTimeline(
            InsertResolvedSceneKeyframe(2)
            && firstTrack.Keyframes.Any(item => item.Frame == 2 && item.Kind == TimelineKeyframeKind.Populated),
            "Resolved scene keyframe insertion did not copy a populated held exposure.");

        first!.Visible = false;
        scene.SynchronizeTimelineTracks();
        AssertTimeline(
            firstTrack.EvaluateExposure(0).SourceKind == TimelineKeyframeKind.Populated,
            "Hiding a scene instance incorrectly marked its layer exposure as blank.");
        first.Visible = true;

        AssertTimeline(
            InsertResolvedSceneKeyframe(7)
            && firstTrack.Keyframes.Any(item => item.Frame == 7 && item.Kind == TimelineKeyframeKind.Blank),
            "Resolved scene keyframe insertion populated a blank held exposure.");

        var addedSecond = project.TryAddSceneInstance(scene.Id, secondDrawingObject.Id, PointF.Empty, 1, out var second);
        AssertTimeline(
            addedSecond
            && second is not null,
            "Validated scene-instance insertion was rejected.");

        var rejectedDuplicateSceneInstanceId = false;
        try
        {
            scene.AddInstance(project, new DrawingObjectInstanceDefinition
            {
                Id = first!.Id,
                DrawingObjectId = thirdDrawingObject.Id
            });
        }
        catch (InvalidOperationException)
        {
            rejectedDuplicateSceneInstanceId = true;
        }

        AssertTimeline(
            rejectedDuplicateSceneInstanceId && scene.Instances.Count == 2,
            "A scene accepted duplicate instance IDs.");

        AssertTimeline(
            first.SceneLayerId == firstLayer.Id
            && second!.SceneLayerId == firstLayer.Id
            && scene.InstancesInLayer(firstLayer.Id).Count == 2
            && scene.TimelineTargetIds.SequenceEqual(new[] { firstLayer.Id })
            && timeline.Tracks.Select(item => item.TargetId).SequenceEqual(scene.TimelineTargetIds)
            && timeline.EvaluateTargetExposure(firstLayer.Id, 0).HasContent,
            "Scene instances in one layer did not share a populated frame-zero layer track.");

        firstDrawingObject.Scene.AddObject(
            0,
            new PointF(-20, 0),
            new SizeF(20, 20),
            0,
            0,
            Color.Teal,
            2,
            ShapeKind.Rectangle);
        secondDrawingObject.Scene.AddObject(
            0,
            new PointF(20, 0),
            new SizeF(20, 20),
            0,
            0,
            Color.Coral,
            2,
            ShapeKind.Rectangle);
        var groupedDestination = new VectorScene();
        var groupedComposition = SceneCompositionBuilder.Build(groupedDestination, scene, project.DrawingObjects, 0);
        AssertTimeline(
            groupedDestination.ObjectCount == 2
            && groupedComposition.ObjectOwners.Values.Select(owner => owner.RootInstanceId).Distinct().Count() == 2,
            "Multiple drawing objects in one scene layer were not composed together.");

        timeline.InsertBlankKeyframe(firstTrack.Id, 10);
        timeline.InsertKeyframe(firstTrack.Id, 12);
        var expectedFirstTrackId = firstTrack.Id;
        var removedFirst = scene.RemoveInstance(first);
        var addedLayer = project.TryAddSceneLayer(scene.Id, out var secondLayer);
        DrawingObjectInstanceDefinition? third = null;
        var addedThird = secondLayer is not null
            && project.TryAddSceneInstance(scene.Id, thirdDrawingObject.Id, PointF.Empty, 2, secondLayer.Id, out third);
        AssertTimeline(
            removedFirst
            && addedThird
            && third is not null,
            "Scene-instance removal, scene-layer insertion, or reinsertion failed during timeline synchronization.");

        var synchronizedFirst = timeline.FindTrackByTargetId(firstLayer.Id);
        var secondTrack = secondLayer is null ? null : timeline.FindTrackByTargetId(secondLayer.Id);
        AssertTimeline(
            scene.Layers.Count == 2
            && timeline.Tracks.Select(item => item.TargetId).SequenceEqual(scene.TimelineTargetIds)
            && scene.InstancesInLayer(firstLayer.Id).Count == 1
            && scene.InstancesInLayer(secondLayer!.Id).Count == 1,
            "Scene timeline tracks did not synchronize to scene layers or retain grouped instances.");
        AssertTimeline(
            synchronizedFirst is not null
            && synchronizedFirst.Id == expectedFirstTrackId
            && synchronizedFirst.EvaluateExposure(0).HasContent
            && synchronizedFirst.Keyframes.Any(item => item.Frame == 10 && item.Kind == TimelineKeyframeKind.Blank),
            "Scene timeline synchronization discarded a surviving scene-layer track or blanked it before its last instance was removed.");
        AssertTimeline(
            secondTrack is not null
            && third!.SceneLayerId == secondLayer!.Id
            && secondTrack.EvaluateExposure(0).HasContent,
            "A new scene layer did not expose its grouped drawing-object instance at frame zero.");

        AssertTimeline(
            scene.RemoveInstance(second!)
            && scene.InstancesInLayer(firstLayer.Id).Count == 0
            && synchronizedFirst!.Keyframes.All(item => item.Kind == TimelineKeyframeKind.Blank)
            && !synchronizedFirst.EvaluateExposure(0).HasContent
            && !synchronizedFirst.EvaluateExposure(12).HasContent,
            "Removing the last instance from a scene layer retained populated keyframes.");
    }

    private static void RunSceneShotRegression()
    {
        RunMinimumShotFrameRegression();
        RunShotAspectRatioRegression();
        RunShotMicroMotionRegression();
        var project = VectorProject.CreateEmpty();
        var scene = project.Scenes[0];
        var firstLayer = scene.Layers[0];
        var secondLayer = scene.AddLayer(project, "Second");
        var thirdLayer = scene.AddLayer(project, "Third");
        var fourthLayer = scene.AddLayer(project, "Fourth");

        var background = scene.AddShot("Background", 12, "Establishing view", [firstLayer.Id]);
        var action = scene.AddShot("Action", 24, "Main beat", [secondLayer.Id, thirdLayer.Id]);
        var closeUp = scene.AddShot("Close up", 6, null, [fourthLayer.Id]);
        var sceneFrameCount = scene.FrameCount;
        AssertTimeline(
            scene.ShotCount == 3
            && scene.ShotSequenceLength == sceneFrameCount
            && scene.GetShotRange(background.Id) == new SceneShotRange(background.Id, "Background", 0, sceneFrameCount - 1)
            && scene.GetShotRange(action.Id) == new SceneShotRange(action.Id, "Action", 0, sceneFrameCount - 1)
            && scene.GetShotRange(closeUp.Id) == new SceneShotRange(closeUp.Id, "Close up", 0, sceneFrameCount - 1)
            && scene.FindShotIndexForFrame(0) == -1
            && scene.FindShotIdForFrame(sceneFrameCount - 1).Length == 0
            && scene.FindShotIdForFrame(sceneFrameCount).Length == 0
            && scene.FindShotIdForLayer(thirdLayer.Id).Length == 0
            && !scene.IsLayerInShot(fourthLayer.Id)
            && background.LayerIds.Count == 0
            && action.LayerIds.Count == 0
            && closeUp.LayerIds.Count == 0,
            "Scene cameras did not remain independent from the continuous scene timeline and layers.");

        AssertTimeline(
            !scene.TryAssignLayersToShot(closeUp.Id, [firstLayer.Id])
            && !scene.TryRemoveLayerFromShot(closeUp.Id, firstLayer.Id)
            && scene.ResolveShotLayerIds(closeUp.Id).Length == 0,
            "Camera selection incorrectly exposed scene-layer ownership commands.");

        AssertTimeline(
            scene.TryMoveShot(closeUp.Id, 0)
            && scene.GetShotRange(closeUp.Id) == new SceneShotRange(closeUp.Id, "Close up", 0, sceneFrameCount - 1)
            && scene.GetShotRangeAt(0).ShotId == closeUp.Id
            && scene.FindShotIdForFrame(6).Length == 0
            && scene.ShotSequenceLength == sceneFrameCount,
            "Reordering cameras changed the continuous scene frame span.");

        AssertTimeline(
            scene.TryRenameShot(background.Id, "  Opening  ")
            && scene.FindShot(background.Id)!.Name == "Opening"
            && scene.TrySetShotDetail(background.Id, "Wide establishing shot")
            && scene.FindShot(background.Id)!.Detail == "Wide establishing shot"
            && scene.TrySetShotDuration(background.Id, 20)
            && scene.GetShotRange(background.Id).FrameCount == sceneFrameCount
            && scene.TrySetShotDuration(background.Id, 0)
            && scene.FindShot(background.Id)!.DurationFrames == sceneFrameCount
            && scene.TrySetShotDuration(background.Id, 20),
            "Camera name, description or compatibility metadata edits were not applied.");

        AssertTimeline(
            !scene.TryExtendTimelineToShotSequence()
            && scene.FrameCount == scene.ShotSequenceLength,
            "The single scene timeline still exposed the former camera sequence fitting command.");

        var maskCreated = project.TryAddSceneMaskLayer(scene.Id, fourthLayer.Id, out var maskLayer)
            && maskLayer is not null;
        AssertTimeline(
            maskCreated
            && scene.ResolveShotLayerIds(closeUp.Id).Length == 0
            && scene.FindShotIdForLayer(maskLayer!.Id).Length == 0,
            "Adding a mask changed camera ownership or scene-layer resolution.");

        var exposures = MainForm.BuildShotExposures(
            [
                new TimelineKeyframe(0, TimelineKeyframeKind.Populated),
                new TimelineKeyframe(4, TimelineKeyframeKind.Blank),
                new TimelineKeyframe(8, TimelineKeyframeKind.Populated)
            ],
            new SceneShotRange("shot", "Shot", 2, 6));
        AssertTimeline(
            exposures.Length == 2
            && exposures[0] == new ShotDirectorExposure(2, 3, true)
            && exposures[1] == new ShotDirectorExposure(4, 6, false),
            "Shot exposure segments did not clip held exposures to the shot span.");
        var emptyExposures = MainForm.BuildShotExposures([], new SceneShotRange("shot", "Shot", 3, 7));
        AssertTimeline(
            emptyExposures.Length == 1
            && emptyExposures[0] == new ShotDirectorExposure(3, 7, false),
            "A shot without keyframes did not report a single empty exposure segment.");

        var snapshot = scene.CreateShotSnapshot();
        AssertTimeline(
            snapshot.Length == 3
            && scene.TryRemoveShot(action.Id)
            && scene.ShotCount == 2
            && scene.FindShotIdForLayer(secondLayer.Id).Length == 0,
            "Removing a camera did not preserve the one-scene timeline contract.");
        scene.RestoreShotSnapshot(snapshot);
        AssertTimeline(
            scene.ShotCount == 3
            && scene.FindShotIdForLayer(secondLayer.Id).Length == 0
            && scene.GetShotRangeAt(0).ShotId == closeUp.Id
            && scene.GetShotRangeAt(1).ShotId == background.Id
            && scene.GetShotRangeAt(2).ShotId == action.Id
            && scene.GetShotRangeAt(2).FrameCount == scene.FrameCount
            && scene.ShotSequenceLength == scene.FrameCount
            && scene.Shots.All(shot => shot.LayerIds.Count == 0),
            "Restoring the camera snapshot did not rebuild independent cameras over the scene.");

        AssertTimeline(
            project.TryRemoveSceneLayers(scene.Id, [thirdLayer.Id])
            && !scene.IsLayerInShot(thirdLayer.Id)
            && scene.FindShot(action.Id) is not null
            && scene.Shots.All(shot => shot.LayerIds.Count == 0),
            "Removing a layer changed camera definitions or left camera ownership metadata.");

        RunSceneShotTimelineFilterRegression();
        RunSceneShotPersistenceRegression();
        RunShotParallaxModelRegression();

        Console.WriteLine("scene_shot_regression=ok");
    }

    private static void RunShotMicroMotionRegression()
    {
        var settings = (SceneShotSettings.Default with
        {
            Kind = SceneShotCameraKind.TwoD, Projection = CameraProjection.Orthographic,
            OrthographicSize = 4000, X = 150, Y = -80, RotationDegrees = 20
        }).Normalized();
        var motion = new SceneShotMicroMotionSettings { Enabled = true, Seed = 37 };
        var sampled = motion.ApplyTo(settings, 0.5, 1920, 1080);
        AssertTimeline(sampled != settings && sampled == motion.ApplyTo(settings, 12d / 24, 1920, 1080)
            && sampled == motion.ApplyTo(settings, 30d / 60, 1920, 1080)
            && sampled != motion.ApplyTo(settings, 2.5, 1920, 1080)
            && sampled != (motion with { Seed = 38 }).ApplyTo(settings, 0.5, 1920, 1080),
            "Camera micro motion was not deterministic, time-based and seed-dependent.");
        AssertTimeline((motion with { Enabled = false }).ApplyTo(settings, 1, 1920, 1080) == settings
            && (motion with { HorizontalPercent = 0, VerticalPercent = 0, RotationDegrees = 0 })
                .ApplyTo(settings, 1, 1920, 1080) == settings
            && motion.ApplyTo(settings, double.NaN, 1920, 1080) == settings,
            "Disabled, zero-amplitude or invalid-time camera motion changed the authored camera.");
        var frame = settings.ResolveWorldFrame(1920, 1080);
        foreach (var time in Enumerable.Range(0, 180).Select(index => index / 30d))
        {
            var evaluated = motion.ApplyTo(settings, time, 1920, 1080);
            var delta = evaluated.Position - settings.Position;
            AssertTimeline(evaluated.IsValid && evaluated.Z == settings.Z
                && Math.Abs(Vector3.Dot(delta, frame.Right)) <= frame.HalfWidth * 2 * motion.HorizontalPercent / 100 + 0.01f
                && Math.Abs(Vector3.Dot(delta, frame.Up)) <= frame.HalfHeight * 2 * motion.VerticalPercent / 100 + 0.01f
                && Math.Abs(evaluated.RotationDegrees - settings.RotationDegrees) <= motion.RotationDegrees + 0.001f,
                "Camera micro motion exceeded its frame-relative amplitude or changed planar depth.");
        }
        AssertTimeline(!new SceneShotMicroMotionSettings().Enabled
            && new SceneShotMicroMotionSettings().IsValid
            && !(motion with { Speed = float.NaN }).IsValid
            && !(motion with { HorizontalPercent = -1 }).IsValid
            && !(motion with { Seed = -1 }).IsValid
            && (motion with { Speed = float.NaN, VerticalPercent = float.PositiveInfinity }).Normalized().IsValid,
            "Camera micro-motion defaults or validation accepted invalid values.");
        var legacy = System.Text.Json.JsonSerializer.Deserialize<SceneShotSnapshot>("{}");
        AssertTimeline(legacy is not null && !legacy.MicroMotion.Enabled && legacy.MicroMotion.IsValid,
            "Legacy camera snapshots did not retain disabled motion defaults.");
        RunShotHandheldDefaultsRegression(settings);

        var project = VectorProject.CreateEmpty();
        var scene = project.Scenes[0];
        var shot = scene.AddShot("Overlay camera", 24);
        scene.UpdateShotAtFrame(shot.Id, 0, settings);
        scene.InsertShotTimelineKeyframe(shot.Id, 12);
        scene.UpdateShotAtFrame(shot.Id, 12, settings with { X = 900 });
        var authoredKeys = shot.StateKeyframes.ToArray();
        var timelineBefore = System.Text.Json.JsonSerializer.Serialize(scene.Timeline.CreateSnapshot());
        var before = scene.CreateShotSnapshot();
        AssertTimeline(scene.TryEvaluateShotSettings(shot.Id, 7, out var authored),
            "Camera motion fixture could not evaluate the authored camera.");
        AssertTimeline(scene.UpdateShotMicroMotion(shot.Id, motion)
            && shot.Settings == settings && shot.StateKeyframes.SequenceEqual(authoredKeys)
            && timelineBefore == System.Text.Json.JsonSerializer.Serialize(scene.Timeline.CreateSnapshot())
            && scene.TryEvaluateShotSettings(shot.Id, 7, out var unchanged) && unchanged == authored,
            "Editing micro motion changed camera frames, exposure, timeline or authored evaluation.");
        AssertTimeline(!scene.UpdateShotMicroMotion(shot.Id, motion with { Speed = -1 }) && shot.MicroMotion == motion,
            "An invalid camera overlay edit partially mutated the camera.");
        var clone = shot.Clone();
        scene.UpdateShotMicroMotion(shot.Id, motion with { Seed = 12 });
        shot.RestoreFrom(clone);
        AssertTimeline(shot.MicroMotion == motion, "Camera clone/restore dropped render-only motion.");
        scene.RestoreShotSnapshot(before);
        AssertTimeline(!scene.FindShot(shot.Id)!.MicroMotion.Enabled
            && scene.FindShot(shot.Id)!.StateKeyframes.SequenceEqual(authoredKeys),
            "Camera snapshot undo failed to restore motion independently from camera frames.");
        RunShotMicroMotionPanelRegression(settings, motion);
        RunShotMicroMotionCaptureRegression(settings, motion);
        RunShotMicroMotionPlaybackRegression();
        Console.WriteLine("shot_micro_motion_regression=ok");
    }

    private static void RunShotHandheldDefaultsRegression(SceneShotSettings settings)
    {
        var untouched = new SceneShotMicroMotionSettings { Enabled = true };
        var initial = settings with { AspectRatio = SceneShotAspectRatio.Landscape16To9, OrthographicSize = 28000 };
        var fitted = untouched.WithHandheldDefaults(initial, 48000, 28000);
        var close = untouched.WithHandheldDefaults(initial with { OrthographicSize = 14000 }, 48000, 28000);
        var wide = untouched.WithHandheldDefaults(initial with { OrthographicSize = 56000 }, 48000, 28000);
        var portrait = untouched.WithHandheldDefaults(initial with { AspectRatio = SceneShotAspectRatio.Portrait9To16 }, 48000, 28000);
        AssertTimeline(fitted.Enabled && fitted.IsValid && fitted.HandheldDefaultsInitialized
            && fitted.Speed == 0.65f && fitted.RotationDegrees is >= 0.11f and <= 0.26f
            && close.HorizontalPercent > fitted.HorizontalPercent && fitted.HorizontalPercent > wide.HorizontalPercent
            && portrait.HorizontalPercent > fitted.HorizontalPercent && portrait.VerticalPercent < fitted.VerticalPercent,
            "Handheld defaults did not adapt to initial framing size and aspect ratio.");
        AssertTimeline(fitted.WithHandheldDefaults(initial with { OrthographicSize = 8000 }, 48000, 28000) == fitted,
            "Seeking or reframing regenerated previously initialized handheld defaults.");
        var custom = untouched with { HorizontalPercent = 1.23f, Speed = 2.3f, Seed = 37 };
        AssertTimeline(custom.WithHandheldDefaults(initial, 48000, 28000) == custom
            && (untouched with { HandheldDefaultsInitialized = true }).WithHandheldDefaults(initial, 48000, 28000)
                == (untouched with { HandheldDefaultsInitialized = true }),
            "Automatic handheld defaults overwrote manual or legacy settings.");
        var reset = custom.WithHandheldDefaults(initial, 48000, 28000, force: true);
        AssertTimeline(reset == (fitted with { Seed = custom.Seed })
            && untouched.WithHandheldDefaults(initial, float.NaN, float.PositiveInfinity).IsValid
            && System.Text.Json.JsonSerializer.Deserialize<SceneShotMicroMotionSettings>(
                System.Text.Json.JsonSerializer.Serialize(fitted)) == fitted,
            "Handheld reset lost its seed, initialization state or valid size fallback.");
        Console.WriteLine("shot_handheld_defaults=ok,initial_size=true,manual_preserved=true,persistence=true");
    }

    private static void RunShotMicroMotionPanelRegression(SceneShotSettings settings, SceneShotMicroMotionSettings motion)
    {
        using var panel = new ShotDirectorPanel { Size = new Size(320, 900) };
        panel.SetExperimental3DEnabled(false);
        panel.Bind(new ShotDirectorState
        {
            IsAvailable = true, ActiveShotId = "motion",
            Shots = [new ShotDirectorItem { Id = "motion", Name = "Motion", Framing = settings, FramingEditable = false }]
        });
        var framingCommits = 0;
        var motionCommits = 0;
        var handheldRequests = 0;
        panel.ShotFramingCommitted += (_, _) => framingCommits++;
        panel.ShotMicroMotionCommitted += (_, eventArgs) =>
        {
            motionCommits++;
            if (eventArgs.UseHandheldDefaults) handheldRequests++;
            panel.SetSelectedShotMicroMotion(eventArgs.Settings);
        };
        var toggle = (ModernToggleSwitch)RequireField(typeof(ShotDirectorPanel), "_microMotionEnabled").GetValue(panel)!;
        AssertTimeline(toggle.Enabled, "Render-only motion incorrectly required an editable timeline exposure.");
        toggle.Checked = true;
        var speed = (ModernNumericUpDown)RequireField(typeof(ShotDirectorPanel), "_microMotionSpeed").GetValue(panel)!;
        speed.Value = 2;
        AssertTimeline(motionCommits == 2 && framingCommits == 0 && panel.SelectedShot!.MicroMotion.Speed == 2
            && panel.SelectedShot.MicroMotion.HandheldDefaultsInitialized,
            "Camera motion controls routed edits through framing/keyframe commands.");
        AssertTimeline(handheldRequests == 0, "Manual camera motion edits unexpectedly requested a preset reset.");
        panel.SetSelectedShotMicroMotion(motion);
        var disclosure = (ShotDirectorPanel.CameraSectionToggle)RequireField(typeof(ShotDirectorPanel), "_microMotionDisclosure").GetValue(panel)!;
        if (!disclosure.Expanded) disclosure.PerformClick();
        foreach (var width in new[] { 320, 272 })
        {
            panel.Width = width;
            panel.PerformLayout();
            AssertTimeline(speed.Visible && speed.Width > 60
                && speed.Height == (int)Math.Round(Theme.ControlHeight * panel.DeviceDpi / 96f)
                && speed.Left >= 0 && speed.Right <= speed.Parent!.ClientSize.Width,
                "Camera motion fields clipped in a narrow inspector.");
        }
        panel.Bind(new ShotDirectorState());
        AssertTimeline(!toggle.Enabled, "Camera motion remained editable without a selected camera.");
    }

    private static void RunShotMicroMotionCaptureRegression(SceneShotSettings settings, SceneShotMicroMotionSettings motion)
    {
        var project = VectorProject.CreateEmpty();
        var scene = project.DrawingObjects[0].Scene;
        scene.AddObject(0, PointF.Empty, new SizeF(600, 600), 0, 0, Color.Red, 1, ShapeKind.Rectangle);
        using var stage = new StageControl(scene) { ClientSize = new Size(720, 480) };
        stage.SetVisibleWorldWidth(10000);
        settings = settings with { X = 0, Y = 0, RotationDegrees = 0, AspectRatio = SceneShotAspectRatio.Landscape16To9 };
        motion = motion with { HorizontalPercent = 5, VerticalPercent = 5, RotationDegrees = 2 };
        stage.SetShotFramingGizmo(settings, "Overlay camera");
        stage.SetShotPreviewMicroMotion(motion);
        stage.SetShotPreviewTime(15, 30);
        var viewBefore = stage.CaptureViewState();
        Bitmap Capture(SceneShotSettings camera, double time, SceneShotMicroMotionSettings effect)
        {
            var captured = stage.TryCaptureShotPreview(camera, new Size(256, 144), out var bitmap,
                timeSeconds: time, microMotion: effect);
            AssertTimeline(captured && bitmap is not null, "Camera motion capture returned no frame.");
            return bitmap!;
        }
        bool SamePixels(Bitmap first, Bitmap second) => first.Size == second.Size
            && Enumerable.Range(0, first.Width).All(column => Enumerable.Range(0, first.Height)
                .All(row => first.GetPixel(column, row) == second.GetPixel(column, row)));
        using var first = Capture(settings, 0.5, motion);
        using var later = Capture(settings, 2.5, motion);
        using var repeated = Capture(settings, 0.5, motion);
        using var expected = Capture(motion.ApplyTo(settings, 0.5, stage.CanvasWorldWidth, stage.CanvasWorldHeight),
            0.5, motion with { Enabled = false });
        using var disabled = Capture(settings, 0.5, motion with { Enabled = false });
        using var original = Capture(settings, 0.5, new SceneShotMicroMotionSettings());
        AssertTimeline(!SamePixels(first, later) && SamePixels(first, repeated) && SamePixels(first, expected)
            && SamePixels(disabled, original),
            "Camera preview omitted, double-applied or failed to reproduce the render-only overlay.");
        AssertTimeline(stage.ShotFramingGizmoSettings == settings && stage.CaptureViewState() == viewBefore
            && scene.X[0] == 0 && scene.Y[0] == 0,
            "Rendering camera motion changed framing handles, editor view or scene geometry.");
    }

    private static void RunShotMicroMotionPlaybackRegression()
    {
        using var form = new MainForm
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-30000, -30000), Size = new Size(1400, 900)
        };
        ConfigureExperimental3DForRegression(form, enabled: false);
        form.Show();
        var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var panel = (ShotDirectorPanel)RequireField(typeof(MainForm), "_shotDirectorPanel").GetValue(form)!;
        var scene = project.Scenes[0];
        scene.DrawingScene.AddObject(0, PointF.Empty, new SizeF(600, 600), 0, 0, Color.Red, 1, ShapeKind.Rectangle);
        var shot = scene.AddShot("Playback motion", 120);
        var settings = SceneShotSettings.Default with
        {
            Kind = SceneShotCameraKind.TwoD, Projection = CameraProjection.Orthographic,
            OrthographicSize = 4000
        };
        scene.UpdateShotAtFrame(shot.Id, 0, settings);
        var motion = new SceneShotMicroMotionSettings { Enabled = true, HorizontalPercent = 5, VerticalPercent = 5 };
        scene.UpdateShotMicroMotion(shot.Id, motion);
        foreach (var track in scene.Timeline.Tracks.ToArray()) scene.Timeline.SetTrackDuration(track.Id, 120);
        tabs.SelectedView = WorkspaceView.ShotDirector;
        RequireMethod(typeof(MainForm), "ActivateSceneShot").Invoke(form, [shot.Id]);
        scene.UpdateShotMicroMotion(shot.Id, new());
        panel.SetSelectedShotMicroMotion(new());
        var motionToggle = (ModernToggleSwitch)RequireField(typeof(ShotDirectorPanel), "_microMotionEnabled").GetValue(panel)!;
        motionToggle.Checked = true;
        var automatic = new SceneShotMicroMotionSettings { Enabled = true }
            .WithHandheldDefaults(settings, stage.CanvasWorldWidth, stage.CanvasWorldHeight);
        AssertTimeline(shot.MicroMotion == automatic && panel.SelectedShot!.MicroMotion == automatic,
            "First enabling camera motion did not fit and bind the handheld defaults.");
        motionToggle.Checked = false;
        motionToggle.Checked = true;
        AssertTimeline(shot.MicroMotion == automatic, "Toggling motion regenerated its initialized defaults.");
        scene.UpdateShotMicroMotion(shot.Id, motion);
        panel.SetSelectedShotMicroMotion(motion);
        var viewBefore = stage.CaptureViewState();
        var authoredBefore = System.Text.Json.JsonSerializer.Serialize(scene.CreateShotSnapshot());
        var timelineBefore = System.Text.Json.JsonSerializer.Serialize(scene.Timeline.CreateSnapshot());
        var shortcut = RequireMethod(typeof(MainForm), "HandleShotWorkspaceShortcut");
        var togglePlayback = RequireMethod(typeof(MainForm), "TogglePlayback");
        var setFrame = RequireMethod(typeof(MainForm), "SetFrame");
        var stop = RequireMethod(typeof(MainForm), "StopPlayback");
        var update = RequireMethod(typeof(MainForm), "UpdateShotFramingGizmo");
        var modeEditor = (ComboBox)RequireField(typeof(ShotDirectorPanel), "_previewModeEditor").GetValue(panel)!;
        void Enter()
        {
            stage.Focus();
            AssertTimeline(shortcut.Invoke(form, [Keys.Enter]) is true, "Camera playback did not handle Enter.");
        }
        Bitmap CaptureStage()
        {
            var bitmap = new Bitmap(stage.Width, stage.Height);
            using var graphics = Graphics.FromImage(bitmap);
            RequireMethod(typeof(StageControl), "DrawGdiFrame").Invoke(stage, [graphics]);
            return bitmap;
        }
        try
        {
            AssertTimeline(stage.CanPreviewPlanarShot && stage.ShotPreviewMode == ShotWorkspacePreviewMode.ObserveCamera,
                "Camera playback fixture did not begin in the default Observe view.");
            var applicationSettingsField = RequireField(typeof(MainForm), "_applicationSettings");
            var applicationSettings = (ApplicationSettings)applicationSettingsField.GetValue(form)!;
            applicationSettingsField.SetValue(form, applicationSettings with { EnterPlaybackView = new() });
            togglePlayback.Invoke(form, null);
            AssertTimeline(stage.PlaybackActive && stage.ShotPreviewMode == ShotWorkspacePreviewMode.ObserveCamera
                && panel.PreviewMode == ShotWorkspacePreviewMode.ObserveCamera,
                "Starting playback through the timeline button forced Camera view with micro motion enabled.");
            togglePlayback.Invoke(form, null);
            AssertTimeline(!stage.PlaybackActive && stage.ShotPreviewMode == ShotWorkspacePreviewMode.ObserveCamera,
                "Pausing through the timeline button changed the Observe view.");
            Enter();
            AssertTimeline(stage.ShotPreviewMode == ShotWorkspacePreviewMode.ObserveCamera,
                "Default Enter playback unexpectedly forced a camera view.");
            stop.Invoke(form, null);
            applicationSettingsField.SetValue(form, applicationSettings with
            {
                EnterPlaybackView = new() { Mode = EnterPlaybackFitMode.Fit }
            });
            Enter();
            AssertTimeline(stage.ShotWorkspacePreviewActive && stage.ShotPreviewMode == ShotWorkspacePreviewMode.CameraView,
                "Enter playback left enabled camera micro motion hidden in Observe view.");
            RequireMethod(typeof(MainForm), "StopPlaybackCompositionPreload").Invoke(form, null);
            setFrame.Invoke(form, [15, true, false, false]);
            AssertTimeline(stage.Frame == 15, "Camera motion fixture did not seek to its first sample.");
            using var first = CaptureStage();
            setFrame.Invoke(form, [75, true, false, false]);
            AssertTimeline(stage.Frame == 75, "Camera motion fixture did not seek to its second sample.");
            using var later = CaptureStage();
            var firstRed = Point.Empty;
            var laterRed = Point.Empty;
            var firstCount = 0;
            var laterCount = 0;
            for (var row = 0; row < first.Height; row++)
            for (var column = 0; column < first.Width; column++)
            {
                if (first.GetPixel(column, row) is { R: > 200, G: < 80, B: < 80 })
                {
                    firstRed.Offset(column, row);
                    firstCount++;
                }
                if (later.GetPixel(column, row) is { R: > 200, G: < 80, B: < 80 })
                {
                    laterRed.Offset(column, row);
                    laterCount++;
                }
            }
            AssertTimeline(firstCount > 0 && laterCount > 0
                && (Math.Abs(firstRed.X / (double)firstCount - laterRed.X / (double)laterCount) > 1
                    || Math.Abs(firstRed.Y / (double)firstCount - laterRed.Y / (double)laterCount) > 1),
                "Main-stage playback did not visibly move actual scene content.");
            Enter();
            AssertTimeline(stage.ShotPreviewMode == ShotWorkspacePreviewMode.ObserveCamera
                && !stage.ShotWorkspacePreviewActive && stage.CaptureViewState() == viewBefore,
                "Stopping playback did not restore the original editing view.");
            applicationSettingsField.SetValue(form, applicationSettings with { EnterPlaybackView = new() });
            modeEditor.SelectedIndex = (int)ShotWorkspacePreviewMode.LockCamera;
            Enter();
            stop.Invoke(form, null);
            AssertTimeline(stage.ShotPreviewMode == ShotWorkspacePreviewMode.LockCamera,
                "Micro-motion playback replaced an explicit Locked view.");
            modeEditor.SelectedIndex = (int)ShotWorkspacePreviewMode.ObserveCamera;
            Enter();
            modeEditor.SelectedIndex = (int)ShotWorkspacePreviewMode.LockCamera;
            stop.Invoke(form, null);
            AssertTimeline(stage.ShotPreviewMode == ShotWorkspacePreviewMode.LockCamera,
                "Stopping playback overwrote a manual view choice made while playing.");
            modeEditor.SelectedIndex = (int)ShotWorkspacePreviewMode.ObserveCamera;
            scene.UpdateShotMicroMotion(shot.Id, motion with { Enabled = false });
            update.Invoke(form, null);
            applicationSettingsField.SetValue(form, applicationSettings with { EnterPlaybackView = new() });
            Enter();
            AssertTimeline(!stage.ShotWorkspacePreviewActive,
                "Disabled micro motion unexpectedly forced a camera preview.");
            stop.Invoke(form, null);
            scene.UpdateShotMicroMotion(shot.Id, motion);
            AssertTimeline(System.Text.Json.JsonSerializer.Serialize(scene.CreateShotSnapshot()) == authoredBefore
                && System.Text.Json.JsonSerializer.Serialize(scene.Timeline.CreateSnapshot()) == timelineBefore,
                "Preview playback changed authored camera frames or timeline exposures.");
        }
        finally
        {
            stop.Invoke(form, null);
        }
        Console.WriteLine("shot_micro_motion_enter_playback=ok,visible_content=true,restore_view=true,frames_unchanged=true");
    }

    private static void RunShotAspectRatioRegression()
    {
        var expected = new[] { 2f, 16f / 9f, 9f / 16f, 4f / 3f, 3f / 2f, 1f, 4f / 5f, 21f / 9f };
        foreach (var preset in Enum.GetValues<SceneShotAspectRatio>())
        foreach (var projection in Enum.GetValues<CameraProjection>())
        {
            var settings = SceneShotSettings.Default with
            {
                AspectRatio = preset, Projection = projection,
                OrthographicSize = 1080, FocalLength = 5000, Zoom = 100
            };
            var world = settings.ResolveWorldFrame(10000, 5000);
            var flat = settings.ToPreviewFraming().ResolveFrame(10000, 5000);
            foreach (var extent in new[] { (world.HalfWidth, world.HalfHeight), (flat.HalfWidth, flat.HalfHeight) })
                AssertTimeline(extent.HalfWidth >= SceneShotSettings.MinimumFrameWidth * 0.5f
                    && extent.HalfHeight >= SceneShotSettings.MinimumFrameHeight * 0.5f
                    && Math.Abs(extent.HalfWidth / extent.HalfHeight - expected[(int)preset]) < 0.0001f,
                    $"Camera preset {preset} lost its ratio or minimum size.");
            var start = SceneShotSettings.Default with { AspectRatio = preset };
            var frame = start.ToPreviewFraming().ResolveFrame(10000, 5000);
            var dragged = StageControl.ResolveShotFramingDrag(start, ShotFramingHandleKind.Right,
                new Vector2(frame.HalfWidth * 2, 0), new Vector2(frame.HalfWidth, 0), 10000, 5000);
            var resized = dragged.ToPreviewFraming().ResolveFrame(10000, 5000);
            AssertTimeline(dragged.AspectRatio == preset
                && Math.Abs(dragged.X - resized.HalfWidth + frame.HalfWidth) < 0.01f
                && Math.Abs(dragged.X + resized.HalfWidth - frame.HalfWidth * 2) < 0.01f,
                $"Resizing {preset} lost the ratio or opposite-edge anchor.");
            var target = start with { AspectRatio = SceneShotAspectRatio.Square1To1 };
            AssertTimeline(SceneShotSettings.Interpolate(start, target, 0.5f).AspectRatio == preset
                && SceneShotSettings.Interpolate(start, target, 1f).AspectRatio == target.AspectRatio,
                "Camera aspect ratio did not switch at the destination keyframe.");
        }
        var legacy = System.Text.Json.JsonSerializer.Deserialize<SceneShotSettings>(
            """{"X":0,"Y":0,"Zoom":1,"RotationDegrees":0}""");
        AssertTimeline(legacy.AspectRatio == SceneShotAspectRatio.FollowScene,
            "Legacy camera JSON no longer follows the scene.");
        AssertTimeline(!(SceneShotSettings.Default with { AspectRatio = (SceneShotAspectRatio)999 }).IsValid,
            "Invalid serialized aspect ratio was accepted.");

        using var panel = new ShotDirectorPanel();
        var combo = (ComboBox)RequireField(typeof(ShotDirectorPanel), "_aspectRatioEditor").GetValue(panel)!;
        var position = (ModernNumericUpDown)RequireField(typeof(ShotDirectorPanel), "_positionX").GetValue(panel)!;
        var commits = 0;
        var committed = SceneShotSettings.Default;
        panel.ShotFramingCommitted += (_, e) => { commits++; committed = e.Settings; };
        panel.Bind(new ShotDirectorState
        {
            IsAvailable = true, ActiveShotId = "ratio",
            Shots = [new ShotDirectorItem { Id = "ratio", Name = "Ratio", FramingEditable = true }]
        });
        AssertTimeline(commits == 0 && combo.Items.Count == expected.Length, "Binding ratio presets committed an edit.");
        combo.SelectedIndex = 2;
        AssertTimeline(commits == 1 && committed.AspectRatio == SceneShotAspectRatio.Portrait9To16,
            "Selecting a ratio did not commit exactly one camera edit.");
        panel.SetSelectedShotFraming(committed, true);
        position.Value = 100;
        AssertTimeline(commits == 2 && committed.AspectRatio == SceneShotAspectRatio.Portrait9To16,
            "Editing a camera position discarded its aspect ratio.");
        panel.SetSelectedShotFraming(SceneShotSettings.Default with { AspectRatio = SceneShotAspectRatio.Square1To1 }, false);
        AssertTimeline(commits == 2 && combo.SelectedIndex == 5 && !combo.Enabled,
            "Playhead refresh lost the aspect ratio or blank-frame edit guard.");
        Console.WriteLine("shot_aspect_ratio_regression=ok");
    }

    private static void RunMinimumShotFrameRegression()
    {
        foreach (var size in new[] { new SizeF(1920, 1080), new SizeF(1000, 500), new SizeF(1080, 1920), new SizeF(3840, 2160) })
        foreach (var projection in new[] { CameraProjection.Perspective, CameraProjection.Orthographic })
        {
            var settings = SceneShotSettings.Default with
            {
                Projection = projection, OrthographicSize = 0.01f,
                FocalLength = SceneShotSettings.MaximumFocalLength, Z = -1f,
                Zoom = SceneShotSettings.MaximumZoom
            };
            var frame = settings.ResolveWorldFrame(size.Width, size.Height);
            var legacy = settings.ResolveFrame(size.Width, size.Height);
            foreach (var extent in new[] { (frame.HalfWidth, frame.HalfHeight), (legacy.HalfWidth, legacy.HalfHeight) })
            {
                AssertTimeline(extent.HalfWidth * 2 >= 1f && extent.HalfHeight * 2 >= 1f
                    && Math.Abs(extent.HalfWidth / extent.HalfHeight - size.Width / size.Height) < 0.0001f,
                    "Camera framing became degenerate or changed aspect ratio.");
            }
        }
        var minimum = (SceneShotSettings.Default with { Projection = CameraProjection.Orthographic, OrthographicSize = 1080f })
            .ResolveWorldFrame(1920, 1080);
        AssertTimeline(minimum.HalfWidth == 960f && minimum.HalfHeight == 540f,
            "A 16:9 camera did not reach exactly 1920 x 1080 vu.");
        var shot = new SceneShotDefinition();
        shot.RestoreStateKeyframes([new SceneShotStateKeyframe(12, SceneShotSettings.Default with
        {
            Projection = CameraProjection.Orthographic,
            OrthographicSize = 1f
        })]);
        AssertTimeline(shot.StateKeyframes.Count == 1 && shot.EvaluateSettings(12).OrthographicSize == 1f,
            "Legacy camera normalization dropped a keyframe instead of applying the new minimum.");
        AssertTimeline(shot.EvaluateSettings(12).ResolveWorldFrame(1920, 1080).HalfHeight < 540f,
            "Small camera sizes are still clamped to full HD framing.");
        Console.WriteLine("minimum_shot_frame=ok,small_camera_frame=ok");
    }

    private static void RunShotFramingGizmoRegression()
    {
        RunShotCameraHandleUsabilityRegression();
        RunShotWorkspacePreviewRegression();
        const float canvasWidth = 10000f;
        const float canvasHeight = 5000f;
        var start = new SceneShotSettings(0f, 0f, 1f, 0f);
        var (corners, center) = StageControl.ResolveShotFramingLocalCorners(start, canvasWidth, canvasHeight);
        AssertTimeline(
            ShotNear(center, Vector2.Zero)
            && ShotNear(corners[0], new Vector2(-5000f, 2500f))
            && ShotNear(corners[1], new Vector2(5000f, 2500f))
            && ShotNear(corners[2], new Vector2(5000f, -2500f))
            && ShotNear(corners[3], new Vector2(-5000f, -2500f)),
            "The shot framing corners did not describe the default framed viewport.");

        var (rotatedCorners, _) = StageControl.ResolveShotFramingLocalCorners(
            start with { RotationDegrees = 90f },
            canvasWidth,
            canvasHeight);
        AssertTimeline(
            ShotNear(rotatedCorners[0], new Vector2(-2500f, -5000f))
            && ShotNear(rotatedCorners[1], new Vector2(-2500f, 5000f)),
            "Rotating the shot framing did not rotate its corners around the frame centre.");

        var (_, _, halfWidth, halfHeight) = (start with { Zoom = 2f }).ResolveFrame(canvasWidth, canvasHeight);
        AssertTimeline(
            ShotNear(halfWidth, 2500f) && ShotNear(halfHeight, 1250f),
            "The framed viewport did not scale with the shot zoom.");

        var moved = StageControl.ResolveShotFramingDrag(
            start,
            ShotFramingHandleKind.Body,
            new Vector2(30f, -12f),
            Vector2.Zero,
            canvasWidth,
            canvasHeight);
        AssertTimeline(
            ShotNear(moved.X, 30f) && ShotNear(moved.Y, -12f) && ShotNear(moved.Zoom, 1f)
            && ShotNear(moved.RotationDegrees, 0f),
            "Moving the shot frame did not translate the framed viewport.");

        // Dragging the right edge keeps the left edge anchored and derives the zoom from the extent.
        var resized = StageControl.ResolveShotFramingDrag(
            start,
            ShotFramingHandleKind.Right,
            new Vector2(10000f, 0f),
            new Vector2(5000f, 0f),
            canvasWidth,
            canvasHeight);
        AssertTimeline(
            ShotNear(resized.Zoom, canvasWidth / 15000f)
            && ShotNear(resized.X, 2500f)
            && ShotNear(resized.X - canvasWidth / (2f * resized.Zoom), -5000f)
            && ShotNear(resized.X + canvasWidth / (2f * resized.Zoom), 10000f),
            "Resizing the shot frame did not keep the opposite edge anchored.");

        var rotatedDrag = StageControl.ResolveShotFramingDrag(
            start,
            ShotFramingHandleKind.Rotate,
            new Vector2(0f, 100f),
            new Vector2(100f, 0f),
            canvasWidth,
            canvasHeight);
        AssertTimeline(
            ShotNear(rotatedDrag.RotationDegrees, 90f)
            && ShotNear(rotatedDrag.Zoom, 1f)
            && ShotNear(rotatedDrag.X, 0f),
            "Rotating the shot frame did not follow the pointer angle around the frame centre.");
        AssertTimeline(
            ShotNear(StageControl.NormalizeShotAngleDeltaDegrees(359f), -1f)
            && ShotNear(StageControl.NormalizeShotAngleDeltaDegrees(-359f), 1f)
            && ShotNear(StageControl.NormalizeShotAngleDeltaDegrees(180f), 180f)
            && ShotNear(StageControl.NormalizeShotAngleDeltaDegrees(-180f), -180f),
            "Shot rotation angle normalization did not preserve the shortest pointer delta.");

        var perspective3D = new SceneShotSettings(
            CameraProjection.Perspective,
            new Vector3(120f, -40f, -800f),
            new Vector3(12f, -18f, 27f),
            120f,
            14_000f);
        var movedPerspective3D = StageControl.ResolveShotFramingDrag(
            perspective3D,
            ShotFramingHandleKind.Body,
            new Vector2(150f, -80f),
            new Vector2(120f, -40f),
            canvasWidth,
            canvasHeight);
        AssertTimeline(
            movedPerspective3D.Projection == CameraProjection.Perspective
            && ShotNear(movedPerspective3D.X, 150f)
            && ShotNear(movedPerspective3D.Y, -80f)
            && ShotNear(movedPerspective3D.Z, -800f)
            && ShotNear(movedPerspective3D.RotationX, 12f)
            && ShotNear(movedPerspective3D.RotationY, -18f)
            && ShotNear(movedPerspective3D.RotationDegrees, 27f)
            && ShotNear(movedPerspective3D.FocalLength, 120f),
            "Moving a 3D perspective camera changed its depth, tilt, yaw, or focal length.");

        var movedCameraBody = StageControl.ResolveShotCameraHandleDrag(
            perspective3D,
            ShotFramingHandleKind.CameraBody,
            new Vector3(40f, -25f, 180f),
            0f,
            0f);
        var movedCameraZ = StageControl.ResolveShotCameraHandleDrag(
            perspective3D,
            ShotFramingHandleKind.CameraPositionZ,
            Vector3.UnitZ * 120f,
            0f,
            0f);
        var rotatedCamera = StageControl.ResolveShotCameraHandleDrag(
            perspective3D,
            ShotFramingHandleKind.CameraRotateX,
            Vector3.Zero,
            18f,
            0f);
        var lensCamera = StageControl.ResolveShotCameraHandleDrag(
            perspective3D,
            ShotFramingHandleKind.CameraLens,
            Vector3.Zero,
            0f,
            20f);
        AssertTimeline(
            ShotNear(movedCameraBody.X, 160f)
            && ShotNear(movedCameraBody.Y, -65f)
            && ShotNear(movedCameraBody.Z, -620f)
            && ShotNear(movedCameraZ.Z, -680f)
            && ShotNear(rotatedCamera.RotationX, 30f)
            && lensCamera.FocalLength > perspective3D.FocalLength
            && lensCamera.Zoom > perspective3D.Zoom,
            "Camera wireframe transform and lens handles did not update the independent 3D camera properties.");

        var orthographic3D = new SceneShotSettings(
            CameraProjection.Orthographic,
            new Vector3(120f, -40f, 640f),
            new Vector3(-9f, 14f, -22f),
            90f,
            12_000f);
        var perspectiveWireframe = StageControl.ResolveShotCameraWireframeWorld(
            perspective3D,
            canvasWidth,
            canvasHeight);
        AssertTimeline(
            perspectiveWireframe.IsPerspective
            && perspectiveWireframe.BodyFrontCorners.Length == 4
            && perspectiveWireframe.BodyBackCorners.Length == 4
            && perspectiveWireframe.FrameCorners.Length == 4
            && perspectiveWireframe.NearFrameCorners.Length == 0
            && perspectiveWireframe.FrameCorners.All(corner =>
                Vector3.Dot(corner - perspectiveWireframe.LensPoint, Vector3.UnitZ) > 0),
            "The perspective camera wireframe did not build a four-corner converging frame.");

        var orthographicWireframe = StageControl.ResolveShotCameraWireframeWorld(
            orthographic3D,
            canvasWidth,
            canvasHeight);
        var orthographicNearEdge = orthographicWireframe.NearFrameCorners[1]
            - orthographicWireframe.NearFrameCorners[0];
        var orthographicFarEdge = orthographicWireframe.FrameCorners[1]
            - orthographicWireframe.FrameCorners[0];
        var orthographicGuideA = orthographicWireframe.FrameCorners[0]
            - orthographicWireframe.NearFrameCorners[0];
        var orthographicGuideB = orthographicWireframe.FrameCorners[1]
            - orthographicWireframe.NearFrameCorners[1];
        AssertTimeline(
            !orthographicWireframe.IsPerspective
            && orthographicWireframe.NearFrameCorners.Length == 4
            && Vector3.Distance(orthographicNearEdge, orthographicFarEdge) < 0.01f
            && Vector3.Distance(orthographicGuideA, orthographicGuideB) < 0.01f,
            "The orthographic camera wireframe did not preserve parallel frame guides.");
        var orthographicLens = StageControl.ResolveShotCameraHandleDrag(
            orthographic3D,
            ShotFramingHandleKind.CameraLens,
            Vector3.Zero,
            0f,
            12f);
        AssertTimeline(
            orthographicLens.OrthographicSize < orthographic3D.OrthographicSize
            && orthographicLens.Zoom > orthographic3D.Zoom,
            "The orthographic camera lens handle did not adjust its orthographic size.");
        var resizedOrthographic3D = StageControl.ResolveShotFramingDrag(
            orthographic3D,
            ShotFramingHandleKind.Right,
            new Vector2(700f, -40f),
            new Vector2(334f, -40f),
            canvasWidth,
            canvasHeight);
        AssertTimeline(
            resizedOrthographic3D.Projection == CameraProjection.Orthographic
            && ShotNear(resizedOrthographic3D.Z, 640f)
            && ShotNear(resizedOrthographic3D.RotationX, -9f)
            && ShotNear(resizedOrthographic3D.RotationY, 14f)
            && ShotNear(resizedOrthographic3D.RotationDegrees, -22f)
            && ShotNear(resizedOrthographic3D.FocalLength, 90f)
            && !ShotNear(resizedOrthographic3D.OrthographicSize, orthographic3D.OrthographicSize)
            && resizedOrthographic3D.IsValid,
            "Resizing an orthographic 3D camera did not preserve its mode and spatial state.");

        var clamped = StageControl.ResolveShotFramingDrag(
            start,
            ShotFramingHandleKind.Bottom,
            new Vector2(0f, 100000f),
            new Vector2(0f, -250f),
            canvasWidth,
            canvasHeight);
        AssertTimeline(
            clamped.Zoom >= SceneShotSettings.MinimumZoom
            && clamped.Zoom <= SceneShotSettings.MaximumZoom
            && clamped.IsValid,
            "A degenerate shot frame resize did not clamp the zoom to the supported range.");

        var handles = StageControl.EnumerateShotFramingHandles(new ShotFramingGizmoGeometry(
            new PointF(0f, 0f),
            new PointF(100f, 0f),
            new PointF(100f, 50f),
            new PointF(0f, 50f),
            new PointF(50f, -40f),
            new PointF(50f, 25f),
            new PointF(50f, 0f))).ToArray();
        AssertTimeline(
            handles.Length == 9
            && handles.Count(handle => handle.Kind == ShotFramingHandleKind.Rotate) == 1
            && handles.Any(handle => handle.Kind == ShotFramingHandleKind.TopLeft)
            && handles.Any(handle => handle.Kind == ShotFramingHandleKind.Bottom),
            "The shot framing gizmo did not expose eight resize handles plus one rotation handle.");

        var inset = StageControl.InsetPolygon(
            [new PointF(0f, 0f), new PointF(100f, 0f), new PointF(100f, 50f), new PointF(0f, 50f)],
            new PointF(50f, 25f),
            10f);
        AssertTimeline(
            inset[0].X > 0f && inset[0].Y > 0f
            && inset[2].X < 100f && inset[2].Y < 50f,
            "The shot framing border band did not shrink towards the frame centre.");

        AssertTimeline(
            StageControl.TryCreateQuadTransform(
                [new PointF(0f, 0f), new PointF(10f, 0f), new PointF(0f, 10f)],
                [new PointF(0f, 0f), new PointF(20f, 0f), new PointF(0f, 20f)],
                out var quad)
            && !StageControl.TryCreateQuadTransform(
                [new PointF(0f, 0f), new PointF(0f, 0f), new PointF(0f, 0f)],
                [new PointF(0f, 0f), new PointF(20f, 0f), new PointF(0f, 20f)],
                out _),
            "The shot preview quad transform did not validate its source points.");
        var projected = new[] { new PointF(10f, 10f) };
        quad.TransformPoints(projected);
        AssertTimeline(
            ShotNear(projected[0].X, 20f) && ShotNear(projected[0].Y, 20f),
            "The shot preview quad transform did not map the framed viewport onto the preview surface.");

        var previewProject = VectorProject.CreateEmpty();
        using var stage = new StageControl(previewProject.DrawingObjects[0].Scene);
        stage.SetShotFramingPresentation(simpleStyle: false, rotationHandles: true);
        stage.SetBounds(0, 0, 320, 180);
        stage.SetShotFramingGizmo(perspective3D, "Perspective camera");
        var expectedCameraOrigin = StageControl.ResolveShotCameraWireframeWorld(
            perspective3D,
            previewProject.DrawingObjects[0].Scene.StageWidth,
            previewProject.DrawingObjects[0].Scene.StageHeight).CameraPoint;
        AssertTimeline(
            stage.TryGetShotCameraWireframeGeometry(out var perspectiveScreenWireframe)
            && perspectiveScreenWireframe.IsPerspective
            && perspectiveScreenWireframe.Segments.Any(segment =>
                segment.Kind == ShotCameraWireframeSegmentKind.Frustum)
            && perspectiveScreenWireframe.Segments.Any(segment =>
                segment.Kind == ShotCameraWireframeSegmentKind.RotationRingZ)
            && perspectiveScreenWireframe.Handles.Any(handle =>
                handle.Kind == ShotFramingHandleKind.CameraBody)
            && perspectiveScreenWireframe.Handles.Any(handle =>
                handle.Kind == ShotFramingHandleKind.CameraLens),
            "The 2D Stage did not render the perspective camera frustum and rotation wireframe.");
        var cameraBodyHandlePoint = PointF.Empty;
        var cameraLensPoint = PointF.Empty;
        var cameraPositionXPoint = PointF.Empty;
        AssertTimeline(
            stage.TryGetShotCameraWireframeInteractionOrigin(out var interactionOrigin)
            && ShotNear(interactionOrigin.X, expectedCameraOrigin.X)
            && ShotNear(interactionOrigin.Y, expectedCameraOrigin.Y)
            && ShotNear(interactionOrigin.Z, expectedCameraOrigin.Z)
            && stage.TryGetShotCameraWireframeHandlePoint(
                ShotFramingHandleKind.CameraBody,
                out cameraBodyHandlePoint)
            && ShotNear(
                cameraBodyHandlePoint.X,
                stage.WorldToScreen(expectedCameraOrigin.X, expectedCameraOrigin.Y).X)
            && ShotNear(
                cameraBodyHandlePoint.Y,
                stage.WorldToScreen(expectedCameraOrigin.X, expectedCameraOrigin.Y).Y),
            "The camera handle origin did not match the visible wireframe body anchor.");
        var perspectiveHandlePoints = perspectiveScreenWireframe.Handles
            .Select(handle => handle.Point)
            .ToArray();
        var minimumHandleSpacing = StageControl.ShotCameraHandleMinimumSpacingPixels
            * stage.SpatialGizmoDpiScale;
        var handlesAreSeparated = Enumerable.Range(0, perspectiveHandlePoints.Length)
            .All(index => Enumerable.Range(index + 1, perspectiveHandlePoints.Length - index - 1)
                .All(next => ShotPointDistance(perspectiveHandlePoints[index], perspectiveHandlePoints[next])
                    >= minimumHandleSpacing - 0.01f));
        AssertTimeline(
            handlesAreSeparated,
            "Camera handles overlapped in the 2D Stage and made hit priority ambiguous: "
            + string.Join(
                "; ",
                perspectiveScreenWireframe.Handles.SelectMany(
                    (handle, index) => perspectiveScreenWireframe.Handles
                        .Skip(index + 1)
                        .Where(other => ShotPointDistance(handle.Point, other.Point)
                            < minimumHandleSpacing - 0.01f)
                        .Select(other =>
                            $"{handle.Kind}{Point.Round(handle.Point)} vs "
                            + $"{other.Kind}{Point.Round(other.Point)}"))));
        AssertTimeline(
            stage.TryGetShotCameraWireframeHandlePoint(
                    ShotFramingHandleKind.CameraBody,
                    out var cameraBodyPoint)
            && stage.HitTestShotFramingGizmo(Point.Round(cameraBodyPoint)).Kind
                == ShotFramingHandleKind.CameraBody
            && stage.TryGetShotCameraWireframeHandlePoint(
                ShotFramingHandleKind.CameraLens,
                out cameraLensPoint)
            && stage.HitTestShotFramingGizmo(Point.Round(cameraLensPoint)).Kind
                == ShotFramingHandleKind.CameraLens
            && stage.TryGetShotCameraWireframeHandlePoint(
                ShotFramingHandleKind.CameraPositionX,
                out cameraPositionXPoint)
            && stage.HitTestShotFramingGizmo(Point.Round(cameraPositionXPoint)).Kind
                == ShotFramingHandleKind.CameraPositionX,
            "The 2D camera body, lens, or position handle did not round-trip through hit testing.");
        var cameraPositionXShaftMidpoint = new PointF(
            (cameraBodyPoint.X + cameraPositionXPoint.X) * 0.5f,
            (cameraBodyPoint.Y + cameraPositionXPoint.Y) * 0.5f);
        AssertTimeline(
            stage.HitTestShotFramingGizmo(Point.Round(cameraPositionXShaftMidpoint)).Kind
                == ShotFramingHandleKind.CameraPositionX,
            "The visible camera position shaft was not interactive between its origin and arrow tip.");
        var bodyFaceCenter = new PointF(
            perspectiveScreenWireframe.BodyFrontCorners.Average(point => point.X),
            perspectiveScreenWireframe.BodyFrontCorners.Average(point => point.Y));
        AssertTimeline(
            perspectiveScreenWireframe.BodyFrontCorners.Length == 4
            && stage.HitTestShotFramingGizmo(Point.Round(bodyFaceCenter)).Kind
                == ShotFramingHandleKind.CameraBody,
            "The camera body face was not interactive away from its outline.");
        // Explicit grips now win over crossing rings. Probe a clear piece of the ring rather than
        // the first segment, which can sit inside an axis grip's hit radius.
        var rotationRingSegment = perspectiveScreenWireframe.Segments
            .Where(segment => segment.Kind == ShotCameraWireframeSegmentKind.RotationRingZ)
            .OrderByDescending(segment => perspectiveScreenWireframe.Handles.Min(handle =>
                ShotPointDistance(handle.Point, new PointF(
                    (segment.Start.X + segment.End.X) * 0.5f,
                    (segment.Start.Y + segment.End.Y) * 0.5f))))
            .FirstOrDefault();
        var rotationRingMidpoint = new PointF(
            (rotationRingSegment.Start.X + rotationRingSegment.End.X) * 0.5f,
            (rotationRingSegment.Start.Y + rotationRingSegment.End.Y) * 0.5f);
        AssertTimeline(
            rotationRingSegment.Kind == ShotCameraWireframeSegmentKind.RotationRingZ
            && stage.HitTestShotFramingGizmo(Point.Round(rotationRingMidpoint)).Kind
                == ShotFramingHandleKind.CameraRotateZ,
            "The camera rotation ring was not interactive between its marker points.");
        AssertTimeline(
            StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraPositionX)
                == StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraRotateX)
            && StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraPositionY)
                == StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraRotateY)
            && StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraPositionZ)
                == StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraRotateZ)
            && StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraPositionX)
                != StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraPositionY),
            "Camera move and rotation handles did not preserve a consistent X/Y/Z color identity.");
        var collapsedAxisSettings = perspective3D with { RotationX = 90f, RotationY = 0f };
        stage.SetShotFramingGizmo(collapsedAxisSettings, "Collapsed axis camera");
        AssertTimeline(
            stage.TryGetShotCameraWireframeGeometry(out var collapsedWireframe)
            && collapsedWireframe.Handles.Count(handle =>
                handle.Kind is ShotFramingHandleKind.CameraBody
                    or ShotFramingHandleKind.CameraPositionX
                    or ShotFramingHandleKind.CameraPositionY
                    or ShotFramingHandleKind.CameraLens) == 4
            && collapsedWireframe.Handles
                .Where(handle => handle.Kind != ShotFramingHandleKind.CameraBody)
                .All(handle => stage.HitTestShotFramingGizmo(Point.Round(handle.Point)).Kind == handle.Kind),
            "A camera axis that collapsed in the 2D projection did not receive a stable visible handle.");
        AssertTimeline(
            collapsedWireframe.Handles
                .Where(handle => handle.Kind != ShotFramingHandleKind.CameraBody)
                .All(handle => float.IsFinite(handle.Anchor.X)
                    && float.IsFinite(handle.Anchor.Y)
                    && float.IsFinite(handle.Point.X)
                    && float.IsFinite(handle.Point.Y)),
            "A stabilized camera handle lost its finite projected anchor.");
        stage.SetShotFramingGizmo(orthographic3D, "Orthographic camera");
        AssertTimeline(
            stage.TryGetShotCameraWireframeGeometry(out var orthographicScreenWireframe)
            && !orthographicScreenWireframe.IsPerspective
            && orthographicScreenWireframe.Segments.Any(segment =>
                segment.Kind == ShotCameraWireframeSegmentKind.OrthographicGuide)
            && orthographicScreenWireframe.Handles.Any(handle =>
                handle.Kind == ShotFramingHandleKind.CameraPositionX)
            && orthographicScreenWireframe.Handles.Any(handle =>
                handle.Kind == ShotFramingHandleKind.CameraLens),
            "The 2D Stage did not render the orthographic camera guide wireframe.");
        var captured = stage.TryCaptureShotPreview(
            new SceneShotSettings(0f, 0f, 1f, 0f),
            new Size(160, 90),
            out var shotPreview);
        AssertTimeline(
            captured && shotPreview is { Width: 160, Height: 90 },
            "Rendering the shot preview did not produce a bitmap of the requested size.");
        shotPreview?.Dispose();
        AssertTimeline(stage.TryCaptureShotPreview(
            SceneShotSettings.Default with { AspectRatio = SceneShotAspectRatio.Portrait9To16 },
            new Size(160, 90), out var portraitPreview)
            && portraitPreview is { Width: 51, Height: 90 },
            "Portrait shot preview was stretched to the monitor dimensions.");
        portraitPreview?.Dispose();
        RunShotPreviewSourceCacheRegression(stage);

        using var preview = new Bitmap(24, 14);
        using var overlay = new ShotPreviewOverlay();
        AssertTimeline(!overlay.HasPreview, "The shot overlay presented a preview without one.");
        overlay.SetPreview(preview, "Shot preview");
        AssertTimeline(
            overlay.HasPreview && overlay.PreviewPixelSize.Width > 0 && overlay.PreviewPixelSize.Height > 0,
            "The shot overlay did not present the rendered shot preview.");
        // The monitor lives on the Stage, so the right director inspector must not reserve a
        // preview region; camera properties are the only inspector content.
        AssertTimeline(
            !ShotDirectorPanelPresentsPreview(),
            "The director inspector still reserves a preview region.");
        overlay.SetPreview(null);
        AssertTimeline(!overlay.HasPreview, "Clearing the shot preview did not remove it from the overlay.");

        // A busy playback queue may deliver another capture before a deferred WM_PAINT.
        // Submit consecutive frames without pumping messages between them.
        // An entirely off-screen PictureBox can receive WM_PAINT with an empty
        // visible region. Give Update a real surface for all three samples.
        using (var monitorHost = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.CenterScreen })
        {
            monitorHost.Controls.Add(overlay);
            overlay.Visible = true;
            monitorHost.Show();
            var picture = overlay.Controls.OfType<PictureBox>().Single();
            Image? presented = null;
            picture.Paint += (_, _) => presented = picture.Image;
            for (var index = 0; index < 3; index++)
            {
                var sample = new Bitmap(24, 14);
                overlay.SetPreview(sample, "Playback", presentNow: true);
                AssertTimeline(ReferenceEquals(presented, sample),
                    "The compact camera monitor replaced a playback sample before painting it.");
            }
        }

        // The optical handle is a screen-space drag, and its axis must track the handle that is
        // actually drawn. A frozen press-time axis makes the yellow lens diamond run away from the
        // pointer as soon as the camera itself moves during the same drag.
        RunShotCameraLensHandleFollowRegression();

        // The camera handles are direct manipulation: the grabbed handle has to end up under the
        // pointer. This drives real MainForm pointer events, so it covers the projection and drag
        // mapping together rather than the pure geometry alone.
        RunAllShotFramesDisplayRegression();
        RunShotCameraHandleTrackingRegression();

        Console.WriteLine("shot_framing_gizmo_regression=ok");
    }

    private static void RunShotPreviewSourceCacheRegression(StageControl stage)
    {
        var settings = SceneShotSettings.Default;
        var size = new Size(160, 90);
        Bitmap Capture(SceneShotSettings camera)
        {
            AssertTimeline(stage.TryCaptureShotPreview(camera, size, out var image) && image is not null,
                "The shot preview source-cache fixture could not capture its camera.");
            return image!;
        }

        using var initial = Capture(settings);
        var builds = stage.ShotPreviewSourceBuildCount;
        using var repeated = Capture(settings);
        using var reframed = Capture(settings with { X = 240, RotationDegrees = 12 });
        AssertTimeline(stage.ShotPreviewSourceBuildCount == builds,
            "Repeated captures and camera-only edits re-rendered the unchanged composition.");

        stage.Scene.AddObject(0, PointF.Empty, new SizeF(2000, 1000), 0, 0,
            Color.Coral, Color.Transparent, 0, ShapeKind.Rectangle);
        using var edited = Capture(settings);
        AssertTimeline(stage.ShotPreviewSourceBuildCount == builds + 1,
            "Editing scene geometry reused a stale shot preview source.");
        stage.ReleaseShotPreviewResources();
        using var cold = Capture(settings);
        for (var y = 0; y < edited.Height; y++)
        for (var x = 0; x < edited.Width; x++)
            AssertTimeline(edited.GetPixel(x, y) == cold.GetPixel(x, y),
                "The cached shot preview differed from a fresh full-resolution capture.");

        builds = stage.ShotPreviewSourceBuildCount;
        stage.RestoreViewState(stage.CaptureViewState() with { CameraX = stage.CameraX + 100 });
        using var navigated = Capture(settings);
        AssertTimeline(stage.ShotPreviewSourceBuildCount == builds + 1,
            "Navigating the Stage reused a stale shot preview source.");
        stage.SetBounds(0, 0, 360, 200);
        using var resized = Capture(settings);
        AssertTimeline(stage.ShotPreviewSourceBuildCount == builds + 2,
            "Resizing the Stage reused a shot preview source of the old size.");

        var planar = settings with { Kind = SceneShotCameraKind.TwoD };
        AssertTimeline(stage.UsesPlanarShotCapture(planar), "The preview fixture did not use planar shot capture.");
        var planarSource = stage.CreateShotPreviewSourceState(usesPlanarCamera: true);
        var spatialSource = stage.CreateShotPreviewSourceState();
        stage.Pan(20, -10);
        stage.ZoomAt(new Point(100, 80), 1.1f);
        AssertTimeline(stage.CreateShotPreviewSourceState(usesPlanarCamera: true) == planarSource
            && stage.CreateShotPreviewSourceState() != spatialSource,
            "Editor navigation changed the planar shot preview key or reused the old spatial crop.");
        stage.Invalidate();
        AssertTimeline(stage.CreateShotPreviewSourceState(usesPlanarCamera: true) != planarSource,
            "A content invalidation after navigation reused the old planar shot preview key.");
        Console.WriteLine("shot_preview_source_cache_regression=ok");
    }

    /// <summary>
    /// Screen direction a one-dimensional handle slid along during a drag, derived from where it
    /// started, where it landed, and the body it is anchored to.
    /// </summary>
    /// <summary>
    /// Axis a dragged handle is expected to slide along, taken from the control as it is drawn: the
    /// handle's own direction away from the camera body. Deriving it from the observed travel would be
    /// circular, and it degenerates exactly when the handle fails to move, which is the failure being
    /// tested for.
    /// </summary>
    private static Vector2 NormalizeHandleAxis(PointF handlePoint, PointF bodyPoint)
    {
        var radial = new Vector2(handlePoint.X - bodyPoint.X, handlePoint.Y - bodyPoint.Y);
        return radial.LengthSquared() > 0.0001f ? Vector2.Normalize(radial) : Vector2.UnitX;
    }
    private static void RunShotWorkspacePreviewRegression()
    {
        var project = VectorProject.CreateEmpty();
        var scene = project.DrawingObjects[0].Scene;
        scene.AddObject(0, PointF.Empty, new SizeF(600, 600), 0, 0, Color.Red, 1, ShapeKind.Rectangle);
        using var stage = new StageControl(scene) { ClientSize = new Size(720, 480) };
        stage.SetVisibleWorldWidth(10000);
        var settings = SceneShotSettings.Default with
        {
            Kind = SceneShotCameraKind.TwoD,
            AspectRatio = SceneShotAspectRatio.Landscape16To9,
            Projection = CameraProjection.Orthographic,
            OrthographicSize = 4000
        };
        stage.SetShotFramingGizmo(settings, "Preview camera");
        stage.WorldGridOpacity = 0;
        using var editing = new Bitmap(stage.Width, stage.Height);
        using (var graphics = Graphics.FromImage(editing))
            RequireMethod(typeof(StageControl), "DrawGdiFrame").Invoke(stage, [graphics]);
        stage.SetReference3DPlaybackActive(true);
        using (var observing = new Bitmap(stage.Width, stage.Height))
        {
            using (var graphics = Graphics.FromImage(observing))
                RequireMethod(typeof(StageControl), "DrawGdiFrame").Invoke(stage, [graphics]);
            var hasOutline = stage.TryGetShotFramingGizmoGeometry(out var outline);
            var frameSample = new PointF((outline.TopLeft.X + outline.TopRight.X) * 0.5f, outline.TopLeft.Y);
            var expectedFramePixel = SampleBitmap(editing, frameSample);
            AssertTimeline(hasOutline
                && expectedFramePixel.ToArgb() != stage.BackColor.ToArgb()
                && Enumerable.Range(-3, 7).All(offset =>
                    SampleBitmap(observing, new PointF(frameSample.X + offset, frameSample.Y))
                        == SampleBitmap(editing, new PointF(frameSample.X + offset, frameSample.Y))),
                "Playback skipped painting the antialiased camera frame in Observe mode.");
        }
        var originalView = stage.CaptureViewState();
        stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.LockCamera);
        AssertTimeline(stage.TryGetShotWorkspaceFrame(out var locked), "Lock camera did not resolve a frame.");
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        using (var surface = new Bitmap(stage.Width, stage.Height))
        using (var graphics = Graphics.FromImage(surface))
        {
            AssertTimeline(!renderer.TryRenderReference3DPlaybackGdi(stage, graphics, out _)
                && renderer.LastReference3DPlaybackGdiStatus == "shot_workspace_preview",
                "Fast playback bypassed the locked-camera presentation.");
        }
        var animated = settings with { X = 900, Y = 600, RotationDegrees = 30, OrthographicSize = 5000 };
        stage.SetShotFramingGizmo(animated, "Preview camera");
        AssertTimeline(stage.TryGetShotWorkspaceFrame(out var afterMove)
            && locked.Zip(afterMove).All(pair => Math.Abs(pair.First.X - pair.Second.X) < 0.01f
                && Math.Abs(pair.First.Y - pair.Second.Y) < 0.01f),
            "The locked camera frame moved with the animated camera.");

        stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.CameraView);
        AssertTimeline(stage.TryGetShotWorkspaceFrame(out var fitted)
            && Math.Abs((fitted[1].X - fitted[0].X) / (fitted[3].Y - fitted[0].Y) - 16f / 9f) < 0.001f
            && fitted.All(point => point.X >= 0 && point.Y >= 0 && point.X <= stage.Width && point.Y <= stage.Height),
            "Camera view did not fit the requested aspect ratio.");
        using var before = new Bitmap(stage.Width, stage.Height);
        using var after = new Bitmap(stage.Width, stage.Height);
        var drawFrame = RequireMethod(typeof(StageControl), "DrawGdiFrame");
        stage.SetShotFramingGizmo(settings, "Preview camera");
        using (var graphics = Graphics.FromImage(before)) drawFrame.Invoke(stage, [graphics]);
        stage.SetShotFramingGizmo(settings with { X = 900 }, "Preview camera");
        using (var graphics = Graphics.FromImage(after)) drawFrame.Invoke(stage, [graphics]);
        AssertTimeline(before.GetPixel(stage.Width / 2, stage.Height / 2).R > 200
            && before.GetPixel(stage.Width / 2, stage.Height / 2).G < 40
            && after.GetPixel(stage.Width / 2, stage.Height / 2).R < 100,
            "The camera-relative scene pixels did not move during camera preview.");
        AssertTimeline(stage.CaptureViewState() == originalView && scene.X[0] == 0 && scene.Y[0] == 0,
            "Camera preview changed the saved editor view or authored geometry.");

        scene.AddObject(0, new PointF(100000, 0), new SizeF(600, 600), 0, 0, Color.Red, 1, ShapeKind.Rectangle);
        AssertTimeline(stage.TryCaptureShotPreview(settings with { X = 100000 }, new Size(320, 180), out var distant),
            "The camera monitor could not render outside the editor viewport.");
        using (distant)
        {
            AssertTimeline(distant is not null && distant.GetPixel(distant.Width / 2, distant.Height / 2).R > 200
                && distant.GetPixel(distant.Width / 2, distant.Height / 2).G < 40,
                "The camera monitor cropped content outside the editor viewport.");
        }
        stage.SetSceneCompositionResult(new SceneCompositionResult(
            Enumerable.Repeat(new SceneCompositionObjectOwner("Preview instance", "Preview symbol"), scene.ObjectCount).ToArray()));
        stage.SetShotFramingGizmo(settings, "Preview camera");
        using (var graphics = Graphics.FromImage(before)) drawFrame.Invoke(stage, [graphics]);
        AssertTimeline(stage.TryCaptureShotPreview(settings with { X = 100000 }, new Size(320, 180), out var spatialMonitor),
            "The spatial Front view could not capture the camera monitor.");
        using (spatialMonitor)
        {
            AssertTimeline(spatialMonitor is not null && spatialMonitor.GetPixel(spatialMonitor.Width / 2, spatialMonitor.Height / 2).R > 200
                && spatialMonitor.GetPixel(spatialMonitor.Width / 2, spatialMonitor.Height / 2).G < 40,
                "The camera monitor reused projected geometry from another view.");
        }
        using (var graphics = Graphics.FromImage(after)) drawFrame.Invoke(stage, [graphics]);
        AssertTimeline(before.GetPixel(stage.Width / 2, stage.Height / 2).ToArgb()
            == after.GetPixel(stage.Width / 2, stage.Height / 2).ToArgb(),
            "The monitor changed the Stage projection after capture.");
        stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.ObserveCamera);
        AssertTimeline(!stage.ShotWorkspacePreviewActive && stage.CaptureViewState() == originalView,
            "Leaving camera preview did not restore the original editor view.");
        stage.SetShotFramingGizmo(SceneShotSettings.Default, "3D camera");
        stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.CameraView);
        AssertTimeline(!stage.ShotWorkspacePreviewActive, "A nonplanar camera entered a planar preview mode.");
        Console.WriteLine("shot_workspace_preview=ok,modes=observe_lock_fit,geometry_unchanged=true");
    }

    /// <summary>
    /// Drives a real camera-handle drag through MainForm and asserts the grabbed handle lands under
    /// the pointer. The body and optical handles are free 2D moves, so they must track the cursor
    /// exactly; axis handles are one-dimensional, so only their own axis component is asserted.
    /// </summary>
    private static void RunAllShotFramesDisplayRegression()
    {
        using var form = new MainForm { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-30000,-30000), Size = new Size(1400,900) };
        ConfigureExperimental3DForRegression(form);
        form.Show();
        var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
        var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        var selected = RequireField(typeof(MainForm), "_activeShotId");
        var update = RequireMethod(typeof(MainForm), "UpdateShotFramingGizmo");
        var scene = project.Scenes[0];
        var a = scene.AddShot("Visible A", 12, "");
        var b = scene.AddShot("Visible B", 12, "");
        scene.UpdateShotAtFrame(b.Id, 0, SceneShotSettings.Default with { X = 2000 });
        tabs.SelectedView = WorkspaceView.ShotDirector;
        selected.SetValue(form, a.Id);
        update.Invoke(form, null);
        AssertTimeline(stage.ShotFrameCollectionVisible && stage.ShotFrameDisplays.Count == scene.Shots.Count
            && stage.ShotFrameDisplays.Count(f => f.Selected) == 1
            && stage.ShotFrameDisplays.Last().Id == a.Id, "Director did not retain all camera frames or highlight selection last.");
        foreach (var display in stage.ShotFrameDisplays)
        {
            AssertTimeline(stage.TryGetShotCameraWireframeGeometry(display.Settings, out var wire, handlesVisible: false)
                && wire.Handles.Length == 0 && wire.Segments.All(s => s.Kind < ShotCameraWireframeSegmentKind.RotationRingX),
                "Display-only camera frames retained manipulation handles or rings.");
            if (display.Selected && stage.TryGetShotDisplayFrame(display, out var geometry))
                AssertTimeline(stage.HitTestShotFramingGizmo(Point.Round(geometry.TopLeft)).IsValid,
                    "Selected camera frame handles were not interactive.");
        }
        AssertTimeline(stage.TryGetShotCameraWireframeGeometry(out var selectedWire) && selectedWire.Handles.Length > 0,
            "Selected camera did not expose manipulation handles.");
        stage.SetShotFramingGizmo(stage.ShotFramingGizmoSettings with { X = 100 }, "Drag preview");
        AssertTimeline(stage.ShotFrameDisplays.Count == scene.Shots.Count && stage.ShotFrameCollectionVisible,
            "Dragging the selected camera hid the other camera frames.");
        selected.SetValue(form, b.Id);
        update.Invoke(form,null);
        AssertTimeline(stage.ShotFrameDisplays.Last().Id == b.Id && stage.ShotFrameDisplays.Last().Selected,
            "Camera selection did not move the frame highlight.");
        selected.SetValue(form, "");
        RequireField(typeof(MainForm), "_playing").SetValue(form, true);
        RequireField(typeof(MainForm), "_frame").SetValue(form, 100);
        update.Invoke(form,null);
        AssertTimeline(stage.ShotFramingGizmoVisible && stage.ShotFrameDisplays.Count == scene.Shots.Count
            && stage.ShotFrameDisplays.All(f => !f.Selected), "Playback or no selection hid camera frames.");
        RequireField(typeof(MainForm), "_playing").SetValue(form, false);
        tabs.SelectedView = WorkspaceView.SceneEditor;
        update.Invoke(form,null);
        AssertTimeline(stage.ShotFrameDisplays.Count == scene.Shots.Count,
            "The integrated scene workspace lost camera frames while the camera timeline page remained active.");
        tabs.SelectedView = WorkspaceView.BasicDrawing;
        update.Invoke(form,null);
        AssertTimeline(!stage.ShotFramingGizmoVisible && stage.ShotFrameDisplays.Count == 0,
            "Camera frames leaked out of the director workspace.");
        RunShotProjectionCacheRegression(stage);
        Console.WriteLine("shot_all_frames_display_selected_handles=ok");
    }

    private static void RunShotProjectionCacheRegression(StageControl stage)
    {
        var cache = (System.Collections.IDictionary)RequireField(typeof(StageControl), "_shotWireframeCache").GetValue(stage)!;
        var outlines = (System.Collections.IDictionary)RequireField(typeof(StageControl), "_shotOutlineCache").GetValue(stage)!;
        var settings = Enumerable.Range(0, 24).Select(i => SceneShotSettings.Default with { X = i * 250, Y = i * 100 }).ToArray();
        var originalView = stage.ReferenceDimension;
        var dimension = typeof(StageControl).GetProperty(nameof(StageControl.ReferenceDimension))!;
        dimension.SetValue(stage, SceneDimension.ThreeD);
        void Frame(bool cold)
        {
            if (cold) { cache.Clear(); outlines.Clear(); }
            for (int i = 0; i < settings.Length; i++)
            {
                stage.TryGetShotCameraWireframeGeometry(settings[i], out _, i == 0);
                stage.TryResolveShotFramingGeometry(settings[i], out _);
            }
        }
        Frame(true);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 30; i++) Frame(true);
        double coldMs = watch.Elapsed.TotalMilliseconds / 30;
        long builds = stage.ShotWireframeBuildCount;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        watch.Restart();
        for (int i = 0; i < 120; i++) Frame(false);
        double warmMs = watch.Elapsed.TotalMilliseconds / 120;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        AssertTimeline(stage.ShotWireframeBuildCount == builds, "Stable 3D camera overlays rebuilt projected geometry.");
        stage.TryGetShotCameraWireframeGeometry(settings[0], out var before);
        var yaw = RequireField(typeof(StageControl), "_referenceYaw");
        float initialYaw = (float)yaw.GetValue(stage)!;
        yaw.SetValue(stage, initialYaw + 0.25f);
        stage.TryGetShotCameraWireframeGeometry(settings[0], out var moved);
        AssertTimeline(stage.ShotWireframeBuildCount == builds + 1 && !before.Segments.SequenceEqual(moved.Segments),
            "Orbiting reused stale camera overlay geometry.");
        cache.Clear();
        stage.TryGetShotCameraWireframeGeometry(settings[0], out var fresh);
        AssertTimeline(moved.Segments.SequenceEqual(fresh.Segments) && moved.Handles.SequenceEqual(fresh.Handles),
            "Cached projection differs from a fresh build.");
        builds = stage.ShotWireframeBuildCount;
        stage.TryGetShotCameraWireframeGeometry(settings[0] with { FocalLength = 90 }, out _);
        AssertTimeline(stage.ShotWireframeBuildCount == builds + 1, "Lens editing failed to invalidate camera geometry.");
        builds = stage.ShotWireframeBuildCount;
        var originalDock = stage.Dock;
        var originalBounds = stage.Bounds;
        stage.Dock = DockStyle.None;
        stage.Width = originalBounds.Width + 1;
        stage.TryGetShotCameraWireframeGeometry(settings[0], out _);
        AssertTimeline(stage.Width != originalBounds.Width && stage.ShotWireframeBuildCount > builds, "Resizing retained stale camera geometry.");
        stage.Bounds = originalBounds;
        stage.Dock = originalDock;
        yaw.SetValue(stage, initialYaw);
        dimension.SetValue(stage, originalView);
        Console.WriteLine($"shot_projection_cache_24_cameras_cold_ms={coldMs:F3},warm_ms={warmMs:F3},warm_allocated_bytes={bytes},invalidation=ok");
    }

    private static void RunShotCameraHandleTrackingRegression()
    {
        var workspaceTabsField = RequireField(typeof(MainForm), "_workspaceTabs");
        var projectField = RequireField(typeof(MainForm), "_project");
        var stageField = RequireField(typeof(MainForm), "_stage");
        var timelineField = RequireField(typeof(MainForm), "_timeline");
        var mouseDown = RequireMethod(typeof(MainForm), "StageMouseDown");
        var mouseMove = RequireMethod(typeof(MainForm), "StageMouseMove");
        var mouseUp = RequireMethod(typeof(MainForm), "StageMouseUp");

        using var form = new MainForm
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-30_000, -30_000),
            Size = new Size(1400, 900)
        };
        ConfigureExperimental3DForRegression(form, simpleCameraStyle: false);
        var workspaceTabs = (WorkspaceTabs)workspaceTabsField.GetValue(form)!;
        var project = (VectorProject)projectField.GetValue(form)!;
        var stage = (StageControl)stageField.GetValue(form)!;
        var timeline = (TimelineStrip)timelineField.GetValue(form)!;

        form.Show();
        Application.DoEvents();
        workspaceTabs.SelectedView = WorkspaceView.ShotDirector;
        Application.DoEvents();

        var scene = project.Scenes[0];
        var shot = scene.AddShot("Tracking camera", 24, "tracking");
        scene.UpdateShotAtFrame(shot.Id, 0, SceneShotSettings.Default);
        timeline.SelectSingleLayerTarget(shot.Id);
        Application.DoEvents();
        AssertTimeline(stage.ShotFramingGizmoVisible, "Tracking regression could not show the gizmo.");
        AssertTimeline(
            stage.RendersReferenceProjection,
            "The shot director is expected to render with the reference projection.");

        // The optical slider is a screen-space control, so it must slide along its own axis as the lens
        // changes and stay clear of the body on every view. The old world-space diamond could collapse
        // onto the body and was then impossible to grab.
        var lensNear = PointF.Empty;
        var lensFar = PointF.Empty;
        var bodyPoint = PointF.Empty;
        foreach (var (focal, capture) in new (float, Action<PointF>)[]
                 {
                     (20f, p => lensNear = p),
                     (140f, p => lensFar = p)
                 })
        {
            stage.SetShotFramingGizmo(SceneShotSettings.Default with { FocalLength = focal }, "tracking");
            AssertTimeline(
                stage.TryGetShotCameraWireframeHandlePoint(ShotFramingHandleKind.CameraLens, out var lens),
                "The optical handle is missing.");
            AssertTimeline(
                stage.TryGetShotCameraWireframeHandlePoint(ShotFramingHandleKind.CameraBody, out bodyPoint),
                "The camera body handle is missing.");
            var lensClearance = MathF.Sqrt(
                (lens.X - bodyPoint.X) * (lens.X - bodyPoint.X)
                + (lens.Y - bodyPoint.Y) * (lens.Y - bodyPoint.Y));
            AssertTimeline(
                lensClearance >= StageControl.ShotCameraHandleMinimumOffsetPixels - 0.5f,
                $"The optical slider collapsed onto the body at focal {focal} "
                + $"(body={bodyPoint} lens={lens} clearance={lensClearance:0.##}).");
            capture(lens);
        }

        var lensTravel = MathF.Sqrt(
            (lensFar.X - lensNear.X) * (lensFar.X - lensNear.X)
            + (lensFar.Y - lensNear.Y) * (lensFar.Y - lensNear.Y));
        // Focal 20mm to 140mm is most of the usable range, so the knob must cross a large part of its
        // travel. A world-space stand-off that barely reacted to the lens would fail this.
        AssertTimeline(
            lensTravel > 30f,
            $"The optical slider barely moved across the lens range ({lensNear} -> {lensFar}).");

        // The slider is logarithmic, so dragging it to a position must reproduce that position's lens
        // and redraw the handle under the cursor. This is the property that makes it准确快速.
        foreach (var fraction in new[] { 0.15f, 0.5f, 0.85f })
        {
            var probe = SceneShotSettings.Default with { FocalLength = 50f };
            var expected = StageControl.ResolveShotCameraLensFromSliderFraction(probe, fraction);
            var resolved = StageControl.ResolveShotCameraLensFromSliderFraction(
                probe with { FocalLength = expected },
                fraction);
            AssertTimeline(
                Math.Abs(resolved - expected) < 0.01f,
                $"The lens slider is not idempotent at {fraction}: {expected} -> {resolved}.");
        }

        var lowFraction = StageControl.ResolveShotCameraLensFromSliderFraction(
            SceneShotSettings.Default,
            0.2f);
        var highFraction = StageControl.ResolveShotCameraLensFromSliderFraction(
            SceneShotSettings.Default,
            0.8f);
        AssertTimeline(
            lowFraction < highFraction,
            $"The lens slider is not monotonic ({lowFraction} !< {highFraction}).");

        // The rotation ring marker must sweep with the camera's angle instead of staying pinned. The
        // form re-pushes the active shot's framing whenever it pumps messages, so the gizmo settings
        // are applied and read without an intervening message loop.
        stage.SetShotFramingGizmo(SceneShotSettings.Default with { RotationDegrees = 0f }, "tracking");
        AssertTimeline(
            stage.TryGetShotCameraWireframeHandlePoint(ShotFramingHandleKind.CameraRotateZ, out var ringZero),
            "The rotation handle is missing.");
        stage.SetShotFramingGizmo(SceneShotSettings.Default with { RotationDegrees = 90f }, "tracking");
        AssertTimeline(
            stage.TryGetShotCameraWireframeHandlePoint(ShotFramingHandleKind.CameraRotateZ, out var ringNinety),
            "The rotation handle is missing.");
        AssertTimeline(
            Math.Abs(ringNinety.Y - ringZero.Y) > 8f || Math.Abs(ringNinety.X - ringZero.X) > 8f,
            $"The rotation handle did not follow the camera rotation ({ringZero} -> {ringNinety}).");

        // The camera must stay anchored on screen while the reference zoom changes.
        scene.UpdateShotAtFrame(shot.Id, 0, SceneShotSettings.Default);
        stage.SetShotFramingGizmo(SceneShotSettings.Default, "tracking");
        Application.DoEvents();
        AssertTimeline(
            stage.TryGetShotCameraWireframeHandlePoint(ShotFramingHandleKind.CameraBody, out var beforeZoom),
            "The camera body handle is missing before zooming.");
        stage.ZoomReferenceCamera(1.6f);
        Application.DoEvents();
        AssertTimeline(
            stage.TryGetShotCameraWireframeHandlePoint(ShotFramingHandleKind.CameraBody, out var afterZoom),
            "The camera body handle is missing after zooming.");
        var anchorDrift = MathF.Sqrt(
            (afterZoom.X - beforeZoom.X) * (afterZoom.X - beforeZoom.X)
            + (afterZoom.Y - beforeZoom.Y) * (afterZoom.Y - beforeZoom.Y));
        AssertTimeline(
            anchorDrift < 2f,
            $"Zooming moved the camera centre by {anchorDrift:0.##} px; zoom must pivot on the camera centre.");
        stage.ZoomReferenceCamera(1f / 1.6f);
        Application.DoEvents();

        RunShotCameraLensZoomInteractionRegression(scene, shot);

        void DragAndMeasure(ShotFramingHandleKind kind, string label, bool expectAxisOnly, Vector2 axis)
        {
            scene.UpdateShotAtFrame(shot.Id, 0, SceneShotSettings.Default);
            stage.SetShotFramingGizmo(SceneShotSettings.Default, "tracking");
            Application.DoEvents();
            AssertTimeline(
                stage.TryGetShotCameraWireframeHandlePoint(kind, out var handlePoint),
                $"{label}: handle is missing.");
            AssertTimeline(
                stage.TryGetShotCameraWireframeHandlePoint(
                    ShotFramingHandleKind.CameraBody,
                    out var bodyPoint),
                $"{label}: camera body handle is missing.");

            var start = Point.Round(handlePoint);
            // Axis handles only travel along their own direction, so the drag is aimed along that
            // direction. Dragging diagonally would ask for travel the control cannot make and would
            // hide a genuine failure to follow the pointer.
            var slideAxis = axis.LengthSquared() > 0.0001f
                ? axis
                : NormalizeHandleAxis(handlePoint, bodyPoint);
            var travel = 70f;
            var target = new Point(
                (int)MathF.Round(start.X + slideAxis.X * travel),
                (int)MathF.Round(start.Y + slideAxis.Y * travel));
            // The handle the operator grabs must be the handle that answers the hit test. The camera
            // body, the rotation rings, and the optical slider overlap in a flattened projection, so
            // this also guards the priority that keeps each of them draggable.
            var hit = stage.HitTestShotFramingGizmo(start);
            AssertTimeline(
                hit.Kind == kind,
                $"{label}: clicking the drawn handle resolved to {hit.Kind} instead of {kind} "
                + $"(start={start}, simpleFraming={stage.SimpleShotFraming}, gizmoVisible={stage.ShotFramingGizmoVisible}, "
                + $"collection={stage.ShotFrameCollectionVisible}, selectedFrame={stage.HasSelectedShotFrame}, "
                + $"rotationHandles={stage.ShowShotRotationHandles}, body={bodyPoint}).");
            mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, start.X, start.Y, 0)]);
            mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, target.X, target.Y, 0)]);
            Application.DoEvents();
            AssertTimeline(
                stage.TryGetShotCameraWireframeHandlePoint(kind, out var landed),
                $"{label}: handle disappeared during the drag.");
            mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, target.X, target.Y, 0)]);
            Application.DoEvents();

            var offset = new Vector2(landed.X - target.X, landed.Y - target.Y);
            if (expectAxisOnly)
            {
                // Axis handles only consume travel along their own axis; the cross-axis part is
                // intentionally ignored, so only the along-axis error has to be small.
                var along = Vector2.Dot(offset, slideAxis);
                AssertTimeline(
                    Math.Abs(along) < 2f,
                    $"{label}: handle lags {along:0.##} px behind the pointer along its axis "
                    + $"(start={start} target={target} landed={Point.Round(landed)} axis={slideAxis}).");
                return;
            }

            AssertTimeline(
                offset.Length() < 2f,
                $"{label}: handle missed the pointer by {offset.Length():0.##} px "
                + $"(start={start} target={target} landed={Point.Round(landed)}).");
        }

        // The body and the optical slider are direct-manipulation controls and must land under the
        // pointer: the body is a free 2D move, and the slider is a screen-space control that follows
        // the cursor along its own axis exactly. The axis handles slide along one world axis, so only
        // their along-axis component is actionable; the cross-axis remainder is ignored by design.
        DragAndMeasure(ShotFramingHandleKind.CameraBody, "body", expectAxisOnly: false, Vector2.Zero);
        DragAndMeasure(ShotFramingHandleKind.CameraLens, "lens", expectAxisOnly: true, Vector2.Zero);
        DragAndMeasure(
            ShotFramingHandleKind.CameraPositionX,
            "posX",
            expectAxisOnly: true,
            Vector2.UnitX);

        RunShotCameraGripContinuityRegression(form, stage, scene, shot);
        RunShotCameraHandleModifierRegression(form, stage, scene, shot);

        Console.WriteLine("shot_camera_handle_tracking_regression=ok");
    }

    private static void RunShotCameraHandleUsabilityRegression()
    {
        var geometry = new ShotCameraWireframeGeometry(PointF.Empty, PointF.Empty, true, false,
            [new(new PointF(80, 5), new PointF(120, 5), ShotCameraWireframeSegmentKind.RotationRingY)],
            true, [new(ShotFramingHandleKind.CameraPositionX, new PointF(100, 0), new PointF(100, 0))], [], []);
        AssertTimeline(
            StageControl.FindNearestShotCameraHandle(geometry, new Point(100, 4), 11f)
                == ShotFramingHandleKind.CameraPositionX,
            "A ring crossing the axis grip stole an explicit endpoint hit.");
        geometry = geometry with
        {
            Segments = [],
            Handles = [new(ShotFramingHandleKind.CameraRotateX, new PointF(100, 100), new PointF(0, 100))]
        };
        AssertTimeline(
            StageControl.FindNearestShotCameraHandle(geometry, new Point(50, 50), 11f) == ShotFramingHandleKind.None
            && StageControl.FindNearestShotCameraHandle(geometry, new Point(0, 50), 11f) == ShotFramingHandleKind.None
            && StageControl.FindNearestShotCameraHandle(geometry, new Point(50, 100), 11f) == ShotFramingHandleKind.CameraRotateX,
            "Rotation hit testing accepted an invisible spoke or missed the visible leader.");
        geometry = geometry with
        {
            Handles = [new(ShotFramingHandleKind.CameraPositionX, new PointF(100, 100), new PointF(100, 0))]
        };
        AssertTimeline(
            StageControl.FindNearestShotCameraHandle(geometry, new Point(50, 50), 11f) == ShotFramingHandleKind.None
            && StageControl.FindNearestShotCameraHandle(geometry, new Point(100, 50), 11f) == ShotFramingHandleKind.CameraPositionX
            && StageControl.FindNearestShotCameraHandle(geometry, new Point(50, 0), 11f) == ShotFramingHandleKind.CameraPositionX,
            "The stabilized position handle did not follow its drawn shaft and leader.");
        var start = (SceneShotSettings.Default with
        {
            X = 1.25f, Y = 2.75f, Z = -1000.25f, RotationX = 3.25f, RotationY = 7.75f,
            RotationDegrees = 9.5f, FocalLength = 50.25f, OrthographicSize = 28025f
        }).Normalized();
        var raw = start with { X = start.X + 100f };
        var effective = StageControl.AccumulateShotFramingDrag(start, raw, start, 1f);
        AssertTimeline(effective == raw, "Ordinary camera movement altered unrelated fractional channels.");
        AssertTimeline(StageControl.AccumulateShotFramingDrag(raw, raw, effective, 0.1f) == effective,
            "Pressing Shift without pointer motion moved the camera.");
        var next = raw with { X = raw.X + 10f };
        effective = StageControl.AccumulateShotFramingDrag(raw, next, effective, 0.1f);
        AssertTimeline(ShotNear(effective.X, start.X + 101f), "Precision rescaled prior camera travel.");
        raw = next;
        next = raw with { X = raw.X + 10f };
        effective = StageControl.AccumulateShotFramingDrag(raw, next, effective, 1f);
        AssertTimeline(ShotNear(effective.X, start.X + 111f), "Releasing Shift lost the accumulated fine adjustment.");
        var snapped = StageControl.SnapShotFramingSettings(start, effective, ShotFramingHandleKind.CameraPositionX);
        AssertTimeline(snapped == (effective with { X = MathF.Round(effective.X) }),
            "An X-axis drag rounded other axes, rotation, or optical settings.");
        var lens = start with { FocalLength = 61.4f, Zoom = 61.4f / 50f };
        var snappedLens = StageControl.SnapShotFramingSettings(start, lens, ShotFramingHandleKind.CameraLens);
        AssertTimeline(snappedLens == (lens with { FocalLength = 61f, Zoom = 61f / 50f }),
            "A lens drag snapped the camera position, rotation, or inactive projection size.");
        AssertTimeline(StageControl.SnapShotFramingSettings(start, start, ShotFramingHandleKind.CameraBody) == start,
            "A click without motion snapped fractional camera coordinates.");
        Console.WriteLine("shot_camera_handle_usability_regression=ok");
    }

    private static void RunShotCameraGripContinuityRegression(
        MainForm form, StageControl stage, SceneDefinition scene, SceneShotDefinition shot)
    {
        var begin = RequireMethod(typeof(MainForm), "TryBeginShotFramingGizmoPointer");
        var update = RequireMethod(typeof(MainForm), "UpdateShotFramingPointer");
        var cancel = RequireMethod(typeof(MainForm), "CancelShotFramingPointer");
        var precisionOverride = RequireField(typeof(MainForm), "_shotFramingPrecisionOverride",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        var oldOverride = precisionOverride.GetValue(null);
        var start = SceneShotSettings.Default;
        try
        {
            SetShiftHeld(false);
            foreach (var kind in new[] { ShotFramingHandleKind.CameraBody, ShotFramingHandleKind.CameraLens })
            {
                scene.UpdateShotAtFrame(shot.Id, 0, start);
                stage.SetShotFramingGizmo(start, "Grip continuity");
                AssertTimeline(stage.TryGetShotCameraWireframeHandlePoint(kind, out var grip), "Grip is missing.");
                var press = Point.Round(new PointF(grip.X + 6f, grip.Y + 2f));
                AssertTimeline(stage.HitTestShotFramingGizmo(press).Kind == kind, "Offset press missed the grip.");
                AssertTimeline((bool)begin.Invoke(form, [press])!, "Offset press did not begin a drag.");
                update.Invoke(form, [press]);
                AssertTimeline(stage.ShotFramingGizmoSettings == start, "A stationary off-centre grab changed settings.");
                var target = new Point(press.X + 24, press.Y - 24);
                update.Invoke(form, [target]);
                AssertTimeline(stage.TryGetShotCameraWireframeHandlePoint(kind, out var landed), "Dragged grip is missing.");
                var movement = new Vector2(landed.X - grip.X, landed.Y - grip.Y);
                var pointerMovement = new Vector2(target.X - press.X, target.Y - press.Y);
                if (kind == ShotFramingHandleKind.CameraBody)
                {
                    AssertTimeline(Vector2.Distance(movement, pointerMovement) < 1.5f,
                        $"Body grab offset drifted: grip={movement}, pointer={pointerMovement}.");
                }
                else
                {
                    stage.TryGetShotCameraWireframeHandlePoint(ShotFramingHandleKind.CameraBody, out var body);
                    var axis = NormalizeHandleAxis(grip, body);
                    AssertTimeline(Math.Abs(Vector2.Dot(movement - pointerMovement, axis)) < 1.5f,
                        "Lens grab offset changed during movement.");
                }
                var beforeShift = stage.ShotFramingGizmoSettings;
                SetShiftHeld(true);
                update.Invoke(form, [target]);
                AssertTimeline(stage.ShotFramingGizmoSettings == beforeShift,
                    "Pressing Shift mid-drag moved a stationary grip.");
                SetShiftHeld(false);
                update.Invoke(form, [target]);
                AssertTimeline(stage.ShotFramingGizmoSettings == beforeShift,
                    "Releasing Shift mid-drag moved a stationary grip.");
                cancel.Invoke(form, null);
                AssertTimeline(scene.TryEvaluateShotSettings(shot.Id, 0, out var restored) && restored == start,
                    "Cancel did not restore an off-centre camera drag.");
            }
        }
        finally
        {
            cancel.Invoke(form, null);
            precisionOverride.SetValue(null, oldOverride);
        }
        Console.WriteLine("shot_camera_grip_continuity_regression=ok");
    }

    /// <summary>
    /// Characterizes wheel zoom stability after the shot camera's lens has been changed. Zoom is a
    /// relative gesture, so the framed camera must not acquire a persistent offset that depends on how
    /// <summary>
    /// Wheel zoom must scale the reference projection without translating it, and it must behave the
    /// same whatever lens the shot camera currently has. Moving the orbit target during a zoom slides
    /// the whole scene on screen, so the gesture drifts instead of scaling and no longer reverses;
    /// because the old drift was solved from the framed camera, changing the lens made it worse.
    /// </summary>
    private static void RunShotCameraLensZoomInteractionRegression(
        SceneDefinition scene,
        SceneShotDefinition shot)
    {
        var wheelProject = VectorProject.CreateEmpty();
        using var wheelStage = new StageControl(wheelProject.DrawingObjects[0].Scene)
        {
            ClientSize = new Size(960, 640)
        };
        wheelStage.SetShotFramingGizmo(SceneShotSettings.Default, "zoom");
        AssertTimeline(
            wheelStage.TryGetShotFramingGizmoGeometry(out var beforeWheel),
            "The framing geometry is missing before wheel zooming.");

        // The projected scene scale is what zoom actually drives. A world point offset from the origin
        // must move FURTHER from the view centre as the zoom increases. Captured before the zoom loop
        // so the comparison is between the unzoomed and zoomed states.
        var worldProbe = new Vector3(4_000f, 3_000f, 0f);
        AssertTimeline(
            wheelStage.TryProjectScenePosition(worldProbe, out var probeBefore, out _),
            "Could not project a scene probe point before zooming.");

        const float tick = 1.12f;
        for (var index = 0; index < 6; index++)
        {
            wheelStage.ZoomReferenceCamera(tick);
        }

        AssertTimeline(
            wheelStage.TryGetShotFramingGizmoGeometry(out var zoomedIn),
            "The framing geometry is missing after wheel zooming in.");
        AssertTimeline(
            ShotNear(wheelStage.ReferenceZoomScale, MathF.Pow(tick, 6f)),
            $"Wheel zoom did not accumulate the requested factor "
            + $"(zoom={wheelStage.ReferenceZoomScale:0.####}).");

        AssertTimeline(
            wheelStage.TryProjectScenePosition(worldProbe, out var probeAfter, out _),
            "Could not project a scene probe point after zooming.");
        var radiusBefore = MathF.Sqrt(
            (probeBefore.X - beforeWheel.Center.X) * (probeBefore.X - beforeWheel.Center.X)
            + (probeBefore.Y - beforeWheel.Center.Y) * (probeBefore.Y - beforeWheel.Center.Y));
        var radiusAfter = MathF.Sqrt(
            (probeAfter.X - zoomedIn.Center.X) * (probeAfter.X - zoomedIn.Center.X)
            + (probeAfter.Y - zoomedIn.Center.Y) * (probeAfter.Y - zoomedIn.Center.Y));
        AssertTimeline(
            radiusAfter > radiusBefore * 1.3f,
            $"Zooming in did not spread scene content away from the view centre "
            + $"({radiusBefore:0.#} px -> {radiusAfter:0.#} px).");

        // The framed centre is the camera, which sits at the origin, so zooming about it must leave the
        // framing centred and simply enlarge it. A run-away target shift would push it off centre.
        var centerDrift = MathF.Sqrt(
            (zoomedIn.Center.X - beforeWheel.Center.X) * (zoomedIn.Center.X - beforeWheel.Center.X)
            + (zoomedIn.Center.Y - beforeWheel.Center.Y) * (zoomedIn.Center.Y - beforeWheel.Center.Y));
        AssertTimeline(
            centerDrift < 2f,
            $"Zooming moved the framing centre by {centerDrift:0.##} px; zoom must scale about the "
            + "camera centre instead of translating the scene.");

        // The camera handles are deliberately drawn at a fixed screen size, so their span cancels the
        // zoom and must NOT be used to measure scaling. What must hold is that zoom changes only the
        // projection scale, and that the framing centre stays put because the camera is at the origin.
        var widthBefore = MathF.Abs(beforeWheel.TopRight.X - beforeWheel.TopLeft.X);
        var widthAfter = MathF.Abs(zoomedIn.TopRight.X - zoomedIn.TopLeft.X);
        AssertTimeline(
            ShotNear(widthAfter, widthBefore),
            $"Zooming changed the screen-stable camera handle span ({widthBefore:0.#} -> {widthAfter:0.#}); "
            + "the handles are meant to keep a constant on-screen size.");

        // Round tripping the same factor must return both the scale and the framing exactly.
        for (var index = 0; index < 6; index++)
        {
            wheelStage.ZoomReferenceCamera(1f / tick);
        }

        AssertTimeline(
            ShotNear(wheelStage.ReferenceZoomScale, 1f),
            $"A wheel round trip did not restore the zoom scale ({wheelStage.ReferenceZoomScale:0.####}).");
        AssertTimeline(
            wheelStage.TryGetShotFramingGizmoGeometry(out var afterRoundTrip),
            "The framing geometry is missing after the wheel round trip.");
        var roundTripDrift = MathF.Sqrt(
            (afterRoundTrip.Center.X - beforeWheel.Center.X) * (afterRoundTrip.Center.X - beforeWheel.Center.X)
            + (afterRoundTrip.Center.Y - beforeWheel.Center.Y) * (afterRoundTrip.Center.Y - beforeWheel.Center.Y));
        AssertTimeline(
            roundTripDrift < 2f,
            $"A wheel round trip drifted the framing centre by {roundTripDrift:0.##} px.");

        // Zoom must be lens-independent: the navigation target is workspace state, not a function of
        // the shot camera's optics, so no lens may cause a zoom to translate the view.
        foreach (var focal in new[] { 24f, 50f, 85f, 135f })
        {
            var lensProject = VectorProject.CreateEmpty();
            using var lensStage = new StageControl(lensProject.DrawingObjects[0].Scene)
            {
                ClientSize = new Size(960, 640)
            };
            lensStage.SetShotFramingGizmo(
                SceneShotSettings.Default with { FocalLength = focal },
                "zoom");
            var targetX = lensStage.ReferenceTargetX;
            var targetY = lensStage.ReferenceTargetY;
            var targetZ = lensStage.ReferenceTargetZ;
            lensStage.ZoomReferenceCamera(tick);
            AssertTimeline(
                ShotNear(lensStage.ReferenceTargetX, targetX)
                && ShotNear(lensStage.ReferenceTargetY, targetY)
                && ShotNear(lensStage.ReferenceTargetZ, targetZ),
                $"Wheel zoom at focal {focal} translated the reference target from "
                + $"({targetX:0.#},{targetY:0.#},{targetZ:0.#}) to "
                + $"({lensStage.ReferenceTargetX:0.#},{lensStage.ReferenceTargetY:0.#},{lensStage.ReferenceTargetZ:0.#}); "
                + "zoom must not move the view target.");
        }

        _ = scene;
        _ = shot;
    }

    /// <summary>
    /// The yellow shot framing frame is a separate control from the camera wireframe, and it is drawn
    /// from the camera's projected world plane. Its corner and edge handles must therefore follow the
    /// pointer, and the framed centre must stay put as the transform focus so the shot does not slide
    /// sideways while it is resized.
    /// </summary>
    private static void RunShotFramingFrameFollowRegression(
        SceneDefinition scene,
        SceneShotDefinition shot,
        StageControl stage,
        MainForm form)
    {
        var mouseDown = RequireMethod(typeof(MainForm), "StageMouseDown");
        var mouseMove = RequireMethod(typeof(MainForm), "StageMouseMove");
        var mouseUp = RequireMethod(typeof(MainForm), "StageMouseUp");

        var start = SceneShotSettings.Default;
        var mutates = new[]
        {
            (ShotFramingHandleKind.Right, "right edge", new Size(60, 0)),
            (ShotFramingHandleKind.Bottom, "bottom edge", new Size(0, 40)),
            (ShotFramingHandleKind.TopLeft, "top-left corner", new Size(60, 40))
        };

        foreach (var (kind, label, travel) in mutates)
        {
            scene.UpdateShotAtFrame(shot.Id, 0, start);
            stage.SetShotFramingGizmo(start, "frame follow");
            Application.DoEvents();

            AssertTimeline(
                stage.TryGetShotFramingGizmoGeometry(out var beforeGeometry),
                $"The framing geometry is missing before dragging the {label}.");
            var grab = StageControl.EnumerateShotFramingHandles(beforeGeometry)
                .Where(entry => entry.Kind == kind)
                .Select(entry => Point.Round(entry.Point))
                .DefaultIfEmpty(Point.Empty)
                .First();
            AssertTimeline(
                grab != Point.Empty,
                $"The {label} handle was not published by the framing geometry.");
            AssertTimeline(
                stage.HitTestShotFramingGizmo(grab).Kind == kind,
                $"Clicking the {label} resolved to {stage.HitTestShotFramingGizmo(grab).Kind} instead.");
            var centerBefore = beforeGeometry.Center;
            var target = new Point(grab.X + travel.Width, grab.Y + travel.Height);

            mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, grab.X, grab.Y, 0)]);
            mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, target.X, target.Y, 0)]);
            Application.DoEvents();
            mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, target.X, target.Y, 0)]);
            Application.DoEvents();

            AssertTimeline(
                stage.TryGetShotFramingGizmoGeometry(out var afterGeometry),
                $"The framing geometry is missing after dragging the {label}.");
            var landed = StageControl.EnumerateShotFramingHandles(afterGeometry)
                .Where(entry => entry.Kind == kind)
                .Select(entry => Point.Round(entry.Point))
                .DefaultIfEmpty(Point.Empty)
                .First();

            // Only the axis the handle owns is consumed, which is how an edge handle is meant to feel.
            // The cross-axis component of the drag is deliberately ignored.
            var axisError = travel.Width != 0
                ? MathF.Abs(landed.X - target.X)
                : MathF.Abs(landed.Y - target.Y);
            AssertTimeline(
                axisError <= 4f,
                $"The {label} did not follow the pointer: dragged to {target} but landed at {landed} "
                + $"(axis error {axisError:0.##} px).");
            AssertTimeline(
                MathF.Abs(landed.X - grab.X) + MathF.Abs(landed.Y - grab.Y) > 20f,
                $"The {label} barely moved ({grab} -> {landed}).");

            // The frame must resize about its own centre, so the framed centre is the transform focus
            // and stays where it was.
            var centerDrift = MathF.Sqrt(
                (afterGeometry.Center.X - centerBefore.X) * (afterGeometry.Center.X - centerBefore.X)
                + (afterGeometry.Center.Y - centerBefore.Y) * (afterGeometry.Center.Y - centerBefore.Y));
            AssertTimeline(
                centerDrift <= 4f,
                $"Dragging the {label} moved the framed centre by {centerDrift:0.##} px; the frame must "
                + "resize about the camera centre instead of sliding sideways.");
        }

        // The frame body must be draggable and must land its centre exactly under the pointer.
        scene.UpdateShotAtFrame(shot.Id, 0, start);
        stage.SetShotFramingGizmo(start, "frame follow");
        Application.DoEvents();
        AssertTimeline(
            stage.TryGetShotFramingGizmoGeometry(out var bodyGeometry),
            "The framing geometry is missing before dragging the frame body.");
        var bodyGrab = Point.Round(bodyGeometry.Center);
        var bodyTarget = new Point(bodyGrab.X + 70, bodyGrab.Y + 50);
        mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, bodyGrab.X, bodyGrab.Y, 0)]);
        mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, bodyTarget.X, bodyTarget.Y, 0)]);
        Application.DoEvents();
        mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, bodyTarget.X, bodyTarget.Y, 0)]);
        Application.DoEvents();
        AssertTimeline(
            stage.TryGetShotFramingGizmoGeometry(out var movedBody),
            "The framing geometry is missing after dragging the frame body.");
        var bodyError = MathF.Sqrt(
            (movedBody.Center.X - bodyTarget.X) * (movedBody.Center.X - bodyTarget.X)
            + (movedBody.Center.Y - bodyTarget.Y) * (movedBody.Center.Y - bodyTarget.Y));
        AssertTimeline(
            bodyError <= 6f,
            $"The frame body did not follow the pointer: dragged to {bodyTarget} but its centre landed "
            + $"at ({movedBody.Center.X:0.#},{movedBody.Center.Y:0.#}) (error {bodyError:0.##} px).");
    }


    /// <summary>
    /// The shot camera handle must stay on screen while playback runs, and it must keep following the
    /// animated shot instead of freezing on the frame playback started from. Hiding it during playback
    /// made the operator lose the control exactly when they were watching the shot move.
    /// </summary>
    private static void RunShotFramingPlaybackVisibilityRegression(
        MainForm form,
        StageControl stage,
        SceneDefinition scene,
        SceneShotDefinition shot)
    {
        var playingField = RequireField(typeof(MainForm), "_playing");
        var updateGizmo = RequireMethod(typeof(MainForm), "UpdateShotFramingGizmo");
        var frameField = RequireField(typeof(MainForm), "_frame");
        var wasPlaying = (bool)playingField.GetValue(form)!;

        try
        {
            // A shot whose framing genuinely changes between frames, so a frozen handle is detectable.
            scene.UpdateShotAtFrame(shot.Id, 0, SceneShotSettings.Default with { X = 0f, Y = 0f });
            scene.UpdateShotAtFrame(shot.Id, 6, SceneShotSettings.Default with { X = 900f, Y = 600f });
            frameField.SetValue(form, 0);
            updateGizmo.Invoke(form, null);
            Application.DoEvents();

            AssertTimeline(
                stage.TryGetShotFramingGizmoGeometry(out var beforePlayback),
                "The shot camera handle was not visible before playback started.");

            playingField.SetValue(form, true);
            updateGizmo.Invoke(form, null);
            Application.DoEvents();
            AssertTimeline(
                stage.TryGetShotFramingGizmoGeometry(out _),
                "The shot camera handle was hidden as soon as playback started.");
            AssertTimeline(
                !stage.IsShotFramingGizmoClearedForTesting,
                "Playback cleared the shot camera handle instead of keeping it on screen.");

            // Advancing the playhead while playing must re-evaluate the handle for the new frame.
            frameField.SetValue(form, 6);
            updateGizmo.Invoke(form, null);
            Application.DoEvents();
            AssertTimeline(
                stage.TryGetShotFramingGizmoGeometry(out var duringPlayback),
                "The shot camera handle disappeared while playing.");

            var moved = MathF.Sqrt(
                (duringPlayback.Center.X - beforePlayback.Center.X) * (duringPlayback.Center.X - beforePlayback.Center.X)
                + (duringPlayback.Center.Y - beforePlayback.Center.Y) * (duringPlayback.Center.Y - beforePlayback.Center.Y));
            AssertTimeline(
                moved > 20f,
                "The shot camera handle froze on the playback start frame instead of following the animated "
                + $"shot (centre moved {moved:0.##} px).");
        }
        finally
        {
            playingField.SetValue(form, wasPlaying);
        }
    }

    /// <summary>
    /// Covers the adjustment aids promised for the rewritten camera handles: Shift slows a drag for
    /// fine work, snapping rounds the camera values to whole units, the drag publishes a live numeric
    /// readout, and Escape restores the pre-drag values.
    /// </summary>
    private static void RunShotCameraHandleModifierRegression(
        MainForm form,
        StageControl stage,
        SceneDefinition scene,
        SceneShotDefinition shot)
    {
        var mouseDown = RequireMethod(typeof(MainForm), "StageMouseDown");
        var mouseMove = RequireMethod(typeof(MainForm), "StageMouseMove");
        var mouseUp = RequireMethod(typeof(MainForm), "StageMouseUp");
        var sessionField = RequireField(typeof(MainForm), "_shotFramingPointerSession");
        var start = SceneShotSettings.Default with { FocalLength = 50f };

        // Shift must reduce the applied change to a tenth, on the same drag that moves it fully when
        // Shift is not held. The comparison is between two identical drags, so any projection scaling
        // cancels out.
        float Run(bool precision)
        {
            scene.UpdateShotAtFrame(shot.Id, 0, start);
            stage.SetShotFramingGizmo(start, "modifiers");
            Application.DoEvents();
            AssertTimeline(
                stage.TryGetShotCameraWireframeHandlePoint(
                    ShotFramingHandleKind.CameraBody,
                    out var bodyPoint),
                "modifiers: camera body handle is missing.");
            var origin = Point.Round(bodyPoint);
            var target = new Point(origin.X + 60, origin.Y + 60);
            mouseDown.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, origin.X, origin.Y, 0)]);
            SetShiftHeld(precision);
            try
            {
                mouseMove.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 0, target.X, target.Y, 0)]);
            }
            finally
            {
                SetShiftHeld(false);
            }

            AssertTimeline(
                stage.TryGetShotCameraWireframeHandlePoint(
                    ShotFramingHandleKind.CameraBody,
                    out var landed),
                "modifiers: camera body handle disappeared during the drag.");
            mouseUp.Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, target.X, target.Y, 0)]);
            Application.DoEvents();
            return MathF.Sqrt(
                (landed.X - origin.X) * (landed.X - origin.X)
                + (landed.Y - origin.Y) * (landed.Y - origin.Y));
        }

        var free = Run(precision: false);
        var fine = Run(precision: true);
        AssertTimeline(
            free > 20f,
            $"A normal camera drag barely moved the handle ({free:0.##} px).");
        AssertTimeline(
            fine < free * 0.25f,
            "Holding Shift did not slow the camera drag for precise adjustment "
            + $"(free={free:0.##} px, fine={fine:0.##} px).");

        RunShotFramingFrameFollowRegression(scene, shot, stage, form);
        RunShotFramingPlaybackVisibilityRegression(form, stage, scene, shot);

        // A free drag ends on arbitrary coordinates; snapping must land the values on whole units.
        AssertTimeline(
            ShotFramingIsWholeNumber(scene, shot),
            "A snapped camera drag left fractional camera values behind.");

        // The live readout must name the value being edited, so the operator can aim for an exact
        // number instead of reading the inspector afterwards.
        foreach (var (kind, expected) in new (ShotFramingHandleKind, string)[]
                 {
                     (ShotFramingHandleKind.CameraPositionX, "X "),
                     (ShotFramingHandleKind.CameraLens, "Lens "),
                     (ShotFramingHandleKind.CameraRotateZ, "Rot Z ")
                 })
        {
            var text = StageControl.DescribeShotCameraSettings(start, kind);
            AssertTimeline(
                text is not null && text.StartsWith(expected, StringComparison.Ordinal),
                $"The camera drag readout for {kind} did not report the edited value (got '{text}').");
        }

        // Escape must abandon the drag and restore what was there before it started.
        scene.UpdateShotAtFrame(shot.Id, 0, start);
        stage.SetShotFramingGizmo(start, "modifiers");
        Application.DoEvents();
        AssertTimeline(
            stage.TryGetShotCameraWireframeHandlePoint(
                ShotFramingHandleKind.CameraBody,
                out var escapePoint),
            "modifiers: camera body handle is missing before the escape check.");
        var escapeOrigin = Point.Round(escapePoint);
        var escapeTarget = new Point(escapeOrigin.X + 90, escapeOrigin.Y + 70);
        mouseDown.Invoke(
            form,
            [stage, new MouseEventArgs(MouseButtons.Left, 1, escapeOrigin.X, escapeOrigin.Y, 0)]);
        mouseMove.Invoke(
            form,
            [stage, new MouseEventArgs(MouseButtons.Left, 0, escapeTarget.X, escapeTarget.Y, 0)]);
        Application.DoEvents();
        var cancel = RequireMethod(typeof(MainForm), "CancelShotFramingPointer");
        cancel.Invoke(form, null);
        Application.DoEvents();
        AssertTimeline(
            sessionField.GetValue(form) is null,
            "Escape did not end the camera pointer session.");
        AssertTimeline(
            scene.TryEvaluateShotSettings(shot.Id, 0, out var restored) && restored == start,
            $"Escape did not restore the pre-drag camera settings (got {restored}).");
    }

    private static bool ShotFramingIsWholeNumber(SceneDefinition scene, SceneShotDefinition shot) =>
        scene.TryEvaluateShotSettings(shot.Id, 0, out var settings)
        && settings.X == MathF.Round(settings.X)
        && settings.Y == MathF.Round(settings.Y)
        && settings.Z == MathF.Round(settings.Z);

    /// <summary>
    /// Mirrors the Shift key state the way the form reads it. The form consults both the control's
    /// modifier keys and the physical key state, so the test drives the same static entry point the
    /// production code uses rather than reaching into private state.
    /// </summary>
    private static void SetShiftHeld(bool held)
    {
        var method = typeof(MainForm).GetMethod(
            "SetShotFramingPrecisionOverrideForTesting",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
        AssertTimeline(
            method is not null,
            "The camera precision override hook is missing, so Shift behaviour cannot be driven.");
        method!.Invoke(null, [held]);
    }

    /// <summary>
    /// Verifies the optical slider is a genuine screen-space control. Its direction is chosen once per
    /// layout from the free room around the body, so it neither collapses onto the body nor rotates
    /// away with the camera. What must hold instead is that the slider is always clear of the body, is
    /// axis-aligned on screen, and that its direction stays stable while the camera turns, because the
    /// pointer mapping is derived from that same direction.
    /// </summary>
    private static void RunShotCameraLensHandleFollowRegression()
    {
        var project = VectorProject.CreateEmpty();
        using var stage = new StageControl(project.DrawingObjects[0].Scene)
        {
            ClientSize = new Size(760, 520)
        };
        var start = SceneShotSettings.Default with
        {
            Kind = SceneShotCameraKind.TwoD,
            X = 60f,
            Y = 40f,
            Z = -2_600f,
            RotationDegrees = 0f
        };

        foreach (var rotation in new[] { 0f, 37f, 90f, 215f })
        {
            stage.SetShotFramingGizmo(start with { RotationDegrees = rotation }, "Lens follow");
            var lens = PointF.Empty;
            var body = PointF.Empty;
            AssertTimeline(
                stage.TryGetShotCameraWireframeHandlePoint(
                    ShotFramingHandleKind.CameraLens,
                    out lens)
                && stage.TryGetShotCameraWireframeHandlePoint(
                    ShotFramingHandleKind.CameraBody,
                    out body),
                $"The optical slider regression could not resolve the 2D camera handles at {rotation}°.");

            var offset = new Vector2(lens.X - body.X, lens.Y - body.Y);
            var length = offset.Length();
            AssertTimeline(
                length >= StageControl.ShotCameraHandleMinimumOffsetPixels - 0.5f,
                $"The optical slider collapsed onto the body at {rotation}° (length={length:0.##}).");

            // The slider is a screen-space control, so it must run along one fixed diagonal rather than
            // following a projected optical axis. That is what makes the pointer mapping predictable.
            AssertTimeline(
                Math.Abs(Math.Abs(offset.X) - Math.Abs(offset.Y)) < 0.01f,
                $"The optical slider is not on a screen diagonal at {rotation}° (offset={offset}).");
        }

        // Rotating the camera must not swing the slider to a different side: the direction is part of
        // the pointer contract and has to remain the value the drag solver derives.
        stage.SetShotFramingGizmo(start, "Lens follow");
        var atZero = PointF.Empty;
        var bodyZero = PointF.Empty;
        AssertTimeline(
            stage.TryGetShotCameraWireframeHandlePoint(ShotFramingHandleKind.CameraLens, out atZero)
            && stage.TryGetShotCameraWireframeHandlePoint(ShotFramingHandleKind.CameraBody, out bodyZero),
            "The optical slider regression could not resolve the unrotated handles.");
        stage.SetShotFramingGizmo(start with { RotationDegrees = 90f }, "Lens follow");
        var atNinety = PointF.Empty;
        var bodyNinety = PointF.Empty;
        AssertTimeline(
            stage.TryGetShotCameraWireframeHandlePoint(ShotFramingHandleKind.CameraLens, out atNinety)
            && stage.TryGetShotCameraWireframeHandlePoint(ShotFramingHandleKind.CameraBody, out bodyNinety),
            "The optical slider regression could not resolve the rotated handles.");

        var directionAtZero = new Vector2(atZero.X - bodyZero.X, atZero.Y - bodyZero.Y);
        var directionAtNinety = new Vector2(atNinety.X - bodyNinety.X, atNinety.Y - bodyNinety.Y);
        if (directionAtZero.LengthSquared() > 0.0001f && directionAtNinety.LengthSquared() > 0.0001f)
        {
            directionAtZero = Vector2.Normalize(directionAtZero);
            directionAtNinety = Vector2.Normalize(directionAtNinety);
            AssertTimeline(
                Vector2.Dot(directionAtZero, directionAtNinety) > 0.99f,
                "The optical slider changed sides when the camera rotated, so the pointer mapping "
                + $"would use a direction the user never grabbed ({directionAtZero} vs {directionAtNinety}).");
        }
    }

    /// <summary>
    /// True when the director inspector still hosts a preview surface. The shot monitor belongs to the
    /// Stage overlay, so the inspector must carry only the camera list and numeric camera properties.
    /// </summary>
    private static bool ShotDirectorPanelPresentsPreview()
    {
        using var panel = new ShotDirectorPanel();
        return Descendants(panel).Any(control => control is PictureBox);
    }

    /// <summary>
    /// A 2D camera pins X/Y rotation but keeps Z depth, Z rotation and the lens fields; a 3D camera
    /// exposes all three rotation channels. The framed plane must also follow the camera's own 3D
    /// orientation instead of collapsing to the legacy flat 2D rectangle.
    /// </summary>
    private static void RunShotCameraKindRegression()
    {
        // Legacy documents predate the kind field, so the zero value must stay a full 3D camera.
        AssertTimeline(
            (int)SceneShotCameraKind.ThreeD == 0,
            "The default camera kind is not the legacy-compatible 3D value.");
        AssertTimeline(
            SceneShotSettings.Default.Kind == SceneShotCameraKind.ThreeD,
            "A new camera did not default to the 3D kind.");

        // A 2D camera keeps its Z position and Z rotation but loses planar rotation.
        var tilted = SceneShotSettings.Default with
        {
            Kind = SceneShotCameraKind.TwoD,
            X = 120f,
            Y = -80f,
            Z = -2_400f,
            RotationX = 35f,
            RotationY = 15f,
            RotationDegrees = 42f
        };
        var enforced = tilted.Normalized();
        AssertTimeline(
            enforced.Kind == SceneShotCameraKind.TwoD
            && enforced.RotationX == 0f
            && enforced.RotationY == 0f,
            "A 2D camera did not pin its planar rotation.");
        AssertTimeline(
            enforced.Z == -2_400f && enforced.RotationDegrees == 42f,
            "A 2D camera lost its Z depth or Z rotation.");
        AssertTimeline(
            enforced.AllowsPlanarRotationEdits == false && enforced.PinsPlanarRotation,
            "A 2D camera still reported editable planar rotation.");

        // A 3D camera keeps every channel.
        var free3D = (SceneShotSettings.Default with
        {
            Kind = SceneShotCameraKind.ThreeD,
            RotationX = 35f,
            RotationY = 15f
        }).Normalized();
        AssertTimeline(
            free3D.RotationX == 35f && free3D.RotationY == 15f && free3D.AllowsPlanarRotationEdits,
            "A 3D camera lost its free planar rotation.");

        // The framed plane follows real 3D orientation: rotating around Y must move the frame's
        // world-space corners instead of leaving a flat 2D rectangle.
        var flat = SceneShotSettings.Default with { Kind = SceneShotCameraKind.ThreeD, RotationY = 0f };
        var yawed = flat with { RotationY = 40f };
        var flatCorners = flat.ResolveWorldFrameCorners(800f, 600f);
        var yawedCorners = yawed.ResolveWorldFrameCorners(800f, 600f);
        AssertTimeline(
            flatCorners.Length == 4 && yawedCorners.Length == 4
            && flatCorners.All(corner => float.IsFinite(corner.X) && float.IsFinite(corner.Y) && float.IsFinite(corner.Z)),
            "The framed camera plane did not resolve four finite world-space corners.");
        var yawShift = 0f;
        for (var index = 0; index < flatCorners.Length; index++)
        {
            yawShift += MathF.Abs(yawedCorners[index].Z - flatCorners[index].Z);
        }

        AssertTimeline(
            yawShift > 1f,
            "Rotating a camera around Y did not change the framed plane's depth, so the preview would ignore 3D orientation.");

        // A Z dolly must change how much scene the frame covers. The camera looks at the stage plane,
        // so the meaningful depth effect is the projected extent, not the anchor point.
        var near = SceneShotSettings.Default with { Kind = SceneShotCameraKind.ThreeD, Z = -1_000f };
        var far = near with { Z = -6_000f };
        var nearFrame = near.ResolveWorldFrame(800f, 600f);
        var farFrame = far.ResolveWorldFrame(800f, 600f);
        AssertTimeline(
            farFrame.HalfHeight > nearFrame.HalfHeight * 1.5f,
            "A Z dolly did not change the framed extent, so depth would not reach the preview.");
        // The anchor stays on the stage plane the camera looks at, so the frame does not drift away.
        AssertTimeline(
            MathF.Abs(farFrame.Center.Z - nearFrame.Center.Z) < 1f,
            "A Z dolly moved the framing anchor off the stage plane.");

        // Kind survives a save/restore round trip through the durable scene snapshot.
        var project = VectorProject.CreateEmpty();
        var scene = project.Scenes[0];
        var shot = scene.AddShot("Camera kind", 20, null, null);
        scene.SynchronizeTimelineTracks();
        var twoD = SceneShotSettings.Default with { Kind = SceneShotCameraKind.TwoD, RotationX = 25f, Z = -3_000f };
        AssertTimeline(
            scene.UpdateShotAtFrame(shot.Id, 0, twoD),
            "Could not store a 2D camera state.");
        var snapshot = scene.CreateShotSnapshot();
        var restoredScene = VectorProject.CreateEmpty().Scenes[0];
        restoredScene.RestoreShotSnapshot(snapshot);
        var restored = restoredScene.FindShot(shot.Id)
            ?? throw new InvalidOperationException("The restored scene lost its camera.");
        AssertTimeline(
            restored.Settings.Kind == SceneShotCameraKind.TwoD && restored.Settings.Z == -3_000f,
            "The camera kind or Z depth did not survive the scene snapshot round trip.");
        AssertTimeline(
            restored.Settings.RotationX == 0f,
            "A restored 2D camera did not keep its planar rotation pinned.");

        // A 2D camera offers no planar rotation rings but keeps the Z dolly shaft and Z rotation ring.
        AssertTimeline(
            !SceneShotCameraKind.TwoD.AllowsPlanarRotationEdits()
            && SceneShotCameraKind.ThreeD.AllowsPlanarRotationEdits(),
            "Camera kind handle availability is inconsistent.");

        // The three position handles must stay separately identifiable: each carries its own axis
        // channel and its own colour, which is what keeps X/Y/Z readable when the projected shafts
        // overlap on a 2D camera.
        AssertTimeline(
            StageControl.IsShotCameraPositionHandle(ShotFramingHandleKind.CameraPositionX)
            && StageControl.IsShotCameraPositionHandle(ShotFramingHandleKind.CameraPositionY)
            && StageControl.IsShotCameraPositionHandle(ShotFramingHandleKind.CameraPositionZ)
            && !StageControl.IsShotCameraPositionHandle(ShotFramingHandleKind.CameraRotateZ)
            && !StageControl.IsShotCameraPositionHandle(ShotFramingHandleKind.CameraLens),
            "The position handles were not classified separately from the other camera handles.");
        var positionColors = new[]
        {
            StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraPositionX),
            StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraPositionY),
            StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraPositionZ)
        };
        AssertTimeline(
            positionColors.Distinct().Count() == 3
            && positionColors.All(color => color != StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraLens)),
            "Two camera position handles shared a colour, so their axis markers are not distinguishable.");
        // A rotation handle is never also a position handle, so the ring and the arrow markers can
        // never be confused by the renderers or by hit testing.
        AssertTimeline(
            StageControl.IsShotCameraRotationHandle(ShotFramingHandleKind.CameraRotateZ)
            && !StageControl.IsShotCameraPositionHandle(ShotFramingHandleKind.CameraRotateZ)
            && StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraPositionZ)
                == StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraRotateZ),
            "The rotation and position handle families overlapped.");

        // Render an actual 2D-camera gizmo and confirm the position markers paint their own axis
        // colour on screen. This is the visible half of the identification work: the structural
        // classification above can pass while the markers still look alike.
        RunShotCameraHandleMarkerPixelRegression();

        Console.WriteLine("shot_camera_kind_regression=ok");
    }

    /// <summary>
    /// Renders a 2D camera gizmo through the normal Stage paint path and verifies each position
    /// handle paints its own axis colour, so X/Y/Z markers stay distinguishable on screen.
    /// </summary>
    private static void RunShotCameraHandleMarkerPixelRegression()
    {
        var project = VectorProject.CreateEmpty();
        using var stage = new StageControl(project.DrawingObjects[0].Scene)
        {
            ClientSize = new Size(760, 520)
        };
        var twoDCamera = SceneShotSettings.Default with
        {
            Kind = SceneShotCameraKind.TwoD,
            X = 60f,
            Y = 40f,
            Z = -2_600f
        };
        // The axis marker plates belong to the detailed camera style; pin it so the pixel expectation
        // does not depend on the saved simple/detailed camera preference.
        stage.SetShotFramingPresentation(simpleStyle: false, rotationHandles: true);
        stage.SetShotFramingGizmo(twoDCamera, "2D camera");
        AssertTimeline(
            stage.TryGetShotCameraWireframeGeometry(out var wireframe)
            && stage.TryGetShotFramingGizmoGeometry(out _),
            "The 2D camera did not produce a drawable handle wireframe for the marker check.");

        // DrawGdi is the direct GDI overlay entry point. DrawToBitmap routes through
        // WM_PRINTCLIENT, which paints an empty surface for this control in a headless run.
        using var bitmap = new Bitmap(stage.ClientSize.Width, stage.ClientSize.Height);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            var drawGdi = typeof(StageControl).GetMethod(
                "DrawGdi",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?? throw new InvalidOperationException(
                    "The GDI shot framing overlay entry point could not be located.");
            drawGdi.Invoke(stage, [graphics]);
        }

        foreach (var (kind, expected) in new[]
        {
            (ShotFramingHandleKind.CameraPositionX, StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraPositionX)),
            (ShotFramingHandleKind.CameraPositionY, StageControl.ShotCameraHandleColor(ShotFramingHandleKind.CameraPositionY))
        })
        {
            var handle = wireframe.Handles.FirstOrDefault(candidate => candidate.Kind == kind);
            AssertTimeline(
                handle.Kind == kind,
                $"The 2D camera gizmo did not present the {kind} position handle.");
            // Each position handle paints a filled axis plate at its tip. Measured against the same
            // gizmo without the plate, the marker contributes ~70 axis-coloured pixels versus ~10 for
            // the bare arrowhead, so a plate-less marker falls far below this bound.
            var markerPixels = ShotCameraMarkerPaintCount(bitmap, handle.Point, expected, radius: 9);
            AssertTimeline(
                markerPixels >= 30,
                $"The {kind} position marker painted only {markerPixels} axis-coloured pixels, so it is "
                + "not identifiable as a distinct axis handle.");
        }
    }

    /// <summary>Counts pixels close to the expected axis colour around a handle marker.</summary>
    private static int ShotCameraMarkerPaintCount(Bitmap bitmap, PointF center, Color expected, int radius)
    {
        var matches = 0;
        var left = Math.Max(0, (int)MathF.Floor(center.X) - radius);
        var right = Math.Min(bitmap.Width - 1, (int)MathF.Ceiling(center.X) + radius);
        var top = Math.Max(0, (int)MathF.Floor(center.Y) - radius);
        var bottom = Math.Min(bitmap.Height - 1, (int)MathF.Ceiling(center.Y) + radius);
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                // Allow for anti-aliasing and the dark plate outline drawn over the marker.
                if (Math.Abs(pixel.R - expected.R) <= 40
                    && Math.Abs(pixel.G - expected.G) <= 40
                    && Math.Abs(pixel.B - expected.B) <= 40)
                {
                    matches++;
                }
            }
        }

        return matches;
    }

    private static bool AllowsPlanarRotationEdits(this SceneShotCameraKind kind) =>
        kind != SceneShotCameraKind.TwoD;

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private static bool ShotNear(float left, float right, float tolerance = 0.01f) =>
        MathF.Abs(left - right) <= tolerance;

    private static bool ShotNear(Vector2 left, Vector2 right, float tolerance = 0.01f) =>
        ShotNear(left.X, right.X, tolerance) && ShotNear(left.Y, right.Y, tolerance);

    private static float ShotPointDistance(PointF left, PointF right)
    {
        var dx = left.X - right.X;
        var dy = left.Y - right.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// The three workspaces zoom independently, so the workbench readout must follow the camera that
    /// actually presents the current view: the 2D drawing camera for Basic Drawing and the 2D Front
    /// scene view, and the reference camera for every reference-projected view.
    /// </summary>
    private static void RunWorkspaceZoomReadoutRegression()
    {
        using var stage = new StageControl(new VectorScene())
        {
            ClientSize = new Size(900, 620)
        };

        var definition = new SceneDefinition
        {
            Dimension = SceneDimension.TwoD,
            Camera = { Projection = CameraProjection.Orthographic }
        };
        // The 2D Front scene view is driven by the 2D drawing camera.
        stage.ConfigureReferenceView(definition, SceneDimension.TwoD, ReferenceCameraMotion.Immediate);
        stage.SetReferenceViewDirection(ReferenceViewDirection.Front, ReferenceCameraMotion.Immediate);
        stage.CompleteReferenceCameraTransition();
        AssertTimeline(
            !stage.RendersReferenceProjection,
            "The 2D Front scene view was not driven by the drawing camera.");
        stage.ZoomAt(new Point(stage.Width / 2, stage.Height / 2), 2f);
        var twoDZoom = stage.ActiveViewZoom;
        AssertTimeline(
            WorkspaceZoomNear(twoDZoom, stage.Zoom) && twoDZoom > 1f,
            "The 2D view reported a zoom that did not match its drawing camera.");

        // A 3D scene view is driven by the reference camera and keeps its own independent zoom.
        definition.Dimension = SceneDimension.ThreeD;
        stage.ConfigureReferenceView(definition, SceneDimension.ThreeD, ReferenceCameraMotion.Immediate);
        stage.CompleteReferenceCameraTransition();
        AssertTimeline(
            stage.RendersReferenceProjection,
            "The 3D scene view did not switch to the reference projection.");
        stage.ZoomReferenceCamera(1.5f);
        var referenceZoom = stage.ActiveViewZoom;
        AssertTimeline(
            WorkspaceZoomNear(referenceZoom, stage.ReferenceZoomScale) && referenceZoom > 1f,
            "The 3D view did not report its reference camera zoom.");
        AssertTimeline(
            !WorkspaceZoomNear(twoDZoom, referenceZoom),
            "The 2D and 3D views reported the same zoom, so the readout is not per workspace.");
        AssertTimeline(
            WorkspaceZoomNear(stage.Zoom, twoDZoom),
            "Zooming the 3D view changed the 2D drawing camera zoom.");

        // A perspective 3D view is still zoomed through the reference zoom scale; a wheel dolly moves
        // the camera distance instead. The readout follows the zoom scale, so it must track zoom
        // commands and must not be driven by an unrelated distance gesture.
        definition.Camera.Projection = CameraProjection.Perspective;
        stage.ConfigureReferenceView(definition, SceneDimension.ThreeD, ReferenceCameraMotion.Immediate);
        stage.CompleteReferenceCameraTransition();
        var beforePerspectiveZoom = stage.ActiveViewZoom;
        stage.ZoomReferenceCamera(1.5f);
        AssertTimeline(
            stage.ActiveViewZoom > beforePerspectiveZoom
            && WorkspaceZoomNear(stage.ActiveViewZoom, stage.ReferenceZoomScale),
            "A perspective 3D zoom did not change the reported zoom.");

        // The reported zoom must stay finite and positive across the whole supported range.
        stage.ZoomReferenceCamera(1000f);
        AssertTimeline(
            float.IsFinite(stage.ActiveViewZoom) && stage.ActiveViewZoom > 0f
            && WorkspaceZoomNear(stage.ActiveViewZoom, stage.ReferenceZoomScale),
            "The reported zoom was not finite and positive at the maximum reference zoom.");
        stage.ZoomReferenceCamera(0.0001f);
        AssertTimeline(
            float.IsFinite(stage.ActiveViewZoom) && stage.ActiveViewZoom > 0f
            && WorkspaceZoomNear(stage.ActiveViewZoom, stage.ReferenceZoomScale),
            "The reported zoom was not finite and positive at the minimum reference zoom.");

        Console.WriteLine("workspace_zoom_readout_regression=ok");
    }

    private static bool WorkspaceZoomNear(float left, float right, float tolerance = 0.0001f) =>
        float.IsFinite(left) && float.IsFinite(right) && MathF.Abs(left - right) <= tolerance;

    private static void RunShotDirectorWorkspaceRegression()
    {
        var workspaceTabsField = RequireField(typeof(MainForm), "_workspaceTabs");
        var shotPanelField = RequireField(typeof(MainForm), "_shotDirectorPanel");
        var headerField = RequireField(typeof(MainForm), "_workspaceHeader");
        var stageField = RequireField(typeof(MainForm), "_stage");
        var timelineField = RequireField(typeof(MainForm), "_timeline");
        var projectField = RequireField(typeof(MainForm), "_project");
        var inspectorField = RequireField(typeof(MainForm), "_inspectorHost");
        var shotDirectorVisibleField = RequireField(typeof(MainForm), "_shotDirectorVisible");

        using var form = new MainForm();
        ConfigureExperimental3DForRegression(form);
        var workspaceTabs = workspaceTabsField.GetValue(form) as WorkspaceTabs
            ?? throw new InvalidOperationException("The shot workspace regression did not find the workspace tabs.");
        var shotPanel = shotPanelField.GetValue(form) as ShotDirectorPanel
            ?? throw new InvalidOperationException("The shot workspace regression did not find the director panel.");
        var header = headerField.GetValue(form) as Control
            ?? throw new InvalidOperationException("The shot workspace regression did not find the workspace header.");
        var stage = stageField.GetValue(form) as Control
            ?? throw new InvalidOperationException("The shot workspace regression did not find the stage.");
        var stageControl = stage as StageControl
            ?? throw new InvalidOperationException("The shot workspace regression did not find the StageControl instance.");
        var timeline = timelineField.GetValue(form) as TimelineStrip
            ?? throw new InvalidOperationException("The shot workspace regression did not find the timeline.");
        var project = projectField.GetValue(form) as VectorProject
            ?? throw new InvalidOperationException("The shot workspace regression did not find the project.");
        var scene = project.Scenes[0];
        var firstShot = scene.AddShot("First camera", 24, "First framing");
        var secondShot = scene.AddShot("Second camera", 24, "Second framing");
        var firstSettings = SceneShotSettings.Default with { X = -140f };
        var secondSettings = SceneShotSettings.Default with { X = 180f };
        AssertTimeline(
            scene.UpdateShotAtFrame(firstShot.Id, 0, firstSettings)
            && scene.UpdateShotAtFrame(secondShot.Id, 0, secondSettings),
            "The shot workspace regression could not prepare independent camera framing states.");
        var inspector = inspectorField.GetValue(form) as Control
            ?? throw new InvalidOperationException("The shot workspace regression did not find the inspector host.");
        var panelHost = shotPanel.Parent
            ?? throw new InvalidOperationException("The director panel was not parented into the inspector host.");
        var body = inspector.Parent
            ?? throw new InvalidOperationException("The inspector host was not parented into the workbench body.");
        var stagePanel = stage.Parent
            ?? throw new InvalidOperationException("The stage was not parented into its stage panel.");

        AssertTimeline(
            ReferenceEquals(header.Parent, body)
            && ReferenceEquals(stagePanel.Parent, body)
            && ReferenceEquals(panelHost, inspector)
            && !workspaceTabs.Views.Contains(WorkspaceView.ShotDirector)
            && !(bool)(shotDirectorVisibleField.GetValue(form) ?? true),
            "The Shots & Directing workspace was not registered as a hidden right-inspector page.");

        workspaceTabs.SelectedView = WorkspaceView.SceneEditor;
        Application.DoEvents();
        AssertTimeline(
            !(bool)(shotDirectorVisibleField.GetValue(form) ?? true)
            && stagePanel.Left == 0
            && stagePanel.Right == inspector.Left,
            "The director page appeared outside its workspace or did not leave the scene inspector intact.");

        var sceneWorkflowRows = timeline.VisibleTrackRowCount;
        var sceneWorkflowHidesCameraTracks = timeline.ShotTracksHidden;
        AssertTimeline(
            !sceneWorkflowHidesCameraTracks && !timeline.HasShotFilter
            && scene.Timeline.ActiveTabGroupId == AnimationTimeline.AllTabGroupId,
            "Scene & Animation did not open the unified All timeline.");

        workspaceTabs.SelectedView = WorkspaceView.ShotDirector;
        Application.DoEvents();
        AssertTimeline(
            (bool)(shotDirectorVisibleField.GetValue(form) ?? false)
            && shotPanel.Dock == DockStyle.Fill
            && stagePanel.Left == 0
            && stagePanel.Right == inspector.Left
            && shotPanel.Bounds == inspector.DisplayRectangle,
            $"The director workspace did not replace the right inspector page: "
            + $"panel={shotPanel.Bounds}/dock={shotPanel.Dock}/index={inspector.Controls.GetChildIndex(shotPanel)} "
            + $"header={header.Bounds}/dock={header.Dock}/index={body.Controls.GetChildIndex(header)} "
            + $"stage={stagePanel.Bounds}/dock={stagePanel.Dock}/index={body.Controls.GetChildIndex(stagePanel)} "
            + $"inspector={inspector.Bounds}/dock={inspector.Dock}/index={body.Controls.GetChildIndex(inspector)} "
            + $"body={body.ClientSize}.");

        AssertTimeline(
            !timeline.HasShotFilter
            && !timeline.ShotTracksHidden
            && timeline.VisibleTrackRowCount == 2
            && timeline.VisibleTrackRowCount < sceneWorkflowRows
            && workspaceTabs.SelectedView == WorkspaceView.SceneEditor
            && scene.Timeline.ActiveTabGroupId == AnimationTimeline.ShotTabGroupId,
            "The integrated Shots group did not show camera-only rows inside Scene & Animation.");

        AssertTimeline(
            stageControl.ShotFramingGizmoVisible
            && string.Equals(timeline.ActiveTrackId, scene.FindShotTrack(firstShot.Id)?.Id, StringComparison.Ordinal)
            && stageControl.ShotFramingGizmoSettings == firstSettings,
            "Selecting the initial camera timeline row did not show its Stage framing component.");

        AssertTimeline(
            timeline.SelectSingleLayerTarget(secondShot.Id)
            && stageControl.ShotFramingGizmoVisible
            && stageControl.ShotFramingGizmoSettings == secondSettings,
            "Selecting another camera timeline row did not update the Stage framing component.");

        var cameraTrack = scene.FindShotTrack(secondShot.Id)!;
        AssertTimeline(cameraTrack.TabGroupId == AnimationTimeline.ShotTabGroupId
            && !scene.Timeline.SetTrackTabGroup(cameraTrack.Id, AnimationTimeline.DefaultTabGroupId)
            && !scene.Timeline.SetTrackTabGroup(scene.Timeline.FindTrackByTargetId(scene.Layers[0].Id)!.Id, AnimationTimeline.ShotTabGroupId),
            "Camera and scene-layer group membership was not protected.");
        timeline.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
        scene.Timeline.SetTabGroupOrder(scene.Timeline.TabGroups.Select(group => group.Id).Reverse().ToArray());
        var visibleRows = (IEnumerable<int>)RequireMethod(typeof(TimelineStrip), "VisibleTrackIndices", Type.EmptyTypes).Invoke(timeline, null)!;
        AssertTimeline(visibleRows.Take(2).All(index => scene.FindShot(scene.Timeline.Tracks[index].TargetId) is not null)
            && timeline.VisibleTrackRowCount == sceneWorkflowRows,
            "Camera rows did not remain pinned above regular groups in All.");
        timeline.SelectSingleLayerTarget(scene.Layers[0].Id);
        AssertTimeline(!(bool)shotDirectorVisibleField.GetValue(form)! && !stageControl.ShotFramingGizmoVisible,
            "Selecting a regular layer did not restore the scene inspector.");

        var removeLayers = RequireMethod(typeof(MainForm), "RemoveTimelineLayers", Type.EmptyTypes);
        var undoRemoval = RequireMethod(typeof(MainForm), "UndoLastEdit", Type.EmptyTypes);
        var openLayerMenu = RequireMethod(typeof(TimelineStrip), "HandleLayerContextMenuOpening");
        var removeMenuItem = (ToolStripMenuItem)RequireField(typeof(TimelineStrip), "_removeLayersMenuItem").GetValue(timeline)!;
        var sceneLayerCount = scene.Layers.Count;
        timeline.SelectSingleLayerTarget(secondShot.Id);
        var menuOpening = new System.ComponentModel.CancelEventArgs();
        openLayerMenu.Invoke(timeline, [null, menuOpening]);
        AssertTimeline(!menuOpening.Cancel && removeMenuItem.Enabled,
            "Camera row deletion was disabled in All.");
        removeLayers.Invoke(form, null);
        AssertTimeline(scene.FindShot(secondShot.Id) is null && scene.FindShotTrack(secondShot.Id) is null
            && scene.Layers.Count == sceneLayerCount && scene.FindShot(firstShot.Id) is not null,
            "Deleting a camera in All did not remove only its camera and track.");

        timeline.SetActiveTabGroup(AnimationTimeline.ShotTabGroupId);
        timeline.SelectSingleLayerTarget(firstShot.Id);
        menuOpening = new System.ComponentModel.CancelEventArgs();
        openLayerMenu.Invoke(timeline, [null, menuOpening]);
        AssertTimeline(!menuOpening.Cancel && removeMenuItem.Enabled,
            "Camera row deletion was disabled in Shots.");
        removeLayers.Invoke(form, null);
        AssertTimeline(scene.ShotCount == 0 && timeline.VisibleTrackRowCount == 0
            && scene.Layers.Count == sceneLayerCount
            && scene.Timeline.TabGroups.Any(group => group.Id == AnimationTimeline.ShotTabGroupId),
            "Deleting the final camera removed scene layers or the built-in Shots group.");
        AssertTimeline(undoRemoval.Invoke(form, null) is true
            && scene.FindShot(firstShot.Id) is not null && scene.FindShotTrack(firstShot.Id) is not null
            && scene.TryEvaluateShotSettings(firstShot.Id, 0, out var restoredFirstSettings)
            && restoredFirstSettings == firstSettings,
            "Undo did not restore the final camera and its framing.");
        AssertTimeline(undoRemoval.Invoke(form, null) is true
            && scene.FindShot(secondShot.Id) is not null && scene.FindShotTrack(secondShot.Id) is not null
            && scene.TryEvaluateShotSettings(secondShot.Id, 0, out var restoredSecondSettings)
            && restoredSecondSettings == secondSettings,
            "Undo did not restore the camera deleted from All.");

        workspaceTabs.SelectedView = WorkspaceView.BasicDrawing;
        Application.DoEvents();
        AssertTimeline(
            !(bool)(shotDirectorVisibleField.GetValue(form) ?? true)
            && stagePanel.Left == 0,
            "The stage did not reclaim the workbench width after leaving the shot workspace.");
        // Leaving the scene workspaces must release the camera-row suppression, otherwise camera
        // rows would stay hidden the next time Scene & Animation is shown.
        AssertTimeline(
            !timeline.HasShotFilter,
            "Leaving the scene workspaces kept the camera-only timeline filter active.");
    }

    private static void RunV2DPlayerRegression()
    {
        var png = new AnimationExportSettings(AnimationExportFormat.PngSequence, new Size(320, 180),
            10, 39, 60m, true, 0, null, "camera", 30m);
        var preview = png with { IsPreview = true };
        var (frame, elapsed) = preview.GetTimelineSample(1);
        AssertTimeline(png.FrameCount == 30 && png.GetTimelineSample(1) == (11, 0d)
            && preview.FrameCount == 60 && frame == 10 && Math.Abs(elapsed - 1d / 60) < 1e-10
            && preview.GetTimelineSample(59).Frame == 39
            && (preview with { Fps = 12m }).FrameCount == 12
            && (preview with { CameraId = null, Fps = 30m }).FrameCount == 30,
            "The player must sample the selected camera rate without retiming source PNG exports.");

        var drawn = new List<int>();
        var session = new V2DPlayerSession(player => AnimationExport.RunOnStaAsync(() =>
            player.Serve(index =>
            {
                drawn.Add(index);
                var bitmap = new Bitmap(1, 1);
                bitmap.SetPixel(0, 0, Color.FromArgb(255, index, 0, 0));
                return bitmap;
            }, null), CancellationToken.None, interactive: true));
        try
        {
            foreach (var index in new[] { 0, 59, 1, 0 })
            {
                using var bitmap = session.ReadAsync(index).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                AssertTimeline(bitmap.GetPixel(0, 0).R == index, "V2D Player returned a stale frame after seeking.");
            }
        }
        finally { session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult(); }
        AssertTimeline(drawn.SequenceEqual([0, 59, 1, 0]), "Quick preview rendered unrequested frames.");

        var directory = Directory.CreateTempSubdirectory("v2d-player-test-");
        try
        {
            // Odd dimensions exercise a shorter final band. A discarded seek must
            // not let the next decode overwrite the still-visible bitmap.
            var size = new Size(513, 257);
            var cache = new PreviewFrameCache(directory.FullName, size);
            using var source = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            var colors = new[] { Color.FromArgb(128, 255, 0, 0), Color.Blue, Color.Lime };
            for (var i = 0; i < colors.Length; i++)
            {
                source.SetPixel(512, 256, colors[i]);
                cache.Write(i, source, CancellationToken.None);
            }
            using var front = cache.ReadAsync(0, null).GetAwaiter().GetResult();
            cache.ReadAsync(1, front).GetAwaiter().GetResult().Dispose();
            using var next = cache.ReadAsync(2, front).GetAwaiter().GetResult();
            AssertTimeline(front.GetPixel(512, 256).ToArgb() == colors[0].ToArgb()
                && next.GetPixel(512, 256).ToArgb() == colors[2].ToArgb()
                && next.GetPixel(0, 0).A == 0, "Preview cache corrupted alpha or reused the displayed frame.");
        }
        finally { directory.Delete(recursive: true); }
    }

    private static void RunSceneShotTimelineRegression()
    {
        var project = VectorProject.CreateEmpty();
        var scene = project.Scenes[0];
        var layer = scene.Layers[0];
        var sceneLayerTrack = scene.Timeline.FindTrackByTargetId(layer.Id)
            ?? throw new InvalidOperationException("Shot timeline regression lost the scene layer track.");
        scene.Timeline.SetTrackDuration(sceneLayerTrack.Id, AnimationTimeline.DefaultDuration);
        var shot = scene.AddShot("Camera", 30, "Shot framing", [layer.Id]);
        var secondaryShot = scene.AddShot("Camera B", 30, "Second capture", null);
        AssertTimeline(
            !scene.TryExtendTimelineToShotSequence()
            && scene.FindShotTrack(shot.Id) is { } initialTrack
            && scene.FindShotTrack(secondaryShot.Id) is { } secondaryTrack
            && initialTrack.Id != secondaryTrack.Id
            && initialTrack.TargetId == shot.Id
            && secondaryTrack.TargetId == secondaryShot.Id
            && initialTrack.Duration == secondaryTrack.Duration
            && initialTrack.Keyframes.Any(keyframe => keyframe.Frame == 0
                && keyframe.Kind == TimelineKeyframeKind.Populated)
            && secondaryTrack.Keyframes.Any(keyframe => keyframe.Frame == 0
                && keyframe.Kind == TimelineKeyframeKind.Populated)
            && scene.TryEvaluateShotSettings(shot.Id, 0, out var initialSettings)
            && initialSettings == SceneShotSettings.Default,
            "Independent cameras did not receive separate populated tracks over the one scene.");

        var startSettings = new SceneShotSettings(
            CameraProjection.Perspective,
            new Vector3(-120f, 60f, -800f),
            new Vector3(10f, -15f, 0f),
            85f,
            28_000f);
        var frameZeroUpdated = scene.UpdateShotAtFrame(shot.Id, 0, startSettings);
        var heldEvaluated = scene.TryEvaluateShotSettings(shot.Id, 12, out var held);
        AssertTimeline(
            frameZeroUpdated
            && heldEvaluated
            && held == startSettings,
            "Shot framing edits did not write the held frame-zero state.");

        AssertTimeline(
            scene.InsertShotTimelineBlankKeyframe(shot.Id, 6)
            && !scene.TryEvaluateShotSettings(shot.Id, 6, out _),
            "A blank shot keyframe still reported framing content.");
        AssertTimeline(
            TimelineStrip.ResolveDisplayedKeyframeKind(scene, shot.Id, TimelineKeyframeKind.Populated, 0)
                == TimelineKeyframeKind.Populated
            && TimelineStrip.ResolveDisplayedKeyframeKind(scene, shot.Id, TimelineKeyframeKind.Blank, 6)
                == TimelineKeyframeKind.Blank,
            "Camera keys did not display the track's populated and blank exposure kinds.");
        AssertTimeline(
            scene.ClearShotTimelineKeyframe(shot.Id, 6)
            && scene.TryEvaluateShotSettings(shot.Id, 6, out var inherited)
            && inherited == startSettings,
            "Clearing a shot keyframe did not restore the inherited framing.");

        var durationBeforeInsert = scene.FindShotTrack(shot.Id)!.Duration;
        AssertTimeline(
            scene.InsertShotTimelineFrame(shot.Id, 4, 3)
            && scene.FindShotTrack(shot.Id)!.Duration == durationBeforeInsert + 3
            && scene.TryEvaluateShotSettings(shot.Id, 15, out var afterInsert)
            && afterInsert == startSettings,
            "Inserting shot frames did not move the framing keyframes with the exposure.");

        var endSettings = new SceneShotSettings(
            CameraProjection.Perspective,
            new Vector3(240f, -90f, -420f),
            new Vector3(35f, 20f, 90f),
            135f,
            24_000f);
        var keyframeInserted = scene.InsertShotTimelineKeyframe(shot.Id, 20);
        var endUpdated = scene.UpdateShotAtFrame(shot.Id, 20, endSettings);
        var tweenCreated = scene.TryCreateTimelineTween(shot.Id, 0, 20, TimelineTweenKind.Classic, out var tweenError);
        var midpointEvaluated = scene.TryEvaluateShotSettings(shot.Id, 10, out var midpoint);
        var shotTrack = scene.FindShotTrack(shot.Id)
            ?? throw new InvalidOperationException("Shot timeline regression lost the camera track after creating its tween.");
        AssertTimeline(
            keyframeInserted && endUpdated && tweenCreated && string.IsNullOrEmpty(tweenError) && midpointEvaluated,
            $"A shot column could not create a Classic framing tween ({tweenError}).");
        AssertTimeline(
            TimelineStrip.ShouldDisplayKeyframeMarker(shotTrack, shotTrack.EvaluateExposure(0), 0)
            && TimelineStrip.ShouldDisplayKeyframeMarker(shotTrack, shotTrack.EvaluateExposure(20), 20)
            && Enumerable.Range(1, 19).All(frame =>
                !TimelineStrip.ShouldDisplayKeyframeMarker(shotTrack, shotTrack.EvaluateExposure(frame), frame)),
            "The camera tween timeline exposed materialized intermediate frames as keyframe markers.");
        var expectedMidpoint = SceneShotSettings.Interpolate(startSettings, endSettings, 0.5f);
        AssertTimeline(
            midpoint == expectedMidpoint
            && SceneShotSettings.Interpolate(startSettings, endSettings, 0f) == startSettings
            && SceneShotSettings.Interpolate(startSettings, endSettings, 1f) == endSettings,
            $"A shot framing tween did not evaluate its midpoint ({midpoint} vs {expectedMidpoint}).");

        var curveReplaced = scene.ReplaceTimelineTweenCurve(
            shot.Id,
            0,
            20,
            [
                new TweenCurveAnchor(0, 0),
                new TweenCurveAnchor(0.5f, 0.25f),
                new TweenCurveAnchor(1, 1)
            ]);
        var easedSpan = scene.FindShotTrack(shot.Id)!.EvaluateTween(10);
        var easedEvaluated = scene.TryEvaluateShotSettings(shot.Id, 10, out var eased);
        AssertTimeline(
            curveReplaced
            && easedSpan is { Kind: TimelineTweenKind.Classic } span
            && Math.Abs(span.ProgressAt(10) - 0.25f) < 0.0005f
            && easedEvaluated
            && eased == SceneShotSettings.Interpolate(startSettings, endSettings, span.ProgressAt(10)),
            "Changing a shot tween curve did not rematerialize the framing frames.");

        var curve = easedSpan!.Value;
        AssertTimeline(
            shot.PlaybackFps == 60m && secondaryShot.PlaybackFps == 60m
            && scene.TryEvaluateShotPlaybackSettings(shot.Id, 10, 1d / 60, 30m, out var subframe)
            && subframe == SceneShotSettings.Interpolate(startSettings, endSettings, curve.ProgressAtNormalized(10.5f / 20))
            && scene.UpdateShotPlaybackFps(shot.Id, 12m)
            && !scene.UpdateShotPlaybackFps(shot.Id, 0m)
            && secondaryShot.PlaybackFps == 60m
            && scene.TryEvaluateShotPlaybackSettings(shot.Id, 11, 0, 30m, out var heldCameraSample)
            && heldCameraSample == eased
            && scene.TryEvaluateShotPlaybackSettings(shot.Id, 20, 0, 30m, out var exactEnd)
            && exactEnd == endSettings,
            "Camera playback did not independently sample the easing curve between frames and reach its exact endpoint.");

        AssertTimeline(
            scene.RemoveTimelineTween(shot.Id, 0, 20)
            && scene.FindShotTrack(shot.Id)!.Tweens.Count == 0
            && scene.FindShotTrack(shot.Id)!.Keyframes.All(keyframe =>
                keyframe.Frame is 0 or 20)
            && scene.TryEvaluateShotSettings(shot.Id, 20, out var afterRemoval)
            && afterRemoval == endSettings,
            "Removing a shot tween did not clear its intermediate framing keyframes.");

        var removedShotFrames = scene.RemoveShotTimelineFrame(shot.Id, 4, 3);
        var removedShotTrack = scene.FindShotTrack(shot.Id);
        var beforeEndEvaluated = scene.TryEvaluateShotSettings(shot.Id, 16, out var beforeEndKey);
        var shiftedEndEvaluated = scene.TryEvaluateShotSettings(shot.Id, 17, out var shiftedEndKey);
        AssertTimeline(
            removedShotFrames
            && removedShotTrack!.Duration == durationBeforeInsert
            && beforeEndEvaluated
            && beforeEndKey == startSettings
            && shiftedEndEvaluated
            && shiftedEndKey == endSettings,
            "Removing shot frames did not shift the framing keyframes with the exposure.");

        var secondaryStart = new SceneShotSettings(
            CameraProjection.Orthographic,
            new Vector3(30f, 40f, 500f),
            new Vector3(0f, 20f, 35f),
            50f,
            12_000f);
        var secondaryEnd = new SceneShotSettings(
            CameraProjection.Orthographic,
            new Vector3(-60f, 80f, 900f),
            new Vector3(-10f, 40f, 75f),
            70f,
            6_000f);
        var secondaryTweenError = string.Empty;
        AssertTimeline(
            scene.UpdateShotAtFrame(secondaryShot.Id, 0, secondaryStart)
            && scene.InsertShotTimelineKeyframe(secondaryShot.Id, 20)
            && scene.UpdateShotAtFrame(secondaryShot.Id, 20, secondaryEnd)
            && scene.TryCreateTimelineTween(secondaryShot.Id, 0, 20, TimelineTweenKind.Classic, out secondaryTweenError)
            && scene.TryEvaluateShotSettings(secondaryShot.Id, 10, out var secondaryMid)
            && secondaryMid.Projection == CameraProjection.Orthographic
            && secondaryMid.FocalLength > secondaryStart.FocalLength
            && secondaryMid.OrthographicSize < secondaryStart.OrthographicSize
            && scene.FindShotTrack(shot.Id)!.TargetId == shot.Id,
            $"The second camera did not preserve orthographic XYZ/focal/size tweening independently ({secondaryTweenError}).");

        RunSceneShotTimelineVisualRegression();
        Console.WriteLine("scene_shot_timeline_regression=ok");
    }

    private static void RunSceneShotTimelineVisualRegression()
    {
        var project = VectorProject.CreateEmpty();
        var scene = project.Scenes[0];
        var shot = scene.AddShot("Camera visual", 20, null, null);
        scene.SynchronizeTimelineTracks();
        var start = SceneShotSettings.Default with
        {
            X = -120f,
            FocalLength = 35f
        };
        var end = SceneShotSettings.Default with
        {
            X = 180f,
            FocalLength = 120f
        };
        var tweenError = string.Empty;
        AssertTimeline(
            scene.UpdateShotAtFrame(shot.Id, 0, start)
            && scene.InsertShotTimelineKeyframe(shot.Id, 16)
            && scene.UpdateShotAtFrame(shot.Id, 16, end)
            && scene.TryCreateTimelineTween(shot.Id, 0, 16, TimelineTweenKind.Classic, out tweenError),
            $"Camera timeline visual regression could not create its tween ({tweenError}).");

        var track = scene.FindShotTrack(shot.Id)
            ?? throw new InvalidOperationException("Camera timeline visual regression lost its track.");
        using var host = new Form
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
            ClientSize = new Size(760, 240)
        };
        using var strip = new TimelineStrip(scene) { Dock = DockStyle.Fill };
        host.Controls.Add(strip);
        strip.ApplyShotFilter(shot.Id, [shot.Id], scene.GetShotRanges());
        strip.SelectSingleFrame(track.Id, 8);
        host.Show();
        Application.DoEvents();

        var layout = RequireMethod(typeof(TimelineStrip), "CreateLayout", Type.EmptyTypes).Invoke(strip, null)!;
        var trackLeft = (int)layout.GetType().GetProperty("TrackLeft")!.GetValue(layout)!;
        var rowTop = (int)layout.GetType().GetProperty("RowTop")!.GetValue(layout)!;
        Func<int, int> frameCenter = frame => trackLeft + frame * strip.FrameWidth + strip.FrameWidth / 2;
        var rowCenter = rowTop + strip.FrameHeight / 2;
        using var bitmap = new Bitmap(760, 240);
        strip.DrawToBitmap(bitmap, strip.ClientRectangle);
        var bandPixel = bitmap.GetPixel(frameCenter(7), rowCenter + 1);
        var exposurePixel = bitmap.GetPixel(frameCenter(7), rowTop + 2);

        var captureDirectory = Environment.GetEnvironmentVariable("VECTOR_BENCH_TIMELINE_CAPTURE_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(captureDirectory))
        {
            Directory.CreateDirectory(captureDirectory);
            bitmap.Save(Path.Combine(captureDirectory, "scene-shot-tween.png"));
        }

        AssertTimeline(
            bandPixel.ToArgb() != exposurePixel.ToArgb(),
            "The camera tween band did not produce a distinct visual lane in the rendered timeline.");

        Console.WriteLine("scene_shot_tween_visual=ok");
    }

    private static void RunSceneShotTimelineFilterRegression()
    {
        var project = VectorProject.CreateEmpty();
        var scene = project.AddScene("Shot filter scene");
        var firstLayer = scene.Layers[0];
        var secondLayer = scene.AddLayer(project, "Layer B");
        var thirdLayer = scene.AddLayer(project, "Layer C");
        var firstShot = scene.AddShot("First shot", 10, null, [firstLayer.Id]);
        scene.AddShot("Second shot", 10, null, [secondLayer.Id, thirdLayer.Id]);
        var firstShotTrack = scene.FindShotTrack(firstShot.Id)
            ?? throw new InvalidOperationException("Shot filter regression lost the first camera track.");
        var filterTweenEnd = SceneShotSettings.Default with
        {
            X = 240f,
            FocalLength = 120f,
            OrthographicSize = 12_000f
        };
        var filterTweenError = string.Empty;
        AssertTimeline(
            scene.InsertShotTimelineKeyframe(firstShot.Id, 9)
            && scene.UpdateShotAtFrame(firstShot.Id, 9, filterTweenEnd)
            && scene.TryCreateTimelineTween(firstShot.Id, 0, 9, TimelineTweenKind.Classic, out filterTweenError),
            $"Shot filter regression could not prepare a camera tween ({filterTweenError}).");

        using var strip = new TimelineStrip(scene);
        strip.SetActiveTabGroup(AnimationTimeline.AllTabGroupId);
        var allRows = strip.VisibleTrackRowCount;
        strip.SelectSingleLayerTarget(firstShot.Id, notifyActiveLayerChanged: false);
        var cameraTrackSelected = string.Equals(strip.ActiveTrackId, firstShotTrack.Id, StringComparison.Ordinal);
        var cameraTrackIds = scene.Shots.Select(shot => shot.Id).ToArray();
        var getVisibleTrackIndices = RequireMethod(typeof(TimelineStrip), "VisibleTrackIndices", Type.EmptyTypes);
        strip.ApplyShotFilter(firstShot.Id, cameraTrackIds, scene.GetShotRanges());
        var filteredRows = strip.VisibleTrackRowCount;
        var directorFilterActive = strip.HasShotFilter;
        var filteredTrackIndices = ((IEnumerable<int>)getVisibleTrackIndices.Invoke(strip, null)!).ToArray();
        var filteredTracksAreCameras = filteredTrackIndices.All(index =>
            cameraTrackIds.Contains(scene.Timeline.Tracks[index].TargetId, StringComparer.Ordinal));
        strip.SelectSingleFrame(firstShotTrack.Id, 4);
        var cameraTweenSelected = strip.SelectedTween is
        {
            TrackId: var selectedTrackId,
            StartFrame: 0,
            EndFrame: 9
        } && string.Equals(selectedTrackId, firstShotTrack.Id, StringComparison.Ordinal);
        var ordinaryTrack = scene.Timeline.FindTrackByTargetId(firstLayer.Id)
            ?? throw new InvalidOperationException("Shot filter regression lost an ordinary layer track.");
        var cameraSelectionBeforeOrdinaryTarget = strip.SelectedFrameCells.ToArray();
        var ordinaryTargetRejected = !strip.SelectSingleLayerTarget(firstLayer.Id, notifyActiveLayerChanged: false)
            && string.Equals(strip.ActiveTrackId, firstShotTrack.Id, StringComparison.Ordinal);
        strip.SelectSingleFrame(ordinaryTrack.Id, 4);
        var ordinaryFrameRejected = strip.SelectedFrameCells.SequenceEqual(cameraSelectionBeforeOrdinaryTarget);
        strip.ApplyShotFilter(
            firstShot.Id,
            [firstShot.Id],
            scene.GetShotRanges());
        var singleCameraRows = strip.VisibleTrackRowCount;
        var keptRanges = strip.ShotRanges.Length;
        strip.ApplyShotFilter(null, null, null);
        var clearedRows = strip.VisibleTrackRowCount;
        strip.ApplyShotFilter(null, null, null, hideShotTracks: true);
        var sceneWorkflowRows = strip.VisibleTrackRowCount;
        var sceneWorkflowTrackIndices = ((IEnumerable<int>)getVisibleTrackIndices.Invoke(strip, null)!).ToArray();
        var sceneWorkflowTracksAreLayers = sceneWorkflowTrackIndices.Length == 3
            && sceneWorkflowTrackIndices.All(index =>
                !cameraTrackIds.Contains(scene.Timeline.Tracks[index].TargetId, StringComparer.Ordinal));
        var sceneWorkflowCameraTargetRejected =
            !strip.SelectSingleLayerTarget(firstShot.Id, notifyActiveLayerChanged: false);
        var sceneWorkflowActiveTrackIsLayer = sceneWorkflowTrackIndices.Any(index =>
            string.Equals(
                scene.Timeline.Tracks[index].Id,
                strip.ActiveTrackId,
                StringComparison.Ordinal));
        strip.ApplyShotFilter(null, null, null);
        var restoredAfterSceneWorkflowRows = strip.VisibleTrackRowCount;
        AssertTimeline(
            // Three element layers plus two independent camera tracks.
            allRows == 5
            && filteredRows == 2
            && singleCameraRows == 1
            && clearedRows == allRows
            && sceneWorkflowRows == 3
            && sceneWorkflowTracksAreLayers
            && sceneWorkflowCameraTargetRejected
            && sceneWorkflowActiveTrackIsLayer
            && restoredAfterSceneWorkflowRows == allRows
            && keptRanges == 2
            && cameraTrackSelected
            && directorFilterActive
            && filteredTracksAreCameras
            && cameraTweenSelected
            && ordinaryTargetRejected
            && ordinaryFrameRejected
            && !strip.HasShotFilter
            && !strip.ShotTracksHidden
            && strip.ActiveShotId is null
            && TimelineStrip.ResolveShotVisibleColumns(0, 9, 0, 20) == (0, 10)
            && TimelineStrip.ResolveShotVisibleColumns(0, 9, 6, 20) == (0, 4)
            && TimelineStrip.ResolveShotVisibleColumns(20, 29, 0, 20) == (0, 0),
            "The director timeline did not isolate camera tracks or restore the scene workflow without camera rows.");
    }

    private static void RunSceneShotPersistenceRegression()
    {
        var project = VectorProject.CreateEmpty();
        var scene = project.Scenes[0];
        var firstLayer = scene.Layers[0];
        var secondLayer = scene.AddLayer(project, "Second");
        scene.AddShot("Open", 18, "Fade in", [firstLayer.Id]);
        scene.AddShot("Beat", 9, "Impact", [secondLayer.Id]);
        scene.Shots[0].SetSettingsAtFrame(0, SceneShotSettings.Default with { AspectRatio = SceneShotAspectRatio.Portrait9To16 });
        scene.InsertShotTimelineKeyframe(scene.Shots[0].Id, 12);
        scene.UpdateShotAtFrame(scene.Shots[0].Id, 12, SceneShotSettings.Default with { AspectRatio = SceneShotAspectRatio.Square1To1 });
        scene.UpdateShotMicroMotion(scene.Shots[0].Id,
            new SceneShotMicroMotionSettings { Enabled = true, HorizontalPercent = 0.6f, Speed = 1.4f, Seed = 73 });
        scene.UpdateShotPlaybackFps(scene.Shots[0].Id, 23.98m);
        var legacyShot = System.Text.Json.JsonSerializer.Deserialize<SceneShotSnapshot>("{}");
        AssertTimeline(legacyShot?.PlaybackFps == 60m, "A legacy camera without an FPS field did not default to 60 FPS.");

        var restartRestored = VectorProject.RestoreRestartSnapshot(
            EditorRestartStore.RoundTripProjectSnapshot(project.CreateRestartSnapshot()));
        AssertSceneShotPersistence(
            restartRestored.Scenes.Single(item => item.Id == scene.Id),
            "Editor restart JSON");

        var temporaryRoot = CreateTemporaryDirectory("scene-shot-regression");
        var manifestPath = Path.Combine(temporaryRoot, "SceneShots.v2dProject");
        try
        {
            ProjectVaultStore.Save(project, manifestPath);
            var vaultRestored = ProjectVaultStore.Load(manifestPath);
            AssertSceneShotPersistence(
                vaultRestored.Scenes.Single(item => item.Id == scene.Id),
                "Project Vault");
        }
        finally
        {
            DeleteTemporaryDirectory(temporaryRoot);
        }
    }

    private static void RunShotParallaxModelRegression()
    {
        var settings = SceneShotSettings.Default with
        {
            Kind = SceneShotCameraKind.TwoD, X = 100, Y = 200,
            Parallax = new SceneShotParallaxSettings { Enabled = true }
        };
        var effect = settings.Parallax;
        foreach (var depth in new[] { -900f, -500f, 0f, 1000f })
        {
            AssertTimeline(effect.ResolveTransform(settings, depth, settings) == Matrix4x4.Identity,
                "Layer depth changed the starting camera composition.");
            var uncompensated = (effect with { KeepSize = false }).ResolveTransform(settings, depth, settings);
            var expectedScale = Math.Clamp((effect.ReferenceZ - settings.Z) / (depth - settings.Z), 0.01f, 100f);
            var anchorPoint = Vector3.Transform(new Vector3(settings.X, settings.Y, 0), uncompensated);
            AssertTimeline(Math.Abs(uncompensated.M11 - expectedScale) < 0.0001f
                && Vector3.Distance(anchorPoint, new Vector3(settings.X, settings.Y, 0)) < 0.001f,
                "Disabling keep-size did not restore depth scale around the camera anchor.");
        }
        var pannedFromAnchor = settings with { X = settings.X + 100, Y = settings.Y + 200 };
        AssertTimeline(effect.ResolveTransform(pannedFromAnchor, -500, settings).M41 < 0
            && effect.ResolveTransform(pannedFromAnchor, 1000, settings).M41 > 0,
            "Relative camera motion lost near/far parallax response.");
        var near = effect.ResolveTransform(settings, -500);
        var far = effect.ResolveTransform(settings, 1000);
        AssertTimeline(near.M11 == 1 && far.M11 == 1 && near.M41 < 0 && far.M41 > 0
            && near.M42 < 0 && far.M42 > 0, "Keep-size parallax lost near/far directional response.");
        AssertTimeline(effect.ResolveTransform(settings, 0) == Matrix4x4.Identity
            && (effect with { Enabled = false }).ResolveTransform(settings, -500) == Matrix4x4.Identity
            && (effect with { Strength = 0 }).ResolveTransform(settings, -500) == Matrix4x4.Identity,
            "Reference, disabled or zero-strength parallax changed the scene.");
        var horizontalOnly = (effect with { VerticalResponse = 0 }).ResolveTransform(settings, -500);
        AssertTimeline(horizontalOnly.M42 == 0 && horizontalOnly.M41 == near.M41,
            "Horizontal and vertical parallax responses were coupled.");
        var moved = settings with { Z = -750 };
        var dolly = effect.ResolveTransform(moved, -500);
        var noDolly = (effect with { DollyScaling = false }).ResolveTransform(moved, -500);
        AssertTimeline(dolly.M11 > 1 && noDolly.M11 == 1,
            "Dolly scaling did not respect the keep-size baseline or toggle.");
        var guarded = effect.ResolveTransform(settings, settings.Z - 100);
        AssertTimeline(float.IsFinite(guarded.M11) && guarded.M11 > 0 && guarded.M11 <= 100,
            "A depth crossing the camera inverted or overflowed parallax.");
        var end = settings with { Parallax = effect with
        {
            Enabled = false, Strength = 2, HorizontalResponse = 0, VerticalResponse = 0.5f,
            ReferenceZ = 100, KeepSize = false
        } };
        var midpoint = SceneShotSettings.Interpolate(settings, end, 0.5f);
        AssertTimeline(midpoint.Parallax.Enabled && midpoint.Parallax.KeepSize
            && midpoint.Parallax.Strength == 1.5f && midpoint.Parallax.HorizontalResponse == 0.5f
            && midpoint.Parallax.ReferenceZ == 50
            && SceneShotSettings.Interpolate(settings, end, 1).Parallax == end.Parallax,
            "Parallax tween scalars or discrete endpoint settings were lost.");
        var legacy = System.Text.Json.JsonSerializer.Deserialize<SceneShotSettings>("""{"X":0,"Y":0,"Zoom":1}""");
        AssertTimeline(!legacy.Parallax.Enabled && legacy.Parallax.Strength == 1
            && legacy.Parallax.KeepSize, "Legacy cameras did not receive safe disabled parallax defaults.");
        AssertTimeline(!(settings with { Parallax = effect with { Strength = float.NaN } }).IsValid,
            "Invalid parallax settings crossed the camera validation boundary.");
        using (var panel = new ShotDirectorPanel { Size = new Size(400, 900) })
        {
            panel.Bind(new ShotDirectorState
            {
                IsAvailable = true, ActiveShotId = "parallax",
                Shots = [new ShotDirectorItem { Id = "parallax", Name = "Parallax", Framing = settings, FramingEditable = true }],
                ParallaxLayers = [new CameraParallaxLayer("layer", "Depth", Color.Red.ToArgb(), -500, true)]
            });
            AssertTimeline(panel.ParallaxEditor.Width > 100 && panel.ParallaxEditor.Top > 100,
                "Binding a planar camera left its parallax inspector unlaid out.");
            var committed = settings;
            panel.ShotFramingCommitted += (_, eventArgs) => committed = eventArgs.Settings;
            ((ModernNumericUpDown)RequireField(typeof(ShotDirectorPanel), "_positionX").GetValue(panel)!).Value = 300;
            AssertTimeline(committed.Parallax == effect,
                "Editing ordinary camera fields discarded parallax settings.");
            var editor = panel.ParallaxEditor;
            var changedDepth = float.NaN;
            editor.LayerChanged += (_, eventArgs) => changedDepth = eventArgs.Depth;
            editor.Bind("parallax", 0, settings,
                [new CameraParallaxLayer("layer", "Depth", Color.Red.ToArgb(), -1500, true)]);
            var layerRows = (System.Collections.IEnumerable)RequireField(typeof(CameraParallaxPanel), "_rows").GetValue(editor)!;
            var layerRow = layerRows.Cast<object>().Single();
            var participation = (CheckBox)layerRow.GetType().GetProperty("Toggle")!.GetValue(layerRow)!;
            participation.Checked = false;
            AssertTimeline(changedDepth == -1500,
                "Disabling layer participation unexpectedly clamped its authored depth.");
            editor.Bind("parallax", 0, settings with { Parallax = effect with { Enabled = false } },
                [new CameraParallaxLayer("layer", "Depth", Color.Red.ToArgb(), -1500, true)]);
            RequireMethod(typeof(CameraParallaxPanel), "ChangeDepth").Invoke(editor, ["layer", -1600f, null]);
            AssertTimeline(changedDepth == -1600,
                "An inactive parallax effect prevented editing a layer behind the camera.");
            float? editedCameraZ = null;
            var editedParallax = effect with { Enabled = false };
            editor.SettingsChanged += (_, eventArgs) =>
            {
                editedCameraZ = eventArgs.CameraZ;
                editedParallax = eventArgs.Settings;
            };
            RequireMethod(typeof(CameraParallaxPanel), "ChangeDepth").Invoke(editor, ["", 100f, null]);
            AssertTimeline(editedCameraZ == 100,
                "An inactive parallax effect constrained camera depth to the reference plane.");
            var resized = settings with
            {
                Z = 100, FocalLength = 125, Zoom = 2.5f, Parallax = effect with { Enabled = false }
            };
            editor.Bind("parallax", 0, resized,
                [new CameraParallaxLayer("layer", "Depth", Color.Red.ToArgb(), -1500, true)]);
            ((CheckBox)RequireField(typeof(CameraParallaxPanel), "_enabled").GetValue(editor)!).Checked = true;
            AssertTimeline(editedCameraZ is null && editedParallax.Enabled,
                "Enabling parallax with saved layer depths requested a camera move.");
        }

        var project = VectorProject.CreateEmpty();
        var scene = project.Scenes[0];
        var layer = scene.Layers[0];
        var mask = scene.AddMaskLayer(project, layer.Id);
        AssertTimeline(mask is not null && scene.SetLayerParallax(layer.Id, -500, true)
            && mask.ParallaxDepth == -500, "Mask depth did not follow content depth.");
        var snapshot = scene.CreateLayerSnapshot();
        scene.SetLayerParallax(layer.Id, 1200, false);
        scene.RestoreLayerSnapshot(snapshot);
        AssertTimeline(scene.FindLayer(layer.Id)?.ParallaxDepth == -500
            && scene.FindLayer(layer.Id)?.ParallaxEnabled == true
            && scene.Layers.Select(item => item.Id).SequenceEqual(snapshot.Layers.Select(item => item.Id)),
            "Layer parallax snapshot changed identity, depth or paint order.");
        var camera = scene.AddShot("Parallax", scene.FrameCount);
        camera.SetSettingsAtFrame(0, settings);
        var otherCamera = scene.AddShot("Reference Plane", scene.FrameCount);
        AssertTimeline(scene.SetShotFramingAlignmentLayer(camera.Id, layer.Id)
            && !scene.SetShotFramingAlignmentLayer(camera.Id, "missing-layer"),
            "Framing alignment must refer to a participating scene layer.");
        AssertTimeline(scene.InsertShotTimelineKeyframe(camera.Id, 12),
            "The parallax persistence fixture could not create its populated camera keyframe.");
        camera.SetSettingsAtFrame(12, settings with { X = 600, Y = -300, Z = -750 });
        AssertTimeline(scene.ResolveShotParallaxAnchor(camera.Id, 12) == settings,
            "Later camera motion replaced the starting parallax anchor.");
        var restarted = settings with { X = 700, Y = -300, Z = -500, FocalLength = 125, Zoom = 2.5f };
        AssertTimeline(scene.UpdateShotAtFrame(camera.Id, 4, settings with { Parallax = effect with { Enabled = false } })
            && scene.UpdateShotAtFrame(camera.Id, 8, restarted), "The fixture could not re-enable parallax.");
        AssertTimeline(scene.ResolveShotParallaxAnchor(camera.Id, 0) == settings
            && scene.ResolveShotParallaxAnchor(camera.Id, 12) == restarted
            && effect.ResolveTransform(restarted, -700, scene.ResolveShotParallaxAnchor(camera.Id, 8)) == Matrix4x4.Identity,
            "Re-enabling parallax did not preserve the new starting composition or its later anchor.");
        var temporaryRoot = CreateTemporaryDirectory("camera-parallax-regression");
        try
        {
            var path = Path.Combine(temporaryRoot, "Parallax.v2dProject");
            ProjectVaultStore.Save(project, path);
            var restored = ProjectVaultStore.Load(path).Scenes.Single(item => item.Id == scene.Id);
            AssertTimeline(restored.ResolveShotParallaxAnchor(camera.Id, 12) == restarted,
                "Reopening the project changed the parallax anchor.");
            AssertTimeline(restored.FindShot(camera.Id)?.Settings.Parallax == effect
                && restored.FindLayer(layer.Id)?.ParallaxDepth == -500,
                "Project round-trip discarded camera or layer parallax.");
            AssertTimeline(restored.FindShot(camera.Id)?.FramingAlignmentLayerId == layer.Id
                && restored.FindShot(otherCamera.Id)?.FramingAlignmentLayerId == "",
                "Project round-trip must preserve each camera's framing alignment independently.");
            using var parallaxPanel = new CameraParallaxPanel();
            var restoredLayer = restored.FindLayer(layer.Id)!;
            parallaxPanel.Bind(camera.Id, 12, restarted,
                [new(restoredLayer.Id, restoredLayer.Name, restoredLayer.ColorArgb, restoredLayer.ParallaxDepth, true)],
                restored.FindShot(camera.Id)!.FramingAlignmentLayerId);
            var selector = (ComboBox)RequireField(typeof(CameraParallaxPanel), "_framingAlignment").GetValue(parallaxPanel)!;
            AssertTimeline(selector.SelectedIndex == 1, "The reopened camera panel must select the saved layer.");
        }
        finally { DeleteTemporaryDirectory(temporaryRoot); }
        Console.WriteLine("camera_parallax_model_regression=ok");
    }

    private static void RunShotParallaxRenderingRegression()
    {
        var project = VectorProject.CreateEmpty();
        var definition = project.Scenes[0];
        var scene = new VectorScene();
        scene.CreateEmpty(frameCount: 1);
        var owners = new SceneCompositionObjectOwner[3];
        var colors = new[] { Color.Red, Color.Lime, Color.DodgerBlue };
        var depths = new[] { -500f, 0f, 1500f };
        for (var index = 0; index < 3; index++)
        {
            var layer = index == 0 ? definition.Layers[0] : definition.AddLayer(project, $"Depth {index}");
            definition.SetLayerParallax(layer.Id, depths[index], true);
            var instance = new DrawingObjectInstanceDefinition
            {
                DrawingObjectId = project.DrawingObjects[0].Id, SceneLayerId = layer.Id
            };
            definition.AddInstance(project, instance);
            owners[index] = new(instance.Id, instance.DrawingObjectId, instance.Id);
            scene.AddObject(0, new PointF(0, (index - 1) * 800), new SizeF(400, 400),
                0, 0, colors[index], 1, ShapeKind.Rectangle);
        }
        var composition = new SceneCompositionResult(owners);
        using var stage = new StageControl(scene) { ClientSize = new Size(720, 480), WorldGridOpacity = 0 };
        stage.SetSceneCompositionResult(composition, scene);
        stage.ConfigureReferenceView(definition, SceneDimension.TwoD);
        var mask = new VectorScene();
        mask.CreateEmpty(frameCount: 1);
        mask.AddObject(0, new PointF(0, -800), new SizeF(400, 400), 0, 0, Color.White, 1, ShapeKind.Rectangle);
        stage.SetSceneCompositionMaskClips([new SceneCompositionMaskClip(scene, mask, 0, new HashSet<int> { 0 })]);
        var settings = SceneShotSettings.Default with
        {
            Kind = SceneShotCameraKind.TwoD, Projection = CameraProjection.Orthographic,
            OrthographicSize = 3200, AspectRatio = SceneShotAspectRatio.Landscape16To9,
            Parallax = new SceneShotParallaxSettings { Enabled = true }
        };
        Bitmap Capture(SceneShotSettings camera)
        {
            AssertTimeline(stage.TryCaptureShotPreview(camera, new Size(640, 360), out var bitmap)
                && bitmap is not null, "Parallax camera preview failed.");
            return bitmap!;
        }
        static double Center(Bitmap bitmap, Color color)
        {
            long sum = 0;
            var count = 0;
            for (var pixelY = 0; pixelY < bitmap.Height; pixelY += 2)
                for (var pixelX = 0; pixelX < bitmap.Width; pixelX += 2)
                    if (bitmap.GetPixel(pixelX, pixelY).ToArgb() == color.ToArgb())
                    {
                        sum += pixelX;
                        count++;
                    }
            AssertTimeline(count > 0, $"Parallax dropped visible {color.Name} content or its mask.");
            return (double)sum / count;
        }
        var view = stage.CaptureViewState();
        var sourceState = stage.CreateShotPreviewSourceState();
        using var start = Capture(settings);
        var moved = settings with { X = 600 };
        using var panned = Capture(moved);
        var nearMovement = Center(start, colors[0]) - Center(panned, colors[0]);
        var referenceMovement = Center(start, colors[1]) - Center(panned, colors[1]);
        var farMovement = Center(start, colors[2]) - Center(panned, colors[2]);
        AssertTimeline(nearMovement > referenceMovement + 20 && referenceMovement > farMovement + 20,
            "Parallax did not move near layers faster and far layers slower.");
        AssertTimeline(stage.CaptureViewState() == view
            && stage.CreateShotPreviewSourceState() == sourceState
            && scene.X.Take(3).All(value => value == 0)
            && composition.ObjectPoses.All(pose => pose == SceneCompositionObjectPose.Identity),
            "Camera parallax mutated authored geometry, composition metadata or editor view.");
        var nearLayer = definition.Layers[0];
        definition.SetLayerParallax(nearLayer.Id, -250, true);
        AssertTimeline(stage.CreateShotPreviewSourceState() != sourceState,
            "Editing layer depth left the camera monitor cache valid.");
        definition.SetLayerParallax(nearLayer.Id, -500, false);
        AssertTimeline(stage.CreateShotPreviewSourceState() != sourceState,
            "Disabling layer participation left the camera monitor cache valid.");
        definition.SetLayerParallax(nearLayer.Id, -500, true);
        AssertTimeline(stage.CreateShotPreviewSourceState() == sourceState,
            "Restoring layer depth and participation failed to restore the preview state.");
        var selectedCamera = definition.AddShot("Selected", definition.FrameCount);
        selectedCamera.SetSettingsAtFrame(0, settings with { X = -900, Z = -1800 });
        stage.SetShotFrameDisplays([new(selectedCamera.Id, selectedCamera.Settings, true)]);
        AssertTimeline(stage.TryCaptureShotPreview(moved, new Size(640, 360), out var explicitAnchorPreview, settings)
            && explicitAnchorPreview is not null, "Explicit camera-anchor preview failed.");
        using (explicitAnchorPreview)
            for (var pixelY = 0; pixelY < panned.Height; pixelY += 4)
                for (var pixelX = 0; pixelX < panned.Width; pixelX += 4)
                    AssertTimeline(panned.GetPixel(pixelX, pixelY) == explicitAnchorPreview!.GetPixel(pixelX, pixelY),
                        "Capturing another camera reused the selected camera's parallax anchor.");
        stage.SetShotFramingGizmo(moved, "Parallax");
        AssertTimeline(stage.TryGetShotFramingGizmoGeometry(out var referenceFrame),
            "Could not resolve the reference-plane camera frame.");
        var farLayer = definition.Layers[2];
        stage.SetShotFramingAlignmentLayer(farLayer.Id);
        AssertTimeline(stage.TryGetShotFramingGizmoGeometry(out var alignedFrame)
            && Math.Abs(alignedFrame.Center.X - referenceFrame.Center.X) > 1,
            "Selecting a far layer did not change the editable framing footprint.");
        definition.SetShotFramingAlignmentLayer(selectedCamera.Id, farLayer.Id);
        var guide = new StageControl.ShotFrameDisplay(selectedCamera.Id, moved, false);
        stage.SetShotFrameDisplays([guide]);
        stage.SetShotFramingAlignmentLayer("");
        AssertTimeline(stage.TryGetShotDisplayFrame(guide, out var passiveFrame)
            && passiveFrame.Corners.SequenceEqual(alignedFrame.Corners),
            "Switching to an artwork layer lost the camera's parallax alignment.");
        stage.SetShotFrameDisplays([guide with { Selected = true }]);
        stage.SetShotFramingAlignmentLayer(farLayer.Id);
        definition.SetShotFramingAlignmentLayer(selectedCamera.Id, "");
        var dragStart = Point.Round(alignedFrame.TopMidpoint);
        var dragEnd = new Point(dragStart.X + 24, dragStart.Y);
        var alignedDrag = stage.ResolveShotFramingDragFromScreen(moved, ShotFramingHandleKind.Body,
            dragEnd, dragStart, alignedFrame.TopMidpoint, alignedFrame.Center);
        stage.SetShotFramingGizmo(alignedDrag, "Parallax");
        AssertTimeline(stage.TryGetShotFramingGizmoGeometry(out var draggedFrame)
            && Math.Abs(draggedFrame.Center.X - alignedFrame.Center.X - 24) < 1
            && Math.Abs(draggedFrame.Center.Y - alignedFrame.Center.Y) < 1,
            "Dragging the aligned camera frame did not follow the pointer.");
        stage.SetShotFramingGizmo(moved, "Parallax");
        definition.SetLayerParallax(farLayer.Id, depths[2], false);
        AssertTimeline(stage.TryGetShotFramingGizmoGeometry(out var fallbackFrame) && fallbackFrame == referenceFrame,
            "A layer that stopped participating did not fall back to the reference-plane frame.");
        definition.SetLayerParallax(farLayer.Id, depths[2], true);
        stage.SetShotFramingAlignmentLayer("");
        stage.ClearShotFramingGizmo();
        foreach (var mode in new[] { ShotWorkspacePreviewMode.LockCamera, ShotWorkspacePreviewMode.CameraView })
        {
            stage.SetShotFramingGizmo(moved, "Parallax");
            stage.SetShotWorkspacePreviewMode(mode, reanchor: true);
            using var before = new Bitmap(stage.Width, stage.Height);
            using var after = new Bitmap(stage.Width, stage.Height);
            using (var graphics = Graphics.FromImage(before)) RequireMethod(typeof(StageControl), "DrawGdiFrame").Invoke(stage, [graphics]);
            using var otherCamera = Capture(settings with { X = -900, Z = -1500 });
            using (var graphics = Graphics.FromImage(after)) RequireMethod(typeof(StageControl), "DrawGdiFrame").Invoke(stage, [graphics]);
            for (var pixelY = 0; pixelY < before.Height; pixelY += 4)
                for (var pixelX = 0; pixelX < before.Width; pixelX += 4)
                    AssertTimeline(before.GetPixel(pixelX, pixelY) == after.GetPixel(pixelX, pixelY),
                        $"{mode} flickered after a different camera-monitor projection.");
        }
        stage.SetShotFrameDisplays([new(selectedCamera.Id, selectedCamera.Settings, false)]);
        stage.SetShotWorkspacePreviewMode(ShotWorkspacePreviewMode.CameraView);
        AssertTimeline(!stage.CanPreviewPlanarShot && !stage.ShotWorkspacePreviewActive,
            "A camera collection without a selected camera entered camera preview.");
        foreach (var sharedMask in new[] { false, true })
        {
            if (sharedMask)
            {
                mask.AddObject(0, PointF.Empty, new SizeF(400, 400), 0, 0, Color.White, 1, ShapeKind.Rectangle);
                stage.SetSceneCompositionMaskClips([
                    new SceneCompositionMaskClip(scene, mask, 0, new HashSet<int> { 0, 1 })]);
            }
            foreach (var participates in new[] { true, false })
            {
                definition.SetLayerParallax(nearLayer.Id, -500, participates);
                stage.SetSceneCompositionResult(composition, scene);
                using var expected = Capture(moved);
                for (var directCount = 1; directCount <= owners.Length; directCount++)
                {
                    var directOwners = owners.Select((owner, index) => index < directCount
                        ? new SceneCompositionObjectOwner("", definition.Id)
                            { SceneLayerId = definition.Layers[index].Id }
                        : owner).ToArray();
                    var directComposition = new SceneCompositionResult(directOwners);
                    stage.SetSceneCompositionResult(directComposition, scene);
                    var directView = stage.CaptureViewState();
                    using var actual = Capture(moved);
                    for (var pixelY = 0; pixelY < expected.Height; pixelY += 4)
                        for (var pixelX = 0; pixelX < expected.Width; pixelX += 4)
                            AssertTimeline(expected.GetPixel(pixelX, pixelY) == actual.GetPixel(pixelX, pixelY),
                                $"Direct scene parallax differs from instance parallax: direct={directCount}, "
                                + $"shared_mask={sharedMask}, participates={participates}.");
                    AssertTimeline(stage.CaptureViewState() == directView
                        && ReferenceEquals(RequireField(typeof(StageControl), "_sceneCompositionResult").GetValue(stage), directComposition)
                        && directComposition.ObjectPoses.All(pose => pose == SceneCompositionObjectPose.Identity)
                        && scene.X.Take(3).All(value => value == 0),
                        "Direct scene parallax capture did not restore composition, geometry or editor view.");
                }
            }
        }
        Console.WriteLine("camera_parallax_rendering_regression=ok");
    }

    private static void AssertSceneShotPersistence(
        SceneDefinition restored,
        string context)
    {
        AssertTimeline(
            restored.ShotCount == 2
            && restored.Shots[0].PlaybackFps == 23.98m
            && restored.Shots[1].PlaybackFps == 60m
            && restored.Shots[0].Settings.AspectRatio == SceneShotAspectRatio.Portrait9To16
            && restored.Shots[0].EvaluateSettings(12).AspectRatio == SceneShotAspectRatio.Square1To1
            && restored.Shots[0].MicroMotion == new SceneShotMicroMotionSettings
                { Enabled = true, HorizontalPercent = 0.6f, Speed = 1.4f, Seed = 73 }
            && !restored.Shots[1].MicroMotion.Enabled
            && restored.Shots[0].Name == "Open"
            && restored.Shots[0].Detail == "Fade in"
            && restored.Shots[0].DurationFrames == 18
            && restored.Shots[0].LayerIds.Count == 0
            && restored.Shots[1].Name == "Beat"
            && restored.Shots[1].DurationFrames == 9
            && restored.Shots[1].LayerIds.Count == 0
            && restored.GetShotRangeAt(0).StartFrame == 0
            && restored.GetShotRangeAt(1).StartFrame == 0
            && restored.GetShotRangeAt(1).EndFrame == restored.FrameCount - 1,
            $"{context} did not preserve independent camera definitions over the continuous scene.");
    }

}
