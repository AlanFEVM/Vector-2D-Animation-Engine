using System.Drawing.Imaging;
using System.Numerics;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{

    private static SymbolFilterOrder RegressionReversedFilterOrder => new(Enum.GetValues<SymbolFilterKind>().Reverse().ToArray());
    private static SymbolGradientStops RegressionFilterStops => new([
        new(0, Color.FromArgb(0, 255, 0, 0).ToArgb()),
        new(0.3f, Color.FromArgb(180, 0, 255, 0).ToArgb()),
        new(0.6f, Color.FromArgb(90, 0, 0, 255).ToArgb()),
        new(1, Color.White.ToArgb())]);

    private static void RunCustomFilterOrderAndStopsModelRegression()
    {
        var order = Enum.GetValues<SymbolFilterKind>().Reverse().ToArray();
        var value = new SymbolFilterOrder(order);
        order[0] = SymbolFilterKind.Blur;
        var exposed = value.Items;
        exposed[0] = SymbolFilterKind.Blur;
        AssertTimeline(value[0] == SymbolFilterKind.GradientGlow && value.Equals(RegressionReversedFilterOrder),
            "Filter order exposed mutable storage or lost structural equality.");
        var stops = RegressionFilterStops;
        var array = stops.Items;
        array[0] = new(0, Color.Magenta.ToArgb());
        AssertTimeline(stops[0].ColorArgb != array[0].ColorArgb && stops.Equals(RegressionFilterStops),
            "Gradient stops exposed mutable storage or lost structural equality.");
        var transparentRedToBlue = new SymbolGradientStops([new(0, Color.FromArgb(0, 255, 0, 0).ToArgb()), new(1, Color.Blue.ToArgb())]).Sample(0.5f);
        AssertTimeline(Math.Abs(transparentRedToBlue.W - 0.5f) < 0.00001f && transparentRedToBlue.Z < 0.00001f
            && transparentRedToBlue.X > 0.999f, "Transparent red contaminated premultiplied gradient interpolation.");
        var linearMidpoint = new SymbolGradientStops([new(0, Color.Black.ToArgb()), new(1, Color.White.ToArgb())]).Sample(0.5f);
        AssertTimeline(linearMidpoint.X is > 0.735f and < 0.736f, "Filter stops did not interpolate in linear light.");
        var filters = new SymbolFilters { Order = value, GradientGlow = SymbolEdgeFilter.Default with { GradientStops = stops } };
        var json = System.Text.Json.JsonSerializer.Serialize(filters);
        AssertTimeline(System.Text.Json.JsonSerializer.Deserialize<SymbolFilters>(json) == filters,
            "Custom filter order or gradient stops failed JSON roundtrip.");
        var legacy = System.Text.Json.JsonSerializer.Deserialize<SymbolFilters>("{}");
        AssertTimeline(legacy.Order is null && legacy.GradientGlow.GradientStops is null,
            "Legacy documents acquired an explicit filter order or gradient.");
        var invalidOrder = false;
        var invalidStops = false;
        try { _ = new SymbolFilterOrder([SymbolFilterKind.Blur, SymbolFilterKind.Blur]); } catch (ArgumentException) { invalidOrder = true; }
        try { _ = new SymbolGradientStops([new(float.NaN, 0), new(1, 0)]); } catch (ArgumentException) { invalidStops = true; }
        var missingEndpointRejected = false;
        try { _ = new SymbolGradientStops([new(0.2f, 0), new(0.8f, 0)]); }
        catch (ArgumentException) { missingEndpointRejected = true; }
        AssertTimeline(missingEndpointRejected, "A gradient without fixed endpoint stops could desynchronize editor indices.");
        AssertTimeline(invalidOrder && invalidStops, "Invalid order/gradient stop data was accepted.");
        Console.WriteLine("symbol_filter_order_stops_immutable_json_linear_premul=ok");
    }

    private static void RunCustomFilterOrderPixelRegression()
    {
        var filters = new SymbolFilters { Blur = SymbolBlurFilter.Default with { BlurX = 3, BlurY = 3 },
            Glow = SymbolGlowFilter.Default with { Strength = 3, ColorArgb = Color.Lime.ToArgb() } };
        using var legacy = Fixture();
        using var explicitLegacy = Fixture();
        using var reversed = Fixture();
        SymbolFilterRasterizer.Apply(legacy, filters);
        SymbolFilterRasterizer.Apply(explicitLegacy, filters with { Order = SymbolFilterOrder.Default });
        SymbolFilterRasterizer.Apply(reversed, filters with { Order = RegressionReversedFilterOrder });
        var differs = false;
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            AssertTimeline(legacy.GetPixel(x, y) == explicitLegacy.GetPixel(x, y), "Explicit default order changed legacy filter pixels.");
            differs |= legacy.GetPixel(x, y) != reversed.GetPixel(x, y);
        }
        AssertTimeline(differs, "Changing the built-in order did not change noncommutative filter output.");
        Console.WriteLine("symbol_filter_custom_order_pixels=ok");
        static Bitmap Fixture()
        {
            var bitmap = new Bitmap(64, 64, PixelFormat.Format32bppPArgb);
            using var graphics = Graphics.FromImage(bitmap);
            graphics.FillRectangle(Brushes.Red, 24, 24, 16, 16);
            return bitmap;
        }
    }

    private static SymbolFlashFilter RegressionFlashGlow => new()
    { Kind = SymbolFlashFilterKind.Glow, Enabled = true, BlurX = 5.5f, BlurY = 3, Quality = 2,
      ColorArgb = Color.Yellow.ToArgb(), Opacity = 0.75f, Strength = 1.5f };

    private static void RunFlashFilterOrderPixelRegression()
    {
        var adjustment = new SymbolFlashFilter { Enabled = true, Kind = SymbolFlashFilterKind.AdjustColor, Saturation = -18 };
        var adjusted = new SymbolFilters { FlashFilters = new SymbolFlashFilterStack([adjustment]) };
        using (var sample = Draw())
        {
            SymbolFilterRasterizer.Apply(sample, adjusted);
            AssertTimeline(SymbolFilterRasterizer.GetPadding(adjusted) == default
                && sample.GetPixel(80, 80).ToArgb() == Color.FromArgb(223, 14, 14).ToArgb()
                && sample.GetPixel(0, 0).A == 0, "Flash saturation changed bounds, alpha or RGB.");
        }
        using (var sample = Draw())
        {
            var darken = adjustment with { Saturation = 0, Brightness = -30 };
            var raiseContrast = adjustment with { Saturation = 0, Contrast = 50 };
            SymbolFilterRasterizer.Apply(sample, new SymbolFilters
                { FlashFilters = new SymbolFlashFilterStack([raiseContrast, darken]) });
            AssertTimeline(sample.GetPixel(80, 80).ToArgb() == Color.FromArgb(225, 0, 0).ToArgb(),
                "Adjust Color filters lost source order or clamped only after the entire stack.");
        }
        AssertTimeline(!(adjusted with { FlashFilters = new SymbolFlashFilterStack([adjustment with { Hue = float.NaN }]) }).IsValid,
            "Nonfinite Flash adjustment accepted.");
        using (var white = Draw())
        {
            SymbolFilterRasterizer.Apply(white, new SymbolFilters { ColorTransform = new SymbolFlashColorTransform
                { Enabled = true, RedOffset = 1, GreenOffset = 1, BlueOffset = 1 } });
            AssertTimeline(white.GetPixel(80, 80).ToArgb() == Color.White.ToArgb() && white.GetPixel(0, 0).A == 0,
                "Flash brightness changed transparency or failed to turn source pixels white.");
        }
        var glow = RegressionFlashGlow;
        using (var translucent = Draw())
        {
            SymbolFilterRasterizer.Apply(translucent, new SymbolFilters { ColorTransform = new SymbolFlashColorTransform
                { Enabled = true, AlphaMultiplier = 0.25f, RedMultiplier = 1, GreenMultiplier = 1, BlueMultiplier = 1 },
                FlashFilters = new SymbolFlashFilterStack([glow with { BlurX = 0, BlurY = 0, Strength = 4, Opacity = 1 }]) });
            AssertTimeline(translucent.GetPixel(80, 80).A == 255, "Flash alpha multiplier was applied after the glow instead of before its alpha mask.");
        }
        var blur = glow with { Kind = SymbolFlashFilterKind.Blur, BlurX = 3.75f, BlurY = 7, Quality = 2 };
        var shadow = glow with { Kind = SymbolFlashFilterKind.Shadow, Distance = 3.5f, Angle = -137, HideObject = true };
        foreach (var legacy in new SymbolFilters[]
        {
            new() { FlashFilters = new([glow]) },
            new() { FlashFilters = new([shadow, glow]) },
            new() { FlashFilters = new([glow with { Inner = true, Knockout = true }, blur, shadow]) }
        })
        {
            var editable = legacy.ToEditableEffects();
            AssertTimeline(editable.FlashFilters is null && editable.Glow.Enabled && editable == editable.ToEditableEffects()
                && SymbolFilterRasterizer.GetPadding(legacy, 1.35f) == SymbolFilterRasterizer.GetPadding(editable, 1.35f),
                "Editable effects changed filter support or failed to normalize.");
            using var original = Draw();
            using var mapped = Draw();
            SymbolFilterRasterizer.Apply(original, legacy, 1.35f);
            SymbolFilterRasterizer.Apply(mapped, editable, 1.35f);
            for (var y = 0; y < original.Height; y++)
            for (var x = 0; x < original.Width; x++)
                AssertTimeline(original.GetPixel(x, y) == mapped.GetPixel(x, y), "Editable effects changed pixels.");
        }
        var repeated = new SymbolFilters { FlashFilters = new([glow, glow]) };
        AssertTimeline(repeated.ToEditableEffects() == repeated && adjusted.ToEditableEffects() == adjusted,
            "An unsupported chain was partially mapped.");
        using var ordered = Draw();
        using var sequential = Draw();
        using var reversed = Draw();
        SymbolFilterRasterizer.Apply(ordered, new SymbolFilters { FlashFilters = new SymbolFlashFilterStack([glow, blur]) });
        SymbolFilterRasterizer.Apply(sequential, new SymbolFilters { FlashFilters = new SymbolFlashFilterStack([glow]) });
        SymbolFilterRasterizer.Apply(sequential, new SymbolFilters { FlashFilters = new SymbolFlashFilterStack([blur]) });
        SymbolFilterRasterizer.Apply(reversed, new SymbolFilters { FlashFilters = new SymbolFlashFilterStack([blur, glow]) });
        bool differs = false;
        for (int y = 0; y < ordered.Height; y++)
        for (int x = 0; x < ordered.Width; x++)
        {
            AssertTimeline(ordered.GetPixel(x, y) == sequential.GetPixel(x, y), "Flash filter stack changed sequential output.");
            differs |= ordered.GetPixel(x, y) != reversed.GetPixel(x, y);
        }
        AssertTimeline(differs, "Flash filter source order was lost.");
        foreach (bool inner in new[] { false, true })
        {
            using var knocked = Draw();
            SymbolFilterRasterizer.Apply(knocked, new SymbolFilters { FlashFilters = new SymbolFlashFilterStack([
                glow with { BlurX = 0, BlurY = 0, Inner = inner, Knockout = true }]) });
            AssertTimeline(knocked.GetPixel(80, 80).A == 0, "Knockout retained the original opaque fill.");
        }
        Console.WriteLine("flash_filter_order_inner_knockout_pixels=ok");
        static Bitmap Draw()
        {
            var bitmap = new Bitmap(160, 160, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(bitmap);
            g.FillRectangle(Brushes.Red, 66, 66, 28, 28);
            return bitmap;
        }
    }
    private static SymbolFilters RegressionSymbolFilters => new()
    {
        Blur = SymbolBlurFilter.Default,
        Glow = SymbolGlowFilter.Default with { ColorArgb = Color.Lime.ToArgb(), Strength = 1.5f },
        Shadow = SymbolShadowFilter.Default with { Angle = 90, Distance = 12 }
    };

    private static void RunSymbolBlendModelRegression()
    {
        var instance = new DrawingObjectInstanceDefinition { BlendMode = LayerBlendMode.Multiply };
        var state = instance.EvaluateState(0);
        instance.SetStateAtFrame(6, state with { BlendMode = LayerBlendMode.Invert });
        var clone = instance.Clone();
        instance.SetStateAtFrame(6, state with { BlendMode = LayerBlendMode.Screen });
        AssertTimeline(clone.BlendMode == LayerBlendMode.Multiply
            && clone.EvaluateState(5).BlendMode == LayerBlendMode.Multiply
            && clone.EvaluateState(6).BlendMode == LayerBlendMode.Invert,
            "Symbol blend cloning or held state lost its independent blend mode.");
        var before = instance.StateKeyframes.ToArray();
        AssertTimeline(!instance.SetStateAtFrame(0, state with { BlendMode = (LayerBlendMode)255 })
            && instance.BlendMode == LayerBlendMode.Multiply,
            "Invalid blend state mutated an instance.");
        var rejected = false;
        try
        {
            instance.RestoreStateKeyframes([new InstanceStateKeyframe(0, state with { BlendMode = LayerBlendMode.Isolate }),
                new InstanceStateKeyframe(8, state with { BlendMode = (LayerBlendMode)255 })]);
        }
        catch (ArgumentOutOfRangeException) { rejected = true; }
        AssertTimeline(rejected && instance.BlendMode == LayerBlendMode.Multiply
            && instance.StateKeyframes.SequenceEqual(before), "Invalid blend restore was not atomic.");
        var jsonOptions = new System.Text.Json.JsonSerializerOptions { IncludeFields = true };
        var legacyState = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(state, jsonOptions))!;
        legacyState.AsObject().Remove(nameof(InstanceFrameState.BlendMode));
        AssertTimeline(System.Text.Json.JsonSerializer.Deserialize<InstanceFrameState>(legacyState.ToJsonString(), jsonOptions).BlendMode
            == LayerBlendMode.Normal, "Legacy state without BlendMode did not default to Normal.");

        var project = VectorProject.CreateEmpty();
        var container = project.DrawingObjects[0];
        container.Scene.CreateEmpty(1, 12);
        var child = project.AddDrawingObject("Blend child");
        child.Scene.AddObject(0, PointF.Empty, new SizeF(500, 500), 0, 0, Color.Coral, Color.Transparent, 0, ShapeKind.Rectangle);
        AssertTimeline(project.TryAddDrawingObjectInstance(container.Id, child.Id, PointF.Empty, out var nested) && nested is not null,
            "Could not create nested blend fixture.");
        nested!.BlendMode = LayerBlendMode.Isolate;
        nested.SetStateAtFrame(6, nested.EvaluateState(0) with { BlendMode = LayerBlendMode.LinearDodge });
        AssertTimeline(project.TryAddSceneInstance(project.Scenes[0].Id, container.Id, PointF.Empty, 0, out var root) && root is not null,
            "Could not create root blend fixture.");
        root!.BlendMode = LayerBlendMode.Multiply;
        var track = project.Scenes[0].Timeline.FindTrackByTargetId(root.SceneLayerId)!;
        project.Scenes[0].Timeline.SetTrackDuration(track.Id, 12);
        project.Scenes[0].Timeline.InsertKeyframe(track.Id, 6);
        root.SetStateAtFrame(6, root.EvaluateState(0) with { BlendMode = LayerBlendMode.Invert });
        CheckProject(VectorProject.RestoreRestartSnapshot(EditorRestartStore.RoundTripProjectSnapshot(project.CreateRestartSnapshot())), "restart");
        var legacy = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(project.CreateRestartSnapshot(), jsonOptions))!;
        RemoveBlendFields(legacy);
        var legacyProject = VectorProject.RestoreRestartSnapshot(System.Text.Json.JsonSerializer.Deserialize<ProjectRestartSnapshot>(legacy.ToJsonString(), jsonOptions)!);
        AssertTimeline(legacyProject.Scenes[0].Instances[0].BlendMode == LayerBlendMode.Normal
            && legacyProject.Scenes[0].Instances[0].EvaluateState(6).BlendMode == LayerBlendMode.Normal,
            "Legacy restart without blend fields did not default to Normal.");
        var directory = CreateTemporaryDirectory("symbol-blend");
        try
        {
            var manifest = Path.Combine(directory, "Blend.v2dProject");
            ProjectVaultStore.Save(project, manifest);
            CheckProject(ProjectVaultStore.Load(manifest), "Save/Open");
            var packagePath = Path.Combine(directory, "Blend.V2DSymbol");
            DrawingObjectSymbolPackageService.CreatePackage(project, container.Id).Write(packagePath);
            var imported = DrawingObjectSymbolPackageService.Import(VectorProject.CreateEmpty(), DrawingObjectSymbolPackage.Read(packagePath));
            AssertTimeline(imported.Instances[0].BlendMode == LayerBlendMode.Isolate
                && imported.Instances[0].EvaluateState(6).BlendMode == LayerBlendMode.LinearDodge,
                "Symbol package lost base or animated blend modes.");
        }
        finally { DeleteTemporaryDirectory(directory); }
        Console.WriteLine("symbol_blend_model_snapshot_persistence=ok");

        void CheckProject(VectorProject loaded, string path)
        {
            var loadedRoot = loaded.Scenes[0].Instances[0];
            var loadedNested = loaded.DrawingObjects.First(item => item.Id == container.Id).Instances[0];
            AssertTimeline(loadedRoot.BlendMode == LayerBlendMode.Multiply && loadedRoot.EvaluateState(6).BlendMode == LayerBlendMode.Invert
                && loadedNested.BlendMode == LayerBlendMode.Isolate && loadedNested.EvaluateState(6).BlendMode == LayerBlendMode.LinearDodge,
                $"{path} discarded symbol blend modes.");
        }
        static void RemoveBlendFields(System.Text.Json.Nodes.JsonNode node)
        {
            if (node is System.Text.Json.Nodes.JsonObject obj)
            {
                obj.Remove("BlendMode");
                foreach (var entry in obj.ToArray()) if (entry.Value is { } value) RemoveBlendFields(value);
            }
            else if (node is System.Text.Json.Nodes.JsonArray array)
                foreach (var value in array) if (value is not null) RemoveBlendFields(value);
        }
    }

    private static void RunSymbolBlendRenderRegression()
    {
        var backdrop = Color.FromArgb(255, 80, 120, 160);
        var bottom = Color.FromArgb(255, 210, 100, 40);
        var top = Color.FromArgb(255, 100, 70, 130);
        var project = VectorProject.CreateEmpty();
        var symbol = project.DrawingObjects[0];
        symbol.Scene.CreateEmpty(2);
        symbol.Scene.AddObject(1, PointF.Empty, new SizeF(1000, 1000), 0, 0, bottom, Color.Transparent, 0, ShapeKind.Rectangle);
        symbol.Scene.AddObject(0, PointF.Empty, new SizeF(600, 600), 0, 0, top, Color.Transparent, 0, ShapeKind.Rectangle);
        var background = project.AddDrawingObject("Blend backdrop");
        background.Scene.AddObject(0, PointF.Empty, new SizeF(3000, 3000), 0, 0, backdrop, Color.Transparent, 0, ShapeKind.Rectangle);
        AssertTimeline(project.TryAddSceneInstance(project.Scenes[0].Id, symbol.Id, PointF.Empty, 0, out var root) && root is not null
            && project.TryAddSceneInstance(project.Scenes[0].Id, background.Id, PointF.Empty, 0, out _), "Could not create blend render fixture.");
        var rendered = new VectorScene();
        using var stage = new StageControl(rendered) { ClientSize = new Size(240, 180), WorldGridOpacity = 0 };
        foreach (var mode in new[] { LayerBlendMode.Multiply, LayerBlendMode.LinearDodge, LayerBlendMode.Invert, LayerBlendMode.Isolate })
        foreach (var opacity in new[] { 1f, 0.5f })
        {
            root!.BlendMode = mode; root.Alpha = opacity;
            Build();
            AssertStagePixel(LayerBlendCompositor.CompositeColorForRegression(backdrop, top, mode, opacity), $"whole {mode} alpha={opacity}");
        }
        root!.BlendMode = LayerBlendMode.Normal; root.Alpha = 0.5f;
        Build();
        AssertStagePixel(LayerBlendCompositor.CompositeColorForRegression(backdrop, top, LayerBlendMode.Normal, 0.5f), "whole Normal alpha");

        var nestedSymbol = project.AddDrawingObject("Nested blend top");
        nestedSymbol.Scene.AddObject(0, PointF.Empty, new SizeF(600, 600), 0, 0, top, Color.Transparent, 0, ShapeKind.Rectangle);
        symbol.Scene.CreateEmpty(2);
        symbol.Scene.AddObject(1, PointF.Empty, new SizeF(1000, 1000), 0, 0, bottom, Color.Transparent, 0, ShapeKind.Rectangle);
        AssertTimeline(project.TryAddDrawingObjectInstance(symbol.Id, nestedSymbol.Id, PointF.Empty, symbol.Scene.LayerIds[0], out var nested)
            && nested is not null, "Could not create isolated nested blend fixture.");
        nested!.BlendMode = LayerBlendMode.Multiply;
        foreach (var opacity in new[] { 1f, 0.5f })
        {
            root.Alpha = opacity; Build();
            var inside = LayerBlendCompositor.CompositeColorForRegression(bottom, top, LayerBlendMode.Multiply);
            AssertStagePixel(LayerBlendCompositor.CompositeColorForRegression(backdrop, inside, LayerBlendMode.Normal, opacity), "Normal parent with blend child");
        }
        // A folder must keep the child's synthetic blend group in its ancestor chain.
        root.Alpha = 1f;
        var folder = symbol.Scene.AddFolderLayer("Blend host folder");
        symbol.Scene.LayerOpacity[folder] = 0.5f;
        Build();
        // Multiply against the folder's transparent backdrop retains the source color.
        // The completed folder then blends normally against its outside sibling.
        var folderResult = LayerBlendCompositor.CompositeColorForRegression(bottom, top, LayerBlendMode.Normal, 0.5f);
        AssertStagePixel(folderResult, "folder opacity once");
        symbol.Scene.LayerVisible[folder] = false; Build();
        AssertStagePixel(bottom, "hidden folder clips nested blend");
        symbol.Scene.LayerVisible[folder] = true;
        root.BlendMode = LayerBlendMode.Multiply; root.Alpha = 0.5f; Build();
        AssertStagePixel(LayerBlendCompositor.CompositeColorForRegression(backdrop, folderResult, LayerBlendMode.Multiply, 0.5f), "restored folder before HWND");
        stage.SetReference3DPlaybackActive(true); // Exclude editor cursors and gizmos from pixel assertions.
        stage.ConfigureReferenceView(project.Scenes[0], SceneDimension.TwoD);
        stage.SetReferenceCameraOrientation(0, 0);
        using var form = new Form
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-30_000, -30_000), ClientSize = stage.ClientSize
        };
        stage.Dock = DockStyle.Fill; form.Controls.Add(stage); form.Show(); Application.DoEvents();
        AssertStagePixel(LayerBlendCompositor.CompositeColorForRegression(backdrop, folderResult, LayerBlendMode.Multiply, 0.5f), "restored folder after HWND");
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var drawFrame = RequireMethod(typeof(StageControl), "DrawGdiFrame");
        foreach (var size in new[] { new Size(240, 180), new Size(300, 220) })
        {
            form.ClientSize = size; Application.DoEvents();
            var expected = LayerBlendCompositor.CompositeColorForRegression(backdrop, folderResult, LayerBlendMode.Multiply, 0.5f);
            AssertStagePixel(expected, $"resized scene {size}");
            AssertTimeline(stage.TryProjectScenePosition(Vector3.Zero, out var samplePoint, out _), "Blend fixture origin could not be projected.");
            using var frame = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(frame)) drawFrame.Invoke(stage, [graphics]);
            AssertBlendColor(SampleBitmap(frame, samplePoint), expected, "GDI frame");
            if (renderer.TryPresentSoftwareFrame(stage, graphics => drawFrame.Invoke(stage, [graphics])))
            {
                var surface = (Bitmap)RequireField(typeof(Direct2DStageRenderer), "_softwareFrameSurface").GetValue(renderer)!;
                AssertTimeline(surface.Size == size, "Blend software presentation retained stale dimensions.");
                AssertBlendColor(SampleBitmap(surface, samplePoint), expected, "software presentation");
            }
            else Console.WriteLine("symbol_blend_software_presentation=unavailable");
        }
        stage.SetReference3DPlaybackActive(false);
        stage.SetSceneCompositionResult(stage.SceneCompositionResult, rendered, projectedFrame: (new object(), stage.Frame));
        stage.Invalidate();
        int[] DrawProjected(bool reuse)
        {
            using var image = new Bitmap(stage.Width, stage.Height, PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(image)) drawFrame.Invoke(stage, [graphics]);
            AssertTimeline(stage.LastGdiBaseFrameCacheReuses == (reuse ? 1 : 0)
                && stage.LastGdiBaseFrameCacheBuilds == (reuse ? 0 : 1),
                $"Unexpected software frame reuse at zoom {stage.ActiveViewZoom}, expected reuse={reuse}.");
            var pixels = new int[stage.Width * stage.Height];
            CopyBitmapPixels(image, pixels);
            return pixels;
        }
        var original = DrawProjected(false);
        stage.ZoomReferenceCamera(2);
        var zoomed = DrawProjected(false);
        AssertTimeline(!original.SequenceEqual(zoomed), "Projected zoom kept the old scene pixels.");
        stage.ZoomReferenceCamera(.5f);
        AssertTimeline(original.SequenceEqual(DrawProjected(true)), "Restored projection changed the layer blend.");
        stage.ZoomReferenceCamera(2);
        AssertTimeline(zoomed.SequenceEqual(DrawProjected(true)), "Restored zoom changed the layer blend.");
        rendered.SetLayerSymbolFilters(0, RegressionSymbolFilters);
        stage.InvalidatePreservingWorkspaceFrameCache();
        stage.ZoomReferenceCamera(.5f);
        DrawProjected(false);
        stage.ZoomReferenceCamera(2);
        stage.Invalidate();
        DrawProjected(false);
        Console.WriteLine("symbol_blend_groups_stage_pixels=ok");

        void Build()
        {
            var composition = SceneCompositionBuilder.Build(rendered, project.Scenes[0], project.DrawingObjects, 0);
            stage.SetSceneCompositionResult(composition, rendered);
        }
        void AssertStagePixel(Color expected, string label)
        {
            using var bitmap = new Bitmap(stage.Width, stage.Height, PixelFormat.Format32bppPArgb);
            using var graphics = Graphics.FromImage(bitmap);
            RequireMethod(typeof(StageControl), "DrawSceneGdi").Invoke(stage, [graphics, rendered, int.MaxValue, false]);
            AssertBlendColor(SampleBitmap(bitmap, stage.WorldToScreen(0, 0)), expected, label);
        }
        static void AssertBlendColor(Color actual, Color expected, string label)
        {
            AssertTimeline(Math.Abs(actual.A - expected.A) <= 2 && Math.Abs(actual.R - expected.R) <= 2
                && Math.Abs(actual.G - expected.G) <= 2 && Math.Abs(actual.B - expected.B) <= 2,
                $"Symbol blend {label}: actual={actual}, expected={expected}.");
        }
    }

    private static void RunSymbolFiltersModelRegression()
    {
        RunSymbolBlendModelRegression();
        RunCustomFilterOrderAndStopsModelRegression();
        RunInstanceColorEffectTweenRegression();
        var filters = RegressionSymbolFilters with
        {
            ColorTransform = new SymbolFlashColorTransform { Enabled = true, AlphaMultiplier = 0.37f, RedMultiplier = 0.75f,
                GreenMultiplier = 0.5f, BlueMultiplier = -0.25f, RedOffset = 0.1f, GreenOffset = -0.2f, BlueOffset = 0.7f },
            Blur = SymbolBlurFilter.Default with { Quality = 1 },
            AdditionalBlurs = new SymbolBlurStack([new SymbolBlurFilter
                { Enabled = true, FlashCompatible = true, BlurX = 7.5f, BlurY = 3, Quality = 2 },
                new SymbolBlurFilter { Enabled = false, FlashCompatible = true, BlurX = 255, BlurY = 255, Quality = 15 }]),
            FlashFilters = new SymbolFlashFilterStack([RegressionFlashGlow, RegressionFlashGlow with
                { Kind = SymbolFlashFilterKind.Shadow, Inner = true, Knockout = true, Angle = -137, Distance = 3.5f }]),
            Glow = RegressionSymbolFilters.Glow with { Quality = 2, Additive = true, Gamma = 2.2f, StrengthSpread = true },
            Shadow = RegressionSymbolFilters.Shadow with { Quality = 15 },
            Bevel = SymbolEdgeFilter.Default with { Quality = 4 },
            GradientBevel = SymbolEdgeFilter.Default with { Quality = 5, GradientStops = RegressionFilterStops },
            GradientGlow = SymbolEdgeFilter.Default with { Quality = 6 },
            Order = RegressionReversedFilterOrder
        };
        var instance = new DrawingObjectInstanceDefinition { Filters = filters };
        var state = instance.EvaluateState(0);
        AssertTimeline(state.Filters == filters && instance.Clone().Filters == filters,
            "Symbol filters were lost by base-state evaluation or cloning.");
        var exported = filters.AdditionalBlurs!.Items;
        exported[0] = default;
        AssertTimeline(filters.AdditionalBlurs[0].Enabled
            && filters.AdditionalBlurs.Equals(new SymbolBlurStack(filters.AdditionalBlurs.Items)),
            "Blur stack exposed mutable snapshot state or lost structural equality.");
        AssertTimeline(!instance.SetStateAtFrame(0, state with
            { Filters = filters with { Blur = filters.Blur with { BlurX = float.NaN } } })
            && instance.Filters == filters, "Invalid filter parameters mutated an instance.");
        var disabled = filters with { Glow = filters.Glow with { Enabled = false } };
        instance.SetStateAtFrame(6, state with { Filters = disabled });
        var clone = instance.Clone();
        instance.SetStateAtFrame(6, state with { Filters = default });
        AssertTimeline(clone.EvaluateState(5).Filters == filters
            && clone.EvaluateState(6).Filters == disabled,
            "Filter keyframes or held exposures shared mutable state with their source.");
        AssertTimeline(default(SymbolFilters).IsValid && !default(SymbolFilters).HasEnabled,
            "Legacy documents did not default to disabled filters.");
        var legacyGlow = System.Text.Json.JsonSerializer.Deserialize<SymbolGlowFilter>("""{"Enabled":true,"Strength":1}""");
        AssertTimeline(!legacyGlow.Additive && legacyGlow.EffectiveGamma == 1 && !legacyGlow.StrengthSpread && legacyGlow.IsValid,
            "Legacy glow acquired a new light mode or gamma.");
        foreach (var invalid in new[] { float.NaN, float.PositiveInfinity, 0f, 0.09f, 4.1f })
            AssertTimeline(!(filters.Glow with { Gamma = invalid }).IsValid, "Invalid glow gamma was accepted.");
        foreach (var invalidQuality in new[] { 0, -1, 16 })
        {
            var invalid = new[]
            {
                filters with { Blur = filters.Blur with { Quality = invalidQuality } },
                filters with { Glow = filters.Glow with { Quality = invalidQuality } },
                filters with { Shadow = filters.Shadow with { Quality = invalidQuality } },
                filters with { Bevel = filters.Bevel with { Quality = invalidQuality } },
                filters with { GradientBevel = filters.GradientBevel with { Quality = invalidQuality } },
                filters with { GradientGlow = filters.GradientGlow with { Quality = invalidQuality } }
            };
            foreach (var value in invalid)
                AssertTimeline(!value.IsValid && !instance.SetStateAtFrame(0, state with { Filters = value }),
                    "Invalid filter quality mutated an instance.");
        }
        var legacyBlur = System.Text.Json.JsonSerializer.Deserialize<SymbolBlurFilter>(
            "{\"Enabled\":true,\"BlurX\":6,\"BlurY\":6}");
        AssertTimeline(legacyBlur.Quality is null && SymbolFilterValidation.Passes(legacyBlur.Quality) == 3,
            "Absent legacy quality did not preserve three-pass rendering.");

        var project = VectorProject.CreateEmpty();
        var container = project.DrawingObjects[0];
        container.Scene.CreateEmpty(1, 12);
        container.Scene.AddFolderLayer("Filter parent folder");
        var child = project.AddDrawingObject("Filter child");
        child.Scene.AddObject(0, PointF.Empty, new SizeF(500, 500), 0, 0,
            Color.Coral, Color.Transparent, 4, ShapeKind.Rectangle);
        AssertTimeline(project.TryAddDrawingObjectInstance(container.Id, child.Id, PointF.Empty, out var nested)
            && nested is not null, "Could not set up nested filter regression.");
        nested!.Filters = filters;
        var scene = project.Scenes[0];
        AssertTimeline(project.TryAddSceneInstance(scene.Id, container.Id, PointF.Empty, 0, out var root)
            && root is not null, "Could not set up root filter regression.");
        root!.Filters = filters;
        var sceneTrack = scene.Timeline.FindTrackByTargetId(root.SceneLayerId)!;
        scene.Timeline.SetTrackDuration(sceneTrack.Id, 12);
        scene.Timeline.InsertKeyframe(sceneTrack.Id, 6);
        root.SetStateAtFrame(6, root.EvaluateState(0) with { Filters = disabled });
        var compositionScene = new VectorScene();
        var composition = SceneCompositionBuilder.Build(compositionScene, scene, project.DrawingObjects, 0);
        var groups = Enumerable.Range(0, compositionScene.LayerCount)
            .Where(layer => compositionScene.GetLayerSymbolFilters(layer).HasEnabled).ToArray();
        AssertTimeline(compositionScene.ObjectCount == 1 && composition.ObjectOwners.Count == 1 && groups.Length == 2,
            "Filtered composition changed geometry/provenance or lost nested effect groups.");
        var ancestry = new HashSet<int>();
        for (var layer = (int)compositionScene.ObjectLayer[0]; layer >= 0; layer = compositionScene.GetLayerParentIndex(layer))
            AssertTimeline(ancestry.Add(layer), "Filter groups introduced a layer cycle.");
        AssertTimeline(groups.All(ancestry.Contains),
            "A symbol inside a folder escaped its parent symbol's filter group.");
        var restoredComposition = new VectorScene();
        restoredComposition.RestoreSnapshot(compositionScene.CreateSnapshot());
        AssertTimeline(restoredComposition.HasSymbolFilters && groups.All(layer =>
            restoredComposition.GetLayerSymbolFilters(layer) == compositionScene.GetLayerSymbolFilters(layer)),
            "Background/pre-render scene snapshots discarded symbol filters.");
        var onions = new VectorScene();
        onions.CombineOnionSkinPreviews([(compositionScene, 0.4f, true)]);
        AssertTimeline(onions.HasSymbolFilters, "Onion-skin composition discarded symbol filters.");

        var restored = VectorProject.RestoreRestartSnapshot(
            EditorRestartStore.RoundTripProjectSnapshot(project.CreateRestartSnapshot()));
        AssertTimeline(restored.Scenes[0].Instances[0].Filters == filters
            && restored.Scenes[0].Instances[0].EvaluateState(6).Filters == disabled,
            "Restart serialization discarded base or animated filter parameters.");
        AssertTimeline(project.TryDuplicateDrawingObject(container.Id, out var duplicate)
            && duplicate!.Instances[0].Filters == nested.Filters,
            "Duplicating a symbol discarded nested instance filters.");

        var directory = CreateTemporaryDirectory("symbol-filters");
        try
        {
            var manifest = Path.Combine(directory, "Filters.v2dProject");
            ProjectVaultStore.Save(project, manifest);
            var loaded = ProjectVaultStore.Load(manifest);
            AssertTimeline(loaded.Scenes[0].Instances[0].Filters == filters
                && loaded.Scenes[0].Instances[0].EvaluateState(6).Filters == disabled
                && loaded.DrawingObjects.First(item => item.Id == container.Id).Instances[0].Filters == nested.Filters,
                "Save/Open did not retain stacked and disabled filter settings.");
            var package = DrawingObjectSymbolPackageService.CreatePackage(project, container.Id);
            var packagePath = Path.Combine(directory, "Filtered.V2DSymbol");
            package.Write(packagePath);
            var readPackage = DrawingObjectSymbolPackage.Read(packagePath);
            var targetProject = VectorProject.CreateEmpty();
            var imported = DrawingObjectSymbolPackageService.Import(targetProject, readPackage);
            AssertTimeline(imported.Instances[0].Filters == nested.Filters,
                "Symbol package import/export discarded filters.");
        }
        finally { DeleteTemporaryDirectory(directory); }
        Console.WriteLine("symbol_filters_model_snapshot_persistence=ok");
    }

    private static void RunInstanceColorEffectTweenRegression()
    {
        var color = Color.Coral.ToArgb();
        var tint = SymbolFlashColorTransform.FromTint(color, 0.8f);
        var start = new InstanceFrameState { Filters = new() { Glow = SymbolGlowFilter.Default } };
        var end = start with { Filters = new() { ColorTransform = tint,
            Blur = SymbolBlurFilter.Default with { BlurX = 24, BlurY = 12, Quality = 2 } } };
        var mid = DrawingObjectInstanceDefinition.InterpolateState(start, end, 0.5f).Filters;
        AssertTimeline(mid.IsValid && mid.ColorTransform.EffectMode == SymbolColorEffectMode.Tint
            && mid.ColorTransform.TintColorArgb == color && Math.Abs(mid.ColorTransform.TintStrength - 0.4f) < 0.0001f
            && mid.Blur.Enabled && mid.Blur.BlurX == 12 && mid.Blur.BlurY == 6 && mid.Blur.Quality == 2
            && mid.Glow == start.Filters.Glow, "Tween did not fade the tint and blur in from identity or retain the start glow.");
        var reverse = DrawingObjectInstanceDefinition.InterpolateState(end, start, 0.5f).Filters;
        AssertTimeline(reverse.Blur == mid.Blur && reverse.ColorTransform == mid.ColorTransform
            && DrawingObjectInstanceDefinition.InterpolateState(start, end, 1).Filters == end.Filters,
            "Tween did not fade effects out symmetrically or retain the exact endpoint.");
        var dark = SymbolFlashColorTransform.FromBrightness(-0.5f);
        var light = SymbolFlashColorTransform.FromBrightness(0.5f);
        AssertTimeline(dark.Interpolate(light, 0.5f).Brightness == 0
            && System.Text.Json.JsonSerializer.Deserialize<SymbolFilters>(System.Text.Json.JsonSerializer.Serialize(end.Filters)) == end.Filters,
            "Brightness tween did not pass through neutral or color effect authoring settings failed to round-trip.");
    }

    private static void RunSymbolFilterQualityRegression()
    {
        for (int kind = 0; kind < 6; kind++)
        {
            var legacy = Effect(kind, null);
            var low = Effect(kind, 1);
            var high = Effect(kind, 15);
            var oldPixels = Render(legacy);
            AssertTimeline(oldPixels.SequenceEqual(Render(Effect(kind, 3))),
                "Explicit quality 3 changed legacy filter pixels.");
            AssertTimeline(!Render(low).SequenceEqual(Render(high)),
                "Changing filter quality did not affect rendered pixels.");
            var lowPadding = SymbolFilterRasterizer.GetPadding(low);
            var highPadding = SymbolFilterRasterizer.GetPadding(high);
            AssertTimeline(highPadding.Left > lowPadding.Left && highPadding.Top > lowPadding.Top,
                "High quality did not expand finite-support bounds.");
        }
        Console.WriteLine("symbol_filter_quality_pixels_legacy_padding=ok");

        static SymbolFilters Effect(int kind, int? quality) => kind switch
        {
            0 => new() { Blur = SymbolBlurFilter.Default with { Quality = quality } },
            1 => new() { Glow = SymbolGlowFilter.Default with { Quality = quality } },
            2 => new() { Shadow = SymbolShadowFilter.Default with { Quality = quality } },
            3 => new() { Bevel = SymbolEdgeFilter.Default with { Quality = quality } },
            4 => new() { GradientBevel = SymbolEdgeFilter.Default with { Quality = quality } },
            _ => new() { GradientGlow = SymbolEdgeFilter.Default with { Quality = quality } }
        };
        static int[] Render(SymbolFilters filters)
        {
            using var bitmap = new Bitmap(160, 160, PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                using var brush = new SolidBrush(Color.FromArgb(170, 210, 80, 30));
                graphics.FillRectangle(brush, 60, 60, 32, 32);
            }
            SymbolFilterRasterizer.Apply(bitmap, filters);
            var pixels = new int[bitmap.Width * bitmap.Height];
            for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++) pixels[y * bitmap.Width + x] = bitmap.GetPixel(x, y).ToArgb();
            return pixels;
        }
    }

    private static void AssertPlanarFilterEligibility()
    {
        var scene = new VectorScene();
        scene.CreateEmpty(3);
        using var stage = new StageControl(scene);
        bool Eligible() => Direct2DStageRenderer.CanDrawPlanarColorGroups(stage);
        var color = new SymbolFilters { ColorTransform = new SymbolFlashColorTransform
            { Enabled = true, RedMultiplier = .4f, GreenMultiplier = 1, BlueMultiplier = 1 } };
        scene.SetLayerSymbolFilters(1, color);
        var snapshot = scene.CreateSnapshot();
        AssertTimeline(Eligible() && scene.UpdateLayerColorTransform(1, color.ColorTransform with { GreenMultiplier = .5f })
            && Eligible(), "Updating a pure color transform changed the compositing path.");
        scene.SetLayerSymbolFilters(2, RegressionSymbolFilters);
        AssertTimeline(!Eligible() && scene.MayHaveNativeGlow, "A newly added glow was treated as a pure color transform.");
        var glowing = scene.CreateSnapshot();
        scene.RestoreSnapshot(snapshot);
        AssertTimeline(Eligible() && !scene.MayHaveNativeGlow, "A restored color-only stack kept a previous glow.");
        scene.RestoreSnapshot(glowing);
        AssertTimeline(!Eligible() && scene.MayHaveNativeGlow, "Restoring a glow lost its compositing requirement.");
        var flash = new SymbolFilters { Glow = SymbolGlowFilter.Default with { QuantizedBlur = true } };
        scene.SetLayerSymbolFilters(2, flash);
        bool Local() => scene.HasLiveLayerEffect(LayerBlendCompositor.IsLocalEffect);
        AssertTimeline(!Eligible() && !scene.MayHaveNativeGlow && Local(), "Imported glow lost its local filter route.");
        var id = scene.LayerIds[2];
        scene.LayerIds[2] = "removed";
        AssertTimeline(Eligible() && !Local(), "A removed layer still contributed a cached filter.");
        scene.LayerIds[2] = scene.LayerIds[0];
        scene.LayerIds[0] = id;
        AssertTimeline(Local() && !Eligible(), "A reordered glow was missed by the filter lookup.");
        (scene.LayerIds[0], scene.LayerIds[2]) = (scene.LayerIds[2], scene.LayerIds[0]);
        scene.SetLayerSymbolFilters(2, default);
        AssertTimeline(Eligible(), "Removing the last spatial filter did not restore color compositing.");
        scene.LayerKinds[2] = DrawingLayerKind.Mask;
        AssertTimeline(!Eligible(), "A mask entered planar color compositing.");
        scene.LayerKinds[2] = DrawingLayerKind.Drawing;
        AssertTimeline(Eligible(), "Removing a mask did not restore planar color compositing.");
    }

    private static void RunSymbolFiltersRenderRegression()
    {
        AssertPlanarFilterEligibility();
        RunCustomFilterOrderPixelRegression();
        RunSymbolFilterQualityRegression();
        RunFlashBlurStackPixelRegression();
        RunFlashFilterOrderPixelRegression();
        AssertOuterGlowPixels();
        AssertAdditiveGlow();
        AssertGlowSpread();
        RunExplicitGpuRegression(AssertPlanarGlowGpu);
        RunSymbolBlendRenderRegression();
        AssertNormalCompositingFastPath();
        AssertBoundedVectorCompositing();
        AssertBoundedFilterCompositing();
        AssertLocalFlashEffects();
        AssertSmallFilterRasters();
        AssertEdgeFilters();
        AssertSymbolFilterGpuParity();
        RunExplicitGpuRegression(AssertFilterThroughput);
        AssertSymbolFilterContentBounds();
        AssertSymbolFilterPresentation();
        using (var bitmap = new Bitmap(64, 64, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(bitmap)) g.FillRectangle(Brushes.Red, 28, 28, 8, 8);
            SymbolFilterRasterizer.Apply(bitmap, new SymbolFilters
                { Blur = SymbolBlurFilter.Default with { BlurY = 0 } });
            var fringe = bitmap.GetPixel(26, 32);
            AssertTimeline(fringe.A > 0 && fringe.A < 255 && fringe.R >= 250 && fringe.G == 0
                && bitmap.GetPixel(32, 27).A == 0,
                "Premultiplied blur darkened a saturated fringe or ignored a zero radius axis.");
        }
        foreach (var angle in new[] { 0f, 90f, -90f, 180f })
        {
            using var bitmap = new Bitmap(64, 64, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bitmap)) g.FillRectangle(Brushes.Red, 30, 30, 4, 4);
            var filter = SymbolShadowFilter.Default with
                { BlurX = 0, BlurY = 0, Distance = 12, Angle = angle, Opacity = 1 };
            SymbolFilterRasterizer.Apply(bitmap, new SymbolFilters { Shadow = filter });
            var x = 31 + (int)Math.Round(Math.Cos(angle * Math.PI / 180) * 12);
            var y = 31 + (int)Math.Round(Math.Sin(angle * Math.PI / 180) * 12);
            AssertTimeline(bitmap.GetPixel(31, 31).ToArgb() == Color.Red.ToArgb()
                && bitmap.GetPixel(x, y).ToArgb() == Color.Black.ToArgb(),
                "Zero-blur drop shadow changed source colors or used the wrong angle/distance.");
        }

        var scene = new VectorScene();
        scene.CreateEmpty(2);
        scene.LayerKinds[0] = DrawingLayerKind.Folder;
        scene.LayerParentIds[1] = scene.LayerIds[0];
        scene.SetLayerSymbolFilters(0, new SymbolFilters
        {
            Shadow = SymbolShadowFilter.Default with { BlurX = 0, BlurY = 0, Angle = 0, Distance = 30, Opacity = 1 }
        });
        using (var output = new Bitmap(64, 64, PixelFormat.Format32bppPArgb))
        using (var g = Graphics.FromImage(output))
        using (var compositor = new LayerBlendCompositor(output.Size, LayerFilterBounds.GetPadding(scene, 1)))
        {
            compositor.CompositeTo(g, scene, (graphics, layer) => graphics.FillRectangle(Brushes.Red, -20, 20, 8, 8));
            AssertTimeline(output.GetPixel(14, 24).ToArgb() == Color.Black.ToArgb(),
                "An offscreen source's inward drop shadow was clipped at the viewport edge.");
        }

        var project = VectorProject.CreateEmpty();
        var symbol = project.DrawingObjects[0];
        symbol.Scene.AddObject(0, PointF.Empty, new SizeF(500, 500), 0, 0,
            Color.Red, Color.Transparent, 4, ShapeKind.Rectangle);
        project.TryAddSceneInstance(project.Scenes[0].Id, symbol.Id, PointF.Empty, 0, out var instance);
        instance!.Filters = RegressionSymbolFilters;
        var rendered = new VectorScene();
        var composition = SceneCompositionBuilder.Build(rendered, project.Scenes[0], project.DrawingObjects, 0);
        using var stage = new StageControl(rendered) { ClientSize = new Size(180, 140), WorldGridOpacity = 0 };
        using (var bitmap = new Bitmap(180, 140, PixelFormat.Format32bppPArgb))
        using (var g = Graphics.FromImage(bitmap))
        {
            RequireMethod(typeof(StageControl), "DrawSceneGdi").Invoke(stage, [g, rendered, int.MaxValue, false]);
            var center = Point.Round(stage.WorldToScreen(0, 0));
            AssertTimeline(bitmap.GetPixel(center.X, center.Y).R > 200
                && bitmap.GetPixel(center.X + 14, center.Y).A > 0
                && bitmap.GetPixel(center.X + 14, center.Y).G > 0,
                "The Stage did not render blur and glow around a selected symbol's source.");
        }

        // Reference projection must preserve the location of raster/SVG source pixels
        // when the filter compositor adds margins to its offscreen surface.
        symbol.Scene.CreateEmpty();
        symbol.Scene.AddImportedSvgObject(0, PointF.Empty, new SizeF(1000, 1000), 0,
            "<svg xmlns='http://www.w3.org/2000/svg' width='40' height='40'><rect width='40' height='40' fill='#ff0000'/></svg>", "Filter raster");
        instance.Filters = new SymbolFilters
        {
            Shadow = SymbolShadowFilter.Default with { BlurX = 0, BlurY = 0, Distance = 25, Angle = 0, Opacity = 1 }
        };
        composition = SceneCompositionBuilder.Build(rendered, project.Scenes[0], project.DrawingObjects, 0);
        stage.ConfigureReferenceView(project.Scenes[0], SceneDimension.ThreeD);
        stage.SetReferenceCameraOrientation(0, 0);
        stage.SetSceneCompositionResult(composition, rendered);
        AssertTimeline(stage.TryProjectScenePosition(Vector3.Zero, out var projectedCenter, out _),
            "Filter reference fixture could not project its origin.");
        using (var bitmap = new Bitmap(180, 140, PixelFormat.Format32bppPArgb))
        using (var g = Graphics.FromImage(bitmap))
        {
            RequireMethod(typeof(StageControl), "DrawReference3DCurrentScene").Invoke(stage, [g]);
            var color = SampleBitmap(bitmap, projectedCenter);
            AssertTimeline(color.R > 245 && color.G < 10 && color.A > 245,
                "Reference projection shifted filtered SVG content by the offscreen padding.");
        }
        Console.WriteLine("symbol_filters_pixels_groups_stage_projection=ok");
    }

    private static void AssertSmallFilterRasters()
    {
        using var cache = new SymbolFilterGpuRasterizer();
        var filters = new SymbolFilters { Blur = SymbolBlurFilter.Default, Glow = SymbolGlowFilter.Default };
        for (int i = 0; i < 12; i++) Check(i, filters, 1, false);
        for (int i = 0; i < 12; i++) Check(i, filters, 1, true);
        Check(12, filters, 1, false);
        Check(12, filters, 1.25f, false);
        Check(12, filters with { Glow = filters.Glow with { ColorArgb = Color.Cyan.ToArgb() } }, 1, false);
        AssertTimeline(cache.CompletedApplications == 0, "Tiny filter fixture unexpectedly used GPU dispatch.");

        void Check(int input, SymbolFilters effect, float scale, bool hit)
        {
            using var source = new Bitmap(32, 32, PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(source)) graphics.FillRectangle(Brushes.White, 12, 12, 8, 8);
            source.SetPixel(15, 15, Color.FromArgb(255, input, 64, 32));
            using var reference = (Bitmap)source.Clone();
            var hits = cache.CacheHits;
            var expected = SymbolFilterRasterizer.Apply(reference, effect, scale);
            var actual = SymbolFilterRasterizer.Apply(source, effect, scale, cache);
            AssertTimeline(expected == actual && cache.CacheHits == hits + (hit ? 1 : 0),
                "Small blur/glow cache missed a match or reused different pixels, parameters or scale.");
            for (int y = 0; y < source.Height; y++)
                for (int x = 0; x < source.Width; x++)
                    if (source.GetPixel(x, y).ToArgb() != reference.GetPixel(x, y).ToArgb())
                        throw new InvalidOperationException($"Small filter raster mismatch at ({x},{y}).");
        }
    }

    private static void AssertLocalFlashEffects()
    {
        var scene = new VectorScene();
        scene.CreateEmpty(2);
        scene.LayerKinds[0] = DrawingLayerKind.Folder;
        scene.LayerParentIds[1] = scene.LayerIds[0];
        var glow = RegressionFlashGlow with { BlurX = 4, BlurY = 4, Quality = 1, ColorArgb = Color.Yellow.ToArgb() };
        var blur = glow with { Kind = SymbolFlashFilterKind.Blur, Quality = 3 };
        using var clip = new Region();
        using var compositor = new LayerBlendCompositor(new Size(96, 64), new(24, 24, 24, 24));
        var viewport = new Rectangle(0, 0, 96, 64);
        var box = new Rectangle(-3, 16, 18, 14);
        Region? Mask(int layer) => new Region(layer == 0 ? new Rectangle(0, 0, 16, 64) : new Rectangle(-8, 8, 20, 32));
        var draws = 0;
        void Draw(Graphics g, int layer) { draws++; g.FillRectangle(Brushes.Red, box); }
        foreach (var effect in new SymbolFilters[]
        {
            new() { FlashFilters = new([blur]) },
            new() { FlashFilters = new([glow, blur]) },
            new() { FlashFilters = new([blur, glow]) }
        })
        {
            scene.SetLayerSymbolFilters(0, effect.ToEditableEffects());
            scene.LayerBlendModes[0] = effect.FlashFilters!.Count == 1 ? LayerBlendMode.LinearDodge : LayerBlendMode.Isolate;
            foreach (var color in new[] { Color.Teal, Color.MidnightBlue })
            {
                using var full = new Bitmap(compositor.SurfaceSize.Width, compositor.SurfaceSize.Height, PixelFormat.Format32bppPArgb);
                using var local = new Bitmap(full.Width, full.Height, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(full)) g.Clear(color);
                using (var g = Graphics.FromImage(local)) g.Clear(color);
                compositor.CompositeRangeOnto(full, scene, 0, 2, clip, Draw, Mask, _ => true, viewport);
                var before = draws;
                compositor.CompositeRangeOnto(local, scene, 0, 2, clip, Draw, Mask, _ => true, viewport,
                    _ => box, (layer, key) => { key.Add(layer); return true; });
                AssertTimeline(draws == before + (color == Color.Teal ? 1 : 0), "Incorrect filtered source reuse.");
                AssertTimeline(full.GetPixel(29, 45).ToArgb() != color.ToArgb(), "Empty filtered reference.");
                for (int y = 0; y < full.Height; y++)
                for (int x = 0; x < full.Width; x++)
                    AssertTimeline(full.GetPixel(x, y) == local.GetPixel(x, y), $"Local Flash effect changed ({x},{y}).");
            }
        }
    }

    private static void AssertBoundedFilterCompositing()
    {
        AssertIsolatedBitmapReplay();
        var scene = new VectorScene();
        scene.CreateEmpty(3);
        scene.LayerKinds[0] = DrawingLayerKind.Folder;
        scene.LayerParentIds[1] = scene.LayerIds[0];
        scene.LayerBlendModes[0] = LayerBlendMode.Isolate;
        using var clip = new Region();
        using var compositor = new LayerBlendCompositor(new Size(80, 48), new(32, 24, 32, 24));
        var viewport = new Rectangle(0, 0, 80, 48);
        foreach (var nested in new[] { false, true })
        foreach (var masked in new[] { false, true })
        foreach (var distance in new[] { 19f, 17f })
        {
            scene.LayerOpacity[1] = nested ? .6f : 1f;
            scene.SetLayerSymbolFilters(0, new SymbolFilters
            {
                Shadow = SymbolShadowFilter.Default with { Distance = distance, Angle = 0, BlurX = 4, BlurY = 3, Opacity = 1 }
            });
            Rectangle Bounds(int layer) => layer == 1 ? new(-15, 8, 12, 12) : new(42, 17, 15, 12);
            Region? Mask(int layer) => masked && layer == 0 ? new Region(new Rectangle(0, 0, 8, 48)) : null;
            void Draw(Graphics g, int layer) => g.FillRectangle(Brushes.Red, Bounds(layer));
            using var full = new Bitmap(compositor.SurfaceSize.Width, compositor.SurfaceSize.Height, PixelFormat.Format32bppPArgb);
            compositor.CompositeRangeOnto(full, scene, 0, 3, clip, Draw, Mask, _ => true, viewport);
            AssertTimeline(full.GetPixel(32 + 6, 24 + 14).A > 0, "Offscreen shadow reference was empty.");
            for (var repeat = 0; repeat < 2; repeat++)
            {
                using var actual = new Bitmap(full.Width, full.Height, PixelFormat.Format32bppPArgb);
                compositor.CompositeRangeOnto(actual, scene, 0, 3, clip, Draw, Mask, _ => true, viewport,
                    layer => Bounds(layer), (layer, key) => { key.Add(layer); return true; }, retainIsolated: true);
                for (var y = 0; y < full.Height; y++)
                for (var x = 0; x < full.Width; x++)
                    AssertTimeline(full.GetPixel(x, y) == actual.GetPixel(x, y), "Bounded shadow or mask changed pixels.");
            }
        }
        Console.WriteLine("bounded_filter_pixels=ok");
    }

    private static void AssertIsolatedBitmapReplay()
    {
        var host = new VectorScene();
        host.CreateEmpty();
        var art = new VectorScene();
        art.CreateEmpty(3);
        art.LayerKinds[0] = art.LayerKinds[1] = DrawingLayerKind.Folder;
        art.LayerParentIds[1] = art.LayerIds[0];
        art.LayerParentIds[2] = art.LayerIds[1];
        art.LayerBlendModes[0] = LayerBlendMode.LinearDodge;
        art.LayerBlendModes[1] = LayerBlendMode.Isolate;
        art.SetLayerSymbolFilters(1, new() { Blur = SymbolBlurFilter.Default });
        var bitmap = art.AddBitmapObject(2, PointF.Empty, new BitmapObjectData
            { ImageAssetId = "smoke", PlacedSize = new SizeF(750, 600) });
        var sampling = BitmapSampling.Linear;
        var image = Pattern("first", 170);
        static BitmapImageRaster Pattern(string id, byte red)
        {
            var raster = new BitmapImageRaster(new(id, 8, 8));
            for (int i = 0; i < raster.Pixels.Length; i += 4)
            {
                raster.Pixels[i + 2] = i % 8 == 0 ? red : (byte)0;
                raster.Pixels[i + 3] = 192;
            }
            return raster;
        }
        StageControl CreateStage()
        {
            var stage = new StageControl(host)
            {
                Size = new Size(128, 96), WorldGridOpacity = 0, BackColor = Color.Black,
                BitmapImageResolver = _ => image, BitmapImageSamplingProvider = _ => sampling
            };
            stage.BindUnderlayScene(art, new Dictionary<int, (int, int)> { [0] = (0, art.LayerCount) });
            stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
            return stage;
        }
        using var editor = CreateStage();
        using var initial = editor.RenderBaseBitmap().Bitmap;
        var compositor = RequireField(typeof(StageControl), "_layerBlendCompositor");
        int Hits() => ((LayerBlendCompositor)compositor.GetValue(editor)!).IsolatedLayerHits;
        void Check(string operation, bool reuse)
        {
            var before = Hits();
            using var actual = editor.RenderBaseBitmap().Bitmap;
            using var cold = CreateStage();
            using var expected = cold.RenderBaseBitmap().Bitmap;
            AssertTimeline(Hits() == before + (reuse ? 1 : 0)
                && ReadFilterPixels(actual).AsSpan().SequenceEqual(ReadFilterPixels(expected)),
                $"Unexpected isolated bitmap replay or pixels after {operation}.");
        }
        Check("repeat", true);
        sampling = BitmapSampling.Point;
        Check("sampling change", false);
        image = Pattern("second", 65);
        Check("image replacement", false);
        art.TranslateObjectsForPreview([bitmap], 175, 0);
        Check("translation", false);
        art.LayerOpacity[1] = .52f;
        Check("child opacity", false);
        art.SetLayerSymbolFilters(1, new() { Blur = SymbolBlurFilter.Default with { BlurX = 2 } });
        Check("child filter", false);
        Check("unchanged nested filter", true);
        var box = art.GetRawObjectWorldBounds(bitmap);
        var envelope = DistortEnvelope.FromBounds(box);
        var anchor = envelope.GetAnchors(DistortSide.Top)[0];
        var handle = new DistortHandleRef(DistortSide.Top, anchor.Id, DistortHandleKind.OutgoingControl);
        var bent = envelope.WithHandle(handle, anchor.OutgoingControl, new PointF(anchor.OutgoingControl.X, box.Top - 100));
        art.SetObjectDistortions(bitmap, [new DistortWarp(TransformOverlayFrame.FromBounds(box), bent)]);
        Check("warp", false);
        Check("completed warp", false);
        Check("retained warp", true);
        art.SetLayerSymbolFilters(1, new() { Glow = SymbolGlowFilter.NewLight });
        Check("additive light", false);
        Check("repeated additive light", false);
    }

    private static void AssertBoundedVectorCompositing()
    {
        AssertRadialReplay();
        AssertPreviewVectorInvalidation();
        var scene = new VectorScene();
        scene.CreateEmpty(3);
        using var clip = new Region();
        using var compositor = new LayerBlendCompositor(new Size(80, 48), new SymbolFilterPadding(5, 4, 3, 6));
        using var ink = new SolidBrush(Color.FromArgb(123, 180, 30, 220));
        foreach (var offset in new[] { 0, 12, -7 })
        {
            Rectangle Bounds(int layer) => new(offset + 4 + layer * 13, 3 + layer * 4, 25, 24);
            void Draw(Graphics graphics, int layer)
            {
                var box = Rectangle.Inflate(Bounds(layer), -2, -2);
                graphics.FillEllipse(ink, box);
                graphics.FillRectangle(ink, box.X + 4, box.Y, 5, 7);
            }
            using var full = new Bitmap(compositor.SurfaceSize.Width, compositor.SurfaceSize.Height, PixelFormat.Format32bppPArgb);
            using var bounded = new Bitmap(full.Width, full.Height, PixelFormat.Format32bppPArgb);
            using var cached = new Bitmap(full.Width, full.Height, PixelFormat.Format32bppPArgb);
            bool Describe(int layer, List<int> key) { key.Add(ink.Color.ToArgb()); return true; }
            compositor.CompositeRangeOnto(full, scene, 0, 3, clip, Draw, null, _ => true, new Rectangle(0, 0, 80, 48));
            compositor.CompositeRangeOnto(bounded, scene, 0, 3, clip, Draw, null, _ => true,
                new Rectangle(0, 0, 80, 48), layer => Bounds(layer), Describe);
            var before = compositor.VectorLayerHits;
            compositor.CompositeRangeOnto(cached, scene, 0, 3, clip, Draw, null, _ => true,
                new Rectangle(0, 0, 80, 48), layer => Bounds(layer), Describe);
            AssertTimeline(compositor.VectorLayerHits == before + 3, "Unchanged layers were not reused.");
            AssertTimeline(full.GetPixel(offset + 19, 17).A > 0, "Missing vector reference pixels.");
            for (var y = 0; y < full.Height; y++)
                for (var x = 0; x < full.Width; x++)
                    AssertTimeline(full.GetPixel(x, y) == bounded.GetPixel(x, y) && full.GetPixel(x, y) == cached.GetPixel(x, y),
                        "Bounded vector composition changed translucent pixels or retained previous layer content.");
            ink.Color = Color.FromArgb(123, 180, 30, 220 + offset + 8);
            compositor.CompositeRangeOnto(cached, scene, 0, 3, clip, Draw, null, _ => true,
                new Rectangle(0, 0, 80, 48), layer => Bounds(layer), Describe);
            AssertTimeline(compositor.VectorLayerHits == before + 3, "A color edit reused old pixels.");
            compositor.BeginVectorFrame(offset, 0, 1, 0);
            compositor.CompositeRangeOnto(cached, scene, 0, 3, clip, Draw, null, _ => true,
                new Rectangle(0, 0, 80, 48), layer => Bounds(layer), Describe);
            AssertTimeline(compositor.VectorLayerHits == before + 3, "A camera change reused old pixels.");
        }

        // A cropped source needs the original backdrop, absolute dissolve
        // coordinates and the actual bitmap stride. Change the backdrop
        // between passes to catch accidental replay of a blended result.
        foreach (var mode in Enum.GetValues<LayerBlendMode>())
        foreach (var backdrop in new[] { Color.Teal, Color.OrangeRed })
        {
            scene.LayerBlendModes[0] = mode;
            scene.LayerOpacity[0] = .57f;
            Rectangle Bounds(int layer) => layer == 0 ? new(11, 6, 14, 14) : new(2, 1, 62, 33);
            using var brush = new SolidBrush(backdrop);
            void Draw(Graphics g, int layer) => g.FillRectangle(layer == 0 ? ink : brush, Bounds(layer));
            using var full = new Bitmap(compositor.SurfaceSize.Width, compositor.SurfaceSize.Height, PixelFormat.Format32bppPArgb);
            using var actual = new Bitmap(full.Width, full.Height, PixelFormat.Format32bppPArgb);
            compositor.CompositeRangeOnto(full, scene, 0, 2, clip, Draw, null, _ => true, null);
            compositor.CompositeRangeOnto(actual, scene, 0, 2, clip, Draw, null, _ => true, null,
                layer => Bounds(layer), (layer, key) => { key.Add(layer == 0 ? ink.Color.ToArgb() : backdrop.ToArgb()); return true; });
            for (var y = 0; y < full.Height; y++)
            for (var x = 0; x < full.Width; x++)
                AssertTimeline(full.GetPixel(x, y) == actual.GetPixel(x, y), $"Cropped {mode} changed pixels at ({x},{y}).");
        }
        Console.WriteLine("bounded_blend_modes=ok");
    }

    private static void AssertActiveExposureBounds()
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        var track = scene.Timeline.FindTrackByTargetId(scene.LayerIds[0])!;
        scene.Timeline.SetTrackDuration(track.Id, 5);
        var order = new SceneRenderOrderBuffer();
        int Add(int x) => scene.AddPathObject(0, [new(x, 0), new(x + 10, 0), new(x, 10)],
            0, Color.Blue, Color.Transparent, 128);
        var a = Add(0);
        scene.Timeline.InsertBlankKeyframe(track.Id, 2);
        scene.Timeline.InsertBlankKeyframe(track.Id, 3);
        scene.EditFrame = 3;
        var b = Add(300);
        for (int i = 1; i < 520; i++) Add(300 + i * 20);
        var view = new RectangleF(-20, -20, 12000, 60);
        foreach (var workers in new[] { 1, 4 })
        {
            using var limit = ParallelBatch.PushWorkerLimit(workers);
            foreach (int frame in new[] { 0, 3, 2, 4, 1 })
            {
                order.Collect(scene, view, frame);
                var drawn = order.GetLayerObjects(0);
                AssertTimeline(drawn.Count == (frame < 2 ? 1 : frame == 2 ? 0 : 520)
                    && (drawn.Count == 0 || drawn[0] == (frame < 2 ? a : b))
                    && drawn.All(i => order.CollectedWorldBounds(i) == scene.GetObjectWorldBounds(i)),
                    $"A sparse, held or blank exposure used stale bounds at frame {frame}.");
            }
        }
    }

    private static void AssertPreviewVectorInvalidation()
    {
        AssertActiveExposureBounds();
        var scene = new VectorScene();
        scene.CreateEmpty();
        int Polygon(float x) => scene.AddPathObject(0, [new(x, 0), new(x + 150, 0), new(x, 200)],
            0, Color.Blue, Color.Transparent, 3);
        var a = Polygon(0);
        var b = Polygon(600);
        var order = new SceneRenderOrderBuffer();
        var view = new RectangleF(-50, -50, 900, 400);
        order.Collect(scene, view, 0);
        var session = scene.BeginTransformSession([a]);
        var before = scene.GeometryRevision;
        scene.ApplyTranslationSessionForPreview(session, -500, 0);
        order.Collect(scene, view, 0);
        AssertTimeline(scene.PreviewBoundsChangesSince(before).SequenceEqual([a])
            && order.GetLayerObjects(0).SequenceEqual([b]), "Preview did not cull the moved polygon.");
        scene.ApplyTransformSession(session, p => new PointF(300 - p.Y, p.X), false, false);
        order.Collect(scene, view, 0);
        AssertTimeline(order.VisibleCount == 2 && order.CollectedWorldBounds(a) == scene.GetObjectWorldBounds(a),
            "Rotated preview reused the previous bounds.");
        // Two edits before the next paint require the complete collection.
        scene.TranslateObjectsForPreview([b], 900, 0);
        scene.ApplyTranslationSessionForPreview(session, 100, 0);
        order.Collect(scene, view, 0);
        AssertTimeline(order.GetLayerObjects(0).SequenceEqual([a]), "A skipped revision left another polygon visible.");

        List<int> Describe()
        {
            var key = new List<int>();
            AssertTimeline(VectorLayerCache.AppendPaint(key, scene, b)
                && VectorLayerCache.AppendObject(key, scene, b, allowPolygons: true), "Polygon was not retained.");
            return key;
        }
        scene.SetLinearGradient(b, Color.Blue, Color.Red);
        var first = Describe();
        scene.SetLinearGradient(b, Color.Blue, Color.Green);
        var second = Describe();
        AssertTimeline(!first.SequenceEqual(second), "Linear paint changed without invalidating the layer.");
        if (!scene.TryGetPathLocalContours(b, out var rings)) throw new InvalidOperationException("Missing polygon.");
        rings[0][0].X += 1;
        AssertTimeline(!second.SequenceEqual(Describe()), "An in-place polygon edit reused old pixels.");
        Console.WriteLine("vector_preview_bounds_and_paint=ok");
    }

    private static void AssertRadialReplay()
    {
        var cache = new RadialGradientCache();
        using var shape = new System.Drawing.Drawing2D.GraphicsPath();
        shape.AddEllipse(11.25f, 4.5f, 140, 80);
        GradientStop[] stops = [new(0, Color.FromArgb(111, 150, 100, 60).ToArgb()),
            new(1, Color.FromArgb(56, 90, 130, 180).ToArgb())];
        var center = new PointF(80, 46);
        var repeat = 0;
        foreach (var color in new[] { Color.Teal, Color.OrangeRed })
        foreach (var radius in new[] { 70f, 64f })
        {
            using var expected = Render(false);
            for (var attempt = 0; attempt < 2; attempt++)
            {
                using var actual = Render(true);
                for (var y = 0; y < actual.Height; y++)
                for (var x = 0; x < actual.Width; x++)
                    AssertTimeline(actual.GetPixel(x, y) == expected.GetPixel(x, y), "Radial gradient replay changed pixels.");
                AssertTimeline(cache.Hits == repeat + attempt, "Gradient replay lost a hit or ignored the backdrop or radius.");
            }
            repeat++;
            Bitmap Render(bool useCache)
            {
                var target = new Bitmap(186, 120, PixelFormat.Format32bppPArgb);
                using var g = Graphics.FromImage(target);
                g.Clear(color);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TranslateTransform(3, 7);
                void Draw() => StageControl.DrawGradientRings(g, shape, center, radius, stops);
                if (!useCache || !cache.TryDraw(target, g, 0, shape, center, radius, stops, Draw)) Draw();
                return target;
            }
        }
        cache.Clear();
        var hits = cache.Hits;
        using var ink = new SolidBrush(Color.FromArgb(110, 150, 120, 110));
        foreach (var background in new[] { Color.Teal, Color.OrangeRed })
        {
            using var expected = new Bitmap(186, 120, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(expected))
            {
                g.Clear(background);
                StageControl.FillPathAntialiased(g, shape, ink);
            }
            for (var attempt = 0; attempt < 2; attempt++)
            {
                using var actual = new Bitmap(186, 120, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(actual))
                {
                    g.Clear(background);
                    AssertTimeline(cache.TryDrawSolid(actual, g, 0, shape, ink) && cache.Hits == hits + attempt,
                        "Solid fill replay ignored a backdrop edit or missed an identical surface.");
                }
                for (var y = 0; y < actual.Height; y++)
                for (var x = 0; x < actual.Width; x++)
                    AssertTimeline(actual.GetPixel(x, y) == expected.GetPixel(x, y), "Solid replay changed pixels.");
            }
            hits++;
        }
        cache.Clear();
        Console.WriteLine("radial_pixels_backdrop=ok");
    }

    private static void AssertNormalCompositingFastPath()
    {
        const int size = 256;
        var source = new int[size * size]; var backdrop = new int[size * size];
        var random = new Random(93721);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            source[y * size + x] = Pixel(x); backdrop[y * size + x] = Pixel(y);
        }
        using var compositor = new LayerBlendCompositor(new Size(size, size));
        var reference = (Func<int, int, LayerBlendMode, float, uint, int, int, int>)
            typeof(LayerBlendCompositor).GetMethod("CompositePixel", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .CreateDelegate(typeof(Func<int, int, LayerBlendMode, float, uint, int, int, int>));
        var composite = (Action<Bitmap, Bitmap, LayerBlendMode, float, uint>)
            typeof(LayerBlendCompositor).GetMethod("CompositeSurface", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .CreateDelegate(typeof(Action<Bitmap, Bitmap, LayerBlendMode, float, uint>), compositor);
        int maxError = 0;
        // Include the old fractional-opacity and non-Normal routes as controls.
        foreach (var mode in new[] { LayerBlendMode.Normal, LayerBlendMode.Multiply, LayerBlendMode.Dissolve })
        foreach (var opacity in new[] { 1f, 0.43f })
        foreach (var crop in new[] { false, true })
        {
            using var src = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            using var dst = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            Copy(src, source, true); Copy(dst, backdrop, true);
            if (crop)
            {
                var regions = (Dictionary<Bitmap, Rectangle>)RequireField(typeof(LayerBlendCompositor), "_filterBounds").GetValue(compositor)!;
                // Column zero has exactly zero alpha, so cropping it is exact.
                regions[src] = new Rectangle(1, 0, size - 1, size);
            }
            composite(dst, src, mode, opacity, 0);
            var actual = new int[size * size]; Copy(dst, actual, false);
            for (int i = 0; i < actual.Length; i++)
            {
                int expected = reference(backdrop[i], source[i], mode, opacity, 0, i % size, i / size);
                for (int shift = 0; shift < 32; shift += 8)
                {
                    int delta = Math.Abs((actual[i] >> shift & 255) - (expected >> shift & 255));
                    maxError = Math.Max(maxError, delta);
                    AssertTimeline(delta <= (mode == LayerBlendMode.Normal && opacity == 1 ? 1 : 0),
                        $"Normal composite changed alpha/color: index={i}, channel={shift}, error={delta}");
                }
            }
        }
        Console.WriteLine($"normal_composite_alpha_pairs=65536,maximum_channel_error={maxError}");
        var scene = new VectorScene(); scene.CreateEmpty();
        using var reuse = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using var reuseGraphics = Graphics.FromImage(reuse);
        scene.SetLayerSymbolFilters(0, RegressionSymbolFilters);
        compositor.CompositeTo(reuseGraphics, scene, (g, _) => g.FillRectangle(Brushes.Red, 20, 20, 12, 12));
        scene.SetLayerSymbolFilters(0, default);
        reuseGraphics.Clear(Color.Transparent);
        compositor.CompositeTo(reuseGraphics, scene, (g, _) => g.FillRectangle(Brushes.Blue, 200, 200, 20, 20));
        AssertTimeline(reuse.GetPixel(210, 210).B == 255 && reuse.GetPixel(25, 25).A == 0,
            "Pooled surface retained the previous filter bounds or pixels.");
        Console.WriteLine("normal_composite_filtered_roi_pool_reuse=ok");
        int Pixel(int alpha) => (alpha << 24) | (random.Next(alpha + 1) << 16) | (random.Next(alpha + 1) << 8) | random.Next(alpha + 1);
        static void Copy(Bitmap bitmap, int[] pixels, bool write)
        {
            var data = bitmap.LockBits(new Rectangle(0, 0, size, size), write ? ImageLockMode.WriteOnly : ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                for (int y = 0; y < size; y++)
                    if (write) System.Runtime.InteropServices.Marshal.Copy(pixels, y * size, data.Scan0 + y * data.Stride, size);
                    else System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * size, size);
            }
            finally { bitmap.UnlockBits(data); }
        }
    }

    private static void AssertEdgeFilters()
    {
        var effect = SymbolEdgeFilter.Default with { StartColorArgb = Color.Red.ToArgb(), EndColorArgb = Color.Blue.ToArgb() };
        SymbolFilters[] cases = [new() { Bevel = effect }, new() { GradientBevel = effect }, new() { GradientGlow = effect }];
        for (int index = 0; index < cases.Length; index++)
        {
            using var source = new Bitmap(96, 96, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(source)) g.FillRectangle(Brushes.Gray, 30, 30, 36, 36);
            using var output = source.Clone(new Rectangle(0, 0, 96, 96), PixelFormat.Format32bppPArgb);
            SymbolFilterRasterizer.Apply(output, cases[index]);
            bool changed = false, expanded = false;
            for (int y = 0; y < 96; y++)
            for (int x = 0; x < 96; x++)
            {
                var before = source.GetPixel(x, y); var after = output.GetPixel(x, y);
                changed |= before.ToArgb() != after.ToArgb();
                expanded |= before.A == 0 && after.A > 0;
                if (index < 2) AssertTimeline(before.A == after.A, "Bevel changed silhouette alpha.");
            }
            AssertTimeline(changed && (index < 2 || expanded), "Edge filter did not shade the silhouette or create gradient glow.");
            var zero = effect with { Opacity = 0 };
            using var unchanged = source.Clone(new Rectangle(0, 0, 96, 96), PixelFormat.Format32bppPArgb);
            SymbolFilterRasterizer.Apply(unchanged, new SymbolFilters { Bevel = zero, GradientBevel = zero, GradientGlow = zero });
            AssertTimeline(unchanged.GetPixel(30, 40) == source.GetPixel(30, 40), "Zero-opacity edge filters changed pixels.");
            using var fallback = source.Clone(new Rectangle(0, 0, 96, 96), PixelFormat.Format32bppPArgb);
            using var gpu = new SymbolFilterGpuRasterizer();
            SymbolFilterRasterizer.Apply(fallback, cases[index], 1, gpu);
            for (int y = 0; y < 96; y++)
            for (int x = 0; x < 96; x++)
                {
                    var a = output.GetPixel(x,y); var b = fallback.GetPixel(x,y);
                    AssertTimeline(Math.Abs(a.A-b.A) <= 1 && Math.Abs(a.R-b.R) <= 1 && Math.Abs(a.G-b.G) <= 1 && Math.Abs(a.B-b.B) <= 1,
                        "Edge filter accelerator changed output.");
                }
        }
        AssertTimeline(!(new SymbolFilters { Bevel = effect with { Distance = float.NaN } }).IsValid,
            "Nonfinite bevel parameters were accepted.");
        Console.WriteLine("symbol_filters_bevel_gradient_pixels=ok");
    }

    private static void AssertOuterGlowPixels()
    {
        foreach (bool flash in new[] { false, true })
        {
            var glow = SymbolGlowFilter.Default with
                { QuantizedBlur = flash, Quality = 3, Strength = 2, Opacity = 128 / 255f };
            using var square = new Bitmap(64, 64, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(square)) g.FillRectangle(Brushes.Red, 24, 24, 16, 16);
            SymbolFilterRasterizer.Apply(square, new SymbolFilters { Glow = glow });
            // Pre-optimization CPU samples, starting just outside the right edge.
            byte[] alpha = flash ? [107, 85, 64, 46, 31, 20, 11, 5, 2, 0] : [112, 84, 58, 37, 22, 11, 5, 2, 0];
            for (int i = 0; i < alpha.Length; i++)
                AssertTimeline(square.GetPixel(40 + i, 32).A == alpha[i], $"Outer glow tail changed at {i}, flash={flash}.");

            foreach (var (x, y, passes) in new[] { (0f, 0f, 1), (0f, 6.5f, 2), (7.5f, 0f, 3), (3.25f, 9.5f, 15) })
            {
                using var fast = new Bitmap(97, 81, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(fast))
                using (var brush = new SolidBrush(Color.FromArgb(137, 240, 33, 99)))
                {
                    g.FillRectangle(Brushes.Blue, 0, 0, 13, 17);
                    g.FillEllipse(brush, 21, 17, 58, 42);
                }
                fast.SetPixel(96, 80, Color.FromArgb(1, 0, 255, 0));
                using var full = fast.Clone(new Rectangle(Point.Empty, fast.Size), fast.PixelFormat);
                var filters = new SymbolFilters { Glow = glow with { BlurX = x, BlurY = y, Quality = passes,
                    ColorArgb = Color.FromArgb(183, 76, 254, 117).ToArgb(), Strength = 8.5f } };
                // Large imported strengths stay in the original Flash stack.
                if (flash && passes == 15)
                    filters = new SymbolFilters { FlashFilters = new([filters.Glow.QuantizedEffect with { Strength = 14 }]) };
                // Force the full float chain without changing support or any pixel.
                var reference = filters with { GradientGlow = SymbolEdgeFilter.Default with
                    { Strength = 0, BlurX = 0, BlurY = 0, Distance = 0 } };
                var bounds = SymbolFilterRasterizer.Apply(fast, filters, 1.35f);
                var expected = SymbolFilterRasterizer.Apply(full, reference, 1.35f);
                AssertTimeline(bounds == expected && ReadFilterPixels(fast).AsSpan().SequenceEqual(ReadFilterPixels(full)),
                    $"Outer glow fast path differs from full chain, flash={flash}, blur={x}x{y}, passes={passes}.");
            }
        }
        Console.WriteLine("symbol_filters_outer_glow_pargb=ok");
    }

    private static void AssertAdditiveGlow()
    {
        var scene = new VectorScene();
        scene.CreateEmpty(layers: 7);
        var colors = new[] { Color.Red, Color.Lime, Color.Blue };
        Rectangle[] emitters = [new(20, 32, 42, 64), new(66, 32, 42, 64), new(36, 8, 56, 53)];
        var glow = SymbolGlowFilter.NewLight with { BlurX = 24, BlurY = 24, Strength = 6 };
        for (var layer = 0; layer < 6; layer += 2)
        {
            scene.LayerKinds[layer] = DrawingLayerKind.Folder;
            scene.LayerParentIds[layer + 1] = scene.LayerIds[layer];
            scene.SetLayerBlendMode(layer, LayerBlendMode.Isolate);
        }
        using var result = new Bitmap(128, 128, PixelFormat.Format32bppPArgb);
        using var compositor = new LayerBlendCompositor(result.Size);
        Color Sample(int lights, bool batched = false, bool reverse = false, float opacity = 1)
        {
            int Index(int layer) => reverse ? 2 - layer / 2 : layer / 2;
            for (var i = 0; i < 6; i += 2)
            {
                var index = Index(i);
                scene.SetLayerSymbolFilters(i, new() { Glow = glow with { ColorArgb = colors[index].ToArgb() } });
                scene.LayerOpacity[i] = opacity;
            }
            void Draw(Graphics g, int layer)
            {
                if (layer == 6) g.FillRectangle(Brushes.Black, 0, 0, 128, 128);
                else if ((lights & (1 << Index(layer))) != 0) g.FillRectangle(Brushes.Coral, emitters[Index(layer)]);
            }
            using var target = Graphics.FromImage(result);
            target.Clear(Color.Transparent);
            if (batched) compositor.CompositeBatchesTo(target, scene, _ => true,
                (g, batch) => { foreach (var layer in batch) Draw(g, layer); });
            else compositor.CompositeTo(target, scene, Draw);
            return result.GetPixel(64, 64);
        }
        AssertTimeline(Sample(3).ToArgb() == Color.Yellow.ToArgb() && Sample(5).ToArgb() == Color.Magenta.ToArgb()
            && Sample(6).ToArgb() == Color.Cyan.ToArgb() && Sample(7).ToArgb() == Color.White.ToArgb()
            && Sample(7, batched: true, reverse: true).ToArgb() == Color.White.ToArgb(),
            "Overlapping RGB halos failed additive primary/secondary mixing across isolated groups.");
        AssertTimeline(result.GetPixel(64, 49).ToArgb() == Color.Coral.ToArgb(),
            "Additive light recolored the opaque foreground emitter.");
        var half = Sample(7, opacity: 0.5f);
        AssertTimeline(half.R is >= 187 and <= 189 && half.R == half.G && half.G == half.B,
            $"Expected half-energy linear white, got {half}.");

        var project = VectorProject.CreateEmpty();
        var symbol = project.DrawingObjects[0];
        symbol.Scene.AddObject(0, PointF.Empty, new SizeF(750, 750), 0, 0,
            Color.Coral, Color.Transparent, 0, ShapeKind.Rectangle);
        PointF[] positions = [new(-450, 0), new(450, 0), new(0, -450)];
        for (int i = 0; i < colors.Length; i++)
        {
            AssertTimeline(project.TryAddSceneInstance(project.Scenes[0].Id, symbol.Id, positions[i], 0, out var item),
                "Could not create RGB symbol instances.");
            item!.Filters = new() { Glow = glow with { ColorArgb = colors[i].ToArgb() } };
        }
        var composed = new VectorScene();
        var composition = SceneCompositionBuilder.Build(composed, project.Scenes[0], project.DrawingObjects, 0);
        using (var export = new StageControl(composed))
        {
            export.SetSceneCompositionResult(composition, composed);
            using var png = export.CaptureTransparentArtwork(PointF.Empty, result.Size, 1);
            AssertTimeline(png.GetPixel(64, 64).ToArgb() == Color.White.ToArgb() && png.GetPixel(0, 0).A == 0,
                $"Transparent symbol export lost the three overlapping lights: {png.GetPixel(64, 64)}.");
        }
        var host = new VectorScene();
        host.CreateEmpty();
        using (var editor = new StageControl(host) { Size = result.Size, WorldGridOpacity = 0, BackColor = Color.Black })
        using (var graphics = Graphics.FromImage(result))
        {
            editor.BindUnderlayScene(composed, new Dictionary<int, (int, int)> { [0] = (0, composed.LayerCount) });
            editor.RestoreViewState(editor.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
            RequireMethod(typeof(StageControl), "DrawGdiBase2D").Invoke(editor, [graphics, false]);
            AssertTimeline(result.GetPixel(64, 64).ToArgb() == Color.White.ToArgb(),
                $"Host composition lost RGB light: {result.GetPixel(64, 64)}.");
        }

        var ring = new VectorScene();
        ring.CreateEmpty();
        using var path = new System.Drawing.Drawing2D.GraphicsPath();
        path.AddEllipse(18, 18, 92, 92);
        path.AddEllipse(40, 40, 48, 48);
        int Halo(float gamma)
        {
            ring.SetLayerSymbolFilters(0, new() { Glow = SymbolGlowFilter.NewLight with
                { Gamma = gamma, ColorArgb = Color.Red.ToArgb(), BlurX = 14, BlurY = 14 } });
            using var target = Graphics.FromImage(result);
            target.Clear(Color.Black);
            compositor.CompositeTo(target, ring, (g, _) => g.FillPath(Brushes.White, path),
                _ => new Region(new Rectangle(48, 0, 80, 128)));
            // The diagonal corner at (108,19) is inside the finite support
            // of both axes. At high gamma it can pick up a faint tail.
            AssertTimeline(result.GetPixel(64, 64).R == 0 && result.GetPixel(48, 19).R > result.GetPixel(108, 19).R
                && result.GetPixel(114, 11).R == 0 && result.GetPixel(47, 19).R == 0
                && result.GetPixel(85, 64).R > 0, "Glow filled a hole, followed the bounding box or escaped its clip.");
            return result.GetPixel(83, 64).R;
        }
        int low = Halo(0.65f), normal = Halo(1), high = Halo(2.2f);
        AssertTimeline(low < normal && normal < high, "Glow gamma did not shape the falloff or reused stale pixels.");
        ring.SetLayerSymbolFilters(0, new() { Glow = glow with { ColorArgb = Color.Red.ToArgb() } });
        using (var target = Graphics.FromImage(result))
        {
            target.Clear(Color.Black);
            compositor.CompositeTo(target, ring, (g, _) => g.FillEllipse(Brushes.Red, 24, 24, 80, 80));
            // GDI+ may rasterize a red edge as A=238, R=237. Compare with
            // the actual premultiplied edge over saturated red, byte for byte.
            using var edge = new Bitmap(128, 128, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(edge))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighQuality;
                g.FillEllipse(Brushes.Red, 24, 24, 80, 80);
            }
            var raw = ReadFilterPixels(edge);
            AssertTimeline(Enumerable.Range(39, 51).All(x =>
            {
                var p = (32 * 128 + x) * 4;
                return result.GetPixel(x, 32).R == raw[p + 2] + 255 - raw[p + 3];
            }),
                "A saturated glow darkened an antialiased edge of its own emitter.");
        }
        var artwork = new VectorScene();
        artwork.CreateEmpty();
        artwork.AddObject(0, PointF.Empty, new SizeF(750, 750), 0, 0, Color.Black, Color.Transparent, 4, ShapeKind.Rectangle);
        artwork.SetLayerSymbolFilters(0, new() { Glow = glow with { ColorArgb = Color.Red.ToArgb() } });
        using var stage = new StageControl(artwork) { Size = result.Size, WorldGridOpacity = 0 };
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        using (var graphics = Graphics.FromImage(result))
        {
            var render = RequireMethod(typeof(StageControl), "DrawGdiBase2D");
            stage.BackColor = Color.Black;
            render.Invoke(stage, [graphics, false]);
            AssertTimeline(result.GetPixel(83, 64).R > 200 && result.GetPixel(64, 64).R == 0,
                "The stage misplaced or lost its additive halo.");
            stage.BackColor = Color.White;
            render.Invoke(stage, [graphics, false]);
            AssertTimeline(result.GetPixel(83, 64).ToArgb() == Color.White.ToArgb() && result.GetPixel(64, 64).R == 0,
                "Adding red light darkened a white stage or changed the emitter.");
        }
        Console.WriteLine($"symbol_additive_glow=ok,rgb=white,secondaries=ok,half={half.R},hole=ok,clip=ok,gamma={low}/{normal}/{high}");
    }

    private static void AssertPlanarGlowGpu()
    {
        var artwork = new VectorScene();
        artwork.CreateEmpty(layers: 4);
        Color[] colors = [Color.Red, Color.Lime, Color.Blue];
        PointF[] positions = [new(-450, 0), new(450, 0), new(0, -450)];
        var glow = SymbolGlowFilter.NewLight.WithSpread(24).WithStrength(6);
        for (int i = 0; i < 3; i++)
        {
            artwork.AddObject(i, positions[i], new SizeF(750, 750), 0, 0, Color.Coral, Color.Transparent, 4,
                ShapeKind.Rectangle);
            artwork.SetLayerSymbolFilters(i, new() { Glow = glow with { ColorArgb = colors[i].ToArgb() } });
        }
        using var host = new Form { ClientSize = new Size(256, 192), ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.None, AutoScaleMode = AutoScaleMode.None };
        using var stage = new StageControl(artwork) { Dock = DockStyle.Fill, WorldGridOpacity = 0, BackColor = Color.Black };
        host.Controls.Add(stage);
        stage.RestoreViewState(stage.CaptureViewState() with { Zoom = 1, CameraX = 0, CameraY = 0 });
        host.Show();
        PaintStage(stage);
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        if (!renderer.ExplicitGpuDeviceActive || Environment.GetEnvironmentVariable("VECTOR_DISABLE_GPU_FILTERS") == "1")
        {
            Console.WriteLine("symbol_planar_glow_gpu=unavailable");
            return;
        }
        Color Sample(int dx = 0, int dy = 0)
        {
            var pixels = CaptureStageGpuPixels(stage);
            AssertTimeline(stage.LastDirect2DSceneDrawPath == "gpu-glow" && stage.FilterRasterOffset == default,
                "Planar glow was not rendered or leaked the atlas transform.");
            int p = ((stage.Height / 2 + dy) * stage.Width + stage.Width / 2 + dx) * 4;
            return Color.FromArgb(pixels[p + 2], pixels[p + 1], pixels[p]);
        }
        AssertTimeline(Sample().ToArgb() == Color.White.ToArgb() && Sample(-18).ToArgb() == Color.Coral.ToArgb(),
            "The GPU did not mix the three lights in linear space or altered the front emitter.");
        artwork.SetLayerVisible(2, false);
        AssertTimeline(Sample().ToArgb() == Color.Yellow.ToArgb(), "A hidden blue light persisted.");
        artwork.SetLayerVisible(1, false);
        int Halo(float gamma)
        {
            artwork.SetLayerSymbolFilters(0, new() { Glow = glow.WithStrength(1) with
                { Gamma = gamma, ColorArgb = Color.Red.ToArgb(), BlurY = 8, Quality = 2 } });
            return Sample(4).R;
        }
        int low = Halo(0.65f), normal = Halo(1), high = Halo(2.2f);
        AssertTimeline(low < normal && normal < high && Sample(-18, 30).ToArgb() == Color.Black.ToArgb(),
            $"GPU glow gamma or asymmetric padding changed: {low}/{normal}/{high}.");
        stage.Pan(-110, 0);
        host.ClientSize = new Size(210, 192);
        AssertTimeline(Sample(-104).R > 0, "Offscreen emitter did not reach the viewport after resize.");
        stage.Pan(110, 0);
        renderer.ReleaseTarget();
        PaintStage(stage);
        AssertTimeline(Sample(4).R == high, "GPU glow changed after target recreation.");
        artwork.AddObject(3, PointF.Empty, new SizeF(10000, 10000), 0, 0,
            Color.Blue, Color.Transparent, 4, ShapeKind.Rectangle);
        AssertTimeline(Sample(4) is { B: 255, G: 0 } additive && additive.R == high,
            "The glow did not add light to the underlying artwork.");
        var sourceOver = artwork.GetLayerSymbolFilters(0).Glow with { Additive = false };
        artwork.SetLayerSymbolFilters(0, new() { Glow = sourceOver });
        AssertTimeline(Sample(4) is { R: > 0, B: < 255, G: 0 }, "Disabling additive light did not restore source-over.");
        artwork.AddPathObjectContours(0, [
            [new(500, -1000), new(2500, -1000), new(2500, 1000), new(500, 1000)],
            [new(1000, -500), new(1000, 500), new(2000, 500), new(2000, -500)]
        ], 0, Color.White, Color.Transparent, 8);
        artwork.SetLayerSymbolFilters(0, new() { Glow = SymbolGlowFilter.NewLight with { ColorArgb = Color.Red.ToArgb() } });
        AssertTimeline(Sample(60).ToArgb() == Color.Blue.ToArgb() && Sample(30).ToArgb() == Color.White.ToArgb()
            && Sample(41).R > 0, "A new vector path lost its hole or inner light edge.");
        artwork.SetLayerSymbolFilters(0, new() { Glow = glow, Blur = SymbolBlurFilter.Default });
        PaintStage(stage);
        AssertTimeline(!stage.LastFrameUsedDirect2D, "The standalone glow shader consumed a filter chain.");
        Console.WriteLine($"symbol_planar_glow_gpu=ok,rgb=white,visibility=ok,gamma={low}/{normal}/{high},resize=ok,reset=ok,backdrop=ok,hole=ok,chain=ok");
    }

    private static void AssertGlowSpread()
    {
        var glow = SymbolGlowFilter.NewLight.WithSpread(24);
        var bright = glow.WithStrength(10);
        var legacy = bright with { StrengthSpread = false };
        var flash = legacy with { QuantizedBlur = true, BlurY = 12 };
        AssertTimeline(glow.EffectiveSpread == (24f, 24f) && legacy.EffectiveSpread == glow.EffectiveSpread
            && bright.Spread == 24 && bright.EffectiveSpread is { X: > 42 and < 43 } expanded && expanded.X == expanded.Y
            && glow.WithStrength(0.25f).EffectiveSpread.X < 24 && bright.WithSpread(0).EffectiveSpread == (0f, 0f)
            && flash.WithStrength(4).EffectiveSpread == (24f, 12f)
            && flash.WithSpread(24).EffectiveSpread.X > 24, "Glow intensity changed the authored or imported radii.");
        var scene = new VectorScene();
        scene.CreateEmpty();
        using var bitmap = new Bitmap(256, 200, PixelFormat.Format32bppPArgb);
        using var compositor = new LayerBlendCompositor(bitmap.Size, new(13, 8, 9, 17));
        using var g = Graphics.FromImage(bitmap);
        var rect = new Rectangle(80, 55, 96, 90);
        void Draw(Graphics graphics, int _) => graphics.FillRectangle(Brushes.Teal, rect);
        Color[] Render(SymbolGlowFilter value, bool bounded, bool mask, bool chain = false)
        {
            scene.SetLayerSymbolFilters(0, new() { Glow = value, Blur = chain ? SymbolBlurFilter.Default : default });
            g.Clear(Color.Black);
            compositor.CompositePlanar(g, scene, Draw, mask ? _ => new Region(new Rectangle(48, 0, 208, 200)) : null,
                bounded ? _ => rect : null);
            g.Flush();
            return Enumerable.Range(0, bitmap.Width).Select(x => bitmap.GetPixel(x, 100)).ToArray();
        }
        bright = bright with { ColorArgb = Color.Red.ToArgb() };
        var old = Render(legacy with { ColorArgb = Color.Red.ToArgb() }, false, false);
        var red = Render(bright, true, false);
        AssertTimeline(old[54].R == 0 && red[54].R > 0 && red.SequenceEqual(Render(bright, false, false)),
            "The stronger halo did not reach beyond its former bounds, or a bounded draw cropped it.");
        var accelerator = (SymbolFilterGpuRasterizer)RequireField(typeof(LayerBlendCompositor), "_filterAccelerator").GetValue(compositor)!;
        var hits = accelerator.CacheHits;
        var blue = Render(bright with { ColorArgb = Color.Blue.ToArgb() }, true, true);
        AssertTimeline(accelerator.CacheHits == hits + 1
            && blue[47].B == 0 && red[47].R > 0 && blue[54].B == red[54].R && blue[54].R == 0
            && red.SequenceEqual(Render(bright, true, false)), "A light mask kept the old tint or clip.");
        AssertTimeline(Render(bright, true, true, true).SequenceEqual(Render(bright, false, true, true)),
            "A filtered emitter changed with bounded composition.");
        using var cache = new SymbolFilterGpuRasterizer();
        var filters = new SymbolFilters { Glow = bright };
        // Same buffer capacity, different active rectangles. After an edit a
        // smaller shape must neither compare nor copy the former padding.
        var bytes = new byte[150 * 120 * 4];
        var entry = cache.BeginRaster(bytes, 150, 120, filters, 1, cpu: true, "glow")!;
        cache.CommitRaster(entry, bytes);
        var other = cache.BeginRaster(bytes, 150, 120, filters, 1, cpu: true, "other");
        cache.CommitRaster(other, bytes);
        var changed = filters with { Glow = bright.WithStrength(5) };
        var smaller = new byte[140 * 120 * 4];
        var reused = cache.BeginRaster(smaller, 140, 120, changed, 1, cpu: true, "glow");
        smaller[^1] = 77;
        cache.CommitRaster(reused, smaller);
        smaller[^1] = 0;
        AssertTimeline(ReferenceEquals(entry, reused)
            && cache.TryRestoreRaster(bytes, 150, 120, filters, 1, cpu: true)
            && !cache.TryRestoreRaster(smaller, 120, 140, changed, 1, cpu: true)
            && !cache.TryRestoreRaster(smaller, 140, 120, filters, 1, cpu: true)
            && cache.TryRestoreRaster(smaller, 140, 120, changed, 1, cpu: true) && smaller[^1] == 77,
            "A resized light did not reuse storage with exact input dimensions.");
        Console.WriteLine("symbol_glow_spread=ok,legacy=ok,reach=ok,bounds=ok,tint=ok,clip=ok,chain=ok");
    }

    private static void AssertSymbolFilterGpuParity()
    {
        var disabled = Environment.GetEnvironmentVariable("VECTOR_DISABLE_GPU_FILTERS");
        var explicitDisabled = Environment.GetEnvironmentVariable("VECTOR_DISABLE_EXPLICIT_GPU");
        try
        {
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_GPU_FILTERS", null);
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_EXPLICIT_GPU", null);
            using var gpu = new SymbolFilterGpuRasterizer();
            var cases = new[]
            {
                new SymbolFilters { ColorTransform = new SymbolFlashColorTransform
                    { Enabled = true, RedOffset = 1, GreenOffset = 1, BlueOffset = 1 } },
                new SymbolFilters { ColorTransform = new SymbolFlashColorTransform
                    { Enabled = true, AlphaMultiplier = 0.37f, RedMultiplier = 0.75f, GreenMultiplier = 0.5f, BlueMultiplier = -0.25f,
                      RedOffset = 0.1f, GreenOffset = -0.2f, BlueOffset = 0.7f },
                    FlashFilters = new SymbolFlashFilterStack([RegressionFlashGlow]) },
                new SymbolFilters { FlashFilters = new SymbolFlashFilterStack([RegressionFlashGlow]) },
                new SymbolFilters { FlashFilters = new([RegressionFlashGlow]) }.ToEditableEffects(),
                new SymbolFilters { FlashFilters = new([RegressionFlashGlow with { BlurX = 0, BlurY = 0, HideObject = true }]) },
                new SymbolFilters { FlashFilters = new([RegressionFlashGlow with { BlurX = 150, BlurY = 3, Strength = 14 }]) },
                new SymbolFilters { FlashFilters = new([RegressionFlashGlow with
                    { Kind = SymbolFlashFilterKind.Blur, BlurX = 255, BlurY = 42.25f, Quality = 2 }]) },
                new SymbolFilters { Glow = SymbolGlowFilter.Default with
                    { QuantizedBlur = true, BlurX = 24, BlurY = 128, Quality = 3 } },
                new SymbolFilters { FlashFilters = new([RegressionFlashGlow,
                    RegressionFlashGlow with { Kind = SymbolFlashFilterKind.Blur, BlurX = 0, BlurY = 5, Quality = 1 },
                    RegressionFlashGlow with { BlurX = 0, BlurY = 0, Inner = true }]) },
                new SymbolFilters { Glow = SymbolGlowFilter.Default with { BlurX = 80, BlurY = 0, Strength = 5 } },
                new SymbolFilters { FlashFilters = new([RegressionFlashGlow with { Inner = true, Knockout = true },
                    RegressionFlashGlow with { Kind = SymbolFlashFilterKind.Shadow, HideObject = true, Distance = 3.5f }]) }.ToEditableEffects(),
                new SymbolFilters { FlashFilters = new SymbolFlashFilterStack([RegressionFlashGlow,
                    new() { Enabled = true, Kind = SymbolFlashFilterKind.AdjustColor,
                        Saturation = -18, Hue = 75, Brightness = 20, Contrast = 45 }]) },
                new SymbolFilters { FlashFilters = new SymbolFlashFilterStack([RegressionFlashGlow with { Inner = true }]) },
                new SymbolFilters { FlashFilters = new SymbolFlashFilterStack([RegressionFlashGlow with { Knockout = true }]) },
                new SymbolFilters { FlashFilters = new SymbolFlashFilterStack([RegressionFlashGlow with { Inner = true, Knockout = true }]) },
                new SymbolFilters { FlashFilters = new SymbolFlashFilterStack([RegressionFlashGlow with
                    { Kind = SymbolFlashFilterKind.Shadow, Distance = 3.5f, Angle = -137, HideObject = true }]) },
                new SymbolFilters { FlashFilters = new SymbolFlashFilterStack([RegressionFlashGlow, RegressionFlashGlow with
                    { Kind = SymbolFlashFilterKind.Blur, BlurX = 4.75f, BlurY = 2, Quality = 2 }]) },
                new SymbolFilters { Bevel = SymbolEdgeFilter.Default },
                new SymbolFilters { Blur = SymbolBlurFilter.Default with { Quality = 1 } },
                new SymbolFilters { Blur = SymbolBlurFilter.Default with { Quality = 15 } },
                new SymbolFilters { Blur = new SymbolBlurFilter
                    { Enabled = true, FlashCompatible = true, BlurX = 5.5f, BlurY = 3, Quality = 2 },
                    AdditionalBlurs = new SymbolBlurStack([new SymbolBlurFilter
                        { Enabled = true, FlashCompatible = true, BlurX = 2, BlurY = 7.75f, Quality = 3 }]) },
                new SymbolFilters { Glow = SymbolGlowFilter.Default with { Quality = 2 } },
                new SymbolFilters { Glow = SymbolGlowFilter.NewLight with { Gamma = 2.2f } },
                new SymbolFilters { Glow = SymbolGlowFilter.NewLight.WithStrength(10) },
                new SymbolFilters { Glow = SymbolGlowFilter.NewLight with { QuantizedBlur = true, Strength = 3.5f } },
                new SymbolFilters { Glow = SymbolGlowFilter.NewLight with { Gamma = 0.65f }, Blur = SymbolBlurFilter.Default },
                new SymbolFilters { Glow = SymbolGlowFilter.Default with { QuantizedBlur = true, Gamma = 2.2f } },
                new SymbolFilters { Glow = SymbolGlowFilter.Default with
                    { QuantizedBlur = true, Gamma = 0.65f, Inner = true, Knockout = true } },
                new SymbolFilters { Shadow = SymbolShadowFilter.Default with { Quality = 5 } },
                new SymbolFilters { Bevel = SymbolEdgeFilter.Default with { Quality = 1 } },
                new SymbolFilters { GradientBevel = SymbolEdgeFilter.Default with { Quality = 2 } },
                new SymbolFilters { GradientGlow = SymbolEdgeFilter.Default with { Quality = 15 } },
                new SymbolFilters { GradientBevel = SymbolEdgeFilter.Default },
                new SymbolFilters { GradientGlow = SymbolEdgeFilter.Default },
                new SymbolFilters { GradientBevel = SymbolEdgeFilter.Default with { GradientStops = RegressionFilterStops } },
                new SymbolFilters { GradientGlow = SymbolEdgeFilter.Default with { GradientStops = RegressionFilterStops } },
                RegressionSymbolFilters with { Order = RegressionReversedFilterOrder,
                    GradientGlow = SymbolEdgeFilter.Default with { GradientStops = RegressionFilterStops } },
                new SymbolFilters { Bevel = SymbolEdgeFilter.Default with { BlurX = 0, BlurY = 0, Distance = 0 } },
                RegressionSymbolFilters with { Bevel = SymbolEdgeFilter.Default, GradientBevel = SymbolEdgeFilter.Default, GradientGlow = SymbolEdgeFilter.Default },
                new SymbolFilters { Blur = SymbolBlurFilter.Default },
                new SymbolFilters { Blur = SymbolBlurFilter.Default with { BlurX = 0, BlurY = 3.7f } },
                new SymbolFilters { Blur = SymbolBlurFilter.Default with { BlurX = 0.03f, BlurY = 0 } },
                new SymbolFilters { Blur = SymbolBlurFilter.Default with { BlurX = 128, BlurY = 107 } },
                new SymbolFilters { Glow = SymbolGlowFilter.Default with { BlurX = 0, BlurY = 0, Opacity = 0.3f } },
                RegressionSymbolFilters with
                {
                    Glow = SymbolGlowFilter.Default with { Strength = 10, Opacity = 0.83f, BlurX = 5.6f, BlurY = 2.9f },
                    Shadow = SymbolShadowFilter.Default with { Strength = 10, Distance = 11.3f, Angle = -137, Opacity = 0.91f }
                },
                RegressionSymbolFilters with { Shadow = SymbolShadowFilter.Default with { Distance = 256, Angle = 43 } }
            };
            var maxError = 0;
            foreach (var size in new[] { new Size(96, 80), new Size(257, 121), new Size(80, 129), new Size(121, 257) })
            foreach (var alpha in new[] { 1, 137, 255 })
            foreach (var filter in cases)
            {
                using var expected = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
                using (var graphics = Graphics.FromImage(expected))
                {
                    using var brush = new SolidBrush(Color.FromArgb(alpha, 220, 71, 39));
                    graphics.FillRectangle(brush, 0, 0, 17, 31);
                    graphics.FillEllipse(brush, size.Width / 3, size.Height / 3, 39, 27);
                    graphics.FillRectangle(brush, size.Width - 9, size.Height - 16, 9, 16);
                }
                using var actual = expected.Clone(new Rectangle(Point.Empty, size), PixelFormat.Format32bppPArgb);
                const float scale = 1.35f;
                SymbolFilterRasterizer.Apply(expected, filter, scale);
                var before = gpu.CompletedApplications;
                SymbolFilterRasterizer.Apply(actual, filter, scale, gpu);
                if (gpu.AdapterName is null && gpu.LastFailure is not null)
                {
                    Console.WriteLine($"symbol_filters_gpu=unavailable:{gpu.LastFailure}");
                    return;
                }
                AssertTimeline(gpu.CompletedApplications == before + 1, $"GPU filter silently fell back: {gpu.LastFailure}");
                var a = ReadFilterPixels(actual); var b = ReadFilterPixels(expected);
                for (int i = 0; i < a.Length; i++)
                {
                    int delta = Math.Abs(a[i] - b[i]);
                    maxError = Math.Max(maxError, delta);
                    if (delta > 1)
                        throw new InvalidOperationException($"GPU filter pixel differs: size={size}, alpha={alpha}, channel={i}, actual={a[i]}, expected={b[i]}, filter={filter}");
                }
            }
            foreach (var light in new[] { false, true })
            using (var gap = new Bitmap(800, 80, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(gap))
                using (var brush = new SolidBrush(Color.FromArgb(137, Color.Coral)))
                {
                    g.FillRectangle(brush, 120, 12, 140, 56);
                    g.FillRectangle(brush, 680, 12, 40, 56);
                }
                using var reference = gap.Clone(new Rectangle(Point.Empty, gap.Size), gap.PixelFormat);
                // This gap is measured for a fixed 128 px kernel, independent of gain.
                var filter = new SymbolFilters { Glow = SymbolGlowFilter.Default with
                    { Additive = light, BlurX = 128, BlurY = 0, Quality = 3, Strength = 3, Gamma = 4 } };
                var before = gpu.CompletedApplications;
                SymbolFilterRasterizer.Apply(reference, filter, 1.35f);
                SymbolFilterRasterizer.Apply(gap, filter, 1.35f, gpu);
                var a = ReadFilterPixels(reference);
                var b = ReadFilterPixels(gap);
                var error = a.Zip(b, (x, y) => Math.Abs(x - y)).Max();
                AssertTimeline(gpu.CompletedApplications == before + 1 && error <= 1
                    && Enumerable.Range(440, 61).All(x => gap.GetPixel(x, 40).A == 0),
                    $"High-gamma glow left light in the transparent gap or diverged from CPU, error={error}.");
                maxError = Math.Max(maxError, error);
            }
            using var fallback = new Bitmap(100, 100, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(fallback)) g.Clear(Color.Coral);
            using var cpu = fallback.Clone(new Rectangle(0, 0, 100, 100), PixelFormat.Format32bppPArgb);
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_GPU_FILTERS", "1");
            var count = gpu.CompletedApplications;
            SymbolFilterRasterizer.Apply(fallback, RegressionSymbolFilters, 1, gpu);
            SymbolFilterRasterizer.Apply(cpu, RegressionSymbolFilters);
            AssertTimeline(count == gpu.CompletedApplications && ReadFilterPixels(cpu).SequenceEqual(ReadFilterPixels(fallback)),
                "Disabled GPU filters did not preserve the CPU fallback.");
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_GPU_FILTERS", null);
            AssertSymbolFilterResultCache(gpu);
            AssertSymbolFilterPresentation(requireGpu: true);
            var reload = HotReloadModuleResolver.Resolve([typeof(SymbolFilterGpuRasterizer)]);
            AssertTimeline(reload.Modules == HotReloadModule.Rendering && reload.RequiresProcessRestart,
                "GPU filter shader changes must release/recompile device resources on restart.");
            Console.WriteLine($"symbol_filters_gpu_adapter={gpu.AdapterName}");
            Console.WriteLine($"symbol_filters_gpu_cases={count},maximum_channel_error={maxError},fallback=ok");
        }
        finally
        {
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_GPU_FILTERS", disabled);
            Environment.SetEnvironmentVariable("VECTOR_DISABLE_EXPLICIT_GPU", explicitDisabled);
        }
    }

    private static byte[] ReadFilterPixels(Bitmap bitmap)
    {
        var bytes = new byte[bitmap.Width * bitmap.Height * 4];
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (int y = 0; y < bitmap.Height; y++) System.Runtime.InteropServices.Marshal.Copy(
                data.Scan0 + data.Stride * y, bytes, y * bitmap.Width * 4, bitmap.Width * 4);
        }
        finally { bitmap.UnlockBits(data); }
        return bytes;
    }

    private static void AssertSymbolFilterResultCache(SymbolFilterGpuRasterizer gpu)
    {
        var input = new byte[128 * 96 * 4];
        for (int p = 0; p < input.Length; p += 4)
        { input[p] = 20; input[p + 1] = 50; input[p + 2] = 70; input[p + 3] = 137; }
        var first = (byte[])input.Clone();
        AssertTimeline(gpu.TryApply(first, 128, 96, RegressionSymbolFilters, 1), "Cache fixture did not dispatch.");
        var applications = gpu.CompletedApplications; var hits = gpu.CacheHits;
        var repeated = (byte[])input.Clone();
        AssertTimeline(gpu.TryApply(repeated, 128, 96, RegressionSymbolFilters, 1)
            && repeated.SequenceEqual(first) && gpu.CompletedApplications == applications && gpu.CacheHits == hits + 1,
            "Identical filter pixels were not reused exactly.");
        // Same byte length but different shape, scale, parameters and a single
        // changed alpha must all invalidate without relying on scene revisions.
        Miss(input, 96, 128, RegressionSymbolFilters, 1);
        Miss(input, 96, 128, RegressionSymbolFilters, 0.75f);
        var changed = RegressionSymbolFilters with { Shadow = SymbolShadowFilter.Default with { Angle = -137 } };
        Miss(input, 96, 128, changed, 0.75f);
        input[3]--; Miss(input, 96, 128, changed, 0.75f);
        Miss(input, 96, 128, changed with { Blur = changed.Blur with { Quality = 1 } }, 0.75f);
        Miss(input, 96, 128, changed with { Glow = changed.Glow with { Gamma = 2.2f } }, 0.75f);
        Miss(input, 96, 128, changed with { Glow = changed.Glow with { Additive = true } }, 0.75f);
        Environment.SetEnvironmentVariable("VECTOR_DISABLE_GPU_FILTERS", "1");
        try { AssertTimeline(!gpu.TryApply((byte[])input.Clone(), 96, 128, changed, 0.75f), "Disable switch used cached GPU output."); }
        finally { Environment.SetEnvironmentVariable("VECTOR_DISABLE_GPU_FILTERS", null); }
        Console.WriteLine("symbol_filters_result_cache_exact_invalidation=ok");
        void Miss(byte[] source, int width, int height, SymbolFilters filter, float scale)
        {
            var before = gpu.CompletedApplications;
            var result = (byte[])source.Clone();
            AssertTimeline(gpu.TryApply(result, width, height, filter, scale) && gpu.CompletedApplications == before + 1, "Filter cache retained stale output.");
            using var fresh = new SymbolFilterGpuRasterizer();
            var expected = (byte[])source.Clone();
            AssertTimeline(fresh.TryApply(expected, width, height, filter, scale) && result.SequenceEqual(expected), "Cache invalidation changed filter pixels.");
        }
    }

    private static void AssertFilterThroughput()
    {
        const int width = 640, height = 480, samples = 12;
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var gpu = new SymbolFilterGpuRasterizer();
        var filters = new SymbolFilters
        {
            Bevel = SymbolEdgeFilter.Default,
            GradientBevel = SymbolEdgeFilter.Default,
            GradientGlow = SymbolEdgeFilter.Default
        };
        void Reset(int i)
        {
            using var g = Graphics.FromImage(bitmap);
            g.Clear(Color.Transparent);
            using var brush = new SolidBrush(Color.FromArgb(180 + i, 100, 80, 180));
            g.FillEllipse(brush, 24, 24, width - 48, height - 48);
        }
        Reset(0); SymbolFilterRasterizer.Apply(bitmap, filters);
        Reset(0); SymbolFilterRasterizer.Apply(bitmap, filters, 1, gpu);
        var cpu = Measure(null, false);
        var accelerated = Measure(gpu, false);
        for (int i = 0; i < 3; i++) { Reset(i); SymbolFilterRasterizer.Apply(bitmap, filters, 1, gpu); }
        var hits = gpu.CacheHits;
        var cached = Measure(gpu, true);
        if (gpu.AdapterName is not null && gpu.LastFailure is null)
            AssertTimeline(gpu.CacheHits >= hits + samples, "Alternating filter symbols thrashed the bounded result cache.");
        Console.WriteLine($"symbol_filters_640x480_cpu_avg_ms={cpu.Average():F3},gpu_avg_ms={accelerated.Average():F3},cached_avg_ms={cached.Average():F3}");
        Console.WriteLine($"symbol_filters_640x480_cpu_p95_ms={cpu.Order().ElementAt(samples-1):F3},gpu_p95_ms={accelerated.Order().ElementAt(samples-1):F3},cached_p95_ms={cached.Order().ElementAt(samples-1):F3},adapter={gpu.AdapterName},failure={gpu.LastFailure}");
        foreach (bool flash in new[] { false, true })
        {
            filters = new SymbolFilters { Glow = SymbolGlowFilter.Default with
                { QuantizedBlur = flash, BlurX = 24, BlurY = 24, Strength = 2, Quality = 3 } };
            var name = flash ? "flash" : "native";
            var cpuTimes = Measure(null, false, name);
            var before = gpu.CompletedApplications;
            var gpuTimes = Measure(gpu, false, name);
            var dispatches = gpu.CompletedApplications - before;
            hits = gpu.CacheHits;
            var reused = Measure(gpu, true, name);
            if (gpu.AdapterName is not null && gpu.LastFailure is null)
                AssertTimeline(dispatches == samples && gpu.CacheHits - hits == samples,
                    $"Glow {name} benchmark did not dispatch or reuse the requested samples.");
            static string Stats(double[] times) =>
                $"first_ms={times[0]:F3},avg_ms={times.Average():F3},p95_ms={times.Order().ElementAt((int)Math.Ceiling(times.Length * 0.95) - 1):F3}";
            Console.WriteLine($"glow_{name}_640x480_cpu_{Stats(cpuTimes)}");
            Console.WriteLine($"glow_{name}_640x480_device_{Stats(gpuTimes)},dispatches={dispatches},adapter={gpu.AdapterName},failure={gpu.LastFailure}");
            Console.WriteLine($"glow_{name}_640x480_cached_{Stats(reused)},hits={gpu.CacheHits - hits}");
        }
        double[] Measure(SymbolFilterGpuRasterizer? device, bool repeated, string? glow = null)
        {
            var times = new double[samples];
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < samples; i++)
            {
                Reset(repeated ? i % 3 + (glow is null ? 0 : 10) : i + 10);
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                SymbolFilterRasterizer.Apply(bitmap, filters, 1, device);
                times[i] = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            var prefix = glow is null ? "symbol_filters" : $"glow_{glow}";
            Console.WriteLine($"{prefix}_allocated_{(device is null ? "cpu" : repeated ? "cached" : "gpu")}={GC.GetAllocatedBytesForCurrentThread()-allocated}");
            return times;
        }
    }

    private static void AssertSymbolFilterContentBounds()
    {
        // Distant corner sentinels force the reference to process the full canvas.
        // Their finite support cannot reach the source or the compared pixels.
        // This catches content-bound cropping of intermediate tails, including
        // low alpha that becomes visible only after a later high-strength effect.
        const int width = 320, height = 240, sentinelMargin = 64;
        Point[] positions = [new(160, 120), new(0, 120), new(318, 120), new(160, 0), new(160, 238)];
        foreach (var angle in new[] { -137f, 43f })
        foreach (var position in positions)
        {
            using var cropped = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(cropped))
            using (var brush = new SolidBrush(position == positions[0]
                       ? Color.FromArgb(1, 255, 80, 20) : Color.FromArgb(137, 255, 80, 20)))
                graphics.FillRectangle(brush, position.X, position.Y, 2, 2);
            using var full = cropped.Clone(new Rectangle(0, 0, width, height), PixelFormat.Format32bppPArgb);
            full.SetPixel(0, 0, Color.FromArgb(1, 255, 255, 255));
            full.SetPixel(width - 1, height - 1, Color.FromArgb(1, 255, 255, 255));
            var filters = new SymbolFilters
            {
                Blur = SymbolBlurFilter.Default with { BlurX = 3.8f, BlurY = 1.7f },
                Glow = SymbolGlowFilter.Default with
                    { BlurX = 5.6f, BlurY = 2.9f, Strength = 10, Opacity = 0.83f },
                Shadow = SymbolShadowFilter.Default with
                    { BlurX = 3.4f, BlurY = 4.1f, Strength = 10, Distance = 11.3f, Angle = angle, Opacity = 0.91f }
            };
            var scale = angle < 0 ? 0.75f : 1.35f;
            SymbolFilterRasterizer.Apply(cropped, filters, scale);
            SymbolFilterRasterizer.Apply(full, filters, scale);
            var actual = ReadPixels(cropped);
            var expected = ReadPixels(full);
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if ((x < sentinelMargin && y < sentinelMargin)
                    || (x >= width - sentinelMargin && y >= height - sentinelMargin)) continue;
                var offset = (y * width + x) * 4;
                for (var channel = 0; channel < 4; channel++)
                    if (Math.Abs(actual[offset + channel] - expected[offset + channel]) > 1)
                        throw new InvalidOperationException(
                            $"Symbol filter ROI changed a full-canvas pixel at ({x},{y}), source={position}, angle={angle}.");
            }
            AssertTimeline(actual.Any(value => value != 0),
                "Symbol filter bounds discarded a low-alpha source.");
        }
        // A one-pixel difference in the final column forces independent
        // processing without affecting any of the other vertical kernels.
        using (var strip = new Bitmap(width, height, PixelFormat.Format32bppPArgb))
        {
            using (var graphics = Graphics.FromImage(strip))
                graphics.FillRectangle(Brushes.Red, 0, 118, width, 4);
            using var reference = strip.Clone(new Rectangle(0, 0, width, height), PixelFormat.Format32bppPArgb);
            reference.SetPixel(width - 1, 120, Color.Blue);
            var vertical = new SymbolFilters
            {
                FlashFilters = new SymbolFlashFilterStack([new SymbolFlashFilter
                {
                    Kind = SymbolFlashFilterKind.Glow, Enabled = true, BlurY = 9, Quality = 3,
                    ColorArgb = Color.White.ToArgb(), Opacity = 1, Strength = 1
                }])
            };
            SymbolFilterRasterizer.Apply(strip, vertical, 8.25f);
            SymbolFilterRasterizer.Apply(reference, vertical, 8.25f);
            var actual = ReadPixels(strip);
            var expected = ReadPixels(reference);
            for (int y = 0; y < height; y++)
            {
                int start = y * width * 4;
                AssertTimeline(actual.AsSpan(start, (width - 1) * 4).SequenceEqual(expected.AsSpan(start, (width - 1) * 4)),
                    $"Vertical glow changed at row {y} when columns were identical.");
            }
            AssertTimeline(strip.GetPixel(width - 1, 120).R == 255 && reference.GetPixel(width - 1, 120).B == 255
                && strip.GetPixel(width - 1, 117).A > 0, "The vertical filter lost a distinct column or its glow.");
        }
        Console.WriteLine("symbol_filters_content_bounds=ok");

        static byte[] ReadPixels(Bitmap bitmap)
        {
            var bytes = new byte[width * height * 4];
            var data = bitmap.LockBits(new Rectangle(0, 0, width, height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                for (var y = 0; y < height; y++)
                    System.Runtime.InteropServices.Marshal.Copy(
                        IntPtr.Add(data.Scan0, y * data.Stride), bytes, y * width * 4, width * 4);
            }
            finally { bitmap.UnlockBits(data); }
            return bytes;
        }
    }

    private static void AssertSymbolFilterPresentation(bool requireGpu = false)
    {
        var scene = new VectorScene();
        scene.CreateEmpty();
        scene.AddObject(0, PointF.Empty, new SizeF(1000, 1000), 0, 0, Color.Red, 4, ShapeKind.Rectangle);
        using var form = new Form
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Location = new Point(-30_000, -30_000), ClientSize = new Size(240, 180)
        };
        using var stage = new StageControl(scene) { Dock = DockStyle.Fill, WorldGridOpacity = 0 };
        form.Controls.Add(stage);
        form.Show();
        Application.DoEvents();
        var renderer = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(stage)!;
        var draw = RequireMethod(typeof(StageControl), "DrawGdiFrame");
        var hardwareAvailable = renderer.TryRender(stage, out _);
        var filters = RegressionSymbolFilters;
        if (hardwareAvailable)
        {
            foreach (var size in new[] { new Size(240, 180), new Size(300, 220) })
            {
                form.ClientSize = size;
                scene.SetLayerSymbolFilters(0, filters);
                AssertTimeline(!renderer.TryRender(stage, out _)
                    && renderer.TryPresentSoftwareFrame(stage, graphics => draw.Invoke(stage, [graphics])),
                    "Filtered software composition could not present after a native Direct2D frame.");
                var surface = (Bitmap)RequireField(typeof(Direct2DStageRenderer), "_softwareFrameSurface").GetValue(renderer)!;
                var center = Point.Round(stage.WorldToScreen(0, 0));
                AssertTimeline(surface.Size == size && surface.GetPixel(center.X + 24, center.Y).G > 40,
                    "Software presentation retained a stale size or omitted the symbol glow.");
                scene.SetLayerSymbolFilters(0, default);
                AssertTimeline(renderer.TryRender(stage, out _),
                    "Disabling symbol filters did not restore native Direct2D rendering.");
            }
            Console.WriteLine("symbol_filters_hardware_software_transitions=ok");
            if (requireGpu)
            {
                var compositor = (LayerBlendCompositor)RequireField(typeof(StageControl), "_layerBlendCompositor").GetValue(stage)!;
                var accelerator = (SymbolFilterGpuRasterizer)RequireField(typeof(LayerBlendCompositor), "_filterAccelerator").GetValue(compositor)!;
                AssertTimeline(accelerator.CompletedApplications > 0 && accelerator.LastFailure is null,
                    $"Stage did not use GPU filters: {accelerator.LastFailure}");
                Console.WriteLine("symbol_filters_gpu_stage_resize_present=ok");
            }
        }
        else Console.WriteLine("symbol_filters_hardware_software_transitions=unavailable");

        scene.SetLayerSymbolFilters(0, filters);
        stage.ConfigureReferenceView(VectorProject.CreateEmpty().Scenes[0], SceneDimension.ThreeD);
        stage.SetReference3DPlaybackActive(true);
        stage.Reference3DGpuOpticsEnabled = false;
        using var playback = new Bitmap(stage.Width, stage.Height);
        using var graphics = Graphics.FromImage(playback);
        AssertTimeline(!renderer.TryRenderReference3DPlaybackGdi(stage, graphics, out _)
            && renderer.LastReference3DPlaybackGdiStatus == "symbol_filters",
            "Fast playback bypassed symbol filter group composition.");

        // Only the full compositor's bitmap can satisfy filtered playback.
        var composition = new SceneCompositionResult();
        using var front = new StageControl(scene) { Size = new Size(320, 240), WorldGridOpacity = 0, BackColor = Color.Black };
        front.SetSceneCompositionResult(composition, scene);
        front.SetReference3DPlaybackActive(true);
        using var worker = new StageControl(new VectorScene()) { Size = front.Size };
        worker.ConfigureReference3DPlaybackPreparation(scene, composition, front.Frame,
            front.CaptureReference3DPlaybackPreparationState());
        var filtered = worker.PrepareFilteredPlaybackFrame();
        AssertTimeline(filtered is not null, "A filtered 2D vector frame was not prepared.");
        using var retained = (IDisposable)filtered!;
        front.SetReference3DPlaybackComposition(scene, composition, null,
            Direct2DStageRenderer.CopyFilteredPlaybackFrame(filtered));
        var presenter = (Direct2DStageRenderer)RequireField(typeof(StageControl), "_direct2DRenderer").GetValue(front)!;
        using var target = new Bitmap(front.Width, front.Height, PixelFormat.Format32bppPArgb);
        using var output = Graphics.FromImage(target);
        using var expected = front.RenderBaseBitmap().Bitmap;
        AssertTimeline(presenter.TryRenderReference3DPlaybackGdi(front, output, out var stats)
            && stats.DrawnObjects == 1 && presenter.TryRenderReference3DPlaybackGdi(front, output, out _),
            "A prepared filtered frame could not be presented and repainted.");
        front.SetReference3DPlaybackRasterFrame(null);
        front.SetReference3DPlaybackComposition(scene, composition, null,
            Direct2DStageRenderer.CopyFilteredPlaybackFrame(filtered));
        AssertTimeline(presenter.TryRenderReference3DPlaybackGdi(front, output, out _),
            "Releasing a presented frame disposed the retained filtered loop surface.");
        AssertTimeline(front.TryProjectScenePosition(Vector3.Zero, out var origin, out _),
            "Could not project the filtered symbol.");
        var sample = Point.Round(origin);
        var glow = Enumerable.Range(sample.X, target.Width - sample.X)
            .Max(x => expected.GetPixel(x, sample.Y).G);
        AssertTimeline(glow > 40 && expected.GetPixel(sample.X, sample.Y).R > 100
            && Enumerable.Range(0, target.Width).All(x =>
                target.GetPixel(x, sample.Y).ToArgb() == expected.GetPixel(x, sample.Y).ToArgb()),
            "Prepared playback changed the filtered group or its glow.");
        if (renderer.ExplicitGpuDeviceActive)
        {
            form.Controls.Add(front);
            front.BringToFront();
            AssertFilteredPlaybackSwapChain(front, presenter, sample);
        }
        composition.LayerMasks = new(new() { [0] = new[] { 0 } }, new() { [0] = Array.Empty<int>() }, new());
        AssertTimeline(!presenter.TryRenderReference3DPlaybackGdi(front, output, out _),
            "Filtered playback reused a bitmap after the mask plan changed.");
        composition.LayerMasks = SceneCompositionMaskPlan.Empty;
        front.Width++;
        AssertTimeline(!presenter.TryRenderReference3DPlaybackGdi(front, output, out _),
            "Filtered playback reused a bitmap after a viewport resize.");
        front.Width--;
        front.DollyReferenceCameraByPixels(-20);
        AssertTimeline(front.ReferenceZoomedDuringPlayback && !presenter.TryRenderReference3DPlaybackGdi(front, output, out _),
            "The previous playback camera was presented during zoom.");
        worker.ConfigureReference3DPlaybackPreparation(scene, composition, front.Frame,
            front.CaptureReference3DPlaybackPreparationState());
        front.SetReference3DPlaybackComposition(scene, composition, null, worker.PrepareFilteredPlaybackFrame());
        AssertTimeline(worker.ReferenceZoomedDuringPlayback && worker.ReferenceZoomScale == front.ReferenceZoomScale
            && presenter.TryRenderReference3DPlaybackGdi(front, output, out _) && presenter.LastReference3DCpuRasterScale == 1f,
            "Playback could not present a full-resolution filtered frame for the new camera.");
        scene.SetLayerOutline(0, true);
        AssertTimeline(!presenter.TryRenderReference3DPlaybackGdi(front, output, out _),
            "Filtered playback reused a bitmap after an outline change.");
        front.SetReference3DPlaybackActive(false);
        AssertTimeline(!front.ReferenceZoomedDuringPlayback, "A zoomed playback session leaked into the next run.");
    }

    private static void AssertFilteredPlaybackSwapChain(StageControl stage, Direct2DStageRenderer renderer, Point sample)
    {
        AssertTimeline(renderer.TryPresentSoftwareFrame(stage, g => g.Clear(Color.Blue), preparedFrame: true),
            "Could not present the initial playback background.");
        var gpu = (StageGpuDevice?)RequireField(typeof(Direct2DStageRenderer), "_gpuDevice").GetValue(renderer)
            ?? throw new InvalidOperationException("Missing playback swap chain.");
        byte[]? pixels = null;
        gpu.CaptureBeforePresent = context => pixels = ReadStageGpuPixels(context, stage.ClientSize);
        try { PaintStage(stage); }
        finally { gpu.CaptureBeforePresent = null; }
        var offset = (sample.Y * stage.Width + sample.X) * 4;
        AssertTimeline(pixels is not null && pixels[offset + 2] > 100
            && renderer.LastReference3DPlaybackPresentedFrame == stage.Frame,
            "The playhead advanced without presenting the prepared symbol on the GPU swap chain.");
    }
}
