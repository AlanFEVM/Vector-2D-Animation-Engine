namespace VectorAnimationEngine;

[Flags]
internal enum HotReloadModule
{
    None = 0,
    Shell = 1 << 0,
    Inspector = 1 << 1,
    Workspace = 1 << 2,
    Timeline = 1 << 3,
    Rendering = 1 << 4,
    Engine = 1 << 5,
    All = Shell | Inspector | Workspace | Timeline | Rendering | Engine
}

internal readonly record struct HotReloadPlan(HotReloadModule Modules, string UpdatedTypes)
{
    public bool Includes(HotReloadModule module) => (Modules & module) != 0;

    public HotReloadPlan Merge(HotReloadPlan other)
    {
        var names = UpdatedTypes
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(other.UpdatedTypes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.Ordinal)
            .Take(24);
        return new HotReloadPlan(Modules | other.Modules, string.Join(", ", names));
    }

    public bool RequiresProcessRestart => Modules == HotReloadModule.All
        || (Modules & (HotReloadModule.Shell
            | HotReloadModule.Inspector
            | HotReloadModule.Workspace
            | HotReloadModule.Timeline)) != 0
        || HotReloadModuleResolver.RequiresProcessRestart(UpdatedTypes);

    // Existing WinForms controls do not rerun their constructors after CLR metadata updates.
    // Recreate the workbench for modules that own a control tree or its layout.
    public bool RequiresWorkbenchRebuild => !RequiresProcessRestart && (Modules & (HotReloadModule.Shell
        | HotReloadModule.Inspector
        | HotReloadModule.Workspace
        | HotReloadModule.Timeline)) != 0;
}

internal static class HotReloadModuleResolver
{
    private static readonly HashSet<string> ProcessRestartTypes = new(StringComparer.Ordinal)
    {
        nameof(MainForm),
        nameof(StageControl),
        nameof(Direct2DStageRenderer),
        nameof(ShotFramingHandleKind),
        nameof(ShotFramingHandleHit),
        nameof(ShotFramingGizmoGeometry),
        nameof(ShotCameraWireframeHandle),
        nameof(LayerBlendCompositor),
        nameof(SymbolFilterGpuRasterizer),
        nameof(TimelineStrip),
        nameof(TweenCurveEditorPanel),
        nameof(TweenCurveEditor),
        nameof(ProfessionalColorPickerDialog),
        nameof(LayerColorDialog),
        nameof(DashDock),
        nameof(WorkspaceColorFlyout),
        nameof(WorkspaceColorPickerPanel),
        nameof(SceneCanvasDialog),
        "MinecraftSceneExtensionPanel",
        "MinecraftEnvironmentPanel",
        "McParticlePanel", "McBreakDialog", "McParticlePreview", "McParticleGallery", "McParticleControls",
        "MinecraftMoonTextures",
        "MinecraftBlockPalette",
        "MinecraftBlockViewport",
        "MinecraftBlockStudio",
        nameof(SceneEnvironmentSettings),
        nameof(SceneEnvironmentPainter),
        nameof(LayerBlendModePanel),
        nameof(DocumentInfoPanel),
        nameof(InspectorRegistry),
        nameof(InspectorCategory),
        nameof(InspectorColumn),
        nameof(InspectorComponents),
#if !EXCLUDE_BENCHMARKS
        nameof(FlaDiagnosticsPanel),
#endif
        nameof(DocumentInfo),
        nameof(DrawingObjectInstancePanel),
        nameof(SymbolFiltersPanel),
        nameof(SymbolFilters),
        nameof(SymbolFilterOrder),
        nameof(SymbolFilterKind),
        nameof(SymbolGradientStops),
        nameof(SymbolGradientStop),
        nameof(SymbolBlurFilter),
        nameof(SymbolBlurStack),
        nameof(SymbolFlashFilterStack),
        nameof(SymbolFlashFilter),
        nameof(SymbolFlashFilterKind),
        nameof(SymbolFlashColorTransform),
        nameof(SymbolGlowFilter),
        nameof(SymbolShadowFilter),
        nameof(TextSettingsPanel),
        nameof(MaterialEditorPanel),
        nameof(SceneLightingPanel),
        nameof(SpatialMaterialPanel),
        nameof(SpatialTransformPanel),
        nameof(InstanceFrameState),
        nameof(SceneEditorPanel),
        nameof(LibraryVaultPanel),
        nameof(HierarchyPanel),
        nameof(HierarchyWindow),
        nameof(ShotDirectorPanel),
        nameof(CameraParallaxPanel),
        nameof(CameraDepthDiagram),
        nameof(ReferenceViewPad),
        nameof(WorkspaceTabs),
        nameof(ProjectTabs),
        nameof(VectorScene),
        nameof(VectorSceneSnapshot),
        nameof(TextObjectData),
        nameof(BitmapObjectData),
        nameof(BitmapImageImportSettings),
        nameof(ImageAssetDefinition),
        nameof(BitmapImageRaster),
        nameof(BitmapImageRasterizer),
        nameof(ImageFilterMode),
        nameof(ImageCompression),
        nameof(ImageAlphaSource),
        nameof(ImageImportSettingsDialog),
        nameof(ImageCropDialog),
        nameof(ImageImportProgressDialog),
        nameof(AssetDeleteDialog),
        nameof(TextGeometry),
        nameof(TextFontStyle),
        nameof(TextHorizontalAlignment),
        nameof(VectorProject),
        nameof(ProjectAssetFolder),
        nameof(ProjectAssetTag),
        nameof(ProjectAssetTagData),
        nameof(DrawingObjectDefinition),
        nameof(DrawingObjectInstanceDefinition),
        nameof(InstanceTimelineMaterialization),
        nameof(SceneObjectInstanceDefinition),
        nameof(SceneDefinition),
        nameof(SceneLightDefinition),
        nameof(SceneLightSettings),
        nameof(SpatialOpticalMaterial),
        nameof(SceneLayerDefinition),
        nameof(SceneLayerSnapshot),
        nameof(SceneLayerSnapshotItem),
        nameof(SceneLayerKind),
        nameof(SceneShotDefinition),
        nameof(SceneShotParallaxSettings),
        nameof(SceneShotMicroMotionSettings),
        nameof(SceneShotAspectRatio),
        nameof(SceneShotRange),
        nameof(SceneShotSnapshot),
        nameof(LayerBlendMode),
        nameof(DrawingObjectPlaybackMode),
        nameof(LineEndpointStyle),
        nameof(CodexBridgeServer),
        nameof(CodexBridgeProtocol)
    };

