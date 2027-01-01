using System.IO.Compression;
using Vector2D.ExtensionContracts;

namespace VectorAnimationEngine;

internal static partial class Benchmark
{
    /// <summary>
    /// Covers the re-importable <c>.V2DSymbol</c> package: nested symbol closure with
    /// timeline state, library folder path, tag names and tag colours, plus the
    /// identity rules that keep repeated imports independent.
    /// </summary>
    private static void RunSymbolPackageRegression()
    {
        RunLocalPluginRegression();
        RunCharacterStudioRegression();
        RunSymbolPackageImageRegression();
        var project = VectorProject.CreateEmpty();
        var root = project.DrawingObjects[0];
        root.Name = "Package Root";

        // Root geometry: two layers so layer metadata must travel with the file.
        root.Scene.CreateEmpty(2, 12);
        root.Scene.AddObject(0, new PointF(-60, 0), new SizeF(90, 60), 0, 8, Color.Coral, 0, ShapeKind.Rectangle);
        root.Scene.AddObject(1, new PointF(70, 20), new SizeF(50, 40), 0, 6, Color.Teal, 0, ShapeKind.Ellipse);

        var child = project.AddDrawingObject("Package Child");
        child.Scene.CreateEmpty(1, 12);
        child.Scene.AddObject(0, PointF.Empty, new SizeF(64, 48), 0, 6, Color.Gold, 0, ShapeKind.Rectangle);

        // The child animates, so the timeline must survive the round trip.
        child.Scene.Timeline.InsertKeyframe(child.Scene.LayerIds[0], 0);
        var childFrame = Math.Min(6, child.Scene.FrameCount - 1);
        child.Scene.Timeline.InsertKeyframe(child.Scene.LayerIds[0], childFrame);

        // Nested instance relationship: root contains child.
        if (!project.TryAddDrawingObjectInstance(root.Id, child.Id, new PointF(40, 24), out var rootToChild)
            || rootToChild is null)
        {
            throw new InvalidOperationException("Symbol package regression could not nest its child symbol.");
        }

        rootToChild.RotationZ = 32;
        rootToChild.ScaleX = 1.5f;
        rootToChild.Alpha = 0.75f;
        rootToChild.Name = "Nested Child Instance";

        // Library metadata: a two-level folder chain plus a coloured tag.
        if (!project.TryAddAssetFolder("Characters", "", out var characters)
            || characters is null
            || !project.TryAddAssetFolder("Heroes", characters.Id, out var heroes)
            || heroes is null
            || !project.TryMoveDrawingObjectToAssetFolder(root.Id, heroes.Id)
            || !project.TryMoveDrawingObjectToAssetFolder(child.Id, characters.Id))
        {
            throw new InvalidOperationException("Symbol package regression could not create its library folders.");
        }

        var tagColor = Color.FromArgb(255, 233, 90, 120).ToArgb();
        var tagId = Guid.NewGuid().ToString("N");
        if (!project.TryApplyAssetTagEdit(
                root.Id,
                [new ProjectAssetTagData(tagId, "Hero", tagColor)],
                [tagId]))
        {
            throw new InvalidOperationException("Symbol package regression could not create its asset tag.");
        }

        var temporaryRoot = CreateTemporaryDirectory("symbol-package");
        try
        {
            var packagePath = Path.Combine(
                temporaryRoot,
                "Package Root" + DrawingObjectSymbolPackage.FileExtension);
            DrawingObjectSymbolPackageService.Export(project, root.Id, packagePath);
            AssertTimeline(File.Exists(packagePath), "Symbol package export did not create a file.");
            RunSymbolPackageDropRegression(packagePath);

            var package = DrawingObjectSymbolPackage.Read(packagePath);
            AssertTimeline(
                package.Symbols.Length == 2 && package.RootSymbolId == root.Id,
                "Symbol package did not capture the complete nested symbol closure.");
            AssertTimeline(
                package.Symbols.Select(item => item.Name).OrderBy(name => name, StringComparer.Ordinal)
                    .SequenceEqual(["Package Child", "Package Root"]),
                "Symbol package did not preserve symbol names.");
            AssertTimeline(
                package.Folders.Select(folder => folder.Path).OrderBy(path => path, StringComparer.Ordinal)
                    .SequenceEqual(["Characters", "Characters/Heroes"]),
                "Symbol package did not preserve the library folder path chain.");
            AssertTimeline(
                package.Tags.Length == 1
                && package.Tags[0].Name == "Hero"
                && package.Tags[0].ColorArgb == tagColor,
                "Symbol package did not preserve the tag name and colour.");

            var packagedRoot = package.Symbols.Single(item => item.Id == root.Id);
            var packagedChild = package.Symbols.Single(item => item.Id == child.Id);
            AssertTimeline(
                packagedRoot.TagNames.SequenceEqual(["Hero"])
                && packagedRoot.FolderPath == "Characters/Heroes"
                && packagedChild.FolderPath == "Characters",
                "Symbol package did not preserve per-symbol tag assignment or folder path.");
            AssertTimeline(
                packagedRoot.Instances.Length == 1
                && packagedRoot.Instances[0].DrawingObjectId == child.Id
                && Math.Abs(packagedRoot.Instances[0].RotationZ - 32) < 0.001f
                && packagedRoot.Instances[0].Name == "Nested Child Instance",
                "Symbol package did not preserve the nested instance transform and reference.");

            // Import into a fresh project that has never seen these symbols.
            var target = VectorProject.CreateEmpty();
            var imported = DrawingObjectSymbolPackageService.Import(target, package);
            AssertTimeline(
                target.DrawingObjects.Count == 3,
                "Symbol package import did not create the complete symbol closure.");

            // Imported symbols must receive fresh identifiers and be independent.
            AssertTimeline(
                !string.Equals(imported.Id, root.Id, StringComparison.Ordinal)
                && target.DrawingObjects.All(item => item.Id != root.Id && item.Id != child.Id),
                "Symbol package import reused packaged identifiers.");

            AssertTimeline(
                imported.Name == "Package Root" && imported.Instances.Count == 1,
                "Symbol package import did not restore the root symbol and its nested instance.");

            var importedChild = target.DrawingObjects.Single(item =>
                string.Equals(item.Id, imported.Instances[0].DrawingObjectId, StringComparison.Ordinal));
            AssertTimeline(
                importedChild.Name == "Package Child" && importedChild.Scene.ObjectCount == 1,
                "Symbol package import did not restore the nested child geometry.");
            AssertTimeline(
                Math.Abs(imported.Instances[0].RotationZ - 32) < 0.001f
                && Math.Abs(imported.Instances[0].ScaleX - 1.5f) < 0.001f
                && Math.Abs(imported.Instances[0].Alpha - 0.75f) < 0.001f,
                "Symbol package import did not restore the nested instance transform.");

            // Layer structure and cel ownership must match the source symbol. The live
            // scene keeps over-allocated backing arrays, so compare against its snapshot.
            var sourceSnapshot = root.Scene.CreateSnapshot();
            AssertTimeline(
                imported.Scene.LayerCount == root.Scene.LayerCount
                && imported.Scene.ObjectCount == root.Scene.ObjectCount
                && imported.Scene.CreateSnapshot().ObjectLayer.SequenceEqual(sourceSnapshot.ObjectLayer)
                && imported.Scene.CreateSnapshot().ObjectKeyframeFrame.SequenceEqual(sourceSnapshot.ObjectKeyframeFrame),
                "Symbol package import did not restore layer and cel ownership.");

            // The child's animation timeline must survive.
            AssertTimeline(
                importedChild.Scene.FrameCount == child.Scene.FrameCount
                && importedChild.Scene.Timeline.Tracks.Count > 0,
                "Symbol package import did not restore the nested symbol timeline.");

            // Library metadata merges by meaning: the folder chain is rebuilt and the
            // tag is matched by name rather than duplicated.
            var importedFolder = target.AssetFolders.SingleOrDefault(folder => folder.Name == "Heroes");
            AssertTimeline(
                importedFolder is not null
                && target.AssetFolders.Any(folder => string.Equals(folder.Id, importedFolder.ParentFolderId, StringComparison.Ordinal)),
                "Symbol package import did not rebuild the library folder path chain.");
            AssertTimeline(
                imported.AssetFolderId == importedFolder!.Id,
                "Symbol package import did not place the root symbol in its library folder.");
            AssertTimeline(
                target.AssetTags.Count == 1
                && target.AssetTags[0].Name == "Hero"
                && target.AssetTags[0].ColorArgb == tagColor
                && imported.AssetTagIds.SequenceEqual([target.AssetTags[0].Id]),
                "Symbol package import did not merge the asset tag by name and colour.");

            // Importing again must produce a second, independent copy that reuses the
            // existing folder and tag instead of multiplying library entries.
            var second = DrawingObjectSymbolPackageService.Import(target, package);
            AssertTimeline(
                !string.Equals(second.Id, imported.Id, StringComparison.Ordinal)
                && target.DrawingObjects.Count == 5,
                "Importing the same package twice did not produce an independent copy.");
            AssertTimeline(
                second.Name == "Package Root 2",
                "Importing a duplicate symbol name did not disambiguate the new symbol name.");
            AssertTimeline(
                target.AssetFolders.Count == 2 && target.AssetTags.Count == 1,
                "Repeated symbol package import duplicated library folders or tags.");

            // Validation must reject tampered packages before any project mutation.
            var mismatched = CopyPackage(package, symbols:
            [
                CopySymbol(package.Symbols[0], geometry: CopyGeometry(package.Symbols[0].Geometry, objectLayer: [99])),
                package.Symbols[1]
            ]);
            ExpectInvalidData(
                () => DrawingObjectSymbolPackageService.Import(VectorProject.CreateEmpty(), mismatched),
                "Symbol package import accepted mismatched geometry and timeline metadata.");

            var dangling = CopyPackage(package, symbols:
            [
                CopySymbol(
                    package.Symbols.Single(item => item.Id == root.Id),
                    instances:
                    [
                        CopyInstance(
                            packagedRoot.Instances[0],
                            drawingObjectId: "missing-symbol")
                    ]),
                package.Symbols[1]
            ]);
            ExpectInvalidData(
                () => DrawingObjectSymbolPackage.Read(
                    WriteTempPackage(temporaryRoot, "dangling", dangling)),
                "Symbol package read accepted a dangling nested symbol reference.");

            // A self-referential package would recurse forever during composition.
            var selfReferential = CopyPackage(package, symbols:
            [
                CopySymbol(
                    package.Symbols.Single(item => item.Id == root.Id),
                    instances:
                    [
                        CopyInstance(packagedRoot.Instances[0], drawingObjectId: packagedRoot.Id)
                    ]),
                package.Symbols[1]
            ]);
            ExpectInvalidData(
                () => DrawingObjectSymbolPackage.Read(
                    WriteTempPackage(temporaryRoot, "self", selfReferential)),
                "Symbol package read accepted a self-referential symbol relationship.");
        }
        finally
        {
            DeleteTemporaryDirectory(temporaryRoot);
        }
    }

