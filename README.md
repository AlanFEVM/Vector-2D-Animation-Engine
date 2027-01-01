# Vector 2D Animation Engine

The source version is set in [Directory.Build.props](Directory.Build.props). See the [documentation index](docs/README.md) for the current guides and [release history](docs/README.md#release-history).

Native Windows desktop prototype for a large-scale 2D vector animation engine. The workbench combines Adobe Animate-style drawing and timeline workflows with a dense WinForms desktop UI and Direct2D rendering.

## Documentation

- [Current User Guide](docs/USER_GUIDE.md): product workflows, shortcuts, behavior, troubleshooting, and limitations.
- [Release Manager](docs/RELEASE_MANAGER.md): version creation, bilingual release-note management, visibility, and formal publishing.
- [Documentation Index](docs/README.md): current documentation and versioned release history.
- [Agent Guide](AGENTS.md): repository workflow and validation rules.

The user guide describes the current source tree. Versioned release notes describe only the corresponding formal package.

## Development Run

Source development requires the stable .NET 8 SDK selected by `global.json`, stable Rust for Windows MSVC (including Cargo), and the Visual Studio C++ build tools. Both Debug and Release build the [FLA importer](tools/q0fla/README.md). Its first build needs access to GitHub and crates.io.

On Windows, the build uses Cargo from `PATH` first. If needed, it looks in `%CARGO_HOME%\bin` and then `%USERPROFILE%\.cargo\bin` for `cargo.exe`. Only the importer build receives the extra directory.

The renderer has two optional build accelerators. On Windows x64, MSVC compiles
[`blur.c`](render-core/kernels/blur.c) into `Vector2D.Kernels.dll` next to
`Vector2D.RenderCore.dll`. The bridge pins separate source and destination planes
for one synchronous axis pass. A missing library or an unsupported architecture
selects the managed implementation. Set `VECTOR_DISABLE_NATIVE_KERNELS=1` before
starting the process to compare that path, or build with `-p:BuildNativeKernels=false`.

When Windows SDK 10 provides `fxc.exe`, the build embeds the six Direct3D 11
compute shader variants from [SymbolFilters.hlsl](native/Rendering/SymbolFilters.hlsl).
Without FXC, or with `-p:PrecompileFilters=false`, the compositor compiles the same
source on demand. Quantized Flash blur uses shared-memory prefix sums for wide
kernels. Unquantized blur preserves its original floating-point accumulation order.
The existing CPU fallback handles unavailable devices and failed GPU work.

```powershell
scripts\publish-development-launcher.ps1
.\VectorAnimationEngine.exe
```

The repository-root `VectorAnimationEngine.exe` is exclusively the ignored development launcher. It starts non-interactive `dotnet watch` with module hot reload, restores the first build when needed, and preserves the open project, selection, frame, and view across supported workbench reloads. Restart the development app after structural edits that hot reload cannot apply.

Equivalent source commands:

```powershell
dotnet run --project launcher\VectorAnimationEngine.Launcher.csproj
.\VectorAnimationEngine.exe --no-hot-reload
```

Install the pinned SDK when it is missing:

```powershell
winget install --id Microsoft.DotNet.SDK.8 --exact --silent --accept-package-agreements --accept-source-agreements --disable-interactivity
```

The app starts with an empty project, one Symbol, and one visible layer. Use the `Stress` validation suite (`--bench`) for the generated stress fixture.

Codex and other MCP clients can connect to the running editor after enabling **Settings → Codex / MCP**. The default Streamable HTTP address is `http://127.0.0.1:43521/mcp/`; state, tools, settings, playback and project commands are discoverable through MCP. Write access is a separate setting. See the [connection instructions and tool catalogue](docs/USER_GUIDE.md#codex--mcp-接口).

## Product Overview

### Workspaces And Content Model

- `Basic Drawing` edits reusable Symbols, drawing layers, Cels, vector geometry, text, materials, and nested Symbol instances.
- `Scene & Animation` assembles Symbol instances without copying source geometry and includes animation timing controls for FPS, loop state, playback range, and keyframe workflows.
- Symbol and scene timelines use stable layer tracks. A Symbol layer can contain local Cel geometry and nested instances; a scene layer can contain multiple scene instances.

### Drawing And Editing

- Shape, Line, Pen, Simple Pen, Pencil, Brush, Pressure Brush, Mixing Brush, Text, Fill, Ink Bottle, Eyedropper, Gradient, and Eraser tools share the Stage interaction and undo model.
- Pencil produces editable open Bezier strokes with `0-100%` smoothing. Fill and stroke topology supports intersections, partial marquee materialization, editable anchors, and connected boundary updates.
- Mixing Brush computes Optical or Pigment color in real time and commits a baked vertex-color triangle region. Repeated topmost regions on the same layer and Cel can merge; hit testing, marquee selection, transforms, deletion, and Fill erasing operate on actual painted connected islands. Legacy trajectory payloads remain load/render compatible.
- Free Transform supports corner and edge scaling, four-corner rotation, edge skew, and a movable focus. The `Use Shift for proportional scaling` operation preference in Settings chooses the default scaling mode: on (the default) scales freely and holding `Shift` preserves the aspect ratio; off scales proportionally and holding `Shift` allows free scaling. Corner and edge handles use the same rule, and Shift temporarily reverses the mode during a drag.
- Stage `Ctrl+A` selects only current-frame visible, unlocked content. Basic Drawing prioritizes local objects and falls back to visible nested instances; Scene & Animation selects visible editable scene instances.

### Layers, Materials, And Timeline

- Drawing layers support folders, masks, visibility, locking, Outline, color identification, opacity, and 27 blend modes. Masks clip before isolated folder or scene-layer blending.
- The combined layer/timeline strip supports populated and blank keys, held exposures, rectangular frame selection, layer reordering, onion skin, Cel clipboard operations, and Adobe Animate-style F5/F6/F7 commands.
- Classic tween supports either one compatible local vector object at each endpoint or exactly one nested Symbol instance on an otherwise geometry-free Symbol layer. Shape tween supports local vector content only and may match different endpoint object counts.
- Tween spans support removal, endpoint-driven recalculation, solid and gradient color interpolation, and a monotone easing-curve editor with animated anchor add, move, and delete feedback.
- Auto Key materializes the current frame before edits when enabled. When disabled, edits target the held exposure source rather than inserting an implicit key at the playhead.

### Scenes, Assets, And Persistence

- Symbols can recursively instance other Symbols with project-level self-reference and cycle rejection. Scene and underlay composition retain root provenance for selection and editor navigation.
- Vault provides search, tag filtering, real-geometry hover previews, contextual tag assignment, and drag placement. Assigned tags appear as colored trailing dots; hovering shows all assigned tag names.
- `Import SVG...` or Stage file drop imports one SVG as a single whole object. `Break Apart` converts supported SVG content, text, or nested instances into local vector geometry when conversion is valid. On a placed bitmap it creates an editable fill that keeps the image as its texture.
- The default `.v2d` package contains the same manifest and data as a folder project. For a folder project, keep the `.v2dProject` manifest, `.Vault` assets and `.TimeLine` files together. The store checks paths, IDs, references, limits and hashes. Images and SVG assets have managed copies.
- Use **File → Export Animation** to render a scene or the current Symbol. A packaged project preserves editable data. See the [user guide](docs/USER_GUIDE.md) for output formats and encoder requirements.

### Rendering And Scale

- WinForms owns the desktop shell. The Stage uses Direct2D hardware rendering with a GDI fallback, render-order-aware selection overlays, low-zoom LOD summaries, and cached composition previews.
- The fixed unit model is `1 px = 25 vu` and `1 pt = 0.5 px = 12.5 vu`.
- The target workload is 1,000+ layers, 100,000+ local vector objects, and 100,000,000+ virtual primitives represented by complexity metadata.

## Architecture

```text
native/App/              Windows entry point, settings, diagnostics, MCP, project I/O, export and benchmarks.
  Import/                Animation bundles and validation of embedded SVG images.
  Import/Flash/          Editor import, XFL and q0fla readers, Adobe bridges and legacy conversion.
  ProjectPackageStore.cs Single-file .v2d container and managed workspace.
  ProjectVaultStore.cs   Folder manifest, .Vault, .TimeLine, checksums and recovery.
native/Engine/           Project model, timeline, packed geometry, snapshots and composition.
  SceneCompositionMaskClip.cs  Mask targets shared by the editor, export and interaction tests.
native/Rendering/        Stage control plus Direct2D/GDI rendering.
native/UI/               WinForms workbench and reusable controls.
native/Extensions/       Native integration, MC editing tools and textures.
render-core/             Reusable render operations and optional native kernels.
tools/q0fla/             Rust command-line importer used to open FLA documents.
extensions/Contracts/    Versioned surface-effect contract shared by host and module.
extensions/MinecraftScene/ Independently versioned MC weather module. See docs/RELEASE_MANAGER.md.
assets/branding/         Application artwork and icon.
launcher/                Source development and hot-reload coordinator.
distribution-launcher/   Stable single-EXE bootstrap.
release-manager/         Themed source release and release-note management tool.
release/                 Bilingual release-notes.json used by the release tooling.
scripts/                 Launcher, publishing, import checks and documentation captures.
  fla/                   Standalone interaction probe and its build target.
docs/                    Current guides, manual, Starlight encyclopedia, design records and releases.
wiki/                    Separate Markdown reference with its own navigation and search.
DemoProject/, demo2/     Sample project data.
TestCase/, svgTest/      Local test material and SVG examples.
.agents/                 Repository-specific Agent and validation workflows.
```

`VectorScene.BuildLayerHierarchy` keeps flat drawings in their original order. For grouped drawings, it indexes only folder and mask IDs during traversal. `TimelineStrip` reuses visible selection blocks across paints, `HierarchyPanel` delays hidden-tree work, and `LibraryVaultPanel` groups assets by folder when rebuilding a category. See the [UI contracts](docs/UI_COMPOSITION.md#大工程中的面板刷新) for invalidation and interaction rules.

The editor and [FLA interaction probe](scripts/test-fla-interaction.ps1) both use [FlashProjectImport](native/App/Import/Flash/FlashProjectImport.cs). The [batch scanner](scripts/test-fla-import.ps1) uses the stricter XFL reader. See [Flash import checks](docs/README.md#flash-import-checks) for the scope of each result.

The model stores scene data in packed arrays, uses spatial indices and deterministic parallel batches for large workloads, and retains complex vector topology on the CPU. Direct2D caches and rasterizes stable content while interaction overlays remain independently updatable. If Direct2D initialization fails, the Stage continues through GDI.

UI components can be composed from source using flat section lists in
`MainForm.UiComposition.cs`. See [UI composition](docs/UI_COMPOSITION.md) for the
layout API, component state/event contracts, and examples for AI-assisted changes.
The same document records shared inspector module titles and boundaries in `InspectorModuleStyle`, used by `LayerBlendModePanel` and `MaterialEditorPanel`.

## Validation

Use the repository validation entry point so builds and benchmarks share the cross-process validation lock:

```powershell
.agents\skills\vector2d-validate-change\scripts\invoke-validation.ps1 -Suite Build
.agents\skills\vector2d-validate-change\scripts\invoke-validation.ps1 -Suite Timeline
.agents\skills\vector2d-validate-change\scripts\invoke-validation.ps1 -Suite Freehand
.agents\skills\vector2d-validate-change\scripts\invoke-validation.ps1 -Suite Render
.agents\skills\vector2d-validate-change\scripts\invoke-validation.ps1 -Suite Stress -EnforcePerformanceBudget
.agents\skills\vector2d-validate-change\scripts\invoke-validation.ps1 -Suite GpuOptics
.agents\skills\vector2d-validate-change\scripts\invoke-validation.ps1 -Suite SelectionPerf
```

The repository has no separate test project or CI pipeline. `native/App/Benchmark*.cs` supplies the focused CLI regression harness. Use a source build for `--bench` and `--bench-*`. The formal packaging script sets `IncludeBenchmarks=false` to keep these development tools out of the single EXE.

`All` includes hardware-required GPU optics checks and `Minecraft`. `Render` also covers selection performance. Run `RealisticInteraction` separately to measure pan, zoom, selection drag and playback. Each run emits a final JSON summary, including failed and unexecuted steps. Use `-ContinueOnFailure` to collect subsequent suite results serially (native build failure still stops execution), and `-EnforcePerformanceBudget` for strict performance acceptance. Without strict enforcement, failed budget markers are reported as `PassedWithWarnings`. `-Plan` only lists planned work and does not establish a pass. Follow the repository's regression-approval rules before executing product suites.

Runner control-flow checks can be run independently with `.agents\skills\vector2d-validate-change\scripts\test-validation-runner.ps1`; these use a mocked dotnet command in a temporary workspace and never build or run the product.

Shared assertions, fixture cleanup, reflection lookup and sampling live in `Benchmark.RegressionHelpers.cs`; feature partials retain their test cases and measurement loops. Use the [benchmark map](.agents/skills/vector2d-validate-change/references/benchmark-map.md) to select suites. `--bench-collision` is a manual project-specific probe, not part of the standard validation suites.

## Release Packaging

Every formal Windows release is one replaceable EXE:

```powershell
scripts\run-release-manager.ps1
scripts\publish-single-exe.ps1
```

Use the themed Release Manager for normal version creation, bilingual release-note editing, in-app visibility, preview, and publishing. The PowerShell command remains the non-interactive entry and rejects version metadata or release-note mismatches. See [Release Manager](docs/RELEASE_MANAGER.md).

```text
VectorAnimationEngine-<version>-win-x64.exe
```

Formal output belongs only under `artifacts\release` or an explicitly supplied empty release directory. Never copy a release package over the repository-root development launcher.

The formal EXE embeds the full `.V2DEngine` archive compressed with Windows LZMS, including the offline FLA importer and its license. Publishing checks the actual EXE size and SHA-256 without a fixed size cap. The bootstrap self-test imports a small FLA using the extracted helper.

On launch, the bootstrap atomically refreshes the external `.V2DEngine` directory. It reuses a valid external `.Runtime` or downloads the matching Microsoft .NET 8 Core and Windows Desktop x64 runtimes, verifies their SHA-512 hashes, and installs them atomically. Replacing the EXE updates the engine. Installed extension packages, `.Runtime`, logs, projects, and user data remain external.

In **Publish**, check plugins to embed in the engine, or choose **Plugins only** for individual `.V2DPlugin` files. For example, run `scripts\publish-single-exe.ps1 -Package Plugins -PluginIds "example.dusk,example.layer-tools"`. The [plugin SDK](extensions/PluginSdk/README.md) describes the manifest and source folders. Existing ZIP plugins remain importable.

## Logs

- Development launcher: `logs/launcher.log`, rotated to `logs/launcher.previous.log` at 8 MiB.
- Native application: `logs/native-yyyyMMdd-HHmmss-pidN.log`.
- Formal bootstrap: `logs/bootstrap.log` beside the packaged application.

The logs capture startup, hot-reload build diagnostics, runtime acquisition, Direct2D fallback, unhandled UI exceptions, and process failures.

## Repository Workflow

Keep completed features and fixes in local git history with concise commits. Agent-assisted work follows [AGENTS.md](AGENTS.md): preserve pre-existing changes, assign one writer to shared hotspots, serialize validation, and keep generated runtime or release artifacts out of source diffs.
