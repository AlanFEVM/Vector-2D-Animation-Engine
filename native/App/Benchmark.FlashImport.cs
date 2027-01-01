using System.IO.Compression;
using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Json;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private const string FlashFixtureNamespace = "http://ns.adobe.com/xfl/2008/";

    private static void RunFlashImportRegression()
    {
        RunFlashInitialHighlightRegression();
        RunFlashNativeLibraryRegression();
        var root = CreateTemporaryDirectory("flash-import");
        try
        {
            var document = FlashAnimationFixture();
            var symbol = FlashSymbolFixture();
            AssertAnimateClipboard(root, symbol);
            AssertAnimateTimelineClipboard(root, symbol);
            AssertFlashPublishVisibility(root);
            AssertDirectImportBatch(root, symbol);
            AssertFlashLibraryOrder(root);
            AssertFlashFilterBitmaps(root);
            var xflDirectory = Path.Combine(root, "Uncompressed");
            Directory.CreateDirectory(Path.Combine(xflDirectory, "LIBRARY"));
            File.WriteAllText(Path.Combine(xflDirectory, "DOMDocument.xml"), document);
            File.WriteAllText(Path.Combine(xflDirectory, "LIBRARY", "Leaf.xml"), symbol);
            var marker = Path.Combine(xflDirectory, "Animation.xfl");
            File.WriteAllText(marker, "PROXY-CS5");

            var fla = Path.Combine(root, "Animation.fla");
            WriteFlashZipFixture(fla, ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", symbol));
            AssertQ0FlashInsert(root, fla);
            AssertTimeline(FlashDocumentImporter.IsZipContainer(fla)
                && !FlashDocumentImporter.IsZipContainer(marker),
                "Flash container detection confused a ZIP FLA with an uncompressed XFL marker.");

            foreach (var source in new[] { fla, marker, xflDirectory, Path.Combine(xflDirectory, "DOMDocument.xml") })
            {
                var imported = FlashDocumentImporter.Load(source);
                AssertTimeline(imported.Width == 160 && imported.Height == 120
                    && imported.Fps == 23.976m && imported.FrameCount == 4
                    && imported.Project.PlaybackFps == 23.976m
                    && imported.Project.PlaybackEndFrame == 3,
                    "Flash import lost stage dimensions, fractional FPS, or the final exposure frame.");
                AssertFlashAnimationProject(imported.Project, requireEditableGeometry: true);
            }

            var project = FlashDocumentImporter.Load(fla).Project;
            var automatic = FlashDocumentImporter.Load(fla);
            var automaticDirectory = Path.Combine(root, "Automatic");
            var automaticManifest = FlashProjectImport.SaveNewProject(automatic, automaticDirectory);
            AssertTimeline(File.Exists(automaticManifest), "Flash conversion did not automatically create its manifest.");
            AssertFlashAnimationProject(ProjectVaultStore.Load(automaticManifest), requireEditableGeometry: true);
            var manifestBefore = File.ReadAllBytes(automaticManifest);
            ExpectInvalidData(() => FlashProjectImport.SaveNewProject(automatic, automaticDirectory), "Flash conversion reused an occupied project directory.");
            AssertTimeline(File.ReadAllBytes(automaticManifest).SequenceEqual(manifestBefore), "Rejected Flash destination changed the existing project.");
            ExpectInvalidData(() => FlashProjectImport.ValidateDestination(xflDirectory), "Flash conversion accepted its occupied source directory.");
            using (var savingDialog = new FlashImportProgressDialog())
            {
                savingDialog.BeginSaving();
                AssertTimeline(savingDialog.CancelButton is Button { Enabled: false } && !savingDialog.CancellationRequested,
                    "Flash saving allowed cancellation while its transaction was running.");
                savingDialog.Complete();
            }
            var ids = project.DrawingObjects.Select(item => item.Id).ToArray();
            var savePath = Path.Combine(root, "Saved", "Animation.v2dProject");
            ProjectVaultStore.Save(project, savePath);
            var reopened = ProjectVaultStore.Load(savePath);
            AssertTimeline(reopened.DrawingObjects.Select(item => item.Id).SequenceEqual(ids),
                "Saving and reopening an imported Flash project replaced stable symbol identifiers.");
            AssertFlashAnimationProject(reopened, requireEditableGeometry: true);

            RunConvertedLegacyXflRegression(root, document, symbol);
            RunFlashAnimationOnlyRegression(root, symbol);
            RunFlashFillGapToleranceRegression(root);
            RunFlashLayerOrderRegression(root);
            RunFlashErrorReportRegression();
            RunFlashGuideRegression(root);
            RunFlashDirectZipCompatibilityRegression(root);
            RunFlashBitmapRegression(root);
            RunFlashIndexedBitmapRegression(root);
            RunFlashNativeStructureRegression(root);
            RunFlashFolderWhitespaceRegression(root);
            RunFlashFolderExposureRegression(root);
            RunFlashGeometryPixelRegression(root);
            RunFlashSolidPaintRegression();
            RunFlashDenseShapeRegression(root);
            RunFlashPathBatchChecks(root);
            RunIndependentFiles("flash-import", root,
                RunFlashBlendRegression,
                RunFlashBlurStackImportRegression,
                RunFlashAdjustColorImportRegression,
                RunFlashStaticTextRegression,
                RunFlashEmptyLibraryTimelineRegression);
            RunFlashRepeatedIncludeRegression(root);
            RunFlashSharedMaskModelRegression(root);
            RunFlashRepeatedMaskedOccurrenceRegression(root);
            RunFlashNestedMaskPlanRegression(root);
            RunFlashEmbeddedImageRegression(root);
            RunFlashBitmapSamplingRegression();
            RunFlashBitmapFillImportRegression(root);
            RunFlashSymbolPlaybackRegression(root);
            RunFlashNestedPlaybackRegression(root);
            RunFlashDiagnosticRegression(root, document, symbol);
            RunFlashRejectedInputRegression(root, document, symbol);
            RunFlashLegacyBridgeRegression(root, document, symbol);
            RunFlashVisualBridgeRegression(root, document, symbol);
            Console.WriteLine("flash_import_regression=ok");
        }
        finally { DeleteTemporaryDirectory(root); }
    }

    private static void RunFlashErrorReportRegression()
    {
        Exception captured;
        try { ThrowSourceFailure(); throw new InvalidOperationException("Expected source failure."); }
        catch (InvalidDataException exception) { captured = new IOException("Flash conversion failed.", exception); }
        var report = FlashImportErrorDialog.BuildReport(captured, @"D:\Animations\中文 & long-name.fla", @"D:\Converted\Flash", "Reading and converting the Flash document");
        AssertTimeline(report.Contains("中文 & long-name.fla", StringComparison.Ordinal)
            && report.Contains(@"D:\Converted\Flash", StringComparison.Ordinal)
            && report.Contains(nameof(ThrowSourceFailure), StringComparison.Ordinal)
            && report.Contains(nameof(InvalidDataException), StringComparison.Ordinal)
            && report.Contains("Build ID (MVID):", StringComparison.Ordinal)
            && report.Contains(typeof(FlashDocumentImporter).Assembly.Location, StringComparison.Ordinal),
            "Flash error report lost source paths, inner exception stack or build identity.");
        using var dialog = new FlashImportErrorDialog(captured, "source.fla", null, "Reading and converting the Flash document");
        var details = (TextBox)RequireField(typeof(FlashImportErrorDialog), "_details").GetValue(dialog)!;
        AssertTimeline(details.ReadOnly && details.Multiline && details.ShortcutsEnabled && details.ScrollBars == ScrollBars.Both
            && details.ContextMenuStrip is AnimatedContextMenuStrip && details.Text.Contains(nameof(ThrowSourceFailure), StringComparison.Ordinal),
            "Flash failure details were not selectable, scrollable or did not include the exception stack.");
        AssertTimeline(HotReloadModuleResolver.Resolve([typeof(FlashImportErrorDialog)]).Includes(HotReloadModule.Workspace),
            "Flash import error dialog was not routed to its workspace module.");
        Console.WriteLine("flash_error_report_exception_stack_build_identity_selectable_details=ok");
        static void ThrowSourceFailure() => throw new InvalidDataException("XFL [Leaf/Layer/frame 1]: Unsupported effect.");
    }

    private static void RunFlashGuideRegression(string root)
    {
        string Document(string edges, string attributes = "", string startMatrix = "", string endMatrix = "tx='100'", string pivot = "") => $"""
            <DOMDocument xmlns='{FlashFixtureNamespace}'><symbols><Include href='Leaf.xml'/></symbols>
            <timelines><DOMTimeline name='Guide'><layers>
            <DOMLayer name='Reference' layerType='guide'><frames><DOMFrame duration='5'><elements><DOMShape><edges><Edge strokeStyle='1' edges='{edges}'/></edges></DOMShape></elements></DOMFrame></frames></DOMLayer>
            <DOMLayer name='Moving' layerType='guided' parentLayerIndex='0'><frames>
            <DOMFrame duration='4' tweenType='motion' motionTweenSnap='true' {attributes}><elements><DOMSymbolInstance libraryItemName='Leaf' symbolType='graphic' loop='single frame'><matrix><Matrix {startMatrix}/></matrix>{pivot}</DOMSymbolInstance></elements></DOMFrame>
            <DOMFrame index='4'><elements><DOMSymbolInstance libraryItemName='Leaf' symbolType='graphic' loop='single frame'><matrix><Matrix {endMatrix}/></matrix>{pivot}</DOMSymbolInstance></elements></DOMFrame>
            </frames></DOMLayer></layers></DOMTimeline></timelines></DOMDocument>
            """;
        var cases = new[]
        {
            (Name: "Curve", Xml: Document("!0 0[1000 2000 2000 0"), X: 50f, Y: 50f, Rotation: 0f),
            (Name: "Reverse", Xml: Document("!2000 0[1000 2000 0 0"), X: 50f, Y: 50f, Rotation: 0f),
            (Name: "UnequalSegments", Xml: Document("!200 0|200 1800 !0 0|200 0", endMatrix: "tx='10' ty='90'"), X: 10f, Y: 40f, Rotation: 0f),
            (Name: "UnevenParameter", Xml: Document("!0 0[200 0 2000 0"), X: 50f, Y: 0f, Rotation: 0f),
            (Name: "Ease", Xml: Document("!0 0|2000 0", "acceleration='-100'"), X: 25f, Y: 0f, Rotation: 0f),
            (Name: "OrientPivot", Xml: Document("!0 0[1000 1000 2000 0", "motionTweenOrientToPath='true'", "tx='-5' ty='-7'", "a='0' b='-1' c='1' d='0' tx='93' ty='5'", "<transformationPoint><Point x='5' y='7'/></transformationPoint>"), X: 50f, Y: 25f, Rotation: -45f)
        };
        foreach (var item in cases)
        {
            var path = Path.Combine(root, "Guide-" + item.Name + ".fla");
            WriteFlashZipFixture(path, ("DOMDocument.xml", item.Xml), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
            var before = File.ReadAllBytes(path); var imported = FlashDocumentImporter.Load(path);
            AssertTimeline(imported.Diagnostics.Any(d => d.Code == "guide-motion-baked")
                && imported.Diagnostics.Any(d => d.Code == "guide-layer-omitted"), "Guide baking was not reported.");
            Check(imported.Project);
            var manifest = ProjectVaultStore.Save(imported.Project, Path.Combine(root, "GuideSaved-" + item.Name, "Guide.v2dProject"));
            Check(ProjectVaultStore.Load(manifest));
            AssertTimeline(File.ReadAllBytes(path).SequenceEqual(before), "Guide conversion changed its source.");
            void Check(VectorProject project)
            {
                var scene = project.Scenes[0];
                AssertTimeline(scene.Layers.Count == 1 && scene.Layers[0].Name == "Moving", "Guide artwork or source layer index leaked into the export.");
                var moving = scene.Instances.Single(instance => instance.Name == "Leaf" && instance.EvaluateState(2).Visible);
                var state = moving.EvaluateState(2);
                var track = scene.Timeline.FindTrackByTargetId(scene.Layers[0].Id)!;
                AssertTimeline(Enumerable.Range(0, 5).All(frame => track.Keyframes.Any(key => key.Frame == frame))
                    && Enumerable.Range(1, 3).All(frame => moving.StateKeyframes.Any(key => key.Frame == frame)),
                    "Baked guide frames were not materialized as editable timeline and instance keys.");
                var anchor = item.Name == "OrientPivot" ? new System.Numerics.Vector2(5, 7) : System.Numerics.Vector2.Zero;
                var offset = System.Numerics.Vector2.TransformNormal(anchor, DrawingObjectInstanceDefinition.CreateLinearTransform(state));
                AssertTimeline(MathF.Abs(VectorUnits.ToPixels(state.X) + offset.X - item.X) < 0.02f
                    && MathF.Abs(VectorUnits.ToPixels(state.Y) + offset.Y - item.Y) < 0.02f
                    && MathF.Abs(state.RotationZ - item.Rotation) < 0.02f, "Guide arc-length position, orientation or transformation-point compensation changed.");
                var composed = new VectorScene();
                SceneCompositionBuilder.Build(composed, scene, project.DrawingObjects, 2, imported.Fps);
                AssertTimeline(composed.ObjectCount == 1, "Guide baking lost visible content or rendered reference artwork.");
            }
        }
        foreach (var invalid in new[]
        {
            Document("!0 0|2000 0 !1000 0|1000 1000"),
            Document("!0 0|1000 0|2000 0 !1000 0|1000 1000"),
            Document("!0 0|2000 0|0 0"),
            Document("!0 0|2000 0", endMatrix: "tx='90'"),
            Document("!0 0|2000 0").Replace("duration='5'", "duration='2'", StringComparison.Ordinal)
        })
        {
            var path = Path.Combine(root, "GuideRejected.fla");
            WriteFlashZipFixture(path, ("DOMDocument.xml", invalid), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
            ExpectInvalidData(() => FlashDocumentImporter.Load(path), "Ambiguous guide motion was silently accepted.");
        }
        var rotated = Path.Combine(root, "GuideEndRotation.fla");
        WriteFlashZipFixture(rotated, ("DOMDocument.xml", Document("!0 0|2000 0", "motionTweenOrientToPath='true'",
            endMatrix: "a='0' b='1' c='-1' d='0' tx='100'")), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        ExpectInvalidData(() => FlashDocumentImporter.Load(rotated), "Strict guide rotation validation was lost.");
        var adjusted = FlashDocumentImporter.Load(rotated, true, animationOnly: true);
        var middle = adjusted.Project.Scenes.Single().Instances.Single(item => item.EvaluateState(2).Visible).EvaluateState(2);
        AssertTimeline(adjusted.Diagnostics.Any(item => item.Code == "guide-rotation-interpolated")
            && MathF.Abs(middle.RotationZ - 45) < 0.01f && Math.Abs(VectorUnits.ToPixels(middle.X) + 225) < 0.01f,
            "Guide rotation correction drifted from the centered path or endpoint rotation.");
        var reference = Path.Combine(root, "ReferenceOnly.fla");
        var referenceXml = FlashAnimationFixture().Replace("name=\"Hidden\"", "name=\"Hidden\" layerType=\"guide\"", StringComparison.Ordinal);
        WriteFlashZipFixture(reference, ("DOMDocument.xml", referenceXml), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        AssertTimeline(FlashDocumentImporter.Load(reference).Project.Scenes[0].Layers.Count == 1, "Unbound reference guide was not omitted.");
        var folderXml = Document("!0 0|2000 0")
            .Replace("<DOMLayer name='Reference'", "<DOMLayer name='Folder' layerType='folder'/><DOMLayer parentLayerIndex='0' name='Reference'", StringComparison.Ordinal)
            .Replace("layerType='guided' parentLayerIndex='0'", "layerType='guided' parentLayerIndex='1'", StringComparison.Ordinal);
        var folderPath = Path.Combine(root, "GuideFolder.fla");
        WriteFlashZipFixture(folderPath, ("DOMDocument.xml", folderXml), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        var folderProject = FlashDocumentImporter.Load(folderPath).Project;
        CheckFolder(folderProject);
        CheckFolder(ProjectVaultStore.Load(ProjectVaultStore.Save(folderProject, Path.Combine(root, "GuideFolderSaved", "Guide.v2dProject"))));
        void CheckFolder(VectorProject project)
        {
            AssertTimeline(project.DrawingObjects.Count == 1
                && project.Scenes[0].Layers.Select(layer => layer.Name).SequenceEqual(new[] { "Moving" }),
                "Guide omission created a helper symbol or lost the native scene content layer.");
        }
        Console.WriteLine("flash_guide_bake_arc_length_ease_orientation_pivot_save_composition=ok");
    }

    private static void RunFlashBlendRegression(string root)
    {
        var modes = new Dictionary<string, LayerBlendMode>
        {
            ["normal"] = LayerBlendMode.Normal, ["layer"] = LayerBlendMode.Isolate,
            ["multiply"] = LayerBlendMode.Multiply, ["screen"] = LayerBlendMode.Screen,
            ["lighten"] = LayerBlendMode.Lighten, ["darken"] = LayerBlendMode.Darken,
            ["difference"] = LayerBlendMode.Difference, ["add"] = LayerBlendMode.LinearDodge,
            ["subtract"] = LayerBlendMode.Subtract, ["invert"] = LayerBlendMode.Invert,
            ["overlay"] = LayerBlendMode.Overlay, ["hardlight"] = LayerBlendMode.HardLight
        };
        foreach (var (name, mode) in modes)
        {
            var path = Path.Combine(root, "Blend-" + name + ".fla");
            var document = FlashAnimationFixture().Replace("libraryItemName=\"Leaf\"", $"libraryItemName=\"Leaf\" blendMode=\"{name}\"", StringComparison.Ordinal);
            WriteFlashZipFixture(path, ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
            var imported = FlashDocumentImporter.Load(path);
            Check(imported.Project);
            var manifest = ProjectVaultStore.Save(imported.Project, Path.Combine(root, "BlendSaved-" + name, "Converted.v2dProject"));
            Check(ProjectVaultStore.Load(manifest));
            void Check(VectorProject project)
            {
                AssertTimeline(project.Scenes[0].Instances.Where(instance => instance.EvaluateState(0).Visible && instance.Name == "Leaf").Single().EvaluateState(0).BlendMode == mode,
                    "Flash instance blend mode was lost during import or saving.");
                var scene = new VectorScene();
                SceneCompositionBuilder.Build(scene, project.Scenes[0], project.DrawingObjects, 0, imported.Fps);
                AssertTimeline(mode == LayerBlendMode.Normal || scene.LayerBlendModes.Contains(mode),
                    "Imported Flash blend mode did not reach composed rendering layers.");
            }
        }
        foreach (var name in new[] { "alpha", "erase", "shader", "3", "unknown" })
        {
            var path = Path.Combine(root, "RejectedBlend-" + name + ".fla");
            WriteFlashZipFixture(path, ("DOMDocument.xml", FlashAnimationFixture().Replace("libraryItemName=\"Leaf\"", $"libraryItemName=\"Leaf\" blendMode=\"{name}\"", StringComparison.Ordinal)), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
            ExpectInvalidData(() => FlashDocumentImporter.Load(path), "Unsupported Flash blend was silently accepted.");
        }
        // Invalid geometry comes first: effect preflight must reject the later filter
        // before beginning any expensive geometry conversion.
        var filtered = Path.Combine(root, "FilterPreflight.fla");
        var xml = FlashAnimationFixture().Replace("<DOMSymbolInstance ", "<DOMShape><edges><Edge edges='invalid'/></edges></DOMShape><DOMSymbolInstance ", StringComparison.Ordinal)
            .Replace("libraryItemName=\"Leaf\"", "libraryItemName=\"Leaf\" blendMode=\"add\"", StringComparison.Ordinal)
            .Replace("<matrix>", "<filters><GradientGlowFilter blurX='20' blurY='20' quality='3'/></filters><matrix>", StringComparison.Ordinal);
        WriteFlashZipFixture(filtered, ("DOMDocument.xml", xml), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        var before = File.ReadAllBytes(filtered);
        try { FlashDocumentImporter.Load(filtered); throw new InvalidOperationException("Unsupported Flash filter was omitted."); }
        catch (InvalidDataException exception)
        {
            AssertTimeline(exception.Message.Contains("GradientGlowFilter", StringComparison.Ordinal)
                && exception.Message.Contains("quality=3", StringComparison.Ordinal)
                && exception.Message.Contains("frame 1", StringComparison.Ordinal),
                "Effect preflight did not identify the exact filter and frame before geometry conversion.");
        }
        AssertTimeline(File.ReadAllBytes(filtered).SequenceEqual(before), "Effect preflight changed the source FLA.");
    }

    private static void RunFlashStaticTextRegression(string root)
    {
        var path = Path.Combine(root, "StaticText.fla");
        var xml = $"<DOMDocument xmlns='{FlashFixtureNamespace}'><timelines><DOMTimeline name='Text'><layers><DOMLayer name='Text'><frames><DOMFrame><elements><DOMStaticText width='240' height='80'><matrix><Matrix tx='12' ty='8'/></matrix><transformationPoint><Point x='120' y='40'/></transformationPoint><textRuns><DOMTextRun><characters>Hello&#13;Flash</characters><textAttrs><DOMTextAttrs face='V2D Missing Font Regression' lineSpacing='0' size='25' fillColor='#33CCFF'/></textAttrs></DOMTextRun></textRuns></DOMStaticText></elements></DOMFrame></frames></DOMLayer></layers></DOMTimeline></timelines></DOMDocument>";
        WriteFlashZipFixture(path, ("DOMDocument.xml", xml));
        var imported = FlashDocumentImporter.Load(path);
        AssertTimeline(imported.Diagnostics.Any(item => item.Code == "text-font-missing")
            && imported.Diagnostics.Any(item => item.Code == "text-layout-mapped"), "Static text font/layout changes were not disclosed.");
        var saved = ProjectVaultStore.Save(imported.Project, Path.Combine(root, "StaticTextSaved", "Text.v2dProject"));
        var reopened = ProjectVaultStore.Load(saved);
        var scene = new VectorScene();
        SceneCompositionBuilder.Build(scene, reopened.Scenes[0], reopened.DrawingObjects, 0, imported.Fps);
        AssertTimeline(scene.ObjectCount == 1 && scene.TryGetTextObjectData(0, out var data)
            && data.Content == "Hello\nFlash" && data.FontFamilyName == "V2D Missing Font Regression"
            && data.FontSizePoints == 18.75f, "Static text lost its content, requested font or size after Save/Open/composition.");
        Console.WriteLine("flash_static_text_import_save_composition=ok");
        const string emptyTextRun =
            "<DOMTextRun><characters></characters><textAttrs><DOMTextAttrs face='Arial' size='12'/></textAttrs></DOMTextRun>";
        var trailingRun = Path.Combine(root, "StaticTextEmptyTrailingRun.fla");
        var textFrame = xml[xml.IndexOf("<DOMFrame>", StringComparison.Ordinal)..xml.IndexOf("</frames>", StringComparison.Ordinal)];
        var delayedFrame = textFrame.Replace("<DOMFrame>", "<DOMFrame index='29' duration='2'>", StringComparison.Ordinal)
            .Replace("</textRuns>", emptyTextRun + "</textRuns>", StringComparison.Ordinal);
        var laterFrame = textFrame.Replace("<DOMFrame>", "<DOMFrame index='44'>", StringComparison.Ordinal)
            .Replace("Hello&#13;Flash", "Later", StringComparison.Ordinal);
        var trailingRunXml = xml.Replace(textFrame, delayedFrame + laterFrame, StringComparison.Ordinal);
        WriteFlashZipFixture(trailingRun, ("DOMDocument.xml", trailingRunXml));
        var trailingRunProject = FlashDocumentImporter.Load(trailingRun).Project;
        var trailingRunSaved = ProjectVaultStore.Save(trailingRunProject, Path.Combine(root, "StaticTextTrailingRunSaved", "Text.v2dProject"));
        var trailingRunReopened = ProjectVaultStore.Load(trailingRunSaved);
        foreach (var frame in new[] { 0, 28, 29, 30, 31, 44 })
        {
            SceneCompositionBuilder.Build(scene, trailingRunReopened.Scenes[0], trailingRunReopened.DrawingObjects, frame, imported.Fps);
            var expected = frame switch { 29 or 30 => "Hello\nFlash", 44 => "Later", _ => null };
            AssertTimeline(expected is null
                ? scene.ObjectCount == 0
                : scene.ObjectCount == 1 && scene.TryGetTextObjectData(0, out var trailingRunData)
                    && trailingRunData.Content == expected && trailingRunData.FontFamilyName == "V2D Missing Font Regression"
                    && trailingRunData.FontSizePoints == 18.75f,
                $"Static text lost its content, style or exposure on frame {frame + 1} after Save/Open.");
        }

        var whitespaceRun = Path.Combine(root, "StaticTextWhitespaceRun.fla");
        WriteFlashZipFixture(whitespaceRun, ("DOMDocument.xml",
            trailingRunXml.Replace("<characters></characters>", "<characters> </characters>", StringComparison.Ordinal)));
        ExpectInvalidData(() => FlashDocumentImporter.Load(whitespaceRun), "A differently styled whitespace run was treated as empty.");
        var bitmapSized = Path.Combine(root, "StaticTextBitmapSize.fla");
        WriteFlashZipFixture(bitmapSized, ("DOMDocument.xml", xml.Replace("size='25'", "bitmapSize='720'", StringComparison.Ordinal)));
        var bitmapSizedProject = FlashDocumentImporter.Load(bitmapSized).Project;
        var bitmapSizedSaved = ProjectVaultStore.Save(bitmapSizedProject, Path.Combine(root, "StaticTextBitmapSizeSaved", "Text.v2dProject"));
        var bitmapSizedReopened = ProjectVaultStore.Load(bitmapSizedSaved);
        SceneCompositionBuilder.Build(scene, bitmapSizedReopened.Scenes[0], bitmapSizedReopened.DrawingObjects, 0, imported.Fps);
        AssertTimeline(scene.TryGetTextObjectData(0, out var bitmapSizedData) && bitmapSizedData.FontSizePoints == 27f,
            "Static text bitmapSize twips were ignored or lost after Save/Open.");
        var invalidBitmapSize = Path.Combine(root, "StaticTextInvalidBitmapSize.fla");
        WriteFlashZipFixture(invalidBitmapSize, ("DOMDocument.xml", xml.Replace("size='25'", "bitmapSize='NaN'", StringComparison.Ordinal)));
        ExpectInvalidData(() => FlashDocumentImporter.Load(invalidBitmapSize), "Nonfinite bitmapSize was silently replaced by the default font size.");
        foreach (var (attributes, expectedPoints) in new[] { ("size='0' bitmapSize='0'", 4f), ("size='0' bitmapSize='720'", 27f) })
        {
            var zero = Path.Combine(root, "ZeroSize.fla");
            WriteFlashZipFixture(zero, ("DOMDocument.xml", xml.Replace("size='25'", attributes).Replace("height='80'", "height='0.6'")));
            var mapped = FlashDocumentImporter.LoadDirect(zero, false);
            var drawing = mapped.Project.Scenes.Single().DrawingScene;
            AssertTimeline(mapped.Diagnostics.Any(item => item.Code == "text-zero-size")
                && drawing.TryGetTextObjectData(0, out var restored) && restored.FontSizePoints == expectedPoints
                && Math.Abs(VectorUnits.ToPixels(drawing.Height[0]) - .6f) < .1f, "Subpixel text lost its size or layout.");
        }
        foreach (var attribute in new[] { "size='4'", "bitmapSize='80'" })
        {
            var tiny = Path.Combine(root, "SmallText.fla");
            WriteFlashZipFixture(tiny, ("DOMDocument.xml", xml.Replace("size='25'", attribute, StringComparison.Ordinal)));
            ExpectInvalidData(() => FlashDocumentImporter.Load(tiny), "Strict text size validation changed.");
            var small = FlashDocumentImporter.Load(tiny, true, animationOnly: true);
            var text = small.Project.Scenes.Single().DrawingScene;
            AssertTimeline(small.Diagnostics.Any(item => item.Code == "text-size-scaled")
                && text.ObjectCount == 1 && text.TryGetTextObjectData(0, out var value)
                && value.FontSizePoints == TextGeometry.MinimumFontSizePoints
                && Math.Abs(VectorUnits.ToPixels(text.Width[0]) - 240) < 0.1f
                && Math.Abs(VectorUnits.ToPixels(text.Height[0]) - 80) < 0.1f
                && Math.Abs(VectorUnits.ToPixels(text.X[0]) - (12 + 120 - 275)) < 0.1f,
                "Compensated small text changed the authored size or origin.");
        }
        Console.WriteLine("flash_static_text_bitmap_size_save_reopen=ok");
        var spaced = Path.Combine(root, "StaticTextLineSpacing.fla");
        WriteFlashZipFixture(spaced, ("DOMDocument.xml", xml.Replace("lineSpacing='0'", "lineSpacing='4'", StringComparison.Ordinal)));
        ExpectInvalidData(() => FlashDocumentImporter.Load(spaced), "Unmapped text leading was silently omitted.");
        var expanded = xml.Replace("width='240'", "autoExpand='true' left='-8' top='2' width='240'", StringComparison.Ordinal)
            .Replace("lineSpacing='0'", "lineSpacing='2' characterPosition='normal' indent='0' leftMargin='0' "
                + "rightMargin='0' letterSpacing='0' rotation='false' useScreenSpacing='false'", StringComparison.Ordinal);
        WriteFlashZipFixture(spaced, ("DOMDocument.xml", expanded));
        var expandedImport = FlashDocumentImporter.Load(spaced);
        var lines = ProjectVaultStore.Load(ProjectVaultStore.Save(expandedImport.Project,
            Path.Combine(root, "TextLeading", "Leading.v2dProject"))).Scenes[0].DrawingScene;
        var rows = Enumerable.Range(0, lines.ObjectCount).OrderBy(i => lines.Y[i]).ToArray();
        AssertTimeline(rows.Length == 2 && lines.TryGetTextObjectData(rows[0], out var firstLine)
            && lines.TryGetTextObjectData(rows[1], out var secondLine)
            && firstLine.Content == "Hello" && secondLine.Content == "Flash"
            && Math.Abs(VectorUnits.ToPixels(lines.X[rows[0]]) - 124) < 0.05f
            && Math.Abs(VectorUnits.ToPixels(lines.Y[rows[1]] - lines.Y[rows[0]]) - 41) < 0.05f
            && expandedImport.Diagnostics.Any(d => d.Code == "text-leading-mapped"),
            "Auto-expanded text lost its line spacing, position or editable lines after reopening.");
        WriteFlashZipFixture(spaced, ("DOMDocument.xml", expanded.Replace("indent='0'", "indent='2'", StringComparison.Ordinal)));
        ExpectInvalidData(() => FlashDocumentImporter.Load(spaced), "Nonzero paragraph indentation was silently omitted.");
        var glowing = Path.Combine(root, "StaticTextGlow.fla");
        WriteFlashZipFixture(glowing, ("DOMDocument.xml", xml.Replace("</DOMStaticText>",
            "<filters><GlowFilter quality='3' blurX='6' blurY='8'/></filters></DOMStaticText>", StringComparison.Ordinal)));
        var glowProject = FlashDocumentImporter.Load(glowing).Project;
        var glowSaved = ProjectVaultStore.Save(glowProject, Path.Combine(root, "StaticTextGlowSaved", "Text.v2dProject"));
        var glowReopened = ProjectVaultStore.Load(glowSaved);
        var glowScene = glowReopened.Scenes[0].DrawingScene;
        var glowFilters = Enumerable.Range(0, glowScene.LayerCount)
            .Select(layer => glowScene.GetLayerSymbolFilters(layer)).Single(filters => filters.HasEnabled);
        AssertTimeline(glowFilters.FlashFilters is null && glowFilters.Glow is
            { Enabled: true, QuantizedBlur: true, Quality: 3, BlurX: 6, BlurY: 8 },
            "Static-text glow parameters were lost after import and Save/Open.");
        Console.WriteLine("flash_static_text_filters_save_reopen=ok");
    }

    private static void RunFlashAdjustColorImportRegression(string root)
    {
        var path = Path.Combine(root, "AdjustColor.fla");
        void Write(string stack) => WriteFlashZipFixture(path,
            ("DOMDocument.xml", FlashAnimationFixture().Replace("<matrix>", $"<filters>{stack}</filters><matrix>", StringComparison.Ordinal)),
            ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        Write("<AdjustColorFilter brightness='0' contrast='0' hue='0' isEnabled='true' saturation='-18'/>"
            + "<BlurFilter blurX='4' blurY='2'/><AdjustColorFilter isEnabled='false' hue='180' brightness='-45' contrast='50'/>");
        foreach (var animation in new[] { false, true })
        {
            var import = FlashDocumentImporter.Load(path, true, animationOnly: animation);
            var reopened = ProjectVaultStore.Load(ProjectVaultStore.Save(import.Project,
                Path.Combine(root, $"AdjustColor-{animation}", "Filters.v2dProject")));
            var stack = reopened.Scenes.Single().Instances.Single(i => i.EvaluateState(1).Visible)
                .EvaluateState(1).Filters.FlashFilters;
            AssertTimeline(import.Diagnostics.All(d => d.Code != "flash-effect-omitted") && stack is { Count: 3 }
                && stack[0] is { Kind: SymbolFlashFilterKind.AdjustColor, Enabled: true, Saturation: -18 }
                && stack[1] is { Kind: SymbolFlashFilterKind.Blur, BlurX: 4, BlurY: 2 }
                && stack[2] is { Kind: SymbolFlashFilterKind.AdjustColor, Enabled: false, Hue: 180, Brightness: -45, Contrast: 50 },
                "Adjust Color lost order, parameters or enable state during Flash import and Save/Open.");
            var composed = new VectorScene();
            SceneCompositionBuilder.Build(composed, reopened.Scenes.Single(), reopened.DrawingObjects, 1, import.Fps);
            AssertTimeline(Enumerable.Range(0, composed.LayerCount).Any(i => Equals(composed.GetLayerSymbolFilters(i).FlashFilters, stack)),
                "Adjust Color did not reach the isolated symbol layer.");
        }
        foreach (var invalid in new[] { "saturation='-101'", "contrast='101'", "hue='181'", "brightness='NaN'",
            "isEnabled='maybe'", "other='1'" })
        {
            Write($"<AdjustColorFilter {invalid}/>");
            foreach (var animation in new[] { false, true })
                ExpectInvalidData(() => FlashDocumentImporter.Load(path, true, animationOnly: animation),
                    "Invalid Adjust Color parameter accepted: " + invalid);
        }
        Console.WriteLine("flash_adjust_color_order_save_composition=ok");
    }

    private static void RunFlashBlurStackImportRegression(string root)
    {
        var path = Path.Combine(root, "BlurStack.fla");
        const string stack = "<filters><BlurFilter blurX='5.5' blurY='3' quality='2'/><BlurFilter blurX='255' blurY='255' quality='15' isEnabled='false'/><BlurFilter blurX='2' blurY='7.75' quality='15'/></filters>";
        var document = FlashAnimationFixture().Replace("<matrix>", stack + "<matrix>", StringComparison.Ordinal);
        WriteFlashZipFixture(path, ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        var original = File.ReadAllBytes(path);
        var imported = FlashDocumentImporter.Load(path);
        var filters = imported.Project.Scenes[0].Instances.Single(item => item.Name == "Leaf" && item.EvaluateState(0).Visible).EvaluateState(0).Filters;
        AssertTimeline(filters.Blur.FlashCompatible && filters.Blur.BlurX == 5.5f && filters.Blur.Quality == 2
            && filters.AdditionalBlurs is { Count: 2 } && !filters.AdditionalBlurs[0].Enabled
            && filters.AdditionalBlurs[1].BlurY == 7.75f && filters.AdditionalBlurs[1].Quality == 15,
            "Flash import merged, reordered or discarded a heterogeneous blur stack.");
        var saved = ProjectVaultStore.Save(imported.Project, Path.Combine(root, "BlurStackSaved", "BlurStack.v2dProject"));
        var reopened = ProjectVaultStore.Load(saved);
        AssertTimeline(reopened.Scenes[0].Instances.Single(item => item.Name == "Leaf" && item.EvaluateState(0).Visible).EvaluateState(0).Filters == filters,
            "Imported blur stack changed after Save/Open.");
        var scene = new VectorScene();
        SceneCompositionBuilder.Build(scene, reopened.Scenes[0], reopened.DrawingObjects, 0, imported.Fps);
        AssertTimeline(Enumerable.Range(0, scene.LayerCount).Any(layer => scene.GetLayerSymbolFilters(layer) == filters),
            "Imported blur stack did not reach isolated composition.");
        AssertTimeline(File.ReadAllBytes(path).SequenceEqual(original), "Blur stack import changed its source.");
        foreach (var invalid in new[] { stack.Replace("quality='2'", "quality='16'", StringComparison.Ordinal),
            "<filters>" + string.Concat(Enumerable.Repeat("<BlurFilter/>", 33)) + "</filters>" })
        {
            WriteFlashZipFixture(path, ("DOMDocument.xml", FlashAnimationFixture().Replace("<matrix>", invalid + "<matrix>", StringComparison.Ordinal)),
                ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
            ExpectInvalidData(() => FlashDocumentImporter.Load(path), "Invalid or excessive blur stack was accepted.");
        }
        Console.WriteLine("flash_blur_stack_import_save_composition=ok");
        var mixed = "<filters><GlowFilter blurX='6' blurY='4' color='#FFFFCC' alpha='0.7' strength='2' inner='true' knockout='true'/><BlurFilter blurX='2' blurY='5'/><DropShadowFilter distance='3.5' angle='-137' hideObject='true'/></filters>";
        WriteFlashZipFixture(path, ("DOMDocument.xml", FlashAnimationFixture().Replace("<matrix>", mixed + "<matrix>", StringComparison.Ordinal)),
            ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        imported = FlashDocumentImporter.Load(path);
        var chain = imported.Project.Scenes[0].Instances.First(item => item.Name == "Leaf").EvaluateState(0).Filters;
        AssertTimeline(chain.FlashFilters is null && chain.Glow is { Enabled: true, Inner: true, Knockout: true }
            && chain.Blur is { Enabled: true, FlashCompatible: true } && chain.Shadow is { Enabled: true, HideObject: true }
            && chain.Order?[0] == SymbolFilterKind.Glow && chain.Order[1] == SymbolFilterKind.Blur
            && chain.Order[2] == SymbolFilterKind.Shadow,
            "Mixed Flash filter order or flags were discarded.");
        var mixedSaved = ProjectVaultStore.Save(imported.Project, Path.Combine(root, "MixedFiltersSaved", "Mixed.v2dProject"));
        AssertTimeline(ProjectVaultStore.Load(mixedSaved).Scenes[0].Instances.First(item => item.Name == "Leaf").EvaluateState(0).Filters == chain,
            "Mixed Flash filters changed after Save/Open.");
        Console.WriteLine("flash_mixed_filter_import_save=ok");
        foreach (var color in new[] { "brightness='1'", "brightness='-1'",
            "tintMultiplier='0.5' tintColor='#33CCFF'", "redMultiplier='0.5' greenOffset='128' blueOffset='-64'" })
        {
            WriteFlashZipFixture(path, ("DOMDocument.xml", FlashAnimationFixture().Replace("<matrix>",
                $"<color><Color {color}/></color>" + mixed + "<matrix>", StringComparison.Ordinal)),
                ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
            var project = FlashDocumentImporter.Load(path).Project;
            var actual = project.Scenes[0].Instances.First(item => item.Name == "Leaf").EvaluateState(0).Filters;
            AssertTimeline(actual.ColorTransform.Enabled && (actual with { ColorTransform = default }) == chain,
                "Flash color transform or filters were discarded.");
            if (color == "brightness='1'") AssertTimeline(actual.ColorTransform.RedMultiplier == 0 && actual.ColorTransform.BlueOffset == 1, "Flash white brightness is incorrect.");
            var colorSaved = ProjectVaultStore.Save(project, Path.Combine(root, "ColorSaved-" + project.Id, "Color.v2dProject"));
            AssertTimeline(ProjectVaultStore.Load(colorSaved).Scenes[0].Instances.First(item => item.Name == "Leaf").EvaluateState(0).Filters == actual,
                "Imported color transform changed after Save/Open.");
        }
        Console.WriteLine("flash_color_transform_import_save=ok");
    }

    private static void RunFlashBlurStackPixelRegression()
    {
        var first = new SymbolBlurFilter { Enabled = true, FlashCompatible = true, BlurX = 5.5f, BlurY = 3, Quality = 2 };
        var second = new SymbolBlurFilter { Enabled = true, FlashCompatible = true, BlurX = 2, BlurY = 7.75f, Quality = 3 };
        var filters = new SymbolFilters { Blur = first, AdditionalBlurs = new SymbolBlurStack([first with { Enabled = false, BlurX = 255 }, second]) };
        var a = SymbolFilterRasterizer.GetPadding(new SymbolFilters { Blur = first });
        var b = SymbolFilterRasterizer.GetPadding(new SymbolFilters { Blur = second });
        AssertTimeline(SymbolFilterRasterizer.GetPadding(filters) == new SymbolFilterPadding(a.Left + b.Left, a.Top + b.Top, a.Right + b.Right, a.Bottom + b.Bottom),
            "Blur chain padding omitted intermediate support or counted a disabled filter.");
        foreach (var scale in new[] { 0.75f, 1f, 1.35f })
        {
            using var actual = new Bitmap(160, 160, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(actual))
            using (var brush = new SolidBrush(Color.FromArgb(137, 220, 71, 39))) g.FillRectangle(brush, 65, 67, 23, 19);
            using var expected = actual.Clone(new Rectangle(0, 0, 160, 160), PixelFormat.Format32bppPArgb);
            SymbolFilterRasterizer.Apply(actual, filters, scale);
            SymbolFilterRasterizer.Apply(expected, new SymbolFilters { Blur = first }, scale);
            SymbolFilterRasterizer.Apply(expected, new SymbolFilters { Blur = second }, scale);
            for (int y = 0; y < actual.Height; y++)
            for (int x = 0; x < actual.Width; x++)
                AssertTimeline(actual.GetPixel(x, y) == expected.GetPixel(x, y), "Blur stack changed sequential Flash blur pixels.");
        }
        Console.WriteLine("flash_blur_stack_sequential_pixels_padding=ok");
    }

    private static void RunFlashBitmapRegression(string root)
    {
        var folder = Path.Combine(root, "BitmapXfl");
        Directory.CreateDirectory(Path.Combine(folder, "bin"));
        var xml = $"<DOMDocument xmlns='{FlashFixtureNamespace}'><media><DOMBitmapItem name='Picture' bitmapDataHRef='M 1.dat' isJPEG='true'/></media><timelines><DOMTimeline name='Bitmap Scene'><layers><DOMLayer name='Images'><frames><DOMFrame index='0' duration='3'><elements><DOMBitmapInstance libraryItemName='Picture'><matrix><Matrix a='2' d='3' tx='10' ty='20'/></matrix></DOMBitmapInstance><DOMBitmapInstance libraryItemName='Picture'><matrix><Matrix tx='40' ty='50'/></matrix></DOMBitmapInstance></elements></DOMFrame></frames></DOMLayer></layers></DOMTimeline></timelines></DOMDocument>";
        File.WriteAllText(Path.Combine(folder, "DOMDocument.xml"), xml);
        var source = Path.Combine(folder, "bin", "M 1.dat");
        using (var image = new Bitmap(4, 3))
        {
            using var graphics = Graphics.FromImage(image);
            graphics.Clear(Color.Red);
            image.Save(source, ImageFormat.Jpeg);
        }
        var original = File.ReadAllBytes(source);
        var imported = FlashDocumentImporter.Load(folder);
        try
        {
            AssertTimeline(imported.Project.ImageAssets.Count == 1, "Bitmap instances did not share a native image asset.");
            var composed = new VectorScene();
            SceneCompositionBuilder.Build(composed, imported.Project.Scenes[0], imported.Project.DrawingObjects, 2, imported.Fps);
            AssertTimeline(composed.ObjectCount == 2 && composed.ShapeKind.Take(2).All(kind => kind == ShapeKind.Bitmap),
                "Flash bitmap placements or held exposure were lost.");
            AssertTimeline(composed.Width.Take(2).Any(width => MathF.Abs(width - VectorUnits.FromPixels(8)) < 0.01f)
                && composed.Height.Take(2).Any(height => MathF.Abs(height - VectorUnits.FromPixels(9)) < 0.01f),
                "Flash bitmap placement lost matrix scale.");
            var manifest = FlashProjectImport.SaveNewProject(imported, Path.Combine(root, "BitmapSaved"));
            var reopened = ProjectVaultStore.Load(manifest);
            FlashDocumentImporter.DeleteTemporaryImages(imported.TemporaryFiles);
            AssertTimeline(File.ReadAllBytes(reopened.ImageAssets.Single().SourcePath).SequenceEqual(original),
                "Flash JPEG was re-encoded or its managed copy was lost.");
            ProjectVaultStore.Save(reopened, manifest);
            AssertTimeline(ProjectVaultStore.Load(manifest).ImageAssets.Count == 1, "Re-saving lost the imported bitmap.");
        }
        finally { FlashDocumentImporter.DeleteTemporaryImages(imported.TemporaryFiles); }
        byte[] Lossless(byte alpha, byte red, byte green, byte blue)
        {
            var header = new byte[26];
            header[0] = 3; header[1] = 5; header[24] = alpha == 255 ? (byte)0 : (byte)1; header[25] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(2), 16);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), 4);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), 3);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), 80);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(20), 60);
            using var compressed = new MemoryStream();
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
                for (var i = 0; i < 12; i++) zlib.Write([alpha, red, green, blue]);
            var payload = compressed.ToArray();
            using var result = new MemoryStream();
            result.Write(header);
            result.Write(BitConverter.GetBytes((ushort)2)); result.Write(payload, 0, 2);
            result.Write(BitConverter.GetBytes((ushort)(payload.Length - 2))); result.Write(payload, 2, payload.Length - 2);
            result.Write([0, 0]);
            return result.ToArray();
        }
        File.WriteAllBytes(source, Lossless(255, 19, 73, 201));
        imported = FlashDocumentImporter.Load(folder);
        try
        {
            using var decoded = new Bitmap(imported.Project.ImageAssets.Single().SourcePath);
            AssertTimeline(decoded.GetPixel(0, 0).ToArgb() == Color.FromArgb(255, 19, 73, 201).ToArgb(),
                "Lossless XFL decoder changed colour channels.");
        }
        finally { FlashDocumentImporter.DeleteTemporaryImages(imported.TemporaryFiles); }
        var alphaFlagOnly = Lossless(255, 19, 73, 201);
        alphaFlagOnly[24] = 1;
        File.WriteAllBytes(source, alphaFlagOnly);
        imported = FlashDocumentImporter.Load(folder);
        try
        {
            using var decoded = new Bitmap(imported.Project.ImageAssets.Single().SourcePath);
            AssertTimeline(decoded.GetPixel(0, 0).ToArgb() == Color.FromArgb(255, 19, 73, 201).ToArgb(),
                "An opaque bitmap with an alpha-channel flag was rejected or changed colour.");
            var saved = ProjectVaultStore.Save(imported.Project, Path.Combine(root, "AlphaFlagBitmapSaved", "Bitmap.v2dProject"));
            using var restored = new Bitmap(ProjectVaultStore.Load(saved).ImageAssets.Single().SourcePath);
            AssertTimeline(restored.GetPixel(0, 0).ToArgb() == decoded.GetPixel(0, 0).ToArgb(),
                "An alpha-flagged opaque bitmap changed after Save/Open.");
        }
        finally { FlashDocumentImporter.DeleteTemporaryImages(imported.TemporaryFiles); }
        File.WriteAllBytes(source, Lossless(129, 10, 20, 30));
        imported = FlashDocumentImporter.Load(folder);
        try
        {
            CheckPremultiplied(imported.Project);
            AssertTimeline(imported.Diagnostics.Any(item => item.Code == "bitmap-premultiplied-decoded"),
                "Canonical decoding of unavailable straight bitmap colours was not reported.");
            var saved = ProjectVaultStore.Save(imported.Project, Path.Combine(root, "PartialAlphaBitmapSaved", "Bitmap.v2dProject"));
            CheckPremultiplied(ProjectVaultStore.Load(saved));
        }
        finally { FlashDocumentImporter.DeleteTemporaryImages(imported.TemporaryFiles); }
        File.WriteAllBytes(source, Lossless(17, 18, 0, 0));
        ExpectInvalidData(() => FlashDocumentImporter.Load(folder), "An invalid premultiplied colour channel was accepted.");
        File.WriteAllBytes(source, Lossless(129, 10, 20, 30));
        Directory.CreateDirectory(Path.Combine(folder, "LIBRARY"));
        using (var originalImage = new Bitmap(4, 3))
        {
            for (var y = 0; y < 3; y++) for (var x = 0; x < 4; x++) originalImage.SetPixel(x, y, Color.FromArgb(129, 20, 40, 60));
            originalImage.Save(Path.Combine(folder, "LIBRARY", "Picture.png"), ImageFormat.Png);
        }
        File.WriteAllText(Path.Combine(folder, "DOMDocument.xml"), xml.Replace("name='Picture' bitmapDataHRef", "name='Picture' href='Picture.png' bitmapDataHRef"));
        imported = FlashDocumentImporter.Load(folder);
        try
        {
            AssertTimeline(File.ReadAllBytes(imported.Project.ImageAssets.Single().SourcePath).SequenceEqual(
                File.ReadAllBytes(Path.Combine(folder, "LIBRARY", "Picture.png"))), "Original transparent PNG was not preserved.");
        }
        finally { FlashDocumentImporter.DeleteTemporaryImages(imported.TemporaryFiles); }
        File.WriteAllBytes(source, Lossless(128, 10, 20, 30));
        imported = FlashDocumentImporter.Load(folder);
        try
        {
            using var decoded = new Bitmap(imported.Project.ImageAssets.Single().SourcePath);
            AssertTimeline(decoded.GetPixel(0, 0).A == 128
                && imported.Diagnostics.Any(item => item.Code == "bitmap-original-mismatch"),
                "A stale original PNG replaced the authoritative embedded bitmap or was not reported.");
            var saved = ProjectVaultStore.Save(imported.Project, Path.Combine(root, "StaleOriginalBitmapSaved", "Bitmap.v2dProject"));
            using var restored = new Bitmap(ProjectVaultStore.Load(saved).ImageAssets.Single().SourcePath);
            AssertTimeline(restored.GetPixel(0, 0).ToArgb() == decoded.GetPixel(0, 0).ToArgb(),
                "The decoded embedded bitmap changed after Save/Open.");
        }
        finally { FlashDocumentImporter.DeleteTemporaryImages(imported.TemporaryFiles); }
        File.WriteAllBytes(source, [3, 5, 1, 2]);
        ExpectInvalidData(() => FlashDocumentImporter.Load(folder), "Unknown Flash bitmap encoding was silently accepted.");

        static void CheckPremultiplied(VectorProject project)
        {
            using var decoded = new Bitmap(project.ImageAssets.Single().SourcePath);
            var pixel = decoded.GetPixel(0, 0);
            AssertTimeline(pixel.A == 129 && (pixel.R * pixel.A + 127) / 255 == 10
                && (pixel.G * pixel.A + 127) / 255 == 20 && (pixel.B * pixel.A + 127) / 255 == 30,
                "Flash bitmap decoding changed alpha or the premultiplied colour channels.");
        }
    }

    private static void RunFlashDirectZipCompatibilityRegression(string root)
    {
        var zip = Path.Combine(root, "AnimateDirectory.fla");
        WriteFlashZipFixture(zip, ("mimetype", "application/vnd.adobe.xfl"), ("DOMDocument.xml", FlashAnimationFixture()), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        var original = File.ReadAllBytes(zip);
        BinaryPrimitives.WriteUInt16LittleEndian(original.AsSpan(4, 2), 20);
        BinaryPrimitives.WriteUInt16LittleEndian(original.AsSpan(6, 2), 0x0800);
        var eocd = original.Length - 22;
        var central = (int)BinaryPrimitives.ReadUInt32LittleEndian(original.AsSpan(eocd + 16, 4));
        var orphaned = original[..central].Concat(original[(central + 54)..]).ToArray();
        eocd -= 54;
        var count = BinaryPrimitives.ReadUInt16LittleEndian(orphaned.AsSpan(eocd + 10, 2));
        BinaryPrimitives.WriteUInt16LittleEndian(orphaned.AsSpan(eocd + 8, 2), (ushort)(count - 1));
        BinaryPrimitives.WriteUInt16LittleEndian(orphaned.AsSpan(eocd + 10, 2), (ushort)(count - 1));
        File.WriteAllBytes(zip, orphaned);
        AssertFlashAnimationProject(FlashDocumentImporter.Load(zip).Project);
        AssertTimeline(File.ReadAllBytes(zip).SequenceEqual(orphaned), "ZIP compatibility rewrote the source FLA.");
        var visual = FlashVisualConversionBridge.Prepare(zip, Path.Combine(root, "AnimateDirectoryVisual"));
        AssertTimeline(File.ReadAllBytes(visual.WorkingSourcePath).SequenceEqual(orphaned)
            && File.ReadAllBytes(zip).SequenceEqual(orphaned),
            "The visual bridge rejected or rewrote a compatible Animate ZIP directory.");
        orphaned[38] ^= 1;
        File.WriteAllBytes(zip, orphaned);
        ExpectInvalidData(() => FlashDocumentImporter.Load(zip), "ZIP compatibility accepted an unknown orphan payload.");
        ExpectInvalidData(() => FlashVisualConversionBridge.Prepare(zip, Path.Combine(root, "InvalidAnimateDirectoryVisual")),
            "The visual bridge accepted an unknown orphan ZIP payload.");

        var held = $"<DOMDocument xmlns='{FlashFixtureNamespace}'><symbols><Include href='Leaf.xml'/></symbols><timelines><DOMTimeline name='Held'><layers><DOMLayer name='Held'><frames><DOMFrame index='0' duration='10000'><elements><DOMSymbolInstance libraryItemName='Leaf' symbolType='graphic' loop='single frame'/></elements></DOMFrame></frames></DOMLayer></layers></DOMTimeline></timelines></DOMDocument>";
        WriteFlashZipFixture(zip, ("DOMDocument.xml", held), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        var imported = FlashDocumentImporter.Load(zip);
        AssertTimeline(imported.Project.Scenes[0].Instances.Single().StateKeyframes.Count <= 1, "Static Flash exposure stored redundant frame states.");
        var composed = new VectorScene();
        SceneCompositionBuilder.Build(composed, imported.Project.Scenes[0], imported.Project.DrawingObjects, 9999, imported.Fps);
        AssertTimeline(composed.ObjectCount > 0, "Compressed exposure disappeared at its last frame.");
    }

    private static void AssertFlashAnimationProject(VectorProject project, bool requireEditableGeometry = false)
    {
        AssertTimeline(project.Scenes.Count == 1 && project.Scenes[0].FrameCount == 4
            && project.DrawingObjects.Any(item => item.Name == "Leaf")
            && project.Scenes.Sum(item => item.Instances.Count) > 0,
            "Flash import did not preserve its scene, reusable library symbol, or nested references.");
        var scene = project.Scenes[0];
        AssertTimeline(scene.Layers.Select(layer => layer.Name).SequenceEqual(new[] { "Animated", "Hidden" }),
            "Flash scene layers were flattened into a synthetic timeline symbol.");
        var layer = scene.Layers.Single(item => item.Name == "Animated");
        var track = scene.Timeline.FindTrackByTargetId(layer.Id)!;
        AssertTimeline(track.Keyframes.Select(key => key.Frame).SequenceEqual(new[] { 0, 2, 3 }),
            "Flash held exposures were expanded into extra native timeline keyframes.");
        AssertTimeline(track.EvaluateExposure(0).HasContent && track.EvaluateExposure(1).HasContent
            && !track.EvaluateExposure(2).HasContent && track.EvaluateExposure(3).HasContent,
            "Flash populated, held, blank, and resumed exposures do not match the source frames.");
        var hidden = scene.Layers.Single(item => item.Name == "Hidden");
        AssertTimeline(!hidden.Visible,
            "Flash import lost the hidden source layer's visibility.");
        var leaf = project.DrawingObjects.Single(item => item.Name == "Leaf");
        if (requireEditableGeometry)
        {
            var kinds = project.DrawingObjects.SelectMany(item => item.Scene.ShapeKind.Take(item.Scene.ObjectCount)).ToArray();
            AssertTimeline(kinds.Length > 0 && !kinds.Contains(ShapeKind.ImportedSvg)
                && kinds.Any(kind => kind is ShapeKind.Path or ShapeKind.Freeform),
                "Automatic Flash import left a vector leaf as an SVG object instead of editable native geometry.");
            // Converted leaf artwork must stay presented as its source component, so the
            // Stage draws one component box instead of a contour around the converted paths.
            AssertTimeline(project.DrawingObjects.All(item => Enumerable.Range(0, item.Scene.ObjectCount).All(index =>
                    item.Scene.ShapeKind[index] is ShapeKind.Path or ShapeKind.Freeform
                        ? item.Scene.ObjectImportedComponent[index] > 0
                        : item.Scene.ObjectImportedComponent[index] == 0)),
                "Converted Flash artwork did not retain its imported-component selection marker.");
        }
        AssertTimeline(scene.InstancesInLayer(layer.Id).Count == 2
            && scene.InstancesInLayer(layer.Id).All(instance => instance.DrawingObjectId == leaf.Id)
            && !project.DrawingObjects.Any(item => item.Scene.LayerNames.Contains("Animated")),
            "Flash scene instances do not directly reuse the native library symbol or retained a staging wrapper.");

        var destination = new VectorScene();
        for (var frame = 0; frame < 4; frame++)
        {
            var composition = SceneCompositionBuilder.Build(destination, project.Scenes[0],
                project.DrawingObjects, frame, project.PlaybackFps);
            if (frame == 2)
            {
                AssertTimeline(destination.ObjectCount == 0,
                    "Flash blank frame retained the preceding cel or leaked hidden layer content.");
                continue;
            }

            AssertTimeline(destination.ObjectCount == 1 && composition.ObjectOwners.Count == 1,
                "Flash frame did not compose exactly its one visible symbol with matching provenance.");
            // The second populated key rotates a 10px square and scales its axes by 2 and 3.
            // These expected bounds come from the source matrix, independently of native decomposition.
            var expected = frame == 3 ? new RectangleF(30, 80, 30, 20) : new RectangleF(20, 30, 10, 10);
            AssertFlashBounds(destination, 0, expected);
            AssertFlashFramePixel(destination, Color.Red);
        }
    }

    private static void AssertFlashBounds(VectorScene scene, int objectIndex, RectangleF expectedPixels)
    {
        // The spatial-query bounds include a minimum 1vu hit-test margin even on SVG
        // objects without a native stroke. Remove that documented margin before
        // comparing source content geometry; keep the affine tolerance unchanged.
        var actual = scene.GetObjectWorldBounds(objectIndex);
        var margin = Math.Max(scene.Stroke[objectIndex] * 0.5f, 1);
        actual.Inflate(-margin, -margin);
        var scale = VectorUnits.UnitsPerPixel;
        AssertTimeline(Math.Abs(actual.X - expectedPixels.X * scale) < 0.1f
            && Math.Abs(actual.Y - expectedPixels.Y * scale) < 0.1f
            && Math.Abs(actual.Width - expectedPixels.Width * scale) < 0.1f
            && Math.Abs(actual.Height - expectedPixels.Height * scale) < 0.1f,
            $"Flash twip/matrix transform changed visible bounds: actual={actual}, expectedPixels={expectedPixels}.");
    }

    private static void AssertFlashFramePixel(VectorScene scene, Color expected)
    {
        var document = DrawingObjectSvgExport.CreateDocument("flash-frame", "Flash frame", scene, 0);
        var raster = ImportedSvgRasterizer.Rasterize(document.ToString(), 64, 64);
        using var bitmap = raster.AcquireBitmap();
        var center = bitmap.Bitmap.GetPixel(32, 32);
        AssertTimeline(center.A >= 250 && Math.Abs(center.R - expected.R) <= 2
            && Math.Abs(center.G - expected.G) <= 2 && Math.Abs(center.B - expected.B) <= 2,
            $"Flash frame has the wrong visible fill/stacking colour: actual={center}, expected={expected}.");
    }

    private static void RunFlashLayerOrderRegression(string root)
    {
        var path = Path.Combine(root, "LayerOrder.fla");
        var document = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" width="40" height="40" frameRate="24">
              <timelines><DOMTimeline name="Stacking"><layers>
                <DOMLayer name="Top"><frames><DOMFrame index="0"><elements>{FlashSquareFixture("#FF0000")}</elements></DOMFrame></frames></DOMLayer>
                <DOMLayer name="Bottom"><frames><DOMFrame index="0"><elements>{FlashSquareFixture("#0000FF")}</elements></DOMFrame></frames></DOMLayer>
              </layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        WriteFlashZipFixture(path, ("DOMDocument.xml", document));
        var imported = FlashDocumentImporter.Load(path);
        var destination = new VectorScene();
        SceneCompositionBuilder.Build(destination, imported.Project.Scenes[0], imported.Project.DrawingObjects, 0, imported.Fps);
        AssertFlashFramePixel(destination, Color.Red);

        // Adobe element order within one layer is back-to-front as well.
        var sameLayer = Path.Combine(root, "SameLayerOrder.fla");
        WriteFlashZipFixture(sameLayer, ("DOMDocument.xml", FlashShapeDocument(
            FlashSquareFixture("#0000FF") + FlashSquareFixture("#FF0000"))));
        var sameLayerImported = FlashDocumentImporter.Load(sameLayer);
        SceneCompositionBuilder.Build(destination, sameLayerImported.Project.Scenes[0], sameLayerImported.Project.DrawingObjects, 0);
        AssertFlashFramePixel(destination, Color.Red);
    }

    private static void RunFlashNativeStructureRegression(string root)
    {
        var document = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" width="100" height="40" frameRate="24">
              <folders><DOMFolderItem name="Assets"/><DOMFolderItem name="Assets/Unused/Empty"/></folders>
              <symbols><Include href="Assets/Shapes/Leaf.xml"/><Include href="Other/Leaf.xml"/></symbols>
              <timelines>
                <DOMTimeline name="First"><layers>
                  <DOMLayer name="Foreground" color="#112233"><frames><DOMFrame index="0" duration="3"><elements>
                    <DOMSymbolInstance libraryItemName="Assets/Shapes/Leaf" name="Left" symbolType="graphic" loop="single frame"/>
                    <DOMSymbolInstance libraryItemName="Assets/Shapes/Leaf" name="Right" symbolType="graphic" loop="single frame"><matrix><Matrix tx="20"/></matrix></DOMSymbolInstance>
                  </elements></DOMFrame></frames></DOMLayer>
                  <DOMLayer name="Hidden" visible="false" color="#445566" outline="true"><frames><DOMFrame index="0" duration="3"><elements><DOMSymbolInstance libraryItemName="Other/Leaf" symbolType="graphic" loop="single frame"/></elements></DOMFrame></frames></DOMLayer>
                  <DOMLayer name="Group" layerType="folder" locked="true" color="#667788" outline="true"/>
                  <DOMLayer name="Locked Child" parentLayerIndex="2" locked="true" color="#778899"><frames><DOMFrame index="0" duration="3"><elements><DOMSymbolInstance libraryItemName="Assets/Shapes/Leaf" symbolType="graphic" loop="single frame"><matrix><Matrix tx="40"/></matrix></DOMSymbolInstance></elements></DOMFrame></frames></DOMLayer>
                  <DOMLayer name="Nested Folder" layerType="folder" parentLayerIndex="2" visible="false" color="#8899AA"/>
                  <DOMLayer name="Nested Hidden" parentLayerIndex="4" outline="true" color="#99AABB"><frames><DOMFrame index="0" duration="3"><elements><DOMSymbolInstance libraryItemName="Other/Leaf" symbolType="graphic" loop="single frame"/></elements></DOMFrame></frames></DOMLayer>
                  <DOMLayer name="Second Child" parentLayerIndex="2" color="#22AA44"><frames><DOMFrame index="0" duration="3"><elements><DOMSymbolInstance libraryItemName="Other/Leaf" symbolType="graphic" loop="single frame"><matrix><Matrix tx="60"/></matrix></DOMSymbolInstance></elements></DOMFrame></frames></DOMLayer>
                  <DOMLayer name="Locked Root" locked="true" visible="false" color="#ABCDEF" outline="true"><frames><DOMFrame index="0" duration="3"><elements><DOMSymbolInstance libraryItemName="Other/Leaf" symbolType="graphic" loop="single frame"/></elements></DOMFrame></frames></DOMLayer>
                </layers></DOMTimeline>
                <DOMTimeline name="Second"><layers><DOMLayer name="Blue" color="#2468AC"><frames>
                  <DOMFrame index="0" duration="2"><elements><DOMSymbolInstance libraryItemName="Other/Leaf" symbolType="graphic" loop="single frame"><matrix><Matrix tx="60"/></matrix></DOMSymbolInstance></elements></DOMFrame>
                </frames></DOMLayer></layers></DOMTimeline>
              </timelines>
            </DOMDocument>
            """;
        var leaf = $"""
            <DOMSymbolItem xmlns="{FlashFixtureNamespace}" name="Assets/Shapes/Leaf" symbolType="graphic">
              <timeline><DOMTimeline name="Leaf"><layers>
                <DOMLayer name="Library Group" layerType="folder" locked="true" color="#AA4422"/>
                <DOMLayer name="Fill" parentLayerIndex="0" color="#102030"><frames><DOMFrame index="0"><elements>{FlashSquareFixture("#FF0000")}</elements></DOMFrame></frames></DOMLayer>
                <DOMLayer name="Sketch" parentLayerIndex="0" visible="false" locked="true" outline="true" color="#305070"><frames><DOMFrame index="0"><elements/></DOMFrame></frames></DOMLayer>
              </layers></DOMTimeline></timeline>
            </DOMSymbolItem>
            """;
        var blueLeaf = FlashSymbolFixture().Replace("name=\"Leaf\"", "name=\"Other/Leaf\"", StringComparison.Ordinal)
            .Replace("#FF0000", "#0000FF", StringComparison.Ordinal);
        var path = Path.Combine(root, "NativeStructure.fla");
        WriteFlashZipFixture(path, ("DOMDocument.xml", document),
            ("LIBRARY/Assets/Shapes/Leaf.xml", leaf), ("LIBRARY/Other/Leaf.xml", blueLeaf));
        var project = FlashDocumentImporter.Load(path).Project;
        AssertFlashNativeStructure(project);
        var structure = FlashNativeStructureSignature(project);
        var saved = Path.Combine(root, "NativeStructureSaved", "NativeStructure.v2dProject");
        ProjectVaultStore.Save(project, saved);
        var reopened = ProjectVaultStore.Load(saved);
        AssertTimeline(FlashNativeStructureSignature(reopened) == structure,
            "Flash native folders, scene/layer/symbol/instance/track identifiers or state keys changed after Save/Open.");
        AssertFlashNativeStructure(reopened);
    }

    private static void RunFlashFolderWhitespaceRegression(string root)
    {
        var path = Path.Combine(root, "FolderWhitespace.fla");
        var document = FlashAnimationFixture().Replace("libraryItemName=\"Leaf\"", "libraryItemName=\"Sprites /Leaf\"", StringComparison.Ordinal);
        var symbol = FlashSymbolFixture().Replace("name=\"Leaf\"", "name=\"Sprites /Leaf\"", StringComparison.Ordinal);
        WriteFlashZipFixture(path, ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", symbol));
        var result = FlashDocumentImporter.Load(path);
        var project = result.Project;
        AssertTimeline(project.AssetFolders.Single().Name == "Sprites"
            && project.DrawingObjects.Single(item => item.Name == "Leaf").AssetFolderId == project.AssetFolders.Single().Id,
            "Flash library folder whitespace normalization lost the native folder identity.");
        AssertTimeline(result.Diagnostics.Any(item => item.Code == "library-folder-name-normalized"),
            "Flash library folder whitespace was silently trimmed.");
        var saved = Path.Combine(root, "FolderWhitespaceSaved", "FolderWhitespace.v2dProject");
        ProjectVaultStore.Save(project, saved);
        var reopened = ProjectVaultStore.Load(saved);
        AssertTimeline(reopened.AssetFolders.Single().Name == "Sprites", "Flash normalized folder name did not survive Save/Open.");
    }

    private static void AssertFlashNativeStructure(VectorProject project)
    {
        AssertTimeline(project.Scenes.Select(scene => scene.Name).SequenceEqual(new[] { "First", "Second" })
            && project.Scenes.Select(scene => scene.FrameCount).SequenceEqual(new[] { 3, 2 }),
            "Flash import merged source scenes or changed their individual durations.");
        var paths = project.AssetFolders.ToDictionary(folder => folder.Id,
            folder => FlashAssetFolderPath(project, folder.Id), StringComparer.Ordinal);
        AssertTimeline(paths.Values.OrderBy(path => path, StringComparer.Ordinal).SequenceEqual(
                new[] { "Assets", "Assets/Shapes", "Assets/Unused", "Assets/Unused/Empty", "Other" }),
            "Flash import did not retain slash-separated library folders and explicitly empty folders.");
        var leaves = project.DrawingObjects.Where(symbol => symbol.Name == "Leaf").ToArray();
        AssertTimeline(leaves.Length == 2, "Distinct Flash library paths with the same leaf name were merged or duplicated.");
        var red = leaves.Single(symbol => paths.GetValueOrDefault(symbol.AssetFolderId) == "Assets/Shapes");
        var blue = leaves.Single(symbol => paths.GetValueOrDefault(symbol.AssetFolderId) == "Other");
        AssertTimeline(red.Id != blue.Id, "Flash library identity was reduced to the display basename.");
        var library = red.Scene;
        AssertTimeline(library.LayerNames.SequenceEqual(new[] { "Library Group", "Fill", "Sketch" })
            && library.LayerKinds[0] == DrawingLayerKind.Folder
            && library.LayerParentIds[1] == library.LayerIds[0]
            && library.LayerParentIds[2] == library.LayerIds[0]
            && library.LayerLocked[0] && !library.LayerLocked[1] && library.LayerLocked[2]
            && library.LayerVisible[0] && library.LayerVisible[1] && !library.LayerVisible[2]
            && library.LayerColorArgb.SequenceEqual(new[] { Color.FromArgb(0xAA, 0x44, 0x22).ToArgb(),
                Color.FromArgb(0x10, 0x20, 0x30).ToArgb(), Color.FromArgb(0x30, 0x50, 0x70).ToArgb() })
            && library.LayerOutline.SequenceEqual(new[] { false, false, true }),
            "Flash library symbol lost native layer hierarchy, visibility, lock, color or outline metadata.");

        var first = project.Scenes[0];
        AssertTimeline(first.Layers.Select(layer => layer.Name).SequenceEqual(new[] { "Foreground", "Hidden", "Locked Child", "Nested Hidden", "Second Child", "Locked Root" }),
            "Flash root layers were not reconstructed as native scene layers.");
        var foreground = first.Layers[0];
        var hidden = first.Layers[1];
        AssertTimeline(foreground.Visible && !foreground.Outline
            && foreground.ColorArgb == Color.FromArgb(0x11, 0x22, 0x33).ToArgb()
            && !hidden.Visible && hidden.Outline && hidden.ColorArgb == Color.FromArgb(0x44, 0x55, 0x66).ToArgb(),
            "Flash ordinary scene layers lost native visibility, color or outline metadata.");
        var references = first.InstancesInLayer(foreground.Id);
        AssertTimeline(references.Count == 2 && references.All(instance => instance.DrawingObjectId == red.Id)
            && references.Select(instance => instance.Name).OrderBy(name => name, StringComparer.Ordinal)
                .SequenceEqual(new[] { "Left", "Right" })
            && first.InstancesInLayer(hidden.Id).Single().DrawingObjectId == blue.Id,
            "Flash scene placements cloned reusable library definitions or lost their names/identities.");
        AssertTimeline(project.DrawingObjects.Count == 2
            && first.DrawingScene.LayerLocked[2] && first.DrawingScene.LayerLocked[3]
            && first.DrawingScene.LayerLocked[4] && first.DrawingScene.LayerLocked[5]
            && !first.Layers[3].Visible && !first.Layers[5].Visible
            && first.Layers[2].Outline && first.Layers[3].Outline && first.Layers[4].Outline && first.Layers[5].Outline
            && first.Layers[2].ColorArgb == Color.FromArgb(0x77, 0x88, 0x99).ToArgb()
            && first.Layers[4].ColorArgb == Color.FromArgb(0x22, 0xAA, 0x44).ToArgb()
            && first.Layers[5].ColorArgb == Color.FromArgb(0xAB, 0xCD, 0xEF).ToArgb(),
            "Native scene layers lost effective source folder visibility, lock, colour or outline state.");
        AssertTimeline(!project.DrawingObjects.Any(symbol => symbol.Name is "First Timeline" or "Second Timeline")
            && !project.DrawingObjects.Any(symbol => symbol.Scene.LayerNames.Contains("Foreground")),
            "Flash scene projection retained a duplicate entire-timeline staging symbol.");
        foreach (var scene in project.Scenes)
        foreach (var track in scene.Timeline.Tracks)
            AssertTimeline(track.Keyframes.Select(key => key.Frame).SequenceEqual(new[] { 0 }),
                "Flash scene held exposures gained extra timeline keyframes during native projection.");

        var destination = new VectorScene();
        for (var frame = 0; frame < first.FrameCount; frame++)
        {
            SceneCompositionBuilder.Build(destination, first, project.DrawingObjects, frame, project.PlaybackFps);
            AssertTimeline(destination.ObjectCount == 4, "Flash scene reconstruction leaked hidden content or lost group content.");
            var positions = Enumerable.Range(0, destination.ObjectCount)
                .OrderBy(index => destination.GetObjectWorldBounds(index).Left).ToArray();
            for (var index = 0; index < positions.Length; index++)
            {
                AssertFlashBounds(destination, positions[index], new RectangleF(index * 20, 0, 10, 10));
                if (index < 2) AssertFlashObjectPixel(destination, positions[index], Color.Red);
                else
                {
                    var composedLayer = destination.ObjectLayer[positions[index]];
                    var expectedOutline = index == 2 ? Color.FromArgb(0x77, 0x88, 0x99) : Color.FromArgb(0x22, 0xAA, 0x44);
                    AssertTimeline(destination.LayerOutline[composedLayer]
                        && destination.LayerColorArgb[composedLayer] == expectedOutline.ToArgb(),
                        "Flash folder outline replaced distinct child layer colors with the folder color.");
                }
            }
        }
        for (var frame = 0; frame < project.Scenes[1].FrameCount; frame++)
        {
            SceneCompositionBuilder.Build(destination, project.Scenes[1], project.DrawingObjects, frame, project.PlaybackFps);
            AssertTimeline(destination.ObjectCount == 1, "Flash second scene contains unexpected geometry.");
            AssertFlashBounds(destination, 0, new RectangleF(60, 0, 10, 10));
            AssertFlashFramePixel(destination, Color.Blue);
        }
    }

    private static string FlashAssetFolderPath(VectorProject project, string folderId)
    {
        var folder = project.AssetFolders.Single(item => item.Id == folderId);
        return string.IsNullOrEmpty(folder.ParentFolderId) ? folder.Name
            : FlashAssetFolderPath(project, folder.ParentFolderId) + "/" + folder.Name;
    }

    private static string FlashNativeStructureSignature(VectorProject project) => JsonSerializer.Serialize(new
    {
        project.Id,
        Folders = project.AssetFolders.Select(folder => new { folder.Id, folder.Name, folder.ParentFolderId }),
        Symbols = project.DrawingObjects.Select(symbol => new
        {
            symbol.Id, symbol.Name, symbol.AssetFolderId,
            symbol.Scene.LayerIds, symbol.Scene.LayerNames, symbol.Scene.LayerKinds, symbol.Scene.LayerParentIds,
            symbol.Scene.LayerVisible, symbol.Scene.LayerLocked, symbol.Scene.LayerColorArgb, symbol.Scene.LayerOutline,
            Tracks = symbol.Timeline.Tracks.Select(track => new { track.Id, track.TargetId, track.Duration, track.Keyframes }),
            Instances = symbol.Instances.Select(instance => new
                { instance.Id, instance.Name, instance.DrawingObjectId, instance.SceneLayerId, instance.StateKeyframes })
        }),
        Scenes = project.Scenes.Select(scene => new
        {
            scene.Id, scene.Name, scene.FrameCount,
            Layers = scene.Layers.Select(layer => new { layer.Id, layer.Name, layer.Visible, layer.ColorArgb, layer.Outline }),
            Tracks = scene.Timeline.Tracks.Select(track => new { track.Id, track.TargetId, track.Duration, track.Keyframes }),
            Instances = scene.Instances.Select(instance => new
                { instance.Id, instance.Name, instance.DrawingObjectId, instance.SceneLayerId, instance.StateKeyframes })
        })
    });

    private static void AssertFlashObjectPixel(VectorScene scene, int objectIndex, Color expected)
    {
        var editable = new VectorScene();
        editable.RestoreSnapshot(scene.CreateSnapshot());
        Array.Fill(editable.LayerLocked, false);
        var isolated = editable.CreateStaticSelectionScene([objectIndex], 0);
        AssertFlashFramePixel(isolated, expected);
    }

    private static void RunFlashFolderExposureRegression(string root)
    {
        var document = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" width="40" height="40" frameRate="24">
              <symbols><Include href="Leaf.xml"/></symbols>
              <timelines><DOMTimeline name="Folder Exposures"><layers>
                <DOMLayer name="Folder" layerType="folder"/>
                <DOMLayer name="A" parentLayerIndex="0"><frames>
                  <DOMFrame index="0" duration="2"><elements><DOMSymbolInstance libraryItemName="Leaf" symbolType="graphic" loop="single frame"/></elements></DOMFrame>
                  <DOMFrame index="2" duration="2"><elements/></DOMFrame>
                  <DOMFrame index="4"><elements><DOMSymbolInstance libraryItemName="Leaf" symbolType="graphic" loop="single frame"/></elements></DOMFrame>
                </frames></DOMLayer>
                <DOMLayer name="B" parentLayerIndex="0"><frames>
                  <DOMFrame index="1" duration="2"><elements><DOMSymbolInstance libraryItemName="Leaf" symbolType="graphic" loop="single frame"><matrix><Matrix tx="20"/></matrix></DOMSymbolInstance></elements></DOMFrame>
                  <DOMFrame index="3" duration="2"><elements/></DOMFrame>
                </frames></DOMLayer>
              </layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        var path = Path.Combine(root, "FolderExposures.fla");
        WriteFlashZipFixture(path, ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        var project = FlashDocumentImporter.Load(path).Project;
        AssertFlashFolderExposures(project);
        var structure = FlashNativeStructureSignature(project);
        var saved = Path.Combine(root, "FolderExposureSaved", "FolderExposures.v2dProject");
        ProjectVaultStore.Save(project, saved);
        var reopened = ProjectVaultStore.Load(saved);
        AssertTimeline(FlashNativeStructureSignature(reopened) == structure,
            "Flash folder exposure union changed its native structure or identifiers after Save/Open.");
        AssertFlashFolderExposures(reopened);
    }

    private static void AssertFlashFolderExposures(VectorProject project)
    {
        var scene = project.Scenes.Single();
        AssertTimeline(scene.Layers.Select(layer => layer.Name).SequenceEqual(new[] { "A", "B" })
            && scene.FrameCount == 5 && project.DrawingObjects.Count == 1,
            "Flash folder children must retain native layers without a helper library symbol.");
        var a = scene.Timeline.FindTrackByTargetId(scene.Layers[0].Id)!;
        var b = scene.Timeline.FindTrackByTargetId(scene.Layers[1].Id)!;
        AssertTimeline(a.Keyframes.Select(key => key.Frame).SequenceEqual(new[] { 0, 2, 4 })
            && b.Keyframes.Select(key => key.Frame).SequenceEqual(new[] { 0, 1, 3 }),
            "Flash folder projection expanded child holds or lost the leading blank exposure.");
        var destination = new VectorScene();
        var counts = new[] { 1, 2, 1, 0, 1 };
        for (var frame = 0; frame < 5; frame++)
        {
            SceneCompositionBuilder.Build(destination, scene, project.DrawingObjects, frame, project.PlaybackFps);
            AssertTimeline(destination.ObjectCount == counts[frame],
                $"Flash staggered folder child exposure composed the wrong object count at frame {frame}.");
            if (frame == 3) continue;
            var positions = Enumerable.Range(0, destination.ObjectCount)
                .OrderBy(index => destination.GetObjectWorldBounds(index).Left).ToArray();
            for (var index = 0; index < positions.Length; index++)
            {
                var x = frame == 2 ? 20 : index * 20;
                AssertFlashBounds(destination, positions[index], new RectangleF(x, 0, 10, 10));
                AssertFlashObjectPixel(destination, positions[index], Color.Red);
            }
        }
    }

    private static void RunFlashGeometryPixelRegression(string root)
    {
        // Disconnected and reordered edge records form a ring; its hole must remain transparent.
        var ring = """
            <DOMShape><fills><FillStyle index="1"><SolidColor color="#FF0000"/></FillStyle></fills><edges>
              <Edge fillStyle1="1" edges="!400 400|0 400"/>
              <Edge fillStyle1="1" edges="!0 0|400 0"/>
              <Edge fillStyle1="1" edges="!0 400|0 0"/>
              <Edge fillStyle1="1" edges="!400 0|400 400"/>
              <Edge fillStyle0="1" edges="!100 100|300 100|300 300|100 300|100 100"/>
            </edges></DOMShape>
            """;
        using (var raster = RasterizeFlashShape(root, "Ring", ring))
        {
            AssertTimeline(raster.Bitmap.GetPixel(32, 32).A == 0
                && raster.Bitmap.GetPixel(8, 32).R >= 250 && raster.Bitmap.GetPixel(8, 32).A >= 250,
                "Flash disconnected fill edges did not preserve the ring and its transparent hole.");
        }

        // The left edge is negative signed 24.8 hexadecimal. A quadratic arch fills below its curve.
        var quadratic = """
            <DOMShape><fills><FillStyle index="1"><SolidColor color="#FF0000"/></FillStyle></fills><edges>
              <Edge fillStyle1="1" edges="!#FFFF38.00 0[0 -200 #C8.00 0|#C8.00 200|#FFFF38.00 200|#FFFF38.00 0"/>
            </edges></DOMShape>
            """;
        using (var raster = RasterizeFlashShape(root, "HexQuadratic", quadratic))
        {
            AssertTimeline(raster.Bitmap.GetPixel(32, 48).R >= 250 && raster.Bitmap.GetPixel(32, 48).A >= 250
                && raster.Bitmap.GetPixel(32, 4).A == 0,
                "Flash signed hexadecimal coordinates or quadratic edges changed the painted arch.");
        }

        var gradientStroke = """
            <DOMShape><fills><FillStyle index="1"><LinearGradient>
              <matrix><Matrix a="0.006103515625" d="0.006103515625" tx="5"/></matrix>
              <GradientEntry ratio="0" color="#FF0000"/><GradientEntry ratio="1" color="#0000FF"/>
            </LinearGradient></FillStyle></fills>
            <strokes><StrokeStyle index="1"><SolidStroke weight="2" caps="none" joints="round"><fill><SolidColor color="#00FF00"/></fill></SolidStroke></StrokeStyle></strokes>
            <edges><Edge fillStyle1="1" strokeStyle="1" edges="!0 0|200 0|200 200|0 200|0 0"/></edges></DOMShape>
            """;
        using (var raster = RasterizeFlashShape(root, "GradientStroke", gradientStroke))
        {
            var left = raster.Bitmap.GetPixel(20, 32);
            var right = raster.Bitmap.GetPixel(44, 32);
            var stroke = raster.Bitmap.GetPixel(6, 32);
            AssertTimeline(left.R > left.B + 50 && right.B > right.R + 50
                && stroke.G > 240 && stroke.R < 10 && stroke.B < 10,
                "Flash gradient direction or solid stroke colour was lost in the rendered result.");
        }
        var vectorPath = Path.Combine(root, "GradientVector.fla");
        var zeroLimit = Path.Combine(root, "ZeroMiter.fla");
        WriteFlashZipFixture(zeroLimit, ("DOMDocument.xml", FlashShapeDocument(
            gradientStroke.Replace("joints=\"round\"", "joints=\"miter\" miterLimit=\"0\""))));
        ExpectInvalidData(() => FlashDocumentImporter.Load(zeroLimit), "Strict miter validation changed.");
        var fallback = FlashDocumentImporter.LoadDirect(zeroLimit, false);
        AssertTimeline(fallback.Diagnostics.Any(item => item.Code == "stroke-zero-miter-limit")
            && fallback.Project.Scenes.Single().DrawingScene.ObjectCount > 0, "Zero miter lost the shape or diagnostic.");
        WriteFlashZipFixture(vectorPath, ("DOMDocument.xml", FlashShapeDocument(gradientStroke)));
        var native = FlashDocumentImporter.Load(vectorPath);
        var nativeSaved = ProjectVaultStore.Save(native.Project, Path.Combine(root, "GradientNativeSaved", "Gradient.v2dProject"));
        var nativeProject = ProjectVaultStore.Load(nativeSaved);
        var nativeScene = nativeProject.Scenes[0].DrawingScene;
        AssertTimeline(nativeScene.ObjectCount > 0 && Enumerable.Range(0, nativeScene.ObjectCount)
            .All(index => nativeScene.ShapeKind[index] != ShapeKind.ImportedSvg)
            && Enumerable.Range(0, nativeScene.ObjectCount).Any(nativeScene.HasGradient),
            "Native gradient import lost editable geometry or paint after Save/Open.");
        var vector = FlashDocumentImporter.Load(vectorPath, editableGeometry: false);
        var vectorSaved = ProjectVaultStore.Save(vector.Project, Path.Combine(root, "GradientVectorSaved", "Gradient.v2dProject"));
        var vectorScene = new VectorScene();
        var vectorProject = ProjectVaultStore.Load(vectorSaved);
        SceneCompositionBuilder.Build(vectorScene, vectorProject.Scenes[0], vectorProject.DrawingObjects, 0, vector.Fps);
        AssertTimeline(vectorScene.ObjectCount > 0 && Enumerable.Range(0, vectorScene.ObjectCount).All(i => vectorScene.TryGetImportedSvgSource(i, out _)),
            "Gradient vector objects were flattened or dropped after Save/Open.");
    }

    private static void RunFlashSolidPaintRegression()
    {
        const string shape = """
            <DOMShape><fills><FillStyle index="1"><SolidColor color="#FF0000" alpha="0.5"/></FillStyle></fills>
            <strokes><StrokeStyle index="1"><SolidStroke weight="10" caps="square" joints="round"><fill><SolidColor color="#0000FF" alpha="0.25"/></fill></SolidStroke></StrokeStyle></strokes>
            <edges><Edge fillStyle1="1" edges="!800 0|1200 0|1200 400|800 400|800 0"/><Edge strokeStyle="1" edges="!0 0|200 200"/></edges></DOMShape>
            """;
        var root = CreateTemporaryDirectory("flash-solid-paint");
        try
        {
            var source = Path.Combine(root, "Solid.fla");
            WriteFlashZipFixture(source, ("DOMDocument.xml", FlashShapeDocument(shape)));
            var project = FlashDocumentImporter.Load(source, editableGeometry: false).Project;
            var manifest = Path.Combine(root, "Saved", "Solid.v2dProject");
            for (var roundTrip = 0; roundTrip < 2; roundTrip++)
            {
                var drawing = project.DrawingObjects.Single(item => item.Scene.ObjectCount > 0);
                AssertTimeline(drawing.Scene.TryGetImportedSvgSource(0, out var svg), "Flash solid paint lost its SVG source.");
                var document = System.Xml.Linq.XDocument.Parse(svg);
                var viewBox = document.Root!.Attribute("viewBox")!.Value.Split(' ')
                    .Select(value => float.Parse(value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                AssertTimeline(viewBox[0] <= -7.071f && viewBox[1] <= -7.071f
                    && !document.Descendants().Any(element => element.Name.LocalName == "linearGradient"),
                    "Flash square caps were clipped or transparent solid paint became a gradient.");
                var extracted = ImportedSvgBreakApart.Extract(svg);
                AssertTimeline(extracted.Approximations == ImportedSvgBreakApproximation.None
                    && extracted.Parts.OfType<ImportedSvgBreakFill>().Any(fill => fill.BezierContours.Length > 0
                        && fill.Paint.Color.A is >= 127 and <= 128)
                    && extracted.Parts.OfType<ImportedSvgBreakStroke>().Any(stroke => stroke.BezierNodes.Length == 2
                        && stroke.Style.Cap == SvgNativeCap.Square && stroke.Paint.Color.A is >= 63 and <= 64),
                    "Flash transparent solid fill/stroke lost editable native curves or opacity.");
                using var raster = ImportedSvgRasterizer.Rasterize(svg, 256, 128).AcquireBitmap();
                var fillPixel = raster.Bitmap.GetPixel(220, 64);
                AssertTimeline(fillPixel.R >= 250 && fillPixel.A is >= 127 and <= 128,
                    "Flash transparent solid fill changed its rendered colour or alpha.");
                ProjectVaultStore.Save(project, manifest);
                project = ProjectVaultStore.Load(manifest);
            }
        }
        finally { DeleteTemporaryDirectory(root); }
        Console.WriteLine("flash_solid_paint=ok,square_caps=ok,fill_alpha=ok,stroke_alpha=ok,editable_curves=ok,save_reopen=ok");
    }

    private sealed class CancelFlashPathImport(CancellationTokenSource stop) : ICancelableFlashProgress
    {
        public CancellationToken Cancellation => stop.Token;
        public void Report(FlashParseProgress value)
        {
            if (value.Stage == "Converting Flash paths" && value.Completed > 0 && value.Completed < value.Total)
                stop.Cancel();
        }
    }

    private static void RunFlashPathBatchChecks(string root)
    {
        const int count = 192;
        var fills = new StringBuilder();
        var edges = new StringBuilder();
        for (var i = 0; i < count; i++)
        {
            var x = i % 16 * 40;
            var y = i / 16 * 40;
            fills.Append(FormattableString.Invariant($"<FillStyle index='{i + 1}'><SolidColor color='#AA00{i:X2}'/></FillStyle>"));
            edges.Append(FormattableString.Invariant($"<Edge fillStyle1='{i + 1}' edges='!{x} {y}|{x + 20} {y}|{x + 20} {y + 20}|{x} {y + 20}|{x} {y}'/>"));
        }
        var path = Path.Combine(root, "PathBatch.fla");
        WriteFlashZipFixture(path, ("DOMDocument.xml", FlashShapeDocument(
            $"<DOMShape><fills>{fills}</fills><edges>{edges}</edges></DOMShape>")));
        foreach (var animation in new[] { false, true })
        {
            using var stop = new CancellationTokenSource();
            try
            {
                FlashDocumentImporter.Load(path, true, new CancelFlashPathImport(stop), animation);
                throw new InvalidOperationException("Flash import ignored cancellation inside a large shape.");
            }
            catch (OperationCanceledException canceled) when (stop.IsCancellationRequested && canceled.CancellationToken == stop.Token) { }

            var imported = FlashDocumentImporter.Load(path, true, animationOnly: animation);
            var scene = imported.Project.Scenes.Single().DrawingScene;
            AssertTimeline(scene.ObjectCount == count && Enumerable.Range(0, count).All(i =>
                scene.ShapeKind[i] == ShapeKind.Path && scene.Argb[i] == Color.FromArgb(170, 0, i).ToArgb()
                && scene.ObjectKeyframeFrame[i] == 0 && (i == 0 || scene.ObjectOrder[i] > scene.ObjectOrder[i - 1])),
                "Flash path batching lost editable geometry, paint, exposure or source order.");
        }

        var staging = new VectorScene();
        staging.CreateEmpty(frameCount: 1);
        var initialBuilds = staging.GeometryIndexBuildCount;
        const string svg = "<svg xmlns='http://www.w3.org/2000/svg' width='1' height='1' viewBox='0 0 1 1'><path d='M0 0 L1 0 L1 1 L0 1 Z' fill='#FF0000'/></svg>";
        for (var i = 0; i < count; i++)
            staging.AppendImportedSvgPath(svg, new PointF(i * 50 + 12.5f, 12.5f), new SizeF(25, 25));
        staging.CompleteDeferredBuild();
        AssertTimeline(staging.ObjectCount == count && staging.GeometryIndexBuildCount == initialBuilds + 1,
            "Flash path import rebuilt geometry before the batch finished.");
        Console.WriteLine("flash_editable_path_batch_cancel=ok");
    }

    private static void RunFlashDenseShapeRegression(string root)
    {
        const int perSide = 25_001;
        var edge = new StringBuilder("!0 0");
        for (var i = 1; i <= perSide; i++) edge.Append(FormattableString.Invariant($"|{i} 0"));
        for (var i = 1; i <= perSide; i++) edge.Append(FormattableString.Invariant($"|{perSide} {i}"));
        for (var i = perSide - 1; i >= 0; i--) edge.Append(FormattableString.Invariant($"|{i} {perSide}"));
        for (var i = perSide - 1; i >= 0; i--) edge.Append(FormattableString.Invariant($"|0 {i}"));
        var shape = $"<DOMShape><fills><FillStyle index='1'><SolidColor color='#FF0000'/></FillStyle></fills><edges><Edge fillStyle1='1' edges='{edge}'/></edges></DOMShape>";
        var path = Path.Combine(root, "DenseShape.fla");
        WriteFlashZipFixture(path, ("DOMDocument.xml", FlashShapeDocument(shape)));
        var imported = FlashDocumentImporter.Load(path, editableGeometry: false);
        Check(imported.Project);
        var manifest = ProjectVaultStore.Save(imported.Project, Path.Combine(root, "DenseSaved", "Dense.v2dProject"));
        Check(ProjectVaultStore.Load(manifest));
        var splitEdges = new StringBuilder();
        const int splitSide = 100_001;
        for (var side = 0; side < 4; side++)
        {
            var stream = new StringBuilder();
            for (var i = 0; i <= splitSide; i++)
            {
                var x = side switch { 0 => i, 1 => splitSide, 2 => splitSide - i, _ => 0 };
                var y = side switch { 0 => 0, 1 => i, 2 => splitSide, _ => splitSide - i };
                stream.Append(FormattableString.Invariant($"{(i == 0 ? '!' : '|')}{x} {y}"));
            }
            splitEdges.Append($"<Edge fillStyle0='2' fillStyle1='1' edges='{stream}'/>");
        }
        var splitShape = $"<DOMShape><fills><FillStyle index='1'><SolidColor color='#FF0000'/></FillStyle><FillStyle index='2'><SolidColor color='#0000FF'/></FillStyle></fills><edges>{splitEdges}</edges></DOMShape>";
        var splitPath = Path.Combine(root, "SplitDense.fla");
        WriteFlashZipFixture(splitPath, ("DOMDocument.xml", FlashShapeDocument(splitShape)));
        var split = FlashDocumentImporter.Load(splitPath, editableGeometry: false);
        CheckSplit(split.Project);
        var splitManifest = ProjectVaultStore.Save(split.Project, Path.Combine(root, "SplitSaved", "Split.v2dProject"));
        CheckSplit(ProjectVaultStore.Load(splitManifest));
        ExpectInvalidData(() => FlashDocumentImporter.Load(WriteInvalid()), "Streaming edge parser accepted malformed trailing data.");

        void CheckSplit(VectorProject project)
        {
            var scene = new VectorScene();
            SceneCompositionBuilder.Build(scene, project.Scenes[0], project.DrawingObjects, 0, split.Fps);
            AssertTimeline(scene.ObjectCount == 2, "Dense independent fill paths were not partitioned into bounded SVG objects.");
            var lines = 0;
            for (var index = 0; index < scene.ObjectCount; index++)
            {
                scene.TryGetImportedSvgSource(index, out var source);
                AssertTimeline(Encoding.UTF8.GetByteCount(source) <= ImportedSvgRasterizer.MaxImportSourceBytes, "Dense SVG chunk exceeded the existing per-object limit.");
                lines += source.Count(character => character == 'L');
            }
            AssertTimeline(lines == splitSide * 8 && scene.ObjectOrder[0] < scene.ObjectOrder[1], "Dense SVG partition lost geometry or drawing order.");
            scene.TryGetImportedSvgSource(0, out var top);
            AssertTimeline(top.Contains("#0000FF", StringComparison.Ordinal) && !top.Contains("#FF0000", StringComparison.Ordinal),
                "Dense SVG chunks reversed the original fill stacking.");
        }

        void Check(VectorProject project)
        {
            var composed = new VectorScene();
            SceneCompositionBuilder.Build(composed, project.Scenes[0], project.DrawingObjects, 0, imported.Fps);
            AssertTimeline(composed.ObjectCount == 1 && composed.TryGetImportedSvgSource(0, out _), "Dense Flash shape was dropped.");
            composed.TryGetImportedSvgSource(0, out var svg);
            AssertTimeline(svg.Count(character => character == 'L') == perSide * 4, "Dense Flash shape lost line segments.");
            using var raster = ImportedSvgRasterizer.Rasterize(svg, 64, 64).AcquireBitmap();
            AssertTimeline(raster.Bitmap.GetPixel(32, 32).R > 250 && raster.Bitmap.GetPixel(32, 32).A > 250,
                "Dense closed contour did not render its fill.");
        }
        string WriteInvalid()
        {
            var invalid = Path.Combine(root, "DenseInvalid.fla");
            WriteFlashZipFixture(invalid, ("DOMDocument.xml", FlashShapeDocument(shape.Replace(edge.ToString(), edge + "?"))));
            return invalid;
        }
    }

    private static ImportedSvgBitmapLease RasterizeFlashShape(string root, string name, string shape)
    {
        var path = Path.Combine(root, name + ".fla");
        WriteFlashZipFixture(path, ("DOMDocument.xml", FlashShapeDocument(shape)));
        var imported = FlashDocumentImporter.Load(path, editableGeometry: false);
        var destination = new VectorScene();
        SceneCompositionBuilder.Build(destination, imported.Project.Scenes[0], imported.Project.DrawingObjects, 0, imported.Fps);
        var svg = DrawingObjectSvgExport.CreateDocument("flash-geometry", name, destination, 0);
        return ImportedSvgRasterizer.Rasterize(svg.ToString(), 64, 64).AcquireBitmap();
    }

    private static string FlashShapeDocument(string elements) => $"""
        <DOMDocument xmlns="{FlashFixtureNamespace}" width="40" height="40" frameRate="24">
          <timelines><DOMTimeline name="Geometry"><layers><DOMLayer name="Artwork"><frames>
            <DOMFrame index="0"><elements>{elements}</elements></DOMFrame>
          </frames></DOMLayer></layers></DOMTimeline></timelines>
        </DOMDocument>
        """;

    private static void RunFlashEmbeddedImageRegression(string root)
    {
        var directory = Path.Combine(root, "VisualBundle");
        Directory.CreateDirectory(directory);
        var manifest = Path.Combine(directory, "animation.json");
        File.WriteAllText(manifest, JsonSerializer.Serialize(new
        {
            version = 1, name = "Embedded Flash image", fps = 24, frameCount = 1, width = 250, height = 250,
            symbols = new[] { new { key = "visual", name = "Visual", frameCount = 1,
                frames = new[] { new { frame = 0, path = "frame.svg", x = 125, y = 125, width = 250, height = 250 } } } },
            scene = new { name = "Visual", instances = new[] { new { name = "Frame", symbol = "visual", playbackMode = "HoldFrame", holdFrame = 0 } } }
        }));
        foreach (var format in new[] { ImageFormat.Png, ImageFormat.Jpeg })
        {
            using var image = new Bitmap(10, 10);
            using (var graphics = Graphics.FromImage(image)) graphics.Clear(Color.Red);
            using var encoded = new MemoryStream();
            image.Save(encoded, format);
            var data = "data:image/" + (format.Equals(ImageFormat.Png) ? "png" : "jpeg")
                + ";base64," + Convert.ToBase64String(encoded.ToArray());
            AssertTimeline(EmbeddedImageValidator.IsValidDataImage(data),
                "A valid bounded embedded PNG/JPEG was rejected.");
            File.WriteAllText(Path.Combine(directory, "frame.svg"), FlashEmbeddedImageSvg(data));
            var imported = AnimationBundleImporter.Load(manifest);
            var destination = new VectorScene();
            SceneCompositionBuilder.Build(destination, imported.Project.Scenes[0], imported.Project.DrawingObjects, 0, imported.Fps);
            AssertFlashFramePixel(destination, Color.Red);
            var savePath = Path.Combine(root, "ImageSaved" + format.Guid.ToString("N"), "Image.v2dProject");
            ProjectVaultStore.Save(imported.Project, savePath);
            var reopened = ProjectVaultStore.Load(savePath);
            SceneCompositionBuilder.Build(destination, reopened.Scenes[0], reopened.DrawingObjects, 0, reopened.PlaybackFps);
            AssertFlashFramePixel(destination, Color.Red);
        }

        var oversized = new byte[33];
        new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }.CopyTo(oversized, 0);
        BinaryPrimitives.WriteInt32BigEndian(oversized.AsSpan(8, 4), 13);
        "IHDR"u8.CopyTo(oversized.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32BigEndian(oversized.AsSpan(16, 4), int.MaxValue);
        BinaryPrimitives.WriteInt32BigEndian(oversized.AsSpan(20, 4), int.MaxValue);
        var oversizedData = "data:image/png;base64," + Convert.ToBase64String(oversized);
        AssertTimeline(!EmbeddedImageValidator.IsValidDataImage(oversizedData),
            "Embedded image decoding accepted an oversized PNG header.");
        foreach (var rejected in new[] { "https://example.invalid/image.png", "file:///C:/image.png",
            "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes("<svg/>")), oversizedData })
        {
            File.WriteAllText(Path.Combine(directory, "frame.svg"), FlashEmbeddedImageSvg(rejected));
            ExpectInvalidData(() => AnimationBundleImporter.Load(manifest),
                "Animation bundle accepted an external, active, or oversized SVG image resource.");
        }
        File.WriteAllText(Path.Combine(directory, "frame.svg"),
            "<svg xmlns=\"http://www.w3.org/2000/svg\"><use href=\"data:image/png;base64,AA==\"/></svg>");
        ExpectInvalidData(() => AnimationBundleImporter.Load(manifest),
            "Animation bundle allowed a data URI on a non-image SVG element.");
    }

    private static string FlashEmbeddedImageSvg(string href) =>
        $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\" viewBox=\"0 0 10 10\"><image width=\"10\" height=\"10\" href=\"{href}\"/></svg>";

    private static void RunFlashRejectedInputRegression(string root, string document, string symbol)
    {
        var traversal = Path.Combine(root, "Traversal.fla");
        var escaped = "flash-escape-" + Guid.NewGuid().ToString("N") + ".xml";
        WriteFlashZipFixture(traversal, ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", symbol),
            ("../" + escaped, "unsafe"));
        ExpectInvalidData(() => FlashDocumentImporter.Load(traversal), "Flash ZIP traversal was accepted.");
        AssertTimeline(!File.Exists(Path.Combine(Path.GetDirectoryName(root)!, escaped)),
            "Flash ZIP traversal wrote content outside the import directory.");

        var duplicate = Path.Combine(root, "Duplicate.fla");
        WriteFlashZipFixture(duplicate, ("DOMDocument.xml", document), ("DOMDocument.xml", document));
        ExpectInvalidData(() => FlashDocumentImporter.Load(duplicate), "Duplicate Flash archive paths were accepted.");
        var dtd = Path.Combine(root, "Dtd.fla");
        WriteFlashZipFixture(dtd, ("DOMDocument.xml", "<!DOCTYPE DOMDocument [<!ENTITY injected 'unsafe'>]>" + document));
        ExpectInvalidData(() => FlashDocumentImporter.Load(dtd), "Flash XML with a DTD was accepted.");
        var deep = Path.Combine(root, "Deep.fla");
        var nested = string.Concat(Enumerable.Repeat("<a>", 129)) + string.Concat(Enumerable.Repeat("</a>", 129));
        WriteFlashZipFixture(deep, ("DOMDocument.xml", document.Replace("</DOMDocument>", nested + "</DOMDocument>")),
            ("LIBRARY/Leaf.xml", symbol));
        ExpectInvalidData(() => FlashDocumentImporter.Load(deep), "Flash XML nesting limit was bypassed.");
        var missing = Path.Combine(root, "MissingSymbol.fla");
        WriteFlashZipFixture(missing, ("DOMDocument.xml", document));
        ExpectInvalidData(() => FlashDocumentImporter.Load(missing), "Flash missing symbol references were accepted.");
        var cycle = Path.Combine(root, "Cycle.fla");
        var cyclic = $"""
            <DOMSymbolItem xmlns="{FlashFixtureNamespace}" name="Leaf" symbolType="graphic">
              <timeline><DOMTimeline name="Leaf"><layers><DOMLayer name="Fill"><frames>
                <DOMFrame index="0"><elements><DOMSymbolInstance libraryItemName="Leaf"/></elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timeline>
            </DOMSymbolItem>
            """;
        WriteFlashZipFixture(cycle, ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", cyclic));
        ExpectInvalidData(() => FlashDocumentImporter.Load(cycle), "Flash recursive symbol containment was accepted.");
        var old = Path.Combine(root, "Old.fla");
        File.WriteAllBytes(old, FlashOleFixture());
        try
        {
            FlashDocumentImporter.Load(old);
            throw new InvalidOperationException("A legacy binary FLA was treated as modern XFL.");
        }
        catch (InvalidDataException exception)
        {
            AssertTimeline(exception.Message.Contains("legacy", StringComparison.OrdinalIgnoreCase)
                || exception.Message.Contains("Animate", StringComparison.OrdinalIgnoreCase)
                || exception.Message.Contains("旧", StringComparison.Ordinal),
                "Legacy FLA rejection did not explain its conversion requirement.");
        }
    }

    private static void RunFlashAnimationOnlyRegression(string root, string symbol)
    {
        AssertTimeline(FlashLegacyXflConverter.LegacyCharset(936) == "GBK"
            && FlashLegacyXflConverter.LegacyCharset(932) == "windows-31j"
            && FlashLegacyXflConverter.LegacyCharset(950) == "x-windows-950"
            && FlashLegacyXflConverter.LegacyCharset(0) == "windows-1252",
            "Legacy ANSI conversion no longer follows the source locale mapping.");
        var doc = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" width="80" height="60" frameRate="24" backgroundColor="#112233">
              <symbols><Include href="Leaf.xml"/></symbols>
              <timelines><DOMTimeline name="Dialogue"><layers><DOMLayer name="Actor"><frames>
                <DOMFrame index="0" duration="3" tweenType="motion object" soundName="old.wav">
                  <SoundEnvelope/><Actionscript><script>stop();</script></Actionscript>
                  <motionObjectXML><AnimationCore duration="3000"><PropertyContainer><Property id="Motion_X">
                    <Keyframe timevalue="0" anchor="0,0"/><Keyframe timevalue="2000" anchor="0,20"/>
                  </Property></PropertyContainer></AnimationCore></motionObjectXML>
                  <elements><DOMSymbolInstance libraryItemName="Leaf"><filters>
                    <BevelFilter/><BlurFilter blurX="4" blurY="2"/>
                  </filters></DOMSymbolInstance></elements>
                </DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        var button = symbol.Replace("symbolType=\"graphic\"", "symbolType=\"button\"", StringComparison.Ordinal);
        var path = Path.Combine(root, "MotionAnimation.fla");
        WriteFlashZipFixture(path, ("DOMDocument.xml", doc), ("LIBRARY/Leaf.xml", button),
            ("conversion-report.txt", "Legacy animation"));
        ExpectInvalidData(() => FlashDocumentImporter.Load(path), "Animation-only compatibility changed strict button import.");
        var imported = FlashDocumentImporter.Load(path, editableGeometry: true, animationOnly: true);
        foreach (var code in new[] { "motion-object-baked", "button-state-retained", "sound-not-converted",
            "script-not-converted", "flash-effect-omitted" })
            AssertTimeline(imported.Diagnostics.Any(item => item.Code == code), "Missing Flash animation diagnostic " + code);
        var legacy = FlashDocumentImporter.LoadConvertedLegacy("Legacy.fla", path, true, null, animationOnly: true);
        var reopened = ProjectVaultStore.Load(ProjectVaultStore.Save(legacy.Project,
            Path.Combine(root, "MotionSaved", "Animation.v2dProject")));
        var actor = reopened.Scenes[0].Instances.Single();
        AssertTimeline(reopened.Scenes[0].Canvas is { Width: 80, Height: 60, BackgroundKind: SceneBackgroundKind.Solid } canvas
            && canvas.ColorArgb == Color.FromArgb(17, 34, 51).ToArgb(), "Flash stage dimensions or color were lost.");
        AssertTimeline(reopened.Scenes[0].FrameCount == 3 && reopened.Scenes[0].Dubbing.Tracks.IsEmpty &&
            actor.EvaluateState(1).Filters.Blur.Enabled, "Animation-only import lost timing or supported effects.");
        for (var frame = 0; frame < 3; frame++)
            AssertTimeline(Math.Abs(actor.EvaluateState(frame).X - VectorUnits.FromPixels(frame * 10 - 40)) < .01f
                && Math.Abs(actor.EvaluateState(frame).Y - VectorUnits.FromPixels(-30)) < .01f,
                "Motion object sampling lost its position on the centered stage.");
        var missing = Path.Combine(root, "MissingActor.fla");
        WriteFlashZipFixture(missing, ("DOMDocument.xml", doc));
        ExpectInvalidData(() => FlashDocumentImporter.Load(missing, true, animationOnly: true),
            "Animation-only import admitted missing referenced artwork.");
        var unsafeXml = Path.Combine(root, "UnsafeAnimation.fla");
        WriteFlashZipFixture(unsafeXml, ("DOMDocument.xml", "<!DOCTYPE DOMDocument>" + doc), ("LIBRARY/Leaf.xml", button));
        ExpectInvalidData(() => FlashDocumentImporter.Load(unsafeXml, true, animationOnly: true),
            "Animation-only import admitted a DTD.");
        var morph = Path.Combine(root, "MorphAnimation.fla");
        var square = FlashSquareFixture("#FF0000");
        var wider = square.Replace("200 0|200 200", "400 0|400 200", StringComparison.Ordinal);
        var shapes = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}"><timelines><DOMTimeline name="Morph">
              <layers><DOMLayer name="Paint"><frames>
                <DOMFrame index="0" duration="2" tweenType="shape"><elements>{square}</elements></DOMFrame>
                <DOMFrame index="2"><elements>{wider}</elements></DOMFrame>
              </frames></DOMLayer></layers>
            </DOMTimeline></timelines></DOMDocument>
            """;
        WriteFlashZipFixture(morph, ("DOMDocument.xml", shapes));
        var animated = FlashDocumentImporter.Load(morph, true, animationOnly: true);
        AssertTimeline(animated.Diagnostics.Any(item => item.Code == "shape-motion-baked"),
            "Matching shape edges did not produce intermediate artwork.");
        var savedMorph = ProjectVaultStore.Load(ProjectVaultStore.Save(animated.Project,
            Path.Combine(root, "MorphSaved", "Animation.v2dProject")));
        foreach (var project in new[] { animated.Project, savedMorph })
        {
            for (var frame = 0; frame < 3; frame++)
            {
                var surface = new VectorScene();
                SceneCompositionBuilder.Build(surface, project.Scenes[0], project.DrawingObjects, frame, animated.Fps);
                AssertTimeline(surface.ObjectCount == 1, $"Expected one shape on morph frame {frame}.");
                AssertFlashBounds(surface, 0, new RectangleF(-275, -200, 10 + 5 * frame, 10));
            }
        }
        var componentPath = Path.Combine(root, "AuthoredComponent.fla");
        var componentDoc = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" width="80" height="60">
              <symbols><Include href="Badge.xml"/></symbols>
              <timelines><DOMTimeline name="Stage"><layers><DOMLayer><frames><DOMFrame><elements>
                <DOMComponentInstance libraryItemName="Badge"><matrix><Matrix tx="45" ty="34"/></matrix>
                  <parametersAsXML/><dataBindingXML/>
                </DOMComponentInstance>
              </elements></DOMFrame></frames></DOMLayer></layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        var component = $"""
            <DOMComponentItem xmlns="{FlashFixtureNamespace}" name="Badge">
              <timeline><DOMTimeline name="Badge"><layers><DOMLayer><frames><DOMFrame><elements>
                <DOMRectangleObject objectWidth="20" objectHeight="10" topLeftRadius="2">
                  <fill><SolidColor color="#112233"/></fill>
                </DOMRectangleObject>
                <DOMOvalObject x="24" objectWidth="12" objectHeight="8">
                  <fill><SolidColor color="#ABCDEF"/></fill>
                </DOMOvalObject>
              </elements></DOMFrame></frames></DOMLayer></layers></DOMTimeline></timeline>
            </DOMComponentItem>
            """;
        WriteFlashZipFixture(componentPath, ("DOMDocument.xml", componentDoc), ("LIBRARY/Badge.xml", component));
        var badge = FlashDocumentImporter.Load(componentPath, true, animationOnly: true);
        var local = badge.Project.DrawingObjects.Single().Scene;
        var composed = new VectorScene();
        SceneCompositionBuilder.Build(composed, badge.Project.Scenes.Single(), badge.Project.DrawingObjects, 0, badge.Fps);
        AssertTimeline(local.ObjectCount == 2 && composed.ObjectCount == 2
            && badge.Diagnostics.Count(d => d.Code == "primitive-converted") == 2
            && badge.Diagnostics.Any(d => d.Code == "component-instance-retained"),
            "Component artwork or primitive conversions were lost.");
        foreach (var (scene, x, y) in new[] { (local, 0, 0), (composed, 5, 4) })
        {
            var left = scene.GetObjectWorldBounds(0).Left < scene.GetObjectWorldBounds(1).Left ? 0 : 1;
            AssertFlashBounds(scene, left, new RectangleF(x, y, 20, 10));
            AssertFlashBounds(scene, 1 - left, new RectangleF(x + 24, y, 12, 8));
        }
        var folder = Path.Combine(root, "ConvertedRaster");
        Directory.CreateDirectory(Path.Combine(folder, "bin"));
        Directory.CreateDirectory(Path.Combine(folder, "LIBRARY"));
        File.WriteAllText(Path.Combine(folder, "conversion-report.txt"), "Legacy raster");
        var longName = new string('a', 95) + ".png";
        var bitmapDoc = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}">
              <media><DOMBitmapItem name="{longName}" href="bitmap-1.png" bitmapDataHRef="bitmap1.dat" isJPEG="false"/></media>
              <timelines><DOMTimeline name="Legacy"><layers><DOMLayer><frames><DOMFrame><elements>
                <DOMBitmapInstance libraryItemName="{longName}"/>
              </elements></DOMFrame></frames></DOMLayer></layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        File.WriteAllText(Path.Combine(folder, "DOMDocument.xml"), bitmapDoc);
        // R3, raw 32-bit ARGB, 2x1 pixels.
        byte[] raw = [3, 5, 8, 0, 2, 0, 1, 0, 0, 0, 0, 0, 40, 0, 0, 0, 0, 0, 0, 0, 20, 0, 0, 0, 0, 0,
            255, 255, 0, 0, 255, 0, 0, 255];
        var data = Path.Combine(folder, "bin", "bitmap1.dat");
        File.WriteAllBytes(data, raw);
        using (var bitmap = new Bitmap(2, 1))
        {
            bitmap.SetPixel(0, 0, Color.Red);
            bitmap.SetPixel(1, 0, Color.Blue);
            bitmap.Save(Path.Combine(folder, "LIBRARY", "bitmap-1.png"), ImageFormat.Png);
        }
        var converted = FlashDocumentImporter.LoadConvertedLegacy("Legacy.fla", folder, true, null, animationOnly: true);
        try
        {
            var item = converted.Project.ImageAssets.Single();
            AssertTimeline(item.Name.Length <= VectorProject.MaxImageAssetNameLength &&
                converted.Diagnostics.Any(d => d.Code == "legacy-bitmap-decoded") &&
                converted.Diagnostics.Any(d => d.Code == "bitmap-name-shortened"),
                "Legacy bitmap decoding or long-name normalization failed.");
            using var bitmap = new Bitmap(item.SourcePath);
            AssertTimeline(bitmap.GetPixel(0, 0).ToArgb() == Color.Red.ToArgb()
                && bitmap.GetPixel(1, 0).ToArgb() == Color.Blue.ToArgb(), "Converted legacy pixels changed.");
        }
        finally { FlashDocumentImporter.DeleteTemporaryImages(converted.TemporaryFiles); }
        raw[4] = 3;
        File.WriteAllBytes(data, raw);
        ExpectInvalidData(() => FlashDocumentImporter.LoadConvertedLegacy("Legacy.fla", folder, true, null, animationOnly: true),
            "Converted PNG with mismatching raster dimensions was accepted.");
        ExpectInvalidData(() => FlashDocumentImporter.Load(folder, true, animationOnly: true),
            "The presence of a report or library PNG bypassed ordinary XFL embedded data validation.");
        var libraryOnly = bitmapDoc.Replace(" bitmapDataHRef=\"bitmap1.dat\"", "", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(folder, "DOMDocument.xml"), libraryOnly);
        var localBitmap = FlashDocumentImporter.Load(folder, true, animationOnly: true);
        try
        {
            AssertTimeline(localBitmap.Project.ImageAssets.Single() is { PixelWidth: 2, PixelHeight: 1 }
                && localBitmap.Diagnostics.Any(d => d.Code == "bitmap-library-image"),
                "An XFL library image without an embedded DAT was lost.");
        }
        finally { FlashDocumentImporter.DeleteTemporaryImages(localBitmap.TemporaryFiles); }
        File.WriteAllText(Path.Combine(folder, "DOMDocument.xml"),
            libraryOnly.Replace("bitmap-1.png", "../bitmap-1.png", StringComparison.Ordinal));
        ExpectInvalidData(() => FlashDocumentImporter.Load(folder, true, animationOnly: true),
            "A library-only bitmap was allowed to escape its library.");
        RunFlashFrameAppearanceRegression(root, symbol);
        RunDirectFlashImportRegression(root, symbol);
        RunFlashAnimationCompatibilityRegression(root, symbol);
        Console.WriteLine("flash_animation_only_motion_shape_integrity=ok");
    }

    private static void RunFlashAnimationCompatibilityRegression(string root, string symbol)
    {
        var path = Path.Combine(root, "AnimationCompatibility.fla");
        var square = FlashSquareFixture("#FFFFFF");
        var gradient = square.Replace("<SolidColor color=\"#FFFFFF\"/>",
            "<LinearGradient><matrix><Matrix a='0' d='0'/></matrix><GradientEntry color='#123456' ratio='0'/>"
            + "<GradientEntry color='#ABCDEF' ratio='1'/></LinearGradient>", StringComparison.Ordinal);
        var document = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}"><timelines><DOMTimeline><layers>
              <DOMLayer name="Matte" layerType="mask"><frames><DOMFrame><elements>{square}</elements></DOMFrame></frames></DOMLayer>
              <DOMLayer name="Paint" parentLayerIndex="0"><frames><DOMFrame><elements>{gradient}</elements></DOMFrame></frames></DOMLayer>
              <DOMLayer name="Clip"><frames><DOMFrame><Framescript language="JavaScript"><script>stop()</script></Framescript>
                <elements><DOMSymbolInstance libraryItemName="Folder/Parent" symbolType="graphic" firstFrame="20" loop="play once"/></elements>
              </DOMFrame></frames></DOMLayer>
            </layers></DOMTimeline></timelines></DOMDocument>
            """;
        var parent = symbol.Replace("name=\"Leaf\"", "name=\"Folder/Parent\"", StringComparison.Ordinal)
            .Replace(FlashSquareFixture("#FF0000"), "<DOMSymbolInstance libraryItemName='Leaf'/>", StringComparison.Ordinal);
        void Write(string scene, string outer, string leaf) => WriteFlashZipFixture(path, ("DOMDocument.xml", scene),
            ("LIBRARY/Folder/Parent.xml", outer), ("LIBRARY/Leaf.xml", leaf), ("LIBRARY/Unused.xml", "<invalid"));
        Write(document, parent, symbol);
        ExpectInvalidData(() => FlashDocumentImporter.Load(path), "Strict import recovered an unlisted symbol.");
        var result = FlashDocumentImporter.Load(path, true, animationOnly: true);
        AssertTimeline(result.Diagnostics.Count(item => item.Code == "library-unlisted-symbol") == 2
            && result.Diagnostics.Any(item => item.Code == "script-not-converted")
            && result.Diagnostics.Any(item => item.Code == "gradient-axis-approximated")
            && result.Diagnostics.Any(item => item.Code == "graphic-start-adjusted"),
            "Animation recovery skipped a nested symbol or failed to disclose a mapping.");
        var saved = ProjectVaultStore.Save(result.Project, Path.Combine(root, "Compatibility", "Animation.v2dProject"));
        var reopened = ProjectVaultStore.Load(saved);
        var scene = reopened.Scenes.Single();
        var matte = scene.Layers.Single(layer => layer.Kind == SceneLayerKind.Mask);
        var drawing = scene.DrawingScene;
        AssertTimeline(reopened.DrawingObjects.Count == 2 && scene.Instances.Single().EvaluateState(0).HoldFrame == 0
            && matte.MaskScene?.ObjectCount == 1 && scene.Layers.Single(item => item.Name == "Paint").MaskLayerId == matte.Id
            && drawing.ObjectCount == 1 && drawing.GetGradientKind(0) == GradientKind.Linear
            && drawing.GetGradientStops(0).Length == 2 && drawing.GetGradientStart(0) != drawing.GetGradientEnd(0),
            "Reopening changed mask ownership, gradient stops or graphic playback.");
        foreach (var invalid in new[] {
            parent.Replace("name=\"Folder/Parent\"", "name=\"Different\"", StringComparison.Ordinal),
            parent.Replace("libraryItemName='Leaf'", "libraryItemName='Folder/Parent'", StringComparison.Ordinal),
            parent.Replace("libraryItemName='Leaf'", "libraryItemName='../Leaf'", StringComparison.Ordinal),
            "<!DOCTYPE DOMSymbolItem>" + parent })
        {
            Write(document, invalid, symbol);
            ExpectInvalidData(() => FlashDocumentImporter.Load(path, true, animationOnly: true),
                "Unlisted XML bypassed path, identity, DTD or cycle checks.");
        }
        Write(document.Replace("<script>stop()</script>", square, StringComparison.Ordinal), parent, symbol);
        ExpectInvalidData(() => FlashDocumentImporter.Load(path, true, animationOnly: true),
            "A frame script wrapper swallowed unexpected artwork.");
        Console.WriteLine("flash_animation_unlisted_symbols_script_mask_gradient_playback=ok");
    }

    private static void RunDirectFlashImportRegression(string root, string symbol)
    {
        var path = Path.Combine(root, "DirectImport.fla");
        void Write(string keys) => WriteFlashZipFixture(path, ("DOMDocument.xml", $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}"><symbols><Include href="Leaf.xml"/></symbols>
            <timelines><DOMTimeline name="Direct"><layers><DOMLayer name="Art"><frames>{keys}</frames></DOMLayer></layers>
            </DOMTimeline></timelines></DOMDocument>
            """), ("LIBRARY/Leaf.xml", symbol));
        const string keys = """
            <DOMFrame index="0" duration="3" tweenType="motion object" acceleration="legacy"><elements>
              <DOMSymbolInstance libraryItemName="Leaf" blendMode="future" loop="unsupported" symbolType="future">
                <filters><FutureFilter/><BlurFilter blurX="9"/><GlowFilter color="bad"/></filters>
              </DOMSymbolInstance>
            </elements></DOMFrame>
            <DOMFrame index="3"><elements><DOMVideoInstance/><DOMSymbolInstance libraryItemName="Leaf">
              <matrix><Matrix tx="20"/></matrix></DOMSymbolInstance></elements>
              <frameFilters><UnknownFilter/></frameFilters></DOMFrame>
            """;
        Write(keys);
        var before = File.ReadAllBytes(path);
        ExpectInvalidData(() => FlashDocumentImporter.Load(path, true, animationOnly: true),
            "Direct fallback changed validation mode.");
        foreach (var animationOnly in new[] { true, false })
        {
            var result = FlashDocumentImporter.LoadDirect(path, animationOnly);
            var scene = result.Project.Scenes.Single();
            var start = scene.Instances.Single(item => item.EvaluateState(0).Visible);
            var end = scene.Instances.Single(item => item.EvaluateState(3).Visible);
            AssertTimeline(result.FrameCount == 4 && scene.Instances.Count == 2
                && start.EvaluateState(2).Visible && !start.EvaluateState(3).Visible
                && !start.EvaluateState(2).Filters.HasEnabled
                && result.Project.DrawingObjects.Single(item => item.Id == start.DrawingObjectId)
                    .Scene.TryGetBitmapObjectData(0, out var baked)
                && result.Project.FindImageAsset(baked.ImageAssetId) is { PixelWidth: > 10 }
                && result.Diagnostics.Any(item => item.Code == "flash-filter-bitmaps")
                && end.EvaluateState(3).X - start.EvaluateState(2).X == VectorUnits.FromPixels(20)
                && result.Diagnostics.Any(item => item.Code == "flash-animation-fallback") == !animationOnly
                && result.Diagnostics.Any(item => item.Code == "tween-keys-retained")
                && result.Diagnostics.Any(item => item.Code == "flash-playback-approximated")
                && result.Diagnostics.Any(item => item.Code == "flash-symbol-approximated")
                && result.Diagnostics.Any(item => item.Code == "flash-ease-approximated")
                && result.Diagnostics.Count(item => item.Code == "flash-effect-omitted") == 4
                && result.Diagnostics.Count(item => item.Code == "flash-element-omitted") == 1
                && before.SequenceEqual(File.ReadAllBytes(path)), "Direct import lost valid effects, timing, artwork or source data.");
        }
        foreach (var invalid in new[] {
            keys.Replace("<FutureFilter/>", string.Concat(Enumerable.Repeat("<BlurFilter/>", 33)), StringComparison.Ordinal),
            keys.Replace("libraryItemName=\"Leaf\"", "libraryItemName=\"Missing\"", StringComparison.Ordinal),
            keys.Replace("libraryItemName=\"Leaf\"", "libraryItemName=\"../Leaf\"", StringComparison.Ordinal) })
        {
            Write(invalid);
            ExpectInvalidData(() => FlashDocumentImporter.LoadDirect(path, false), "Direct import bypassed a document limit or reference check.");
        }
        Console.WriteLine("flash_direct_import_effects_timing_references=ok");
    }

    private static void RunFlashFrameAppearanceRegression(string root, string symbol)
    {
        const string effects = """
            <frameFilters><BlurFilter blurX="59" blurY="59" quality="3"/></frameFilters>
            <frameColor><Color tintMultiplier="0.48" tintColor="#FF9900"/></frameColor>
            """;
        var square = FlashSquareFixture("#FFFFFF");
        var clip = $"""
            <DOMSymbolItem xmlns="{FlashFixtureNamespace}" name="Clip" symbolType="graphic">
              <timeline><DOMTimeline name="Clip"><layers><DOMLayer name="Paint"><frames>
                <DOMFrame index="0" duration="2"><elements>{square}</elements>{effects}</DOMFrame>
                <DOMFrame index="2"><elements><DOMSymbolInstance libraryItemName="Leaf"/></elements>{effects}</DOMFrame>
                <DOMFrame index="3"><elements>{square}</elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timeline>
            </DOMSymbolItem>
            """;
        var document = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}"><symbols><Include href="Leaf.xml"/><Include href="Clip.xml"/></symbols>
              <timelines><DOMTimeline name="Stage"><layers><DOMLayer><frames>
                <DOMFrame index="0" duration="4"><elements><DOMSymbolInstance libraryItemName="Clip" symbolType="graphic"/></elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        var path = Path.Combine(root, "FrameAppearance.fla");
        void Write(string data) => WriteFlashZipFixture(path, ("DOMDocument.xml", document),
            ("LIBRARY/Leaf.xml", symbol), ("LIBRARY/Clip.xml", data));
        Write(clip);
        ExpectInvalidData(() => FlashDocumentImporter.Load(path), "Strict import silently accepted frame effects.");
        var imported = FlashDocumentImporter.Load(path, true, animationOnly: true);
        var reopened = ProjectVaultStore.Load(ProjectVaultStore.Save(imported.Project,
            Path.Combine(root, "FrameAppearanceSaved", "Frame.v2dProject")));
        foreach (var project in new[] { imported.Project, reopened })
        {
            AssertTimeline(project.DrawingObjects.Count == 2, "Frame effects created helper library symbols.");
            for (var frame = 0; frame < 4; frame++)
            {
                var scene = new VectorScene();
                SceneCompositionBuilder.Build(scene, project.Scenes.Single(), project.DrawingObjects, frame, imported.Fps);
                var active = Enumerable.Range(0, scene.LayerCount).Select(scene.GetLayerSymbolFilters)
                    .Where(filter => filter.HasEnabled).ToArray();
                AssertTimeline(scene.ObjectCount == 1 && active.Length == (frame == 3 ? 0 : 1),
                    $"Frame effects leaked, duplicated or lost artwork on frame {frame}.");
                if (frame == 3) continue;
                var tint = active[0].ColorTransform;
                AssertTimeline(active[0].Blur is { Enabled: true, FlashCompatible: true, BlurX: 59, BlurY: 59, Quality: 3 }
                    && tint.Enabled && Math.Abs(tint.RedMultiplier - 0.52f) < 0.0001f
                    && Math.Abs(tint.RedOffset - 0.48f) < 0.0001f && Math.Abs(tint.GreenOffset - 0.288f) < 0.0001f
                    && tint.BlueOffset == 0, $"Frame blur or color changed on frame {frame}.");
            }
        }
        foreach (var invalid in new[] { effects + effects, "<frameFilters><UnknownFilter/></frameFilters>",
            "<frameColor><Color tintMultiplier='2'/></frameColor>",
            "<frameFilters>" + string.Concat(Enumerable.Repeat("<BlurFilter/>", 33)) + "</frameFilters>" })
        {
            Write(clip.Replace(effects, invalid, StringComparison.Ordinal));
            ExpectInvalidData(() => FlashDocumentImporter.Load(path, true, animationOnly: true),
                "Malformed or excessive frame effects bypassed validation.");
        }
        Console.WriteLine("flash_frame_effects_shape_instance_hold_save_reopen=ok");
    }

    private static void RunConvertedLegacyXflRegression(string root, string document, string symbol)
    {
        var original = Path.Combine(root, "Legacy artwork.fla");
        var converted = Path.Combine(root, "converted-legacy.flazip");
        WriteFlashZipFixture(converted,
            ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", symbol),
            ("conversion-report.txt", "Example converter diagnostic"));
        var result = FlashDocumentImporter.LoadConvertedLegacy(original, converted, editableGeometry: true, progress: null);
        AssertFlashAnimationProject(result.Project, requireEditableGeometry: true);
        AssertTimeline(result.Name == "Legacy artwork" && result.Project.Name == result.Name
            && result.Diagnostics.Any(item => item.Code == "legacy-fla-converted"
                && item.Message.Contains("Example converter diagnostic", StringComparison.Ordinal)),
            "Legacy import lost its original filename or converter diagnostic.");

        var missingReport = Path.Combine(root, "converted-without-report.flazip");
        WriteFlashZipFixture(missingReport,
            ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", symbol));
        ExpectInvalidData(() => FlashDocumentImporter.LoadConvertedLegacy(original, missingReport, editableGeometry: true, progress: null),
            "Legacy converter output without a report was accepted.");

        const string boundary = "<Edge edges='!200 0|200 200' fillStyle0='0' fillStyle1='0'/>";
        var adjacent = """
            <DOMShape><fills><FillStyle index='1'><SolidColor color='#FF0000'/></FillStyle>
            <FillStyle index='2'><SolidColor color='#0000FF'/></FillStyle></fills><edges>
            <Edge edges='!200 200|0 200|0 0|200 0' fillStyle0='1'/>
            <Edge edges='!200 0|400 0|400 200|200 200' fillStyle0='2'/>
            """ + boundary + "</edges></DOMShape>";
        void WriteEdges(string shape) => WriteFlashZipFixture(converted, ("DOMDocument.xml", document),
            ("LIBRARY/Leaf.xml", symbol.Replace(FlashSquareFixture("#FF0000"), shape, StringComparison.Ordinal)),
            ("conversion-report.txt", "Legacy contours"));
        WriteEdges(adjacent);
        ExpectInvalidData(() => FlashDocumentImporter.Load(converted, true, animationOnly: true),
            "An ordinary XFL borrowed an unpainted edge to close an oversized gap.");
        var recovered = FlashDocumentImporter.LoadConvertedLegacy(original, converted, true, null, animationOnly: true);
        AssertTimeline(recovered.Diagnostics.Any(d => d.Code == "legacy-shared-edge-restored")
            && recovered.Project.DrawingObjects.Single().Scene.ObjectCount == 2, "Shared legacy edge did not restore both fills.");
        foreach (var alternative in new[] { "", boundary + boundary, "<Edge edges='!201 0|200 200'/>" })
        {
            WriteEdges(adjacent.Replace(boundary, alternative, StringComparison.Ordinal));
            ExpectInvalidData(() => FlashDocumentImporter.LoadConvertedLegacy(original, converted, true, null, animationOnly: true),
                "A missing, ambiguous or mismatched source edge was accepted.");
        }
    }

    private static void RunFlashSymbolPlaybackRegression(string root)
    {
        var symbol = $"""
            <DOMSymbolItem xmlns="{FlashFixtureNamespace}" name="Leaf" symbolType="graphic">
              <timeline><DOMTimeline name="Leaf"><layers><DOMLayer name="Fill"><frames>
                <DOMFrame index="0"><elements>{FlashSquareFixture("#FF0000")}</elements></DOMFrame>
                <DOMFrame index="1"><elements>{FlashSquareFixture("#0000FF")}</elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timeline>
            </DOMSymbolItem>
            """;
        var document = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" width="40" height="40" frameRate="24">
              <symbols><Include href="Leaf.xml"/></symbols>
              <timelines><DOMTimeline name="Playback"><layers><DOMLayer name="Animated"><frames>
                <DOMFrame index="0" duration="4"><elements><DOMSymbolInstance libraryItemName="Leaf" symbolType="graphic" loop="loop" firstFrame="1"/></elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        var path = Path.Combine(root, "Playback.fla");
        WriteFlashZipFixture(path, ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", symbol));
        var imported = FlashDocumentImporter.Load(path, editableGeometry: false);
        var destination = new VectorScene();
        for (var frame = 0; frame < 4; frame++)
        {
            SceneCompositionBuilder.Build(destination, imported.Project.Scenes[0], imported.Project.DrawingObjects, frame, imported.Fps);
            AssertFlashFramePixel(destination, frame % 2 == 0 ? Color.Blue : Color.Red);
        }

        var singleFramePath = Path.Combine(root, "SingleFrameLoop.fla");
        var singleFrameDocument = document.Replace("firstFrame=\"1\"", "firstFrame=\"14\"", StringComparison.Ordinal);
        var singleFrameSymbol = symbol.Replace("<DOMFrame index=\"1\"><elements>" + FlashSquareFixture("#0000FF") + "</elements></DOMFrame>", "", StringComparison.Ordinal);
        WriteFlashZipFixture(singleFramePath, ("DOMDocument.xml", singleFrameDocument), ("LIBRARY/Leaf.xml", singleFrameSymbol));
        var singleFrame = FlashDocumentImporter.Load(singleFramePath, editableGeometry: false);
        AssertTimeline(singleFrame.Diagnostics.Any(item => item.Code == "single-frame-loop-normalized"),
            "A stale firstFrame offset on a one-frame loop was not reported.");
        var singleFrameSaved = ProjectVaultStore.Save(singleFrame.Project, Path.Combine(root, "SingleFrameLoopSaved", "Loop.v2dProject"));
        var singleFrameReopened = ProjectVaultStore.Load(singleFrameSaved);
        for (var frame = 0; frame < 4; frame++)
        {
            SceneCompositionBuilder.Build(destination, singleFrameReopened.Scenes[0], singleFrameReopened.DrawingObjects, frame, singleFrame.Fps);
            AssertFlashFramePixel(destination, Color.Red);
        }
        WriteFlashZipFixture(singleFramePath, ("DOMDocument.xml", singleFrameDocument.Replace("loop=\"loop\"", "loop=\"single frame\"", StringComparison.Ordinal)),
            ("LIBRARY/Leaf.xml", singleFrameSymbol));
        ExpectInvalidData(() => FlashDocumentImporter.Load(singleFramePath), "Unverified non-loop firstFrame overflow was accepted.");
        Console.WriteLine("flash_single_frame_loop_offset_save_composition=ok");

        var threeFrames = symbol.Replace("</frames>", "<DOMFrame index='2'><elements>"
            + FlashSquareFixture("#00FF00") + "</elements></DOMFrame></frames>", StringComparison.Ordinal);
        foreach (var (mode, last, frames) in new (string, int?, int[])[]
        {
            ("loop reverse", null, [1, 0, 2, 1]), ("play once reverse", null, [1, 0, 0, 0]),
            ("loop reverse", 0, [1, 0, 1, 0]), ("play once reverse", 2, [1, 0, 2, 2]),
            ("loop", 2, [1, 2, 1, 2]), ("play once", 0, [1, 2, 0, 0])
        })
        {
            var range = last is null ? "" : $" lastFrame='{last}'";
            var animation = document.Replace("loop=\"loop\"", $"loop='{mode}'{range}", StringComparison.Ordinal);
            WriteFlashZipFixture(path, ("DOMDocument.xml", animation), ("LIBRARY/Leaf.xml", threeFrames));
            var placement = FlashDocumentImporter.Load(path, true, animationOnly: true).Project.Scenes.Single().Instances.Single();
            AssertTimeline(Enumerable.Range(0, 4).Select(frame => placement.EvaluateState(frame).HoldFrame).SequenceEqual(frames),
                $"Graphic playback range or direction changed for {mode}.");
        }

        // A simple classic tween must visibly move between endpoints, rather than holding frame zero.
        var tweenDocument = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" width="40" height="40" frameRate="24">
              <symbols><Include href="Leaf.xml"/></symbols>
              <timelines><DOMTimeline name="Tween"><layers><DOMLayer name="Animated"><frames>
                <DOMFrame index="0" duration="3" tweenType="motion"><elements><DOMSymbolInstance libraryItemName="Leaf" symbolType="graphic" loop="single frame"/></elements></DOMFrame>
                <DOMFrame index="3"><elements><DOMSymbolInstance libraryItemName="Leaf" symbolType="graphic" loop="single frame"><matrix><Matrix tx="30"/></matrix></DOMSymbolInstance></elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        var tweenPath = Path.Combine(root, "Tween.fla");
        WriteFlashZipFixture(tweenPath, ("DOMDocument.xml", tweenDocument), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        var tween = FlashDocumentImporter.Load(tweenPath);
        AssertTimeline(tween.Diagnostics.Any(item => item.Code == "tween-baked"),
            "Flash import did not disclose its classic tween conversion.");
        for (var frame = 0; frame < 4; frame++)
        {
            SceneCompositionBuilder.Build(destination, tween.Project.Scenes[0], tween.Project.DrawingObjects, frame, tween.Fps);
            AssertTimeline(destination.ObjectCount == 1, "Flash classic tween lost its visible symbol.");
            AssertFlashBounds(destination, 0, new RectangleF(frame * 10, 0, 10, 10));
        }
        var easedDocument = tweenDocument
            .Replace("duration=\"3\" tweenType=\"motion\"><elements>", "duration=\"3\" tweenType=\"motion\" motionTweenSnap=\"true\"><tweens><CustomEase target='all'><Point/><Point x='0.3333333333333333'/><Point x='0.6666666666666667' y='1'/><Point x='1' y='1'/></CustomEase></tweens><elements>", StringComparison.Ordinal)
            .Replace("index=\"3\"><elements>", "index=\"3\" tweenType=\"motion\"><elements>", StringComparison.Ordinal)
            .Replace("<matrix><Matrix tx=\"30\"/></matrix>", "<filters><BlurFilter blurX='9' blurY='6' quality='3'/></filters><color><Color brightness='1'/></color><matrix><Matrix tx=\"30\"/></matrix>", StringComparison.Ordinal);
        WriteFlashZipFixture(tweenPath, ("DOMDocument.xml", easedDocument), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        var eased = FlashDocumentImporter.Load(tweenPath);
        var actor = eased.Project.Scenes[0].Instances.First(item => item.Name == "Leaf");
        var middle = actor.EvaluateState(1);
        const float expected = 7f / 27;
        AssertTimeline(Math.Abs(VectorUnits.ToPixels(middle.X) - 30 * expected) < 0.001f
            && Math.Abs(middle.Filters.Blur.BlurX - 9 * expected) < 0.001f
            && Math.Abs(middle.Filters.ColorTransform.RedOffset - expected) < 0.001f,
            "CustomEase or missing blur/color endpoint interpolation changed baked frame output.");
        AssertTimeline(eased.Project.Scenes[0].Instances.Single(item => item.Name == "Leaf" && item.EvaluateState(3).Visible).EvaluateState(3).Filters.Blur.BlurX == 9, "Terminal motion marker lost its endpoint.");
        Console.WriteLine("flash_custom_ease_filter_color_tween=ok");
        var adjustTween = tweenDocument.Replace("<matrix>", "<filters><AdjustColorFilter saturation='-54' hue='90'/></filters><matrix>",
            StringComparison.Ordinal);
        WriteFlashZipFixture(tweenPath, ("DOMDocument.xml", adjustTween), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        foreach (var animation in new[] { false, true })
        {
            var adjusted = FlashDocumentImporter.Load(tweenPath, true, animationOnly: animation);
            var sample = adjusted.Project.Scenes.Single().Instances.Single(i => i.EvaluateState(1).Visible)
                .EvaluateState(1).Filters.FlashFilters;
            AssertTimeline(sample is { Count: 1 } && Math.Abs(sample[0].Saturation + 18) < 0.001f
                && Math.Abs(sample[0].Hue - 30) < 0.001f, "Missing Adjust Color endpoint did not interpolate from neutral.");
        }
        var namedDocument = tweenDocument.Replace("duration=\"3\" tweenType=\"motion\"><elements>",
            "duration=\"3\" tweenType=\"motion\"><tweens><Ease target='all' method='cubicOut'/></tweens><elements>", StringComparison.Ordinal);
        WriteFlashZipFixture(tweenPath, ("DOMDocument.xml", namedDocument), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        var named = FlashDocumentImporter.Load(tweenPath);
        AssertTimeline(Math.Abs(VectorUnits.ToPixels(named.Project.Scenes[0].Instances.First(item => item.Name == "Leaf").EvaluateState(1).X) - 30 * 19f / 27) < 0.001f,
            "Flash cubicOut was replaced by linear easing.");
        foreach (var (method, first, second) in new[] { ("quadIn", 1f / 9, 4f / 9), ("quadOut", 5f / 9, 8f / 9), ("quadInOut", 2f / 9, 7f / 9) })
        {
            WriteFlashZipFixture(tweenPath, ("DOMDocument.xml", namedDocument.Replace("cubicOut", method, StringComparison.Ordinal)),
                ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
            var quadratic = FlashDocumentImporter.Load(tweenPath);
            var saved = ProjectVaultStore.Save(quadratic.Project, Path.Combine(root, method, "Tween.v2dProject"));
            foreach (var candidate in new[] { quadratic.Project, ProjectVaultStore.Load(saved) })
            {
                var moving = candidate.Scenes[0].Instances.First(item => item.Name == "Leaf");
                AssertTimeline(Math.Abs(VectorUnits.ToPixels(moving.EvaluateState(1).X) - 30 * first) < 0.001f
                    && Math.Abs(VectorUnits.ToPixels(moving.EvaluateState(2).X) - 30 * second) < 0.001f,
                    "Flash quadratic easing changed its baked positions after import or Save/Open: " + method);
                SceneCompositionBuilder.Build(destination, candidate.Scenes[0], candidate.DrawingObjects, 3, quadratic.Fps);
                AssertFlashBounds(destination, 0, new RectangleF(30, 0, 10, 10));
            }
        }
        Console.WriteLine("flash_quadratic_ease_baked_positions_save_reopen_endpoint=ok");
    }

    private static void RunFlashNestedPlaybackRegression(string root)
    {
        var document = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" width="100" height="40" frameRate="24">
              <symbols><Include href="Actor.xml"/><Include href="Leaf.xml"/></symbols>
              <timelines><DOMTimeline name="Nested"><layers><DOMLayer name="Actor"><frames>
                <DOMFrame index="0" duration="5"><elements><DOMSymbolInstance libraryItemName="Actor" symbolType="graphic" loop="loop" firstFrame="1"><matrix><Matrix tx="20"/></matrix></DOMSymbolInstance></elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        var actor = $"""
            <DOMSymbolItem xmlns="{FlashFixtureNamespace}" name="Actor" symbolType="graphic">
              <timeline><DOMTimeline name="Actor"><layers><DOMLayer name="Child"><frames>
                <DOMFrame index="0" duration="3"><elements><DOMSymbolInstance libraryItemName="Leaf" symbolType="graphic" loop="loop" firstFrame="1"><matrix><Matrix tx="5"/></matrix></DOMSymbolInstance></elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timeline>
            </DOMSymbolItem>
            """;
        var leaf = $"""
            <DOMSymbolItem xmlns="{FlashFixtureNamespace}" name="Leaf" symbolType="graphic">
              <timeline><DOMTimeline name="Leaf"><layers><DOMLayer name="Fill"><frames>
                <DOMFrame index="0"><elements>{FlashSquareFixture("#FF0000")}</elements></DOMFrame>
                <DOMFrame index="1"><elements>{FlashSquareFixture("#0000FF")}</elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timeline>
            </DOMSymbolItem>
            """;
        var path = Path.Combine(root, "NestedPlayback.fla");
        WriteFlashZipFixture(path, ("DOMDocument.xml", document), ("LIBRARY/Actor.xml", actor), ("LIBRARY/Leaf.xml", leaf));
        var project = FlashDocumentImporter.Load(path).Project;
        AssertFlashNestedPlayback(project);
        var structure = FlashNativeStructureSignature(project);
        var saved = Path.Combine(root, "NestedPlaybackSaved", "NestedPlayback.v2dProject");
        ProjectVaultStore.Save(project, saved);
        var reopened = ProjectVaultStore.Load(saved);
        AssertTimeline(FlashNativeStructureSignature(reopened) == structure,
            "Flash nested animation references or baked instance states changed after Save/Open.");
        AssertFlashNestedPlayback(reopened);
    }

    private static void AssertFlashNestedPlayback(VectorProject project)
    {
        var scene = project.Scenes.Single();
        var actor = project.DrawingObjects.Single(symbol => symbol.Name == "Actor");
        var leaf = project.DrawingObjects.Single(symbol => symbol.Name == "Leaf");
        AssertTimeline(scene.Instances.Single().DrawingObjectId == actor.Id
            && actor.Instances.Single().DrawingObjectId == leaf.Id
            && scene.Timeline.Tracks.Single().Keyframes.Select(key => key.Frame).SequenceEqual(new[] { 0 })
            && actor.Timeline.Tracks.Single().Keyframes.Select(key => key.Frame).SequenceEqual(new[] { 0 })
            && leaf.Timeline.Tracks.Single().Keyframes.Select(key => key.Frame).SequenceEqual(new[] { 0, 1 }),
            "Flash forward symbol reference or nested held exposures were flattened/cloned into extra source keys.");
        var destination = new VectorScene();
        var expected = new[] { Color.Red, Color.Blue, Color.Blue, Color.Red, Color.Blue };
        for (var frame = 0; frame < expected.Length; frame++)
        {
            var composition = SceneCompositionBuilder.Build(destination, scene, project.DrawingObjects, frame, project.PlaybackFps);
            AssertTimeline(destination.ObjectCount == 1, "Flash nested animation lost or duplicated its visible leaf.");
            AssertTimeline(composition.ObjectPoses[0].ExtrusionVector == System.Numerics.Vector3.Zero,
                "A planar Flash symbol acquired extrusion depth during composition.");
            AssertFlashBounds(destination, 0, new RectangleF(25, 0, 10, 10));
            AssertFlashFramePixel(destination, expected[frame]);
        }
    }

    private static void RunFlashDiagnosticRegression(string root, string document, string symbol)
    {
        var reported = document.Replace("<DOMFrame index=\"0\" duration=\"2\">",
                "<DOMFrame index=\"0\" duration=\"2\" name=\"entry\" soundName=\"voice\">", StringComparison.Ordinal)
            .Replace("<elements><DOMSymbolInstance", "<Actionscript><script><![CDATA[stop();]]></script></Actionscript><elements><DOMSymbolInstance", StringComparison.Ordinal);
        var path = Path.Combine(root, "Diagnostics.fla");
        WriteFlashZipFixture(path, ("DOMDocument.xml", reported), ("LIBRARY/Leaf.xml", symbol));
        var imported = FlashDocumentImporter.Load(path);
        AssertTimeline(new[] { "script-not-converted", "label-not-converted", "sound-not-converted" }
                .All(code => imported.Diagnostics.Any(item => item.Code == code
                    && !string.IsNullOrWhiteSpace(item.Location) && !string.IsNullOrWhiteSpace(item.Message))),
            "Flash import silently dropped scripts, frame labels, or sound without an actionable report.");
        AssertFlashAnimationProject(imported.Project);

        var unsupported = Path.Combine(root, "UnsupportedMask.fla");
        WriteFlashZipFixture(unsupported,
            ("DOMDocument.xml", document.Replace("name=\"Animated\"", "name=\"Animated\" layerType=\"mask\"", StringComparison.Ordinal)),
            ("LIBRARY/Leaf.xml", symbol));
        var maskProject = FlashDocumentImporter.Load(unsupported).Project;
        AssertTimeline(maskProject.Scenes[0].Layers.Select((layer, index) => (layer, index))
            .Any(item => item.layer.Kind == SceneLayerKind.Mask && maskProject.Scenes[0].DrawingScene.LayerLocked[item.index]),
            "Flash mask layer was not retained as a locked native mask.");
    }

    private static void RunFlashLegacyBridgeRegression(string root, string document, string symbol)
    {
        var source = Path.Combine(root, "旧版 'quoted'.fla");
        var sourceBytes = FlashOleFixture();
        File.WriteAllBytes(source, sourceBytes);
        var output = Path.Combine(root, "conversion '中文'");
        var plan = FlashLegacyConversionBridge.Prepare(source, output);
        AssertTimeline(File.ReadAllBytes(source).SequenceEqual(sourceBytes)
            && File.ReadAllBytes(plan.WorkingSourcePath).SequenceEqual(sourceBytes)
            && !string.Equals(source, plan.WorkingSourcePath, StringComparison.OrdinalIgnoreCase),
            "Legacy Flash conversion modified its original file or failed to use an independent copy.");
        var script = File.ReadAllText(plan.ScriptPath);
        AssertTimeline(script.Contains("FLfile.platformPathToURI", StringComparison.Ordinal)
            && script.Contains(JsonSerializer.Serialize(plan.WorkingSourcePath), StringComparison.Ordinal)
            && script.Contains(JsonSerializer.Serialize(plan.ExpectedFlaPath), StringComparison.Ordinal),
            "Legacy conversion JSFL did not safely encode Unicode, apostrophes, and Windows paths.");
        AssertTimeline(!FlashLegacyConversionBridge.TryGetCompletedPath(plan, out _, out var pendingError)
            && !string.IsNullOrWhiteSpace(pendingError),
            "Legacy conversion adopted an unfinished output without explaining its pending state.");
        try
        {
            FlashLegacyConversionBridge.Prepare(source, output);
            throw new InvalidOperationException("Legacy conversion overwrote a nonempty output directory.");
        }
        catch (IOException) { }
        File.WriteAllText(plan.CompletionPath, "SUCCEEDED");
        File.WriteAllBytes(plan.ExpectedFlaPath, sourceBytes);
        AssertTimeline(!FlashLegacyConversionBridge.TryGetCompletedPath(plan, out _, out _),
            "Legacy conversion accepted an OLE file merely because its completion marker claimed success.");
        WriteFlashZipFixture(plan.ExpectedFlaPath, ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", symbol));
        File.WriteAllText(plan.CompletionPath, "FAILED\nAdobe save failed");
        AssertTimeline(!FlashLegacyConversionBridge.TryGetCompletedPath(plan, out _, out _),
            "Legacy conversion accepted output from a failed conversion.");
        ExpectInvalidData(() => FlashProjectImport.Load(plan.ExpectedFlaPath),
            "The editor bypassed a failed Adobe conversion when a readable FLA already existed.");
        File.WriteAllText(plan.CompletionPath, "SUCCEEDED\nSaved as current Animate document");
        AssertTimeline(FlashLegacyConversionBridge.TryGetCompletedPath(plan, out var completed, out var error)
            && completed == plan.ExpectedFlaPath && string.IsNullOrEmpty(error),
            "Legacy conversion did not accept its validated completed modern FLA.");
        AssertFlashAnimationProject(FlashDocumentImporter.Load(completed).Project);
        AssertTimeline(File.ReadAllBytes(source).SequenceEqual(sourceBytes),
            "Legacy conversion completion altered the original binary FLA.");

        var invalidSource = Path.Combine(root, "NotLegacy.fla");
        File.WriteAllText(invalidSource, "not an OLE document");
        var rejectedDirectory = Path.Combine(root, "rejected-conversion");
        ExpectInvalidData(() => FlashLegacyConversionBridge.Prepare(invalidSource, rejectedDirectory),
            "Legacy conversion accepted an unsigned non-Flash source.");
        AssertTimeline(!Directory.Exists(rejectedDirectory),
            "Rejected legacy source left conversion output behind.");
    }

    private static void RunFlashVisualBridgeRegression(string root, string document, string symbol)
    {
        RunFlashVisualArchiveRegression(root, document, symbol);
        var modernSource = Path.Combine(root, "视觉 'modern'.fla");
        WriteFlashZipFixture(modernSource, ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", symbol));
        var legacySource = Path.Combine(root, "视觉 'legacy'.fla");
        File.WriteAllBytes(legacySource, FlashOleFixture());
        foreach (var source in new[] { modernSource, legacySource })
        {
            var before = File.ReadAllBytes(source);
            var output = Path.Combine(root, Path.GetFileNameWithoutExtension(source) + " output");
            var plan = FlashVisualConversionBridge.Prepare(source, output);
            AssertTimeline(File.ReadAllBytes(source).SequenceEqual(before)
                && File.ReadAllBytes(plan.WorkingSourcePath).SequenceEqual(before)
                && plan.WorkingSourcePath != source,
                "Flash visual bake did not isolate its source from the original document.");
            var script = File.ReadAllText(plan.ScriptPath);
            AssertTimeline(script.Contains(JsonSerializer.Serialize(plan.WorkingSourcePath), StringComparison.Ordinal)
                && script.Contains(JsonSerializer.Serialize(plan.ExpectedManifestPath), StringComparison.Ordinal)
                && script.Contains("FLfile.platformPathToURI", StringComparison.Ordinal),
                "Flash visual JSFL did not safely encode its source and manifest paths.");
            AssertTimeline(!FlashVisualConversionBridge.TryGetCompletedPath(plan, out _, out var pending)
                && !string.IsNullOrWhiteSpace(pending),
                "Flash visual bake adopted a pending or absent manifest.");
            try
            {
                FlashVisualConversionBridge.Prepare(source, output);
                throw new InvalidOperationException("Flash visual bake overwrote an occupied output directory.");
            }
            catch (IOException) { }

            File.WriteAllText(plan.CompletionPath, "SUCCEEDED\nSimulated fixture; Adobe was not run");
            File.WriteAllText(plan.ExpectedManifestPath, FlashVisualManifestFixture());
            AssertTimeline(!FlashVisualConversionBridge.TryGetCompletedPath(plan, out _, out _),
                "Flash visual bake accepted a manifest before its frame existed.");
            Directory.CreateDirectory(Path.Combine(output, "frames"));
            var frame = Path.Combine(output, "frames", "frame-00000.svg");
            File.WriteAllText(frame, "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\"><rect width=\"10\" height=\"10\" fill=\"red\"/></svg>");
            AssertTimeline(FlashVisualConversionBridge.TryGetCompletedPath(plan, out var completed, out var error)
                && completed == plan.ExpectedManifestPath && string.IsNullOrEmpty(error),
                "Flash visual bake did not validate a complete full-stage animation-bundle fixture.");
            var visual = FlashProjectImport.Load(completed);
            AssertTimeline(visual.Diagnostics.Any(note => note.Code == "visual-animation-baked"),
                "Opening the visual manifest lost its baked animation diagnostic.");
            File.WriteAllText(plan.CompletionPath, "RUNNING");
            ExpectInvalidData(() => FlashProjectImport.Load(completed),
                "The editor imported a visual manifest while Adobe was still writing frames.");
            File.WriteAllText(plan.CompletionPath, "SUCCEEDED");
            var imported = AnimationBundleImporter.Load(completed);
            var destination = new VectorScene();
            SceneCompositionBuilder.Build(destination, imported.Project.Scenes[0], imported.Project.DrawingObjects, 0, imported.Fps);
            AssertFlashFramePixel(destination, Color.Red);
            File.WriteAllText(frame, "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\"><text>font dependency</text></svg>");
            AssertTimeline(!FlashVisualConversionBridge.TryGetCompletedPath(plan, out _, out _),
                "Flash visual bake accepted text that still depends on installed fonts.");
            File.WriteAllText(frame, "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 5 5\"><rect width=\"5\" height=\"5\"/></svg>");
            AssertTimeline(!FlashVisualConversionBridge.TryGetCompletedPath(plan, out _, out _),
                "Flash visual bake accepted cropped content as a full-stage frame.");
            AssertTimeline(File.ReadAllBytes(source).SequenceEqual(before),
                "Flash visual result checking modified the source document.");
        }

        var nonFla = Path.Combine(root, "NotFlash.txt");
        File.WriteAllBytes(nonFla, FlashOleFixture());
        try
        {
            FlashVisualConversionBridge.Prepare(nonFla, Path.Combine(root, "invalid-visual-extension"));
            throw new InvalidOperationException("Flash visual bake accepted a non-FLA source extension.");
        }
        catch (ArgumentException) { }
        var unsigned = Path.Combine(root, "Unsigned.fla");
        File.WriteAllBytes(unsigned, new byte[512]);
        ExpectInvalidData(() => FlashVisualConversionBridge.Prepare(unsigned, Path.Combine(root, "unsigned-visual")),
            "Flash visual bake accepted an unsigned binary source.");
    }

    private static string FlashVisualManifestFixture() => """
        {"version":1,"name":"Simulated Adobe visual bake","fps":24,"frameCount":1,"width":250,"height":250,
         "symbols":[{"key":"visual-bake","name":"Visual Frames","frameCount":1,
          "frames":[{"frame":0,"path":"frames/frame-00000.svg","x":0,"y":0,"width":250,"height":250}],"instances":[]}],
         "scene":{"name":"Visual","instances":[{"name":"Visual Playback","symbol":"visual-bake","playbackMode":"Loop"}]}}
        """;

    private sealed class FlashReadCounter : IProgress<FlashParseProgress>
    {
        internal int Documents, Symbols;
        public void Report(FlashParseProgress value)
        {
            if (value.Stage == "Reading Flash document") Documents++;
            if (value.Stage == "Converting Flash symbols" && value.Completed == value.Total) Symbols++;
        }
    }

    private static void AssertFlashLibraryOrder(string root)
    {
        // Cross several worker batches with forward references to the final symbol.
        var names = Enumerable.Range(0, 200).Select(i => $"Part{i}").Append("Leaf").ToArray();
        var includes = string.Concat(names.Select(name => $"<Include href=\"{name}.xml\"/>"));
        var document = FlashAnimationFixture().Replace("<Include href=\"Leaf.xml\"/>", includes);
        var entries = new List<(string, string)> { ("DOMDocument.xml", document) };
        foreach (var name in names)
        {
            var symbol = FlashSymbolFixture().Replace("Leaf", name).Replace("index=\"0\"", "index=\"0\" duration=\"3\"");
            if (name != "Leaf")
                symbol = symbol.Replace("</elements>", "<DOMSymbolInstance libraryItemName=\"Leaf\" firstFrame=\"2\"/></elements>");
            entries.Add(($"LIBRARY/{name}.xml", symbol));
        }
        var file = Path.Combine(root, "Ordered.fla");
        WriteFlashZipFixture(file, entries.ToArray());
        var result = FlashDocumentImporter.LoadDirect(file, animationOnly: false);
        var symbols = result.Project.DrawingObjects;
        AssertTimeline(!result.Diagnostics.Any(note => note.Code == "flash-animation-fallback")
            && symbols.Select(symbol => symbol.Name).SequenceEqual(names), "Flash library order changed.");
        for (var i = 0; i < names.Length; i++)
        {
            var scene = symbols[i].Scene;
            AssertTimeline(scene.ObjectCount == 1 && scene.ObjectImportedComponent[0] == i + 1,
                "Flash drawing components must remain distinct in library order.");
            if (i == 0) AssertImportedSummaries(scene);
            if (i == names.Length - 1) continue;
            var placement = symbols[i].Instances.Single();
            AssertTimeline(placement.DrawingObjectId == symbols[^1].Id && placement.EvaluateState(0).HoldFrame == 2
                && placement.EvaluateState(1).HoldFrame == 0, "Flash forward reference lost its playback range.");
        }

        static void AssertImportedSummaries(VectorScene scene)
        {
            var eager = new VectorScene();
            eager.RestoreSnapshot(scene.CreateSnapshot());
            var revision = scene.SummaryRevision;
            Compare();
            AssertTimeline(scene.SummaryRevision == revision, "Reading Flash previews invalidated the scene.");
            foreach (var drawing in new[] { scene, eager })
                drawing.AddObject(0, new PointF(1234, 900), new SizeF(10, 10), 0, 1, Color.Blue, 4);
            Compare();

            void Compare() => AssertTimeline(scene.TileCount.Any(count => count > 0)
                && scene.TileCount.SequenceEqual(eager.TileCount) && scene.TileAtoms.SequenceEqual(eager.TileAtoms)
                && scene.TileArgb.SequenceEqual(eager.TileArgb) && scene.OverviewCount.SequenceEqual(eager.OverviewCount)
                && scene.OverviewAtoms.SequenceEqual(eager.OverviewAtoms) && scene.OverviewArgb.SequenceEqual(eager.OverviewArgb),
                "Imported symbol preview grids differ from a restored scene.");
        }

        entries[0] = ("DOMDocument.xml", document.Replace("symbolType=\"graphic\"", "symbolType=\"button\""));
        var fallback = Path.Combine(root, "ButtonPlacement.fla");
        WriteFlashZipFixture(fallback, entries.ToArray());
        var counter = new FlashReadCounter();
        var compatible = FlashDocumentImporter.LoadDirect(fallback, animationOnly: false, counter);
        AssertTimeline(counter.Documents == 1 && counter.Symbols == 1
            && compatible.Diagnostics.Count(note => note.Code == "flash-animation-fallback") == 1
            && compatible.Project.DrawingObjects.Count == names.Length,
            "Flash button compatibility should reuse the parsed library and build it once.");
    }

    private static void AssertDirectImportBatch(string root, string leaf)
    {
        var file = Path.Combine(root, "Shared.fla");
        var instances = string.Concat(Enumerable.Range(0, 844).Select(i =>
            $"<DOMSymbolInstance libraryItemName=\"Holder\"><matrix><Matrix tx=\"{i % 640}\" ty=\"30\"/></matrix></DOMSymbolInstance>"));
        var document = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" width="640" height="360" backgroundColor="#4B4B4B">
              <symbols><Include href="Holder.xml"/><Include href="Leaf.xml"/></symbols>
              <timelines><DOMTimeline name="Scene"><layers><DOMLayer name="Art"><frames>
                <DOMFrame index="0"><elements/></DOMFrame>
                <DOMFrame index="1" duration="2"><elements>{instances}</elements></DOMFrame>
                <DOMFrame index="3"><elements/></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        var holder = $"""
            <DOMSymbolItem xmlns="{FlashFixtureNamespace}" name="Holder" symbolType="graphic">
              <timeline><DOMTimeline name="Holder"><layers><DOMLayer name="Inside"><frames>
                <DOMFrame index="0"><elements><DOMSymbolInstance libraryItemName="Leaf">
                  <matrix><Matrix tx="7"/></matrix></DOMSymbolInstance></elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timeline>
            </DOMSymbolItem>
            """;
        WriteFlashZipFixture(file, ("DOMDocument.xml", document), ("LIBRARY/Holder.xml", holder), ("LIBRARY/Leaf.xml", leaf));
        var result = FlashDocumentImporter.LoadDirect(file, animationOnly: false);
        AssertTimeline(!result.Diagnostics.Any(item => item.Code == "flash-animation-fallback"),
            "Strict import unexpectedly fell back to animation mode.");
        Check(result.Project);
        var manifest = Path.Combine(root, "Shared", "Shared.v2dProject");
        ProjectVaultStore.Save(result.Project, manifest);
        Check(ProjectVaultStore.Load(manifest));

        static void Check(VectorProject project)
        {
            var scene = project.Scenes.Single();
            var parent = project.DrawingObjects.Single(item => item.Name == "Holder");
            var child = parent.Instances.Single();
            var track = scene.Timeline.FindTrackByTargetId(scene.Instances[0].SceneLayerId)!;
            AssertTimeline(scene.Canvas is { Width: 640, Height: 360, BackgroundKind: SceneBackgroundKind.Solid } canvas
                && canvas.ColorArgb == Color.FromArgb(75, 75, 75).ToArgb()
                && project.DrawingObjects.Count == 2 && scene.Instances.Count == 844
                && scene.Instances.All(item => item.DrawingObjectId == parent.Id)
                && child.DrawingObjectId == project.DrawingObjects.Single(item => item.Name == "Leaf").Id
                && child.EvaluateState(0).X == VectorUnits.FromPixels(7)
                && scene.Instances.Any(item => item.EvaluateState(1).X == VectorUnits.FromPixels(-320))
                && !track.EvaluateExposure(0).HasContent && track.EvaluateExposure(1).HasContent
                && track.EvaluateExposure(2).SourceKeyframeFrame == 1 && !track.EvaluateExposure(3).HasContent,
                "Batch import changed the canvas, local transforms, shared references or blank/held exposures.");
        }
    }

    private static void AssertFlashPublishVisibility(string root)
    {
        var symbol = FlashSymbolFixture().Replace("name=\"Fill\"",
            "name=\"Fill\" visible=\"false\" locked=\"true\"", StringComparison.Ordinal);
        foreach (var flag in new[] { "1", "0", "missing", "broken" })
        {
            var file = Path.Combine(root, $"visibility-{flag}.fla");
            var settings = $"""
                <flash_profiles>
                  <flash_profile current="false"><PublishFlashProperties><InvisibleLayer>1</InvisibleLayer></PublishFlashProperties></flash_profile>
                  <flash_profile current="true"><PublishFlashProperties enabled="true"><InvisibleLayer>{flag}</InvisibleLayer></PublishFlashProperties></flash_profile>
                </flash_profiles>
                """;
            var entries = new List<(string, string)> { ("DOMDocument.xml", FlashAnimationFixture()), ("LIBRARY/Leaf.xml", symbol) };
            if (flag != "missing") entries.Add(("PublishSettings.xml", flag == "broken" ? "<broken>" : settings));
            WriteFlashZipFixture(file, entries.ToArray());
            foreach (var animation in new[] { false, true })
            {
                var imported = FlashDocumentImporter.LoadDirect(file, animation);
                var project = imported.Project;
                var scene = project.Scenes.Single();
                var leaf = project.DrawingObjects.Single(item => item.Name == "Leaf").Scene;
                var output = new VectorScene();
                SceneCompositionBuilder.Build(output, scene, project.DrawingObjects, 0, project.PlaybackFps);
                AssertTimeline(leaf.LayerLocked[0] && leaf.LayerVisible[0] == (flag == "1")
                    && !scene.Layers.Single(l => l.Name == "Hidden").Visible
                    && (output.ObjectCount > 0) == (flag == "1")
                    && imported.Diagnostics.Any(d => d.Code == "publish-visibility-unavailable") == (flag == "broken"),
                    $"Flash publish visibility changed scene or symbol artwork ({flag}, animation={animation}).");
            }
        }
    }

    private static void RunFlashInitialHighlightRegression()
    {
        var root = CreateTemporaryDirectory("flash-initial-highlight");
        try
        {
            var path = Path.Combine(root, "Layers.fla");
            WriteFlashZipFixture(path, ("DOMDocument.xml", FlashAnimationFixture().Replace(
                "visible=\"false\"", "visible=\"true\"", StringComparison.Ordinal)), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
            var imported = FlashDocumentImporter.LoadDirect(path, false, null);
            using var form = new MainForm();
            var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
            var timeline = (TimelineStrip)RequireField(typeof(MainForm), "_timeline").GetValue(form)!;
            RequireMethod(typeof(MainForm), "OpenImportedFlashProject").Invoke(form, [imported, path]);
            AssertTimeline(!stage.LayerContentHighlightVisible, "Flash import highlighted the initial layer.");
            RequireMethod(typeof(MainForm), "RefreshStageLayerContentHighlight").Invoke(form, null);
            AssertTimeline(!stage.LayerContentHighlightVisible, "Refreshing the imported scene restored the initial highlight.");
            var initial = timeline.ActiveTrackIndex;
            var other = initial == 0 ? 1 : 0;
            var prepare = RequireMethod(typeof(TimelineStrip), "PrepareLayerTrackAction");
            var visibility = RequireMethod(typeof(TimelineStrip), "SetSelectedTrackVisibility");
            prepare.Invoke(timeline, [other]);
            visibility.Invoke(timeline, [false]);
            stage.ZoomAt(new Point(100, 100), 1.35f, interactivePreview: true);
            RequireMethod(typeof(StageControl), "EndZoomLodPreview").Invoke(stage, [true]);
            AssertTimeline(!stage.LayerContentHighlightVisible, "Hiding the other layer and zooming highlighted artwork.");
            timeline.ActiveTrackIndex = initial;
            AssertTimeline(stage.LayerContentHighlightVisible, "Selecting another imported layer did not restore highlighting.");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void AssertAnimateClipboard(string root, string leaf)
    {
        const string format = "Flash 11 Picture";
        var archive = Path.Combine(root, "Selection.fla");
        var document = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" width="160" height="120" frameRate="24">
              <symbols><Include href="Leaf.xml"/><Include href="Parent.xml"/></symbols>
              <timelines><DOMTimeline name="Selection"><layers><DOMLayer name="Layer 1"><frames>
                <DOMFrame index="0"><elements><DOMSymbolInstance libraryItemName="Parent" symbolType="graphic" loop="single frame">
                  <matrix><Matrix a="2" d="3" tx="20" ty="30"/></matrix>
                </DOMSymbolInstance></elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        var parent = leaf.Replace("Leaf", "Parent", StringComparison.Ordinal).Replace(FlashSquareFixture("#FF0000"),
            "<DOMSymbolInstance libraryItemName=\"Leaf\"/>", StringComparison.Ordinal);
        WriteFlashZipFixture(archive, ("mimetype", "application/vnd.adobe.xfl"), ("DOMDocument.xml", document),
            ("LIBRARY/Leaf.xml", leaf), ("LIBRARY/Parent.xml", parent));
        using var stream = new MemoryStream(File.ReadAllBytes(archive)) { Position = 3 };
        using var preview = new Bitmap(8, 8);
        var data = new DataObject(DataFormats.Bitmap, preview);
        data.SetData(format, false, stream);
        using var form = new MainForm();
        var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var host = project.DrawingObjects[0];
        var paste = RequireMethod(typeof(MainForm), "PasteClipboardResource", [typeof(IDataObject), typeof(bool)]);
        AssertTimeline(paste.Invoke(form, [data, true]) is true && stream.Position == 3 && project.ImageAssets.Count == 0
            && host.Instances.Count == 1, "Animate paste chose the preview bitmap or consumed the clipboard stream.");
        var instance = host.Instances.Single();
        var nested = project.DrawingObjects.Single(symbol => symbol.Id == instance.DrawingObjectId);
        var artwork = project.DrawingObjects.Single(symbol => symbol.Id == nested.Instances.Single().DrawingObjectId);
        AssertTimeline(instance.X == VectorUnits.FromPixels(-60) && instance.Y == VectorUnits.FromPixels(-30)
            && instance.ScaleX == 2 && instance.ScaleY == 3 && instance.PlaybackMode == DrawingObjectPlaybackMode.HoldFrame
            && artwork.Scene.ObjectCount > 0 && artwork.Scene.ShapeKind[0] is ShapeKind.Path or ShapeKind.Freeform,
            "Animate paste lost native geometry, nested symbol references, playback or stage registration.");
        AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null) is true && host.Instances.Count == 0,
            "Animate paste could not be undone in one step.");
        var invalid = new DataObject(format, FlashOleFixture());
        ExpectInvalidData(() => MainForm.ReadAnimatePicture(invalid), "Clipboard data reached the legacy FLA converter.");
    }

    private static void AssertAnimateTimelineClipboard(string root, string leaf)
    {
        const string name = "V2D_Timeline_v1_1798776911537";
        var archive = Path.Combine(root, "ClipboardTimeline.fla");
        var document = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" width="640" height="360" frameRate="30">
              <symbols><Include href="Leaf.xml"/><Include href="{name}.xml"/></symbols>
              <timelines><DOMTimeline name="Selection"><layers><DOMLayer name="Layer 1"><frames>
                <DOMFrame index="0"><elements><DOMSymbolInstance libraryItemName="{name}" symbolType="graphic"/></elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        var timeline = $"""
            <DOMSymbolItem xmlns="{FlashFixtureNamespace}" name="{name}" symbolType="graphic">
              <timeline><DOMTimeline name="{name}"><layers>
                <DOMLayer name="Ink"><frames>
                  <DOMFrame index="0" duration="2"><elements>{FlashSquareFixture("#FF0000")}</elements></DOMFrame>
                  <DOMFrame index="2"><elements/></DOMFrame>
                </frames></DOMLayer>
                <DOMLayer name="Actor"><frames>
                  <DOMFrame index="0" duration="3"><elements><DOMSymbolInstance libraryItemName="Leaf" symbolType="graphic"/></elements></DOMFrame>
                </frames></DOMLayer>
              </layers></DOMTimeline></timeline>
            </DOMSymbolItem>
            """;
        WriteFlashZipFixture(archive, ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", leaf),
            ($"LIBRARY/{name}.xml", timeline));
        using var stream = new MemoryStream(File.ReadAllBytes(archive));
        using var form = new MainForm();
        var host = ((VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!).DrawingObjects[0];
        var originalId = host.Scene.LayerIds[0];
        host.Timeline.SetTrackDuration(host.Timeline.Tracks[0].Id, 20);
        RequireMethod(typeof(MainForm), "SetFrame", [typeof(int), typeof(bool), typeof(bool), typeof(bool)])
            .Invoke(form, [7, true, true, false]);
        var paste = RequireMethod(typeof(MainForm), "PasteClipboardResource", [typeof(IDataObject), typeof(bool)]);
        paste.Invoke(form, [new DataObject("Flash 11 Picture", stream), false]);
        AssertTimeline(host.Scene.LayerCount == 3 && host.Scene.LayerIds[2] == originalId
            && host.Scene.LayerNames[0] == "Ink" && host.Scene.LayerNames[1] == "Actor"
            && host.Instances.Single().SceneLayerId == host.Scene.LayerIds[1]
            && host.Scene.ObjectCount > 0 && !host.Scene.IsObjectActive(0, 6)
            && host.Scene.IsObjectActive(0, 7) && host.Scene.IsObjectActive(0, 8)
            && !host.Scene.IsObjectActive(0, 9) && host.Timeline.Tracks[1].Duration == 10,
            "Animate frame paste lost the blank lead-in, held exposure, layer order, or nested placement.");
        AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null) is true
            && host.Scene.LayerCount == 1 && host.Instances.Count == 0
            && RequireMethod(typeof(MainForm), "RedoLastEdit").Invoke(form, null) is true
            && host.Instances.Single().SceneLayerId == host.Scene.LayerIds[1],
            "Animate timeline history did not restore the pasted instance on its own row.");
    }

    private static string FlashAnimationFixture() => $"""
        <DOMDocument xmlns="{FlashFixtureNamespace}" width="160" height="120" frameRate="23.976">
          <symbols><Include href="Leaf.xml"/></symbols>
          <timelines><DOMTimeline name="Animation"><layers>
            <DOMLayer name="Animated"><frames>
              <DOMFrame index="0" duration="2"><elements><DOMSymbolInstance libraryItemName="Leaf" symbolType="graphic" loop="single frame"><matrix><Matrix tx="20" ty="30"/></matrix></DOMSymbolInstance></elements></DOMFrame>
              <DOMFrame index="2" duration="1"><elements/></DOMFrame>
              <DOMFrame index="3" duration="1"><elements><DOMSymbolInstance libraryItemName="Leaf" symbolType="graphic" loop="single frame"><matrix><Matrix a="0" b="2" c="-3" d="0" tx="60" ty="80"/></matrix></DOMSymbolInstance></elements></DOMFrame>
            </frames></DOMLayer>
            <DOMLayer name="Hidden" visible="false"><frames><DOMFrame index="0" duration="4"><elements>{FlashSquareFixture("#0000FF")}</elements></DOMFrame></frames></DOMLayer>
          </layers></DOMTimeline></timelines>
        </DOMDocument>
        """;

    private static void AssertFlashFilterBitmaps(string root)
    {
        var file = Path.Combine(root, "FilterBitmaps.fla");
        var leaf = FlashSymbolFixture().Replace("</frames>",
            $"<DOMFrame index='1'><elements>{FlashSquareFixture("#0000FF")}</elements></DOMFrame></frames>",
            StringComparison.Ordinal);
        var holder = $"""
            <DOMSymbolItem xmlns="{FlashFixtureNamespace}" name="Holder" symbolType="graphic">
              <timeline><DOMTimeline name="Holder"><layers><DOMLayer name="Art"><frames>
                <DOMFrame index="0" duration="3"><elements>
                  <DOMSymbolInstance libraryItemName="Leaf" name="original"/>
                  <DOMSymbolInstance libraryItemName="Leaf" name="first"><matrix><Matrix tx="15"/></matrix>
                    <filters><BlurFilter blurX="4" blurY="4"/><GlowFilter color="#00FF00"/></filters></DOMSymbolInstance>
                  <DOMSymbolInstance libraryItemName="Leaf" name="second"><matrix><Matrix tx="45"/></matrix>
                    <filters><BlurFilter blurX="4" blurY="4"/><GlowFilter color="#00FF00"/></filters></DOMSymbolInstance>
                </elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timeline>
            </DOMSymbolItem>
            """;
        var document = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" backgroundColor="#FFFFFF">
              <symbols><Include href="Holder.xml"/><Include href="Leaf.xml"/></symbols>
              <timelines><DOMTimeline name="Scene"><layers><DOMLayer name="Art"><frames>
                <DOMFrame index="0" duration="3"><elements><DOMSymbolInstance libraryItemName="Holder"/></elements></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        WriteFlashZipFixture(file, ("DOMDocument.xml", document), ("LIBRARY/Holder.xml", holder), ("LIBRARY/Leaf.xml", leaf));
        var imported = FlashDocumentImporter.LoadDirect(file, false);
        Check(imported.Project);
        var path = Path.Combine(root, "FilterBitmaps.v2d");
        ProjectPackageStore.SavePackage(imported.Project, path);
        Check(ProjectPackageStore.OpenPackage(path).Project);

        static void Check(VectorProject project)
        {
            var parent = project.DrawingObjects.Single(symbol => symbol.Name == "Holder");
            var source = project.DrawingObjects.Single(symbol => symbol.Name == "Leaf");
            var first = parent.Instances.Single(item => item.Name == "first");
            var second = parent.Instances.Single(item => item.Name == "second");
            AssertTimeline(parent.Instances.Single(item => item.Name == "original").DrawingObjectId == source.Id
                && source.Scene.ShapeKind[0] != ShapeKind.Bitmap && first.DrawingObjectId != source.Id
                && second.DrawingObjectId == first.DrawingObjectId && second.X - first.X == VectorUnits.FromPixels(30)
                && project.ImageAssets.Count == 2, "Filtered placements changed their shared source, position or PNG reuse.");
            var baked = project.DrawingObjects.Single(symbol => symbol.Id == first.DrawingObjectId);
            for (var frame = 0; frame < 3; frame++)
            {
                var state = first.EvaluateState(frame);
                var cel = baked.Scene.GetCelObjectIndices(0, state.HoldFrame).Single();
                AssertTimeline(!state.Filters.HasEnabled && state.HoldFrame == frame % 2
                    && baked.Scene.TryGetBitmapObjectData(cel, out _), "A filtered frame froze or retained a live effect.");
                baked.Scene.TryGetBitmapObjectData(cel, out var data);
                using var png = new Bitmap(project.FindImageAsset(data.ImageAssetId)!.SourcePath);
                var middle = png.GetPixel(png.Width / 2, png.Height / 2);
                var edge = png.GetPixel(png.Width / 2 - 6, png.Height / 2);
                AssertTimeline(png.GetPixel(0, 0).A == 0 && middle.A > 0
                    && (frame == 1 ? middle.B > middle.R : middle.R > middle.B)
                    && edge.A is > 0 and < 255 && edge.G > 0, "The PNG lost transparency, glow or animated artwork.");
            }
        }
    }

    private static string FlashSymbolFixture() => $"""
        <DOMSymbolItem xmlns="{FlashFixtureNamespace}" name="Leaf" symbolType="graphic">
          <timeline><DOMTimeline name="Leaf"><layers><DOMLayer name="Fill"><frames>
            <DOMFrame index="0"><elements>{FlashSquareFixture("#FF0000")}</elements></DOMFrame>
          </frames></DOMLayer></layers></DOMTimeline></timeline>
        </DOMSymbolItem>
        """;

    private static string FlashSquareFixture(string color) => $"""
        <DOMShape><fills><FillStyle index="1"><SolidColor color="{color}"/></FillStyle></fills>
          <edges><Edge fillStyle1="1" edges="!0 0|200 0|200 200|0 200|0 0"/></edges></DOMShape>
        """;

    private static byte[] FlashOleFixture()
    {
        var bytes = new byte[512];
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(bytes, 0);
        return bytes;
    }

    private static void WriteFlashZipFixture(string path, params (string Name, string Content)[] entries)
    {
        using var stream = File.Create(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var entry in entries)
        {
            using var writer = new StreamWriter(archive.CreateEntry(entry.Name, entry.Name == "mimetype" ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
            writer.Write(entry.Content);
        }
    }
}