    private static void RunCharacterStudioRegression()
    {
        var source = VectorProject.CreateEmpty();
        DrawingObjectDefinition Add(string name, int frames = 1)
        {
            var symbol = source.AddDrawingObject(name);
            symbol.Scene.CreateEmpty(1, frames);
            symbol.Scene.AddObject(0, PointF.Empty, new SizeF(20, 32), 0, 0, Color.Teal, 0, ShapeKind.Rectangle);
            return symbol;
        }

        var left = Add("Actor_Head_Left45");
        var front = Add("Actor_Head_Front");
        var torso = Add("Actor_Torso_Front");
        var turned = Add("Actor_Torso_Left45");
        var boot = Add("Actor_Boot_08");
        var otherBoot = Add("Actor_Boot_01");
        var gesture = Add("Actor_Gesture", 3);
        var profile = CharacterCatalog.Recognize(source,
            [left.Id, front.Id, torso.Id, turned.Id, left.Id, boot.Id, otherBoot.Id, gesture.Id]).Single();
        var boots = profile.Parts.Single(part => part.Name == "Boot").Frames;
        AssertTimeline(profile.Name == "Actor" && profile.Parts.Length == 4 &&
            boots.Select(frame => frame.SymbolId).SequenceEqual([otherBoot.Id, boot.Id]) &&
            boots.All(frame => frame.Angle is null), "Ordinal parts were treated as angles or sorted incorrectly.");
        var count = source.DrawingObjects.Count;
        var draft = CharacterRigBuilder.CreateDraft(source, profile, -1);
        AssertTimeline(source.DrawingObjects.Count == count && draft.FrameCount == 2,
            "Character preview changed the source project or duplicated an angle.");
        var rig = CharacterRigBuilder.Build(source, profile, -1);
        var package = DrawingObjectSymbolPackageService.CreatePackage(source, rig.Id);
        var target = VectorProject.CreateEmpty();
        var imported = DrawingObjectSymbolPackageService.Import(target, DrawingObjectSymbolPackage.Decode(package.Encode()));
        for (var index = 0; index < 2; index++)
        {
            var visible = imported.Instances.Where(item => item.EvaluateState(index).Visible)
                .Select(item => target.DrawingObjects.Single(symbol => symbol.Id == item.DrawingObjectId).Name).ToHashSet();
            AssertTimeline(visible.SetEquals(index == 0 ? new[] { front.Name, torso.Name } : new[] { left.Name, turned.Name }),
                "The character package lost direction matching or exposed another pose.");
        }
        var hand = CharacterRigBuilder.CreateDraft(source, profile, Array.FindIndex(profile.Parts, p => p.Name == "Gesture"));
        AssertTimeline(hand.FrameCount == 3 && hand.Instances.Single().EvaluateState(2) is
            { PlaybackMode: DrawingObjectPlaybackMode.HoldFrame, HoldFrame: 2 },
            "The original multi-frame symbol was not held on the selected frame.");

        var face = Add("Head");
        var glasses = Add("Glasses", 2);
        var state = new DrawingObjectInstanceDefinition().EvaluateState(0);
        var intake = new CharacterIntake(source, []);
        var originalCount = source.DrawingObjects.Count;
        intake.AddStage([.. new[] { 200, 0, 100 }.SelectMany(x => new CharacterLayer[]
        {
            new(glasses.Id, glasses.Name, 1, state with { X = x + 3, Y = -4, ScaleX = .75f },
                new RectangleF(x - 5, -8, 16, 8), 0),
            new(face.Id, face.Name, 0, state with { X = x }, new RectangleF(x - 10, -16, 20, 32), 1)
        })], null);
        AssertTimeline(intake.Rows.Select(p => p.Angle).SequenceEqual(new int?[] { -90, 0, 90 })
            && intake.Rows.Select(p => p.Layers[1].Center).SequenceEqual(new float[] { 0, 100, 200 }),
            "Repeated stage symbols lost their positions, layers or directional order.");
        intake.Split(1);
        intake.Stack([1, 2]);
        intake.Rows[1].Angle = 0;
        var confirmed = intake.Confirm().Single();
        var stack = confirmed.Parts.Single().Frames[1].Stack!.Symbol;
        AssertTimeline(source.DrawingObjects.Count == originalCount && stack.Instances.Count == 2 &&
            stack.Instances[0].DrawingObjectId == glasses.Id && stack.Instances[0].EvaluateState(0) is
            { X: 3, Y: -4, ScaleX: .75f, HoldFrame: 1, PlaybackMode: DrawingObjectPlaybackMode.HoldFrame },
            "Review changed the project or displaced a held overlay.");
        var stackedPackage = DrawingObjectSymbolPackageService.CaptureRoots(source, [stack]);
        var copied = DrawingObjectSymbolPackageService.Import(target, DrawingObjectSymbolPackage.Decode(stackedPackage.Encode()));
        AssertTimeline(copied.Scene.LayerCount == 2 && copied.Instances[0].DrawingObjectId != glasses.Id &&
            copied.Instances[0].EvaluateState(0).HoldFrame == 1 && copied.Instances[1].Name == face.Name,
            "Layer order or references changed during character stack package import.");
    }

