namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private static void AssertQ0FlashInsert(string root, string fla)
    {
        AssertQ0Geometry();
        AssertImportedLiveGlows(root);
        foreach (var animation in new[] { false, true })
        {
            var result = MainForm.LoadFlashImportSource(fla, animationOnly: animation);
            AssertTimeline(result.Fps == 24 && result.Diagnostics.Any(note => note.Code == "q0fla-warning")
                && result.Width == 160 && result.Height == 120 && result.FrameCount == 4,
                "Insert did not use q0fla's integer clock and conversion report.");
            Check(result.Project);
            var path = MainForm.SaveImportedFlashProject(result, Path.Combine(root, "Rust" + animation));
            Check(ProjectVaultStore.Load(path));
        }

        var damaged = Path.Combine(root, "损坏的动画.FLA");
        File.WriteAllBytes(damaged, FlashOleFixture());
        ExpectInvalidData(() => MainForm.LoadFlashImportSource(damaged), "q0fla accepted a truncated OLE container.");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        try
        {
            MainForm.LoadFlashImportSource(fla, new CancelFlashPathImport(stop));
            throw new InvalidOperationException("Canceled q0fla import opened a document.");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }

        static void Check(VectorProject project)
        {
            var scene = project.Scenes.Single();
            var leaf = project.DrawingObjects.Single(s => s.Name == "Leaf");
            var track = scene.Timeline.FindTrackByTargetId(scene.Layers.Single(l => l.Name == "Animated").Id)!;
            AssertTimeline(leaf.Scene.ObjectCount > 0 && leaf.Scene.ShapeKind[0] == ShapeKind.Path
                && track.EvaluateExposure(1).SourceKeyframeFrame == 0 && !track.EvaluateExposure(2).HasContent
                && scene.Instances.Count(i => i.DrawingObjectId == leaf.Id) == 2,
                "q0fla lost editable paths, shared symbols or held and blank exposures.");
            var destination = new VectorScene();
            for (var frame = 0; frame < 4; frame++)
            {
                SceneCompositionBuilder.Build(destination, scene, project.DrawingObjects, frame, project.PlaybackFps);
                AssertTimeline(destination.ObjectCount == (frame == 2 ? 0 : 1), "q0fla visibility mismatch.");
                if (frame == 2) continue;
                AssertFlashBounds(destination, 0, frame == 3
                    ? new RectangleF(-50, 20, 30, 20) : new RectangleF(-60, -30, 10, 10));
                AssertFlashFramePixel(destination, Color.Red);
            }
        }
    }

    private static void AssertQ0Geometry()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        void Point(float x, float y, byte type)
        {
            writer.Write(x);
            writer.Write(y);
            writer.Write(type);
        }
        Point(-1.25f, 0, 0);
        Point(2, 3.75f, 3);
        Point(4, 5, 3);
        Point(6, 7, 3);
        Point(8, 0, 0x81);
        var bytes = stream.ToArray();
        using var path = FlashDocumentImporter.ReadQ0Geometry(bytes, default);
        AssertTimeline(path.PointCount == 5 && path.PathPoints[0].X == -1.25f
            && path.PathPoints[1].Y == 3.75f && path.PathTypes[3] == 3 && path.PathTypes[4] == 0x81,
            "q0fla lost a control point or the close flag.");
        ExpectInvalidData(() => FlashDocumentImporter.ReadQ0Geometry(bytes[..^1], default), "Partial q0fla point accepted.");
        ExpectInvalidData(() => FlashDocumentImporter.ReadQ0Geometry(bytes[..27], default), "Partial q0fla cubic accepted.");
        bytes[17] = 0x83;
        ExpectInvalidData(() => FlashDocumentImporter.ReadQ0Geometry(bytes, default), "Closed mid-cubic.");
        bytes[17] = 3;
        BitConverter.TryWriteBytes(bytes.AsSpan(), float.NaN);
        ExpectInvalidData(() => FlashDocumentImporter.ReadQ0Geometry(bytes, default), "Non-finite point accepted.");
    }

    private static void AssertImportedLiveGlows(string root)
    {
        var folder = Path.Combine(root, "GlowSources");
        Directory.CreateDirectory(Path.Combine(folder, "LIBRARY"));
        var fla = Path.Combine(folder, "Effects.fla");
        var xfl = Path.Combine(folder, "Effects.xfl");
        var symbol = FlashSymbolFixture();
        File.WriteAllText(xfl, "PROXY-CS5");
        File.WriteAllText(Path.Combine(folder, "LIBRARY", "Leaf.xml"), symbol);
        const string glow = """<GlowFilter blurX="8" blurY="6" quality="3" color="#FFCC33" strength="6" alpha="0.5"/>""";
        static string Instance(int x, string filters) => $"""
            <DOMSymbolInstance libraryItemName="Leaf" symbolType="graphic">
              <matrix><Matrix tx="{x}" ty="30"/></matrix><filters>{filters}</filters>
            </DOMSymbolInstance>
            """;
        static string Document(string frames) => $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" width="160" height="120" frameRate="24">
              <symbols><Include href="Leaf.xml"/></symbols>
              <timelines><DOMTimeline name="Scene"><layers><DOMLayer name="Art"><frames>
                {frames}
              </frames></DOMLayer></layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        void Write(string document)
        {
            WriteFlashZipFixture(fla, ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", symbol));
            File.WriteAllText(Path.Combine(folder, "DOMDocument.xml"), document);
        }
        Write(Document("<DOMFrame index='0' duration='1'><elements>"
            + Instance(20, glow + "<BlurFilter blurX='3'/>")
            + Instance(50, "<GlowFilter isEnabled='false' strength='8'/>")
            + Instance(80, glow + "<GlowFilter strength='14' inner='true' knockout='true'/>")
            + Instance(110, "<GlowFilter hideObject='true'/>")
            + "</elements></DOMFrame>"));
        foreach (var file in new[] { fla, xfl })
        foreach (var animation in new[] { false, true })
        {
            var result = MainForm.LoadFlashImportSource(file, animationOnly: animation);
            AssertTimeline(!result.Diagnostics.Any(n => n.Code is "flash-glow-fallback" or "flash-filter-bitmaps")
                && (file != fla || result.Diagnostics.Any(n => n.Code == "flash-glow-source")),
                "Flash import did not recover live glow from the original placement.");
            Check(result.Project);
            var output = Path.Combine(root, "GlowSaved" + Path.GetExtension(file) + animation);
            Check(ProjectVaultStore.Load(MainForm.SaveImportedFlashProject(result, output)));
        }
        static void Check(VectorProject project)
        {
            var filters = project.Scenes.Single().Instances.Select(i => i.EvaluateState(0))
                .OrderBy(state => state.X).Select(state => state.Filters).ToArray();
            AssertTimeline(project.ImageAssets.Count == 0 && filters.Length == 4
                && filters[0].Glow is { QuantizedBlur: true, Strength: 6, Opacity: 0.5f, BlurX: 8, BlurY: 6, Quality: 3 }
                && filters[0].Order?[0] == SymbolFilterKind.Glow && filters[0].Order?[1] == SymbolFilterKind.Blur
                && filters[1].Glow is { Enabled: false, QuantizedBlur: true, Strength: 8 }
                && filters[2].FlashFilters is { Count: 2 } stack && stack[0].Strength == 6
                && stack[1] is { Strength: 14, Inner: true, Knockout: true }
                && filters[3].FlashFilters?[0].HideObject == true,
                "Glow identity, source order, modes, precision or strength was lost.");
        }

        var end = glow.Replace("strength=\"6\"", "strength=\"10\"", StringComparison.Ordinal)
            .Replace("blurX=\"8\"", "blurX=\"16\"", StringComparison.Ordinal);
        foreach (var start in new[] { glow, "" })
        {
            Write(Document("<DOMFrame index='0' duration='2' tweenType='motion'><elements>" + Instance(20, start)
                + "</elements></DOMFrame><DOMFrame index='2' duration='1'><elements>" + Instance(60, end)
                + "</elements></DOMFrame>"));
            foreach (var file in new[] { fla, xfl })
            {
                var scene = MainForm.LoadFlashImportSource(file).Project.Scenes.Single();
                var middle = scene.Instances.Select(i => i.EvaluateState(1)).Single(s => s.Visible);
                var actual = middle.Filters.Glow;
                AssertTimeline(actual is { Opacity: 0.5f, QuantizedBlur: true }
                    && actual.Strength == (start == "" ? 5 : 8) && actual.BlurX == (start == "" ? 16 : 12),
                    "A sampled glow tween reused q0's clamped strength or held the first key.");
            }
        }

        var holder = $"""
            <DOMSymbolItem xmlns="{FlashFixtureNamespace}" name="Holder" symbolType="graphic">
              <timeline><DOMTimeline name="Holder"><layers><DOMLayer name="Child"><frames>
                <DOMFrame index="0"><elements>{Instance(10, glow)}</elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timeline>
            </DOMSymbolItem>
            """;
        var nested = Document("<DOMFrame index='0'><elements>"
            + Instance(10, "<BlurFilter blurX='3'/>").Replace("Leaf", "Holder", StringComparison.Ordinal)
            + "</elements></DOMFrame>").Replace("</symbols>", "<Include href='Holder.xml'/></symbols>", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(folder, "LIBRARY", "Holder.xml"), holder);
        File.WriteAllText(Path.Combine(folder, "DOMDocument.xml"), nested);
        WriteFlashZipFixture(fla, ("DOMDocument.xml", nested), ("LIBRARY/Leaf.xml", symbol), ("LIBRARY/Holder.xml", holder));
        foreach (var file in new[] { fla, xfl })
        {
            var project = MainForm.LoadFlashImportSource(file).Project;
            var parent = project.DrawingObjects.Single(s => s.Name == "Holder");
            AssertTimeline(project.ImageAssets.Count == 0 && project.Scenes.Single().Instances.Single().Filters.Blur.Enabled
                && parent.Instances.Single().Filters.Glow is { Strength: 6, Opacity: 0.5f },
                "A parent blur baked the nested glow or lost its library parameters.");
        }

        Write(Document("<DOMFrame index='0'><elements>" + Instance(20, "<GlowFilter strength='300'/>")
            + Instance(60, glow + "<BevelFilter/>") + "</elements></DOMFrame>"));
        var fallback = MainForm.LoadFlashImportSource(fla);
        var recovered = fallback.Project.Scenes.Single().Instances.OrderBy(i => i.X).ToArray();
        AssertTimeline(fallback.Diagnostics.Any(d => d.Code == "flash-glow-fallback")
            && fallback.Diagnostics.Any(d => d.Code == "flash-effect-omitted")
            && recovered[0].Filters.Glow.Strength == 4 && recovered[1].Filters.Glow.Strength == 6,
            "An unsupported parameter or adjacent filter silently lost another placement's original glow.");
        Console.WriteLine("flash_live_glow_order_modes_tween_save=ok");
    }
}
