namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    private static void RunFlashNativeLibraryRegression()
    {
        var root = CreateTemporaryDirectory("flash-native-library");
        try
        {
            var holder = $"""
                <DOMSymbolItem xmlns="{FlashFixtureNamespace}" name="Holder" symbolType="graphic">
                  <timeline><DOMTimeline name="Holder"><layers>
                    <DOMLayer name="Mixed"><frames><DOMFrame index="0" duration="2"><elements>
                      {FlashSquareFixture("#00FF00")}
                      <DOMSymbolInstance libraryItemName="Leaf" symbolType="graphic" loop="single frame"/>
                      {FlashSquareFixture("#0000FF")}
                    </elements></DOMFrame></frames></DOMLayer>
                  </layers></DOMTimeline></timeline>
                </DOMSymbolItem>
                """;
            var document = FlashAnimationFixture().Replace("<Include href=\"Leaf.xml\"/>",
                "<Include href=\"Leaf.xml\"/><Include href=\"Holder.xml\"/>");
            var file = Path.Combine(root, "Native.fla");
            WriteFlashZipFixture(file, ("DOMDocument.xml", document),
                ("LIBRARY/Leaf.xml", FlashSymbolFixture()), ("LIBRARY/Holder.xml", holder));
            var imported = FlashDocumentImporter.Load(file);
            Check(imported.Project);
            var manifest = ProjectVaultStore.Save(imported.Project, Path.Combine(root, "Saved", "Native.v2dProject"));
            Check(ProjectVaultStore.Load(manifest));
            Console.WriteLine("flash_native_library_count_layers_editability_roundtrip=passed");
            RunFlashSharedExposureRegression(root);
            RunFlashAnimatedMaskRowsRegression(root);
            RunFlashMaskPrecisionRegression();
            var maskedDocument = $"""
                <DOMDocument xmlns="{FlashFixtureNamespace}"><symbols><Include href="Leaf.xml"/></symbols>
                  <timelines><DOMTimeline name="Masked"><layers>
                    <DOMLayer name="Mask" layerType="mask"><frames><DOMFrame><elements>
                      <DOMSymbolInstance libraryItemName="Leaf" symbolType="graphic" loop="single frame"/>
                    </elements></DOMFrame></frames></DOMLayer>
                    <DOMLayer name="Blue" parentLayerIndex="0"><frames><DOMFrame><elements>{FlashSquareFixture("#0000FF")}</elements></DOMFrame></frames></DOMLayer>
                    <DOMLayer name="Green" parentLayerIndex="0"><frames><DOMFrame><elements>{FlashSquareFixture("#00FF00")}</elements></DOMFrame></frames></DOMLayer>
                  </layers></DOMTimeline></timelines>
                </DOMDocument>
                """;
            var maskedPath = Path.Combine(root, "Masked.fla");
            WriteFlashZipFixture(maskedPath, ("DOMDocument.xml", maskedDocument), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
            var masked = FlashDocumentImporter.Load(maskedPath).Project;
            CheckMasks(masked);
            CheckMasks(ProjectVaultStore.Load(ProjectVaultStore.Save(masked, Path.Combine(root, "MaskSaved", "Masked.v2dProject"))));
            Console.WriteLine("flash_native_scene_masks_no_helper_symbols_roundtrip=passed");

            void CheckMasks(VectorProject project)
            {
                var scene = project.Scenes[0];
                var contents = scene.Layers.Where(layer => layer.Kind == SceneLayerKind.Content).ToArray();
                AssertTimeline(project.DrawingObjects.Count == 1 && contents.Length == 2
                    && contents.All(layer => layer.MaskLayerId.Length > 0)
                    && contents.Select(layer => layer.MaskLayerId).Distinct().Count() == 2
                    && contents.All(layer => scene.IsMaskLayerActive(layer.MaskLayerId, 0))
                    && scene.Layers.Where(layer => layer.Kind == SceneLayerKind.Mask)
                        .All(layer => layer.MaskScene is { ObjectCount: > 0 })
                    && scene.Instances.Count == 0,
                    "Scene masks lost native geometry/shared consumers or created helper symbols.");
            }

            void Check(VectorProject project)
            {
                AssertFlashAnimationProject(project, requireEditableGeometry: true);
                AssertTimeline(project.DrawingObjects.Count == 2
                    && project.DrawingObjects.Select(item => item.Name).Order().SequenceEqual(new[] { "Holder", "Leaf" })
                    && project.DrawingObjects.All(item => Enumerable.Range(0, item.Scene.ObjectCount)
                        .All(index => item.Scene.ShapeKind[index] != ShapeKind.ImportedSvg)),
                    "FLA import created extra helper assets or retained opaque SVG leaves.");
                var nested = project.DrawingObjects.Single(item => item.Name == "Holder");
                AssertTimeline(nested.Scene.ObjectCount == 2 && nested.Instances.Count == 1
                    && nested.Scene.LayerNames.Contains("Mixed")
                    && nested.Instances[0].DrawingObjectId == project.DrawingObjects.Single(item => item.Name == "Leaf").Id,
                    "Native import lost editable drawing, source layers or the reusable nested reference.");
                var composed = new VectorScene();
                SceneCompositionBuilder.BuildDrawingObjectPreview(composed, nested, project.DrawingObjects,
                    PointF.Empty, 0, opacity: 1);
                AssertTimeline(composed.ObjectCount == 3, "Mixed native drawing and nested symbol lost content.");
                AssertFlashFramePixel(composed, Color.Blue);
                AssertTimeline(project.Scenes[0].DrawingScene.ObjectCount == 1,
                    "Scene drawing remained in an auxiliary library symbol.");
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void RunFlashMaskPrecisionRegression()
    {
        var project = VectorProject.CreateEmpty();
        var symbol = project.DrawingObjects[0];
        var source = symbol.Scene;
        var mask = source.AddMaskLayer("Compound mask");
        var content = source.GetMaskContentLayerIndex(mask);
        static PathBezierNode Node(float x, float y) => new(new(x, y), new(x, y), new(x, y));
        AssertTimeline(source.AppendPathBezierObjectContours(mask,
            [[Node(-40, -40), Node(40, -40), Node(40, 40), Node(-40, 40)],
             [Node(0, 0), Node(0, 1), Node(1, 1), Node(1, 0)]], 0, Color.White, Color.Transparent, 8) >= 0
            && source.AddFreehandBezierStroke(content, [Node(0, 0), Node(1, 0)], 12, Color.Blue, 3) >= 0,
            "Could not create small source contours.");
        source.LayerLocked[mask] = true;
        source.CompleteDeferredBuild();
        var scene = project.Scenes[0];
        AssertTimeline(project.TryAddSceneInstance(scene.Id, symbol.Id, PointF.Empty, 0, out var placement),
            "Could not prepare a transformed mask.");
        var initial = placement!.EvaluateState(0);
        foreach (var scale in new[] { 1f, .25f, 1f })
        {
            placement.SetStateAtFrame(0, initial with { ScaleX = scale, ScaleY = scale, RotationZ = .65f });
            var composed = new VectorScene();
            var result = SceneCompositionBuilder.Build(composed, scene, project.DrawingObjects, 0, project.PlaybackFps);
            AssertTimeline(composed.ObjectCount == 2 && result.LayerMasks.ClipsByLayer.Count == 1
                && composed.TryGetPathBezierWorldContours(0, out var paths) && paths.Length == 2
                && paths[1].Select(node => node.Anchor).Distinct().Count() == 4
                && composed.TryGetFreehandBezierWorldNodes(1, out var stroke)
                && stroke[0].Anchor != stroke[^1].Anchor,
                "A transformed mask hole or its short content stroke collapsed on the vector grid.");
        }
    }

    private static void RunFlashAnimatedMaskRowsRegression(string root)
    {
        var matte = $"""
            <DOMSymbolItem xmlns="{FlashFixtureNamespace}" name="Matte" symbolType="graphic">
              <timeline><DOMTimeline name="Matte"><layers><DOMLayer name="Fill"><frames>
                <DOMFrame index="0"><elements/></DOMFrame>
                <DOMFrame index="1" duration="2"><elements>{FlashSquareFixture("#FF0000")}</elements></DOMFrame>
                <DOMFrame index="3"><elements/></DOMFrame>
              </frames></DOMLayer></layers></DOMTimeline></timeline>
            </DOMSymbolItem>
            """;
        var document = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" width="80" height="80">
              <symbols><Include href="Leaf.xml"/><Include href="Matte.xml"/></symbols>
              <timelines><DOMTimeline name="Stage"><layers>
                <DOMLayer name="Mask" layerType="mask" color="#FF800A"><frames>
                  <DOMFrame index="0" duration="4"><elements><DOMSymbolInstance libraryItemName="Matte" symbolType="graphic"/></elements></DOMFrame>
                </frames></DOMLayer>
                <DOMLayer name="Mixed" parentLayerIndex="0" locked="true" outline="true"><frames>
                  <DOMFrame index="0" duration="4"><elements><DOMSymbolInstance libraryItemName="Leaf"/>{FlashSquareFixture("#0000FF")}</elements></DOMFrame>
                </frames></DOMLayer>
                <DOMLayer name="Back" parentLayerIndex="0"><frames>
                  <DOMFrame index="0" duration="4"><elements>{FlashSquareFixture("#00FF00")}</elements></DOMFrame>
                </frames></DOMLayer>
              </layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        var path = Path.Combine(root, "AnimatedMatte.fla");
        WriteFlashZipFixture(path, ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", FlashSymbolFixture()),
            ("LIBRARY/Matte.xml", matte));
        var project = FlashDocumentImporter.LoadDirect(path, animationOnly: true).Project;
        Check(project);
        Check(ProjectVaultStore.Load(ProjectVaultStore.Save(project, Path.Combine(root, "MatteSaved", "Matte.v2dProject"))));
        Console.WriteLine("flash_animated_shared_mask_exposures_order_timeline_roundtrip=ok");

        static void Check(VectorProject project)
        {
            var scene = project.Scenes.Single();
            AssertTimeline(scene.Layers.Select(row => row.Name).SequenceEqual(new[] { "Mask", "Mixed", "Mask", "Mixed / 2", "Mask", "Back" }),
                "Mask splitting changed the stacking order of sibling content.");
            using var strip = new TimelineStrip(scene);
            var depth = RequireMethod(typeof(TimelineStrip), "GetTrackDisplayDepth", [typeof(int)]);
            var group = RequireMethod(typeof(TimelineStrip), "IsTrackMaskGroup", [typeof(int)]);
            for (var i = 0; i < 6; i += 2)
            {
                var mask = scene.Layers[i];
                var content = scene.Layers[i + 1];
                var track = scene.Timeline.FindTrackByTargetId(mask.Id)!;
                AssertTimeline(content.MaskLayerId == mask.Id && scene.DrawingScene.LayerLocked[i]
                    && mask.ColorArgb == Color.FromArgb(255, 128, 10).ToArgb()
                    && scene.DrawingScene.LayerLocked[i + 1] == (i < 4) && content.Outline == (i < 4)
                    && track.Keyframes.Select(key => key.Frame).SequenceEqual(new[] { 0, 1, 3 })
                    && Enumerable.Range(0, 4).All(frame => scene.IsMaskLayerActive(mask.Id, frame) == (frame is 1 or 2))
                    && (bool)group.Invoke(strip, [i])! && (int)depth.Invoke(strip, [i + 1])! == 1,
                    "Imported animated mask lost its exposures, layer state or timeline hierarchy.");
            }
        }
    }

    private static void RunFlashSharedExposureRegression(string root)
    {
        const string symbol = "<DOMSymbolInstance libraryItemName='Leaf' name='Back'/>";
        var drawing = FlashSquareFixture("#0000FF");
        var document = $"""
            <DOMDocument xmlns="{FlashFixtureNamespace}" width="80" height="80">
              <symbols><Include href="Leaf.xml"/></symbols>
              <timelines><DOMTimeline name="Stage"><layers>
                <DOMLayer name="Head"><frames>
                  <DOMFrame index="0"><elements>{symbol}</elements></DOMFrame>
                  <DOMFrame index="1" duration="2"><elements><DOMGroup><members>
                    {symbol}<DOMSymbolInstance libraryItemName="Leaf" name="Front">
                      <color><Color brightness="0.5"/></color>
                    </DOMSymbolInstance>
                  </members></DOMGroup></elements></DOMFrame>
                  <DOMFrame index="3"><elements/></DOMFrame>
                  <DOMFrame index="4" duration="2"><elements>{drawing}{symbol}</elements></DOMFrame>
                </frames></DOMLayer>
                <DOMLayer name="Overlap" visible="false"><frames>
                  <DOMFrame index="0"><elements>{symbol}{drawing}</elements></DOMFrame>
                  <DOMFrame index="1"><elements>{symbol}{drawing}</elements></DOMFrame>
                  <DOMFrame index="2" duration="4"><elements/></DOMFrame>
                </frames></DOMLayer>
              </layers></DOMTimeline></timelines>
            </DOMDocument>
            """;
        var path = Path.Combine(root, "SharedExposure.fla");
        WriteFlashZipFixture(path, ("DOMDocument.xml", document), ("LIBRARY/Leaf.xml", FlashSymbolFixture()));
        var project = FlashDocumentImporter.LoadDirect(path, animationOnly: true).Project;
        Check(project);
        Check(ProjectVaultStore.Load(ProjectVaultStore.Save(project,
            Path.Combine(root, "SharedExposureSaved", "SharedExposure.v2dProject"))));
        Console.WriteLine("flash_shared_exposure_order_blank_held_roundtrip=ok");

        static void Check(VectorProject project)
        {
            var scene = project.Scenes.Single();
            AssertTimeline(scene.Layers.Count == 3 && scene.Layers[0].Name == "Head"
                && scene.Layers.Skip(1).All(layer => !layer.Visible),
                "Flash placements multiplied the host layer or failed to reuse the two overlapping rows.");
            var head = scene.Layers[0];
            var track = scene.Timeline.FindTrackByTargetId(head.Id)!;
            AssertTimeline(track.Keyframes.Select(key => key.Frame).SequenceEqual(new[] { 0, 1, 3, 4 })
                && !track.EvaluateExposure(3).HasContent && track.EvaluateExposure(5).SourceKeyframeFrame == 4,
                "Mixed Flash artwork changed the source key, blank or held exposures.");
            var instances = scene.InstancesInLayer(head.Id);
            var pair = instances.Where(instance => instance.EvaluateState(2).Visible).ToArray();
            AssertTimeline(pair.Select(instance => instance.Name).SequenceEqual(new[] { "Front", "Back" })
                && pair[0].EvaluateState(2).Filters.ColorTransform.Enabled && !pair[1].EvaluateState(2).Filters.HasEnabled
                && instances.All(instance => !instance.EvaluateState(3).Visible),
                "Same-frame symbol order, per-instance appearance or visibility was lost.");
            var composed = new VectorScene();
            SceneCompositionBuilder.Build(composed, scene, project.DrawingObjects, 5, project.PlaybackFps);
            AssertTimeline(composed.ObjectCount == 2, "The held drawing and symbol must both be visible.");
            AssertFlashFramePixel(composed, Color.Red);
        }
    }
}