    public static HotReloadPlan Resolve(Type[]? updatedTypes)
    {
        if (updatedTypes is not { Length: > 0 }) return new HotReloadPlan(HotReloadModule.All, "unknown");

        var modules = HotReloadModule.None;
        var names = new List<string>(updatedTypes.Length);
        foreach (var updatedType in updatedTypes)
        {
            var name = RootTypeName(updatedType);
            names.Add(name);
            modules |= ModuleFor(name);
        }

        return new HotReloadPlan(
            modules == HotReloadModule.None ? HotReloadModule.Shell : modules,
            string.Join(", ", names.Distinct(StringComparer.Ordinal).Take(12)));
    }

    private static string RootTypeName(Type type)
    {
        while (type.DeclaringType is not null) type = type.DeclaringType;
        return type.Name;
    }

    internal static bool RequiresProcessRestart(string updatedTypes)
    {
        if (string.IsNullOrWhiteSpace(updatedTypes)
            || string.Equals(updatedTypes, "unknown", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return updatedTypes
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(ProcessRestartTypes.Contains);
    }

    private static HotReloadModule ModuleFor(string typeName)
    {
        if (typeName is nameof(StageControl)
            or nameof(Direct2DStageRenderer)
            or nameof(SmartSnapIndex)
            or nameof(SmartSnapResult)
            or nameof(SmartSnapLine)
            or nameof(SmartSnapAxis)
            or nameof(SmartSnapKind)
            or nameof(SmartLayout)
            or nameof(SmartLayoutAction)
            or nameof(SmartLayoutReference)
            or nameof(ShotFramingHandleKind)
            or nameof(ShotFramingHandleHit)
            or nameof(ShotFramingGizmoGeometry)
            or nameof(ShotCameraWireframeHandle)
            or nameof(LayerBlendCompositor)
            or nameof(SymbolFilterRasterizer)
            or nameof(SymbolFilterGpuRasterizer)
            or nameof(SymbolFilterPadding)
            or nameof(LayerFilterBounds)
            or nameof(SceneRenderOrderBuffer)
            or nameof(WorldGridLayout)
            or nameof(PolarGridLayout))
        {
            return HotReloadModule.Rendering;
        }

        if (typeName is nameof(SceneCanvasPresentation) or nameof(SceneCanvasCheckerboard) or nameof(SceneEnvironmentPainter))
        {
            return HotReloadModule.Rendering;
        }

        if (typeName is nameof(ReferenceViewDirection)
            or nameof(SpatialTransformMode)
            or nameof(SpatialTransformSpace)
            or nameof(SpatialGizmoBasis)
            or nameof(SpatialTransformAxis)
            or nameof(SpatialTransformHandleHit)
            or nameof(SpatialRay)
            or nameof(SceneCompositionMaskClip)
            or nameof(Reference3DProjectedContour)
            or nameof(Reference3DOpticalResponse)
            or nameof(Reference3DOpticalSurface)
            or nameof(Reference3DLinearLightStop)
            or nameof(Reference3DShadowLayer)
            or nameof(Reference3DLocalLightLayer)
            or nameof(SceneLightGizmoHandleKind)
            or nameof(SceneLightGizmoHandleHit)
            or nameof(SceneLightGizmoScreenGeometry))
        {
            return HotReloadModule.Rendering;
        }

        if (typeName is nameof(TimelineStrip) or nameof(TimelineParentRequestedEventArgs)
            or nameof(DubbingTrackView) or nameof(DubbingEditorDialog) or nameof(DubbingTimeline)
            or nameof(PostClip) or nameof(PostEdit)
            or nameof(DubbingTrack) or nameof(DubbingClip) or nameof(DubbingSource)
            or nameof(TimelineMotionParentLink) or nameof(TimelineTabGroupOrderDialog)
            or nameof(LayerColorDialog) or nameof(PlaybackSettingsPanel) or nameof(AnimationTimeline))
        {
            return HotReloadModule.Timeline;
        }

        if (typeName is nameof(LibraryVaultPanel)
            or nameof(AssetDeleteDialog)
            or nameof(ImageImportSettingsDialog)
            or nameof(ImageCropDialog)
            or nameof(ImageImportProgressDialog)
            or nameof(ImageBatchFile)
            or nameof(ImageBatchImportSelection)
            or nameof(ImageDisplayDetector)
            or nameof(FlashImportProgressDialog)
            or nameof(FlashImportErrorDialog)
            or nameof(HierarchyPanel)
            or nameof(HierarchyWindow)
            or nameof(SceneEditorPanel)
            or nameof(ReferenceViewPad)
            or nameof(ReferenceViewRequestedEventArgs)
            or nameof(ShotDirectorPanel)
            or nameof(CameraParallaxPanel)
            or nameof(CameraDepthDiagram)
            or nameof(CameraParallaxLayer)
            or nameof(CameraParallaxLayerEventArgs)
            or nameof(ShotDirectorState)
            or nameof(ShotDirectorItem)
            or nameof(ShotDirectorMicroMotionEventArgs)
            or nameof(ShotDirectorLayer)
            or nameof(ShotDirectorExposure)
            or nameof(ShotDirectorEventArgs)
            or nameof(ShotDirectorMoveEventArgs)
            or nameof(ShotDirectorPropertiesEventArgs)
            or nameof(ShotDirectorLayerEventArgs)
            or nameof(WorkspaceTabs)
            or nameof(ProjectTabs)
            or nameof(DrawSnappingStrip))
        {
            return HotReloadModule.Workspace;
        }

        if (typeName is nameof(MaterialEditorPanel)
            or nameof(SceneLightingPanel)
            or nameof(SpatialMaterialPanel)
            or nameof(SceneLightEditorState)
            or nameof(SceneLightChangedEventArgs)
            or nameof(SpatialMaterialChangedEventArgs)
            or nameof(TweenCurveEditorPanel)
            or nameof(TweenCurveEditor)
            or nameof(TextSettingsPanel)
            or nameof(SvgIcons)
            or nameof(UiDrawingHelpers)
            or nameof(SvgIconButton)
            or nameof(ThemedScrollPanel)
            or nameof(InspectorTransitionOverlay)
            or nameof(CollapseMotion)
            or nameof(InspectorModuleStyle)
            or nameof(InspectorRegistry)
            or nameof(InspectorCategory)
            or nameof(InspectorColumn)
            or nameof(InspectorComponents)
            or nameof(UiComposition)
            or nameof(UiSection)
            or nameof(SelectionSummaryPanel)
            or nameof(ToolContextPanel)
            or nameof(ToolOptionKind)
            or nameof(ObjectGeometryPanel)
            or nameof(ObjectAppearancePanel)
            or nameof(ObjectTransformField)
            or nameof(ImageInspectorPanel)
            or nameof(ImageInspectorState)
            or nameof(ImageSettingsRequestedEventArgs)
            or nameof(ShapeSettingsState)
            or nameof(ShapeSettingsChangedEventArgs)
            or nameof(ColorComponentSlider)
            or nameof(HsvColorPlane)
            or nameof(TraditionalColorPlane)
            or nameof(VerticalColorComponentSlider)
            or nameof(HarmonyColorWheel)
            or nameof(ColorTargetButton)
            or nameof(ColorPaletteGrid)
            or nameof(GradientPreset)
            or nameof(GradientPresetGrid)
            or nameof(MaterialPaletteStore)
            or nameof(GradientPreviewRenderer)
            or nameof(GradientStopStrip)
            or nameof(BrushTipPanel)
            or nameof(MixingBrushSettingsPanel)
            or nameof(DrawSettingsPanel)
            or nameof(ShapeSettingsPanel)
            or nameof(LayerBlendModePanel)
            or nameof(DocumentInfoPanel)
#if !EXCLUDE_BENCHMARKS
            or nameof(FlaDiagnosticsPanel)
#endif
            or nameof(DocumentInfo)
            or nameof(EnterPlaybackViewSettings)
            or nameof(EnterPlaybackFitMode)
            or nameof(DrawingObjectInstancePanel)
            or nameof(SymbolFiltersPanel)
            or nameof(SymbolFiltersChangedEventArgs)
            or nameof(SpatialTransformPanel)
            or nameof(SpatialTransformValues)
            or nameof(SpatialTransformValuesChangedEventArgs)
            or nameof(SpatialTransformValueGroup)
            or nameof(SpatialTransformModeChangedEventArgs)
            or nameof(SpatialTransformSpaceChangedEventArgs)
            or nameof(SpatialPivotKind)
            or nameof(SpatialPivotKindChangedEventArgs)
            or nameof(DrawSettings)
            or nameof(ModernSlider)
            or nameof(ModernNumericUpDown)
            or nameof(ModernToggleSwitch))
        {
            return HotReloadModule.Inspector;
        }

        if (typeName is nameof(AnimatedContextMenuStrip)
            or nameof(ImageCropDialog)
            or nameof(ModernDialogForm)
            or nameof(HelloPage)
            or nameof(PluginManagerDialog)
#if !EXCLUDE_BENCHMARKS
            or nameof(CharacterStudio)
            or nameof(CharacterDirectionDial)
            or nameof(CharacterFrameStrip)
            or nameof(CharacterLibraryStore)
            or nameof(CharacterCatalog)
            or nameof(CharacterIntake)
            or nameof(CharacterStack)
            or nameof(CharacterLayer)
            or nameof(CharacterRigBuilder)
#endif
            or nameof(PluginCommandDialog)
            or nameof(PluginUi)
            or nameof(PluginStore)
            or nameof(PluginLayerPlan)
            or nameof(ModernMessageDialog)
            or nameof(ProfessionalColorPickerDialog)
            or nameof(ColorPickerSupport)
            or nameof(DashDock)
            or nameof(WorkspaceColorFlyout)
            or nameof(WorkspaceColorPickerPanel)
            or nameof(SceneCanvasDialog)
            or "MinecraftEnvironmentPanel"
            or "McParticlePanel" or "McBreakDialog" or "McParticlePreview" or "McParticleGallery" or "McParticleControls"
            or nameof(ReleaseNotesCatalog)
            or nameof(ReleaseNotesDialog)
            or nameof(ReleaseNotesPanel)
            or nameof(AcknowledgementsDialog)
            or nameof(SettingsDialog)
            or nameof(AnimationExportDialog)
            or nameof(RenderPreviewWindow)
            or nameof(PreviewFrameView)
            or nameof(OperationPreferencesPanel)
            or nameof(SelectionPreferencesPanel)
            or nameof(SelectionArrowSettings)
            or nameof(SelectionArrowBehavior)
            or nameof(SettingsPageLayout)
            or nameof(CodexIntegrationPanel)
            or nameof(CodexBridgeServer)
            or nameof(CodexBridgeProtocol)
            or nameof(ShortcutProfileEditorPanel)
            or nameof(UiLocalization)
            or nameof(DrawingScopeButton)
            or nameof(ModernTextInput)
            or nameof(Theme)
            or nameof(ApplicationColorTheme)
            or nameof(ApplicationSettingsStore)
            or nameof(ShortcutProfiles)
            or nameof(ShortcutProfileRecord)
            or nameof(ToolShortcutMap))
        {
            return HotReloadModule.Shell;
        }

        if (typeName is nameof(VectorScene)
            or nameof(SymbolFilters)
            or nameof(SymbolFilterOrder)
            or nameof(SymbolFilterKind)
            or nameof(SymbolGradientStops)
            or nameof(SymbolGradientStop)
            or nameof(SymbolBlurFilter)
            or nameof(SymbolBlurStack)
            or nameof(SymbolFlashFilterStack)
            or nameof(SymbolFlashFilter)
            or nameof(SymbolFlashFilterKind)
            or nameof(SymbolFlashColorTransform)
            or nameof(SymbolGlowFilter)
            or nameof(SymbolEdgeFilter)
            or nameof(SymbolShadowFilter)
            or nameof(SymbolFilterValidation)
            or nameof(VectorProject)
            or nameof(SceneCanvasSettings)
            or nameof(SceneEnvironmentSettings)
            or nameof(EnvironmentDimension)
            or nameof(EnvironmentWeather)
            or nameof(SceneBackgroundKind)
            or nameof(CanvasImageFit)
            or nameof(SceneCanvasLayout)
            or nameof(ProjectAssetFolder)
            or nameof(ProjectAssetTag)
            or nameof(ProjectAssetTagData)
            or nameof(VectorSceneSnapshot)
            or nameof(TextObjectData)
            or nameof(BitmapObjectData)
            or nameof(BitmapImageImportSettings)
            or nameof(ImageAssetDefinition)
            or nameof(BitmapImageFormats)
            or nameof(BitmapImageRasterizer)
            or nameof(BitmapImageRaster)
            or nameof(ImageFilterMode)
            or nameof(ImageCompression)
            or nameof(ImageAlphaSource)
            or nameof(BitmapSampling)
            or nameof(TextGeometry)
            or nameof(TextFontStyle)
            or nameof(TextHorizontalAlignment)
            or nameof(LineEndpointStyle)
            or nameof(LayerBlendMode)
            or nameof(LineJoinGeometry)
            or nameof(SceneCompositionBuilder)
            or nameof(FreehandStrokeProcessor)
            or nameof(BrushShape)
            or nameof(BrushMixingMode)
            or nameof(MixingBrushSettings)
            or nameof(MixingBrushColorSample)
            or nameof(MixingBrushTrajectorySample)
            or nameof(MixingBrushRuntime)
            or nameof(PaintColorMixer)
            or nameof(MixingBrushProcessor)
            or nameof(MixingBrushPaintSampler)
            or nameof(VectorUnits)
            or nameof(DrawingTopologyRules)
            or nameof(DrawingObjectDefinition)
            or nameof(InstanceFrameState)
            or nameof(DrawingObjectInstanceDefinition)
            or nameof(InstanceTimelineMaterialization)
            or nameof(DrawingObjectPlaybackMode)
            or nameof(SceneDefinition)
            or nameof(SceneLightDefinition)
            or nameof(SceneLightSettings)
            or nameof(SceneLightKind)
            or nameof(SpatialOpticalMaterial)
            or nameof(SceneLayerDefinition)
            or nameof(SceneLayerSnapshot)
            or nameof(SceneLayerSnapshotItem)
            or nameof(SceneLayerKind)
            or nameof(SceneShotDefinition)
            or nameof(SceneShotAspectRatio)
            or nameof(SceneShotParallaxSettings)
            or nameof(SceneShotMicroMotionSettings)
            or nameof(SceneShotRange)
            or nameof(SceneShotSnapshot)
            or nameof(SceneObjectInstanceDefinition)
            or nameof(ICompositionDefinition))
        {
            return HotReloadModule.Engine;
        }

        // Unknown roots are treated conservatively. A full workbench refresh is
        // preferable to silently retaining stale controls or engine-derived state.
        return HotReloadModule.All;
    }
}

internal readonly record struct HotReloadBatch(long Generation, HotReloadPlan Plan, DateTime QueuedUtc);

internal enum HotReloadUiState
{
    Applying,
    Applied,
    Recovering,
    Failed
}