    private static void RunLocalPluginRegression()
    {
        var root = CreateTemporaryDirectory("local-plugins");
        try
        {
            var store = new PluginStore(Path.Combine(root, "store"));
            var command = new PluginCommand
            {
                Id = "rename", Title = "Rename", Action = "renameLayers",
                Template = "{text}{index} {name}", Input = "Prefix"
            };
            var tools = new PluginManifest
            {
                ApiVersion = 1, Id = "sample.tools", Version = "1.0.0", Name = "Tools", Commands = [command]
            };
            var resources = tools with { Id = "sample.art", Commands = [], Images = ["star.png"], Colors = ["#EE9977"] };
            string Package(PluginManifest manifest, string? extra = null, bool broken = false)
            {
                var path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".zip");
                using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
                using (var json = zip.CreateEntry("plugin.json").Open()) json.Write(manifest.ToJson());
                if (extra is not null) zip.CreateEntry(extra);
                foreach (var file in manifest.Files)
                {
                    using var output = zip.CreateEntry(file).Open();
                    using var bitmap = new Bitmap(4, 4);
                    if (broken) output.WriteByte(0);
                    else
                    {
                        using var pixels = new MemoryStream();
                        bitmap.Save(pixels, System.Drawing.Imaging.ImageFormat.Png);
                        pixels.WriteTo(output);
                    }
                }
                return path;
            }
            static void Rejected(Action action)
            {
                try { action(); }
                catch (InvalidDataException) { return; }
                throw new InvalidOperationException("Accepted an invalid local plugin.");
            }

            var zip = Package(tools);
            AssertTimeline(PluginStore.IsPluginZip(zip), "The generic ZIP was routed to MC.");
            AssertTimeline(MainForm.IsPluginPackagePath(zip) && MainForm.IsPluginPackagePath("Sample.V2DPlugin")
                && MainForm.IsPluginPackagePath("Sample.v2dplugin") && !MainForm.IsPluginPackagePath("Sample.V2DPlugin.dll"),
                "Incorrect plugin file filter.");
            Rejected(() => PluginStore.IsPluginZip(Package(tools, "minecraft-scene.v2dextension")));
            store.Install(zip);
            var package = Path.Combine(root, "sample.art.V2DPlugin");
            File.Move(Package(resources), package);
            AssertTimeline(PluginStore.IsPluginZip(package), "The .V2DPlugin was not recognized.");
            var art = store.Install(package);
            File.Delete(package);
            store = new PluginStore(Path.Combine(root, "store"));
            AssertTimeline(store.List().Count == 2 && File.Exists(Path.Combine(art.Directory, "star.png")),
                "Resource and command packages did not coexist.");
            Rejected(() => store.Install(Package(tools, "../outside"), replace: true));
            Rejected(() => store.Install(Package(tools, "untrusted.dll"), replace: true));
            Rejected(() => store.Install(Package(tools, "plugin.json"), replace: true));
            Rejected(() => store.Install(Package(resources, broken: true), replace: true));
            Rejected(() => (tools with { ApiVersion = 2 }).ToJson());
            Rejected(() => (tools with { Commands = [command with { Action = "unsupported" }] }).ToJson());
            Rejected(() => (resources with { Images = ["../star.png"] }).ToJson());
            store.SetEnabled(tools.Id, false);
            var update = Package(tools with { Version = "2.0.0" });
            var conflict = false;
            try { store.Install(update); }
            catch (PluginConflictException) { conflict = true; }
            var next = store.Install(update, replace: true);
            AssertTimeline(conflict && !next.Enabled && next.PreviousVersion == "1.0.0", "Update lost state.");
            store = new PluginStore(Path.Combine(root, "store"));
            store.Rollback(tools.Id);
            var original = store.List().Single(x => x.Manifest.Id == tools.Id);
            AssertTimeline(!original.Enabled && original.Manifest.Version == "1.0.0" && original.PreviousVersion == "2.0.0",
                "Rollback failed after reopening the store.");
            store.SetEnabled(tools.Id, true);
            store.Remove(resources.Id);
            AssertTimeline(store.List().Single().Enabled && !Directory.Exists(art.Directory), "Uninstall affected another plugin.");

            var bundled = new PluginStore(Path.Combine(root, "bundled"));
            Rejected(() => bundled.InstallBundledPlugin("wrong.id", () => File.OpenRead(zip)));
            AssertTimeline(bundled.InstallBundledPlugin(tools.Id, () => File.OpenRead(zip)), "First installation failed.");
            bundled.SetEnabled(tools.Id, false);
            bundled.Install(update, replace: true);
            bundled = new PluginStore(Path.Combine(root, "bundled"));
            Stream UnexpectedOpen() => throw new InvalidOperationException("Reopened a bundled plugin on restart.");
            AssertTimeline(!bundled.InstallBundledPlugin(tools.Id, UnexpectedOpen)
                && bundled.List().Single() is { Enabled: false, Manifest.Version: "2.0.0" },
                "Bundled plugin replaced a user update or enablement.");
            bundled.Rollback(tools.Id);
            AssertTimeline(!bundled.InstallBundledPlugin(tools.Id, UnexpectedOpen), "Bundled plugin undid rollback.");
            bundled.Remove(tools.Id);
            bundled = new PluginStore(Path.Combine(root, "bundled"));
            AssertTimeline(!bundled.InstallBundledPlugin(tools.Id, UnexpectedOpen) && bundled.List().Count == 0,
                "Uninstalled plugin was silently reinstalled.");
            AssertTimeline(bundled.Install(zip).Enabled, "Could not manually reinstall a removed plugin.");

            using var form = new MainForm();
            var tabs = (WorkspaceTabs)RequireField(typeof(MainForm), "_workspaceTabs").GetValue(form)!;
            tabs.SelectedView = WorkspaceView.BasicDrawing;
            var drawing = (VectorScene)RequireField(typeof(MainForm), "_scene").GetValue(form)!;
            drawing.AddLayer("Draft");
            drawing.SetLayerLocked(drawing.AddLayer("Protected"), true);
            var before = PluginLayerPlan.Read(drawing);
            var edits = PluginLayerPlan.Build(original.Manifest.Commands.Single(), "{name}", before);
            AssertTimeline(edits.Length >= 2 && edits[0].Name.StartsWith("{name}1 ", StringComparison.Ordinal)
                && edits.All(edit => edit.Source is { Locked: false }), "Incorrect token expansion or lock handling.");
            RequireMethod(typeof(MainForm), "ApplyPluginDrawingEdits").Invoke(form, [drawing, edits]);
            AssertTimeline(edits.All(edit => drawing.LayerNames[Array.IndexOf(drawing.LayerIds, edit.Source!.Id)] == edit.Name)
                && RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null) is true
                && before.SequenceEqual(PluginLayerPlan.Read(drawing)), "Batch rename did not undo as one command.");
            var project = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
            var scene = project.Scenes[0];
            AssertTimeline(project.TryAddSceneLayer(scene.Id, "Draft", out _), "Could not create the scene fixture.");
            tabs.SelectedView = WorkspaceView.SceneEditor;
            var sceneBefore = PluginLayerPlan.Read(scene);
            var sceneEdits = PluginLayerPlan.Build(command, "Scene ", sceneBefore);
            var notifications = 0;
            void Count(object? sender, EventArgs args) => notifications++;
            project.Changed += Count;
            try
            {
                RequireMethod(typeof(MainForm), "ApplyPluginSceneEdits").Invoke(form, [scene, sceneEdits]);
            }
            finally { project.Changed -= Count; }
            AssertTimeline(notifications == 1 && sceneEdits.All(e => scene.FindLayer(e.Source!.Id)?.Name == e.Name)
                && RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null) is true
                && sceneBefore.SequenceEqual(PluginLayerPlan.Read(scene)), "Scene batch was not atomic and undoable.");
        }
        finally { DeleteTemporaryDirectory(root); }
    }

    private static void RunSymbolPackageImageRegression()
    {
        var directory = CreateTemporaryDirectory("symbol-package-images");
        try
        {
            var sourcePath = Path.Combine(directory, "source.png");
            WriteFixturePng(sourcePath, 64, 48);
            var project = VectorProject.CreateEmpty();
            var root = project.DrawingObjects[0];
            var child = project.AddDrawingObject("Image child");
            project.TryAddDrawingObjectInstance(root.Id, child.Id, PointF.Empty, out _);
            var settings = BitmapImageImportSettings.Default with { FilterMode = ImageFilterMode.Point, PixelsPerUnit = 144 };
            AssertTimeline(project.TryAddImageAssetFromSource("Packed image", sourcePath,
                BitmapImageRasterizer.ComputeSha256(sourcePath), 64, 48, 96, settings, out var asset),
                "Image package fixture could not create its image.");
            var contours = new[] { new[] { new PointF(0, 0), new PointF(1, 0), new PointF(1, 1) } };
            child.Scene.AddBitmapObject(0, PointF.Empty,
                new BitmapObjectData { ImageAssetId = asset!.Id, PlacedSize = new SizeF(64, 48), VisibleContours = contours });
            root.Scene.AddBitmapObject(0, new PointF(100, 0),
                new BitmapObjectData { ImageAssetId = asset.Id, PlacedSize = new SizeF(32, 24) });
            var path = Path.Combine(directory, "images.V2DSymbol");
            DrawingObjectSymbolPackageService.Export(project, root.Id, path);
            RunProjectTabClipboardRegression(project, sourcePath, asset);
            File.Delete(sourcePath);
            var package = DrawingObjectSymbolPackage.Read(path);
            AssertTimeline(package.ImageAssets.Length == 1, "Shared image dependencies were not deduplicated.");
            var target = VectorProject.CreateEmpty();
            var imported = DrawingObjectSymbolPackageService.Import(target, package);
            var image = target.ImageAssets.Single();
            var importedChild = target.DrawingObjects.Single(symbol => symbol.Id == imported.Instances.Single().DrawingObjectId);
            var bitmap = importedChild.Scene.CreateSnapshot().BitmapObjects.Values.Single();
            AssertTimeline(image.Id != asset.Id && image.ImportSettings == settings && File.Exists(image.SourcePath)
                && bitmap.ImageAssetId == image.Id && bitmap.VisibleContours![0].SequenceEqual(contours[0]),
                "Image package import lost its owned bytes, import settings, id remapping or erased contour.");
            var second = DrawingObjectSymbolPackageService.Import(target, package);
            AssertTimeline(second.Id != imported.Id && target.ImageAssets.Count == 1
                && second.Scene.CreateSnapshot().BitmapObjects.Values.Single().ImageAssetId == image.Id,
                "Repeated package import did not create an independent symbol that reuses the same image.");
            var manifest = ProjectVaultStore.Save(target, Path.Combine(directory, "target", "Images.v2dProject"));
            var reopened = ProjectVaultStore.Load(manifest);
            AssertTimeline(reopened.ImageAssets.Count == 1 && File.Exists(reopened.ImageAssets.Single().SourcePath),
                "Packaged images did not survive project save and reopen.");
            var data = package.ImageAssets[0].Data;
            data[0] ^= 1;
            var initialCount = target.DrawingObjects.Count;
            ExpectInvalidData(() => DrawingObjectSymbolPackageService.Import(target, package),
                "An image package with a damaged checksum was accepted.");
            data[0] ^= 1;
            AssertTimeline(target.DrawingObjects.Count == initialCount && target.ImageAssets.Count == 1,
                "Rejected image package import changed the live project.");
            Console.WriteLine("symbol_package_images=ok");
        }
        finally { DeleteTemporaryDirectory(directory); }
    }

    private static bool PasteTerrainForRegression(Func<bool> paste, DialogResult? choice)
    {
        var prompts = 0;
        var clicked = false;
        using var timer = new System.Windows.Forms.Timer { Interval = 1 };
        timer.Tick += (_, _) =>
        {
            if (Application.OpenForms.OfType<ModernMessageDialog>().FirstOrDefault() is { } error)
                error.DialogResult = DialogResult.Cancel;
            if (Application.OpenForms.OfType<TerrainPasteDialog>().FirstOrDefault() is not { Visible: true } dialog) return;
            prompts++;
            var text = choice switch
            {
                DialogResult.Yes => "Bake lossless PNG",
                DialogResult.No => "Keep chunks",
                _ => "Cancel"
            };
            var action = Descendants(dialog).OfType<Button>().FirstOrDefault(button => button.Text == UiLocalization.T(text));
            if (action is not null && dialog.AcceptButton is Button keep && keep.Text == UiLocalization.T("Keep chunks"))
            {
                action.PerformClick();
                clicked = dialog.DialogResult == choice;
            }
            if (dialog.DialogResult == DialogResult.None) dialog.DialogResult = DialogResult.Cancel;
        };
        timer.Start();
        var result = paste();
        AssertTimeline(choice.HasValue ? prompts == 1 && clicked : prompts == 0,
            $"Unexpected terrain prompt count or action (expected {choice}, prompts {prompts}).");
        return result;
    }

    private static void RunProjectTabClipboardRegression(VectorProject source, string sourcePath, ImageAssetDefinition image)
    {
        var sourceArt = source.Scenes[0].DrawingScene;
        source.Scenes[0].BlockGrid = new SceneBlockGrid(new()
        {
            Columns = 32, Rows = 1, CellPixels = 16,
            Layers = new() { [0] = sourceArt.LayerIds[0] }, Palette = [new("stone", image.Id, true)],
            Positions = [0, 1, 16], Materials = [0, 0, 0]
        });
        var appearance = new BitmapObjectData
        {
            ImageAssetId = image.Id, PlacedSize = new SizeF(400, 400), BlockGridKey = 0,
            BiomeTintArgb = Color.ForestGreen.ToArgb(), BiomeTintGrassSide = true,
            ShadowCorners = 0x12345678, WarmLightCorners = 0x23456789, LeafTextureVariant = 7
        };
        var index = sourceArt.AddBitmapObject(0, new PointF(20, 30), appearance);
        var adjacent = sourceArt.AddBitmapObject(0, new PointF(420, 430), new BitmapObjectData
        {
            ImageAssetId = image.Id, PlacedSize = appearance.PlacedSize, BlockGridKey = 1
        });
        var otherChunk = sourceArt.AddBitmapObject(0, new PointF(1120, 30), new BitmapObjectData
        {
            ImageAssetId = image.Id, PlacedSize = appearance.PlacedSize, BlockGridKey = 16
        });
        var target = VectorProject.CreateEmpty();
        AssertTimeline(target.TryAddImageAssetFromSource("Same pixels, different filter", sourcePath, image.Sha256,
            image.PixelWidth, image.PixelHeight, image.NaturalPixelsPerUnit,
            image.ImportSettings with { FilterMode = ImageFilterMode.Bilinear }, out var other),
            "Project clipboard fixture could not create the alternate sampling settings.");

        static EditorRestartState State(VectorProject project, int[] selected) => new()
        {
            Project = project, Workspace = WorkspaceView.SceneEditor, SelectedObjects = selected,
            ActiveSceneIndex = 0, ActiveDrawingObjectIndex = 0, Frame = 0,
            WindowBounds = new Rectangle(-30_000, -30_000, 1280, 800), WindowState = FormWindowState.Normal,
            StageView = default(StageViewState) with { Zoom = 1, ReferenceDistance = 1000, ReferenceZoomScale = 1 }
        };

        using var form = MainForm.CreateForRestart(State(source, []) with { InactiveProjects = [State(target, [])] });
        RequireMethod(typeof(MainForm), "ChangeBlockSceneEditingMode").Invoke(form, [true]);
        RequireMethod(typeof(MainForm), "SetSelection", [typeof(IEnumerable<int>), typeof(bool), typeof(bool), typeof(bool)])
            .Invoke(form, [new[] { index, adjacent, otherChunk }, false, false, false]);
        var copy = RequireMethod(typeof(MainForm), "CopySelectedObjects");
        var paste = RequireMethod(typeof(MainForm), "PasteCopiedObjects");
        var selectTab = RequireMethod(typeof(MainForm), "SelectProjectTab");
        var targetArt = target.Scenes[0].DrawingScene;
        AssertTimeline(copy.Invoke(form, null) is true, "Project clipboard fixture could not copy the bitmap.");
        selectTab.Invoke(form, [1]);
        bool KeepChunks() => PasteTerrainForRegression(() => paste.Invoke(form, null) is true, DialogResult.No);
        AssertTimeline(KeepChunks() && targetArt.ObjectCount == 3 && target.ImageAssets.Count == 2
            && targetArt.TryGetBitmapObjectData(0, out var placed) && placed.ImageAssetId != other!.Id
            && placed.BlockGridKey is null && placed.AlignTileEdges && placed.BiomeTintArgb == appearance.BiomeTintArgb
            && placed.BiomeTintGrassSide && placed.LeafTextureVariant == appearance.LeafTextureVariant
            && placed.ShadowCorners == appearance.ShadowCorners && placed.WarmLightCorners == appearance.WarmLightCorners,
            "Cross-tab paste changed the bitmap appearance, matched different settings or copied the source block key.");
        AssertTimeline(KeepChunks() && targetArt.ObjectCount == 6 && target.ImageAssets.Count == 2
            && sourceArt.ObjectCount == 3, "Repeated cross-tab paste duplicated the matching texture or changed the source scene.");
        RequireMethod(typeof(MainForm), "SetSelection", [typeof(int), typeof(bool)]).Invoke(form, [0, false]);
        var selected = (List<int>)RequireField(typeof(MainForm), "_selectedObjects").GetValue(form)!;
        AssertTimeline(selected.SequenceEqual(new[] { 0, 1 }) && targetArt.GetImportedComponent(0) > 0
            && targetArt.GetImportedComponent(2) > 0 && targetArt.GetImportedComponent(2) != targetArt.GetImportedComponent(0),
            "Picking one pasted block included another source chunk or another paste.");
        AssertTimeline(RequireMethod(typeof(MainForm), "UndoLastEdit").Invoke(form, null) is true
            && targetArt.ObjectCount == 3 && target.ImageAssets.Count == 2,
            "Cross-tab paste did not undo the last placement while retaining the imported texture.");

        var stage = (StageControl)RequireField(typeof(MainForm), "_stage").GetValue(form)!;
        stage.RestoreViewState(stage.CaptureViewState() with { CameraX = 0, CameraY = 0, Zoom = 1 });
        RequireMethod(typeof(MainForm), "ActivateTool", [typeof(ToolMode)]).Invoke(form, [ToolMode.Select]);
        var before = Enumerable.Range(0, 3).Select(i => new PointF(targetArt.X[i], targetArt.Y[i])).ToArray();
        var start = Point.Round(stage.WorldToScreen(before[0].X, before[1].Y));
        var end = new Point(start.X - 25, start.Y + 15);
        AssertTimeline(!targetArt.HitTestElement(stage.ScreenToWorld(start), stage.Frame, 0).IsValid,
            "The pasted terrain drag fixture needs an empty point inside the first component outline.");
        Pointer("StageMouseDown", start);
        AssertTimeline(stage.SelectedObjects.ToHashSet().SetEquals(new[] { 0, 1 }),
            "Pressing the empty area inside the pasted terrain outline did not select that component.");
        Pointer("StageMouseMove", end);
        Pointer("StageMouseUp", end);
        AssertTimeline(targetArt.X[0] != before[0].X && targetArt.X[1] != before[1].X
            && new PointF(targetArt.X[2], targetArt.Y[2]) == before[2],
            "Dragging a pasted terrain outline moved the wrong objects.");

        void Pointer(string method, Point point) =>
            RequireMethod(typeof(MainForm), method, [typeof(object), typeof(MouseEventArgs)])
                .Invoke(form, [stage, new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)]);
    }

    private static void RunSymbolPackageDropRegression(string packagePath)
    {
        var secondPath = Path.Combine(Path.GetDirectoryName(packagePath)!, "second.V2DSYMBOL");
        File.Copy(packagePath, secondPath);
        var directoryPath = Path.Combine(Path.GetDirectoryName(packagePath)!, "folder.V2DSymbol");
        Directory.CreateDirectory(directoryPath);
        var unrelatedPath = Path.Combine(Path.GetDirectoryName(packagePath)!, "unrelated.svg");
        File.WriteAllText(unrelatedPath, "<svg />");

        static DataObject FileDrop(params string[] paths)
        {
            var data = new DataObject();
            data.SetData(DataFormats.FileDrop, paths);
            return data;
        }

        var multiple = FileDrop(packagePath, secondPath, packagePath.ToUpperInvariant());
        AssertTimeline(
            LibraryVaultPanel.TryResolveDroppedSymbolFiles(multiple, out var resolved)
            && resolved.SequenceEqual([packagePath, secondPath]),
            "Symbol file drop must accept case-insensitive extensions and preserve distinct file order.");
        AssertTimeline(
            MainForm.TryResolveDroppedSvgFile(FileDrop(unrelatedPath), out var svgPath) && svgPath == unrelatedPath,
            "Symbol file drop changed the existing SVG file-drop recognition.");

        var dragEnter = RequireMethod(typeof(Control), "OnDragEnter", [typeof(DragEventArgs)]);
        var dragOver = RequireMethod(typeof(Control), "OnDragOver", [typeof(DragEventArgs)]);
        var dragDrop = RequireMethod(typeof(Control), "OnDragDrop", [typeof(DragEventArgs)]);
        static DragEventArgs Drag(IDataObject? data, DragDropEffects allowed = DragDropEffects.Copy | DragDropEffects.Move) =>
            new(data, 0, 0, 0, allowed, DragDropEffects.None);

        using (var unbound = new LibraryVaultPanel())
        {
            var unboundTree = (TreeView)RequireField(typeof(LibraryVaultPanel), "_projectObjects").GetValue(unbound)!;
            var unboundDrag = Drag(multiple);
            var requested = false;
            unbound.DrawingObjectSymbolImportRequested += (_, _) => requested = true;
            dragEnter.Invoke(unboundTree, [unboundDrag]);
            dragDrop.Invoke(unboundTree, [unboundDrag]);
            AssertTimeline(unboundDrag.Effect == DragDropEffects.None && !requested,
                "An unbound asset library accepted a symbol file drop.");
        }

        // Exercise the real panel event and MainForm import subscription without
        // opening a file picker or running an interactive OLE drag loop.
        using var form = new MainForm();
        var panel = (LibraryVaultPanel)RequireField(typeof(MainForm), "_libraryVaultPanel").GetValue(form)!;
        var tree = (TreeView)RequireField(typeof(LibraryVaultPanel), "_projectObjects").GetValue(panel)!;
        var target = (VectorProject)RequireField(typeof(MainForm), "_project").GetValue(form)!;
        var originalIds = target.DrawingObjects.Select(symbol => symbol.Id).ToHashSet(StringComparer.Ordinal);
        var importRequests = 0;
        IReadOnlyList<string> requestedFiles = [];
        panel.DrawingObjectSymbolImportRequested += (_, e) =>
        {
            importRequests++;
            requestedFiles = e.FileNames;
        };

        foreach (var invalid in new IDataObject?[]
        {
            null, new DataObject(DataFormats.Text, packagePath), FileDrop(), FileDrop(""),
            FileDrop(directoryPath), FileDrop(packagePath, unrelatedPath),
            FileDrop(Path.Combine(Path.GetDirectoryName(packagePath)!, "missing.V2DSymbol"))
        })
        {
            var rejected = Drag(invalid);
            dragEnter.Invoke(tree, [rejected]);
            dragOver.Invoke(tree, [rejected]);
            dragDrop.Invoke(tree, [rejected]);
            AssertTimeline(rejected.Effect == DragDropEffects.None && importRequests == 0,
                "The asset library accepted an unrelated, mixed, missing or non-file drop.");
        }

        // A lone SVG is an external-SVG link drop handled by its own importer; the symbol
        // importer must not claim it.
        AssertTimeline(
            LibraryVaultPanel.TryResolveDroppedAssetFiles(FileDrop(unrelatedPath), out var svgDrop)
            && svgDrop.SvgFiles.SequenceEqual([unrelatedPath])
            && svgDrop.SymbolFiles.Length == 0
            && !LibraryVaultPanel.TryResolveDroppedSymbolFiles(FileDrop(unrelatedPath), out _),
            "A lone SVG drop must be classified as an external-SVG link, not a symbol package.");

        var moveOnly = Drag(multiple, DragDropEffects.Move);
        dragEnter.Invoke(tree, [moveOnly]);
        dragDrop.Invoke(tree, [moveOnly]);
        AssertTimeline(moveOnly.Effect == DragDropEffects.None && importRequests == 0,
            "Symbol files must be copied into the project, never moved from disk.");

        var single = Drag(FileDrop(packagePath));
        dragEnter.Invoke(tree, [single]);
        dragOver.Invoke(tree, [single]);
        AssertTimeline(single.Effect == DragDropEffects.Copy && target.DrawingObjects.Count == originalIds.Count,
            "Symbol drag feedback must advertise Copy without importing during hover.");
        dragDrop.Invoke(tree, [single]);
        var firstRoot = (DrawingObjectDefinition)RequireMethod(typeof(MainForm), "ActiveDrawingObject").Invoke(form, null)!;
        AssertTimeline(importRequests == 1 && requestedFiles.SequenceEqual([packagePath])
            && target.DrawingObjects.Count == originalIds.Count + 2
            && !originalIds.Contains(firstRoot.Id) && firstRoot.Instances.Count == 1,
            "Dropping a symbol file did not import its dependency closure and open its root.");

        var batch = Drag(multiple);
        dragEnter.Invoke(tree, [batch]);
        dragDrop.Invoke(tree, [batch]);
        var lastRoot = (DrawingObjectDefinition)RequireMethod(typeof(MainForm), "ActiveDrawingObject").Invoke(form, null)!;
        AssertTimeline(importRequests == 2 && requestedFiles.SequenceEqual([packagePath, secondPath])
            && target.DrawingObjects.Count == originalIds.Count + 6
            && lastRoot.Id != firstRoot.Id && lastRoot.Instances.Count == 1
            && File.Exists(packagePath) && File.Exists(secondPath),
            "A multi-file drop did not import independent copies and select the last root.");

        // Existing project-local moves still dispatch their original typed events.
        ProjectAssetMoveRequestedEventArgs? movedSymbol = null;
        panel.DrawingObjectMoveRequested += (_, e) => movedSymbol = e;
        var internalSymbol = new DataObject();
        internalSymbol.SetData(typeof(DrawingObjectDragData), new DrawingObjectDragData(target.Id, firstRoot.Id));
        var symbolMove = Drag(internalSymbol);
        dragEnter.Invoke(tree, [symbolMove]);
        dragDrop.Invoke(tree, [symbolMove]);
        AssertTimeline(symbolMove.Effect == DragDropEffects.Move && movedSymbol?.AssetId == firstRoot.Id
            && importRequests == 2, "Symbol file drop broke project-local symbol moves.");

        ProjectAssetMoveRequestedEventArgs? movedFolder = null;
        panel.AssetFolderMoveRequested += (_, e) => movedFolder = e;
        var folder = target.AssetFolders.Single(item => item.Name == "Heroes");
        var internalFolder = new DataObject();
        internalFolder.SetData(typeof(ProjectAssetFolderDragData), new ProjectAssetFolderDragData(target.Id, folder.Id));
        var folderMove = Drag(internalFolder);
        dragEnter.Invoke(tree, [folderMove]);
        dragDrop.Invoke(tree, [folderMove]);
        AssertTimeline(folderMove.Effect == DragDropEffects.Move && movedFolder?.AssetId == folder.Id
            && importRequests == 2, "Symbol file drop broke project-local folder moves.");
        Console.WriteLine("symbol_package_vault_drop_regression=passed");
    }

    private static string WriteTempPackage(
        string directory,
        string name,
        DrawingObjectSymbolPackage package)
    {
        var path = Path.Combine(directory, $"{name}{DrawingObjectSymbolPackage.FileExtension}");
        package.Write(path);
        return path;
    }

    private static DrawingObjectSymbolPackage CopyPackage(
        DrawingObjectSymbolPackage source,
        DrawingObjectSymbolPackage.SymbolPackageEntry[] symbols) => new()
    {
        FormatVersion = source.FormatVersion,
        RootSymbolName = source.RootSymbolName,
        RootSymbolId = source.RootSymbolId,
        Symbols = symbols,
        Folders = source.Folders,
        Tags = source.Tags
    };

    private static DrawingObjectSymbolPackage.SymbolPackageEntry CopySymbol(
        DrawingObjectSymbolPackage.SymbolPackageEntry source,
        DrawingObjectSymbolPackage.GeometrySnapshot? geometry = null,
        DrawingObjectSymbolPackage.InstancePackageEntry[]? instances = null) => new()
    {
        Id = source.Id,
        Name = source.Name,
        Kind = source.Kind,
        Detail = source.Detail,
        AnchorX = source.AnchorX,
        AnchorY = source.AnchorY,
        TagNames = source.TagNames,
        FolderPath = source.FolderPath,
        Geometry = geometry ?? source.Geometry,
        Timeline = source.Timeline,
        Instances = instances ?? source.Instances
    };

    private static DrawingObjectSymbolPackage.GeometrySnapshot CopyGeometry(
        DrawingObjectSymbolPackage.GeometrySnapshot source,
        ushort[] objectLayer) => new()
    {
        Svg = source.Svg,
        Layers = source.Layers,
        ActiveLayer = source.ActiveLayer,
        OnionSkinEnabled = source.OnionSkinEnabled,
        OnionSkinPreviousFrames = source.OnionSkinPreviousFrames,
        OnionSkinNextFrames = source.OnionSkinNextFrames,
        ObjectLayer = objectLayer,
        ObjectKeyframeFrame = source.ObjectKeyframeFrame
    };

    private static DrawingObjectSymbolPackage.InstancePackageEntry CopyInstance(
        DrawingObjectSymbolPackage.InstancePackageEntry source,
        string drawingObjectId) => new()
    {
        Id = source.Id,
        DrawingObjectId = drawingObjectId,
        SceneLayerId = source.SceneLayerId,
        Name = source.Name,
        Visible = source.Visible,
        X = source.X,
        Y = source.Y,
        Z = source.Z,
        RotationX = source.RotationX,
        RotationY = source.RotationY,
        RotationZ = source.RotationZ,
        SkewX = source.SkewX,
        SkewY = source.SkewY,
        ScaleX = source.ScaleX,
        ScaleY = source.ScaleY,
        ScaleZ = source.ScaleZ,
        RotationPivot = source.RotationPivot,
        ScalePivot = source.ScalePivot,
        Distortion = source.Distortion,
        Alpha = source.Alpha,
        TintArgb = source.TintArgb,
        OpticalMaterialOverride = source.OpticalMaterialOverride,
        PlaybackFps = source.PlaybackFps,
        PlaybackMode = source.PlaybackMode,
        HoldFrame = source.HoldFrame,
        StateKeyframes = source.StateKeyframes
    };
}
