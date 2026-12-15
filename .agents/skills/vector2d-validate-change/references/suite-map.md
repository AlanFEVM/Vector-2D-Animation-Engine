# Validation Suite Map

## Minimum Matrix

| Changed behavior | Required suite |
| --- | --- |
| Any `native/` C# | `Build` |
| Project graph, timeline, Cels, keyframes, tween, snapshots, instances, masks, persistence, composition | `Timeline` |
| Pressure sampling/smoothing or pressure brush commit | `Pressure` |
| Drawing tools, freehand, brush/mixing, topology, hit testing, Boolean/merge/materialize, Bezier geometry | `Freehand` |
| Stress generation, spatial index, deterministic parallel or composition batching/performance | `Stress` |
| Stage interaction, Direct2D/GDI, LOD, underlay, renderer caches, reference 3D/cameras, hot-reload render routing | `Render` |
| Explicit GPU optical shading, pixel comparison, swap-chain resize/presentation | `GpuOptics` plus affected `Render` checks |
| Focused large-selection frame-time and spike budgets | `SelectionPerf` (also reached by `Render`) |
| Realistic-scale (50–1,000 mixed objects with layer effects) pan/zoom/drag/playback frame-time data at 1080p and 4K | `RealisticInteraction` |
| Large bitmap placement storage, Cel indexing, composition reuse, terrain batches, camera and timeline editing or Minecraft export | `Minecraft` plus affected suites above |
| Source launcher, dotnet watch, restart-token or development-launcher behavior | `Launcher` |
| `release-manager/`, release manifest/version sources, distribution bootstrap, or publishing scripts | `Release` |
| Non-Stage panel/control layout | affected build suite plus UI screenshot/manual matrix |
| Visible Stage/spatial behavior | functional suite plus real-HWND/manual check |

`Build` is implied before native benchmark suites unless `-NoBuild` is set. `Release` builds the Release Manager and runs disposable formal-package validation; it does not replace affected native functional suites.

## Worker limits and measurements

Suites always run in order under the repository lock. The runner defaults to half the available logical processors, rounded down and clamped to 1–4. `-Workers 1` preserves serial order. Only `Timeline`, `Freehand` and `Pressure` accept additional workers (`--workers 2` through `--workers 8` after the native argument). Direct native calls default to one. Shared state, UI, rendering, GC and performance checks stay outside independent batches. A failed batch joins running cases before returning the failure.

`-Plan` shows the requested limit and each step's limit. Compare `DurationMilliseconds` on the same build, suites and machine with `-Workers 1` and the candidate limit. Inspect `Results[].Batches` for completed counts, actual peak concurrency and the slowest case. Batch diagnostics do not change performance budgets.

The separate PowerShell 7 scanner `scripts/test-fla-import.ps1 -Source <file-or-folder> -OutputDirectory <new-folder> -AnimationOnly -Workers 2` uses the same repository lock and one isolated STA process per file. The automatic limit is half the logical processors clamped to 1–2, with a manual range of 1–8. Use one worker for large files under memory pressure. Omit `-AnimationOnly` for the regular importer. Inspect `results.csv` in inventory order and `summary.json` for timings, build identity and failures.

## CLI Entry Points

| Suite | Native argument | Main coverage |
| --- | --- | --- |
| `Timeline` | `--bench-timeline` | project graph, assets/persistence, layers/Cels, frame commands, tween, composition |
| `Pressure` | `--bench-pressure` | pressure brush sampling and continuity |
| `Freehand` | `--bench-freehand` | tools, freehand/brush, Bezier, topology, fill/materialize/merge |
| `Stress` | `--bench` | large deterministic build, spatial queries, order, batching, composition budgets |
| `Render` | `--bench-render` | shared geometry, Stage interaction, hot reload, Direct2D/GDI, cache/LOD, reference views |
| `GpuOptics` | `--bench-gpu-optics` | hardware GPU/CPU optical comparison, alpha, resize/presentation; requires a hardware Direct3D device |
| `SelectionPerf` | `--bench-selection-perf` | focused large-selection frame-time and spike budgets |
| `RealisticInteraction` | `--bench-realistic-interaction` | diagnostic frame-time table for 50/200/500/1,000 objects at 1080p and 4K across pan, zoom, selection drag and playback |
| `Minecraft` | `--bench-minecraft` | Minecraft terrain playback, camera and playhead interactions, cross-document layer editing, mixed artwork and effects, Direct2D seam capture, PNG export, and MP4 with FFmpeg |

`All` includes `GpuOptics`; unsupported hardware is a failure, not a skipped pass. `SelectionPerf` is available separately but is not repeated by `All`, because `Render` already calls it. `RealisticInteraction` is a measurement entry point and does not fail on an over-budget tier; it prints `budget_met` per action for comparison. `--bench-collision` remains an external-fixture manual probe.

`All` also includes `Minecraft`. Its time budgets always fail the suite when exceeded. Run it serially on a Windows desktop with the Minecraft extension and hardware Direct2D. Record the actual viewport and renderer. The interactive P95 target is 33.3 ms at 30 fps. The logs include first, average and maximum times, and independent budgets for playback gaps, single actions and export. The MP4 case runs when FFmpeg is installed. Set `VECTOR_BENCH_MINECRAFT_SCRUB_PROJECT` to a local `.v2d` document to add camera and playhead checks on real terrain. The package is loaded for measurement without saving it.

The [bitmap evidence check](../scripts/assert-bitmap-regression.ps1) runs for `Minecraft` including `All` and `-NoBuild`. Selected-camera wheel and pan must draw all 30,721 objects. The 960×540 camera capture must draw all 30,724 objects throughout 24 edits. Both require hardware rendering, zero warm terrain rebuilds/uploads, P95 ≤ 33.333 ms and maximum ≤ 100 ms. Missing samples, missing editability checks or failed Stage/PNG seam checks fail validation even with a successful native exit code. Run `test-validation-runner.ps1` after changes to this check.

`GpuOptics` rejects `VECTOR_BENCH_SCENE_PERFORMANCE=1`: that variable replaces the optical checks with a separate manual scene benchmark. The GPU colour delta is currently diagnostic; only its existing assertions are enforced. A successful suite does not establish a new colour-error tolerance.

See [benchmark-map.md](benchmark-map.md) for the partial-to-entrypoint map.

## Failure Interpretation

1. Record command, exit code, and first build error/exception.
2. Locate the failing method in the benchmark map and inspect its callers.
3. Check whether another entry point shares the same regression.
4. Compare with the pre-change dirty baseline when feasible; otherwise report uncertainty.
5. Never waive a failure only because it appears outside the nominal feature area.

With `-EnforcePerformanceBudget`, any output line ending in `_budget_met=false` (allowing trailing whitespace) fails validation even if the native process exits zero. Without the switch, these markers fail `Minecraft` and produce warnings and `PassedWithWarnings` for other suites. Existing in-process budget assertions remain mandatory in either mode.

Every run emits a final JSON summary, including on failure, with per-step `Passed`, `PassedWithWarnings`, `Failed` or `NotRun`, elapsed time, benchmark exit code and failure/budget details. `-Plan` uses `Planned` and executes nothing. The default remains fail-fast; `-ContinueOnFailure` continues subsequent suites serially but still fails the overall run. Native build failure always stops the run to avoid testing stale binaries. Results are suite-level: a failing assertion can still prevent later cases within that suite from running.
