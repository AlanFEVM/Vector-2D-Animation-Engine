# Editable bitmap composition

User gestures, extensions and MCP edits go through the same model commands. Keep cache decisions inside the engine. A new tool supplies the changed content and its revisions. It must never clear all renderer caches on every pointer event or suppress revision updates to force reuse.

## Data and ownership

- `BitmapObjectStore` shares immutable full-image payloads and uses copy-on-write pages. Copy mutable contours for each owner. Read `VectorSceneSnapshot.BitmapObjectView` on hot paths. The legacy `BitmapObjects` dictionary materializes the entire snapshot for serialization or interchange.
- Use `VectorScene.GetCelObjectIndices` with the layer and held source frame. Preserve hidden placements, selection remaps, F6 and Auto Key ownership. Verify earlier exposures after edits and undo.
- `SceneCompositionBuilder.TryAppendCompositeBitmaps` retains ordered source placements and owner, pose and material ranges. Keep original image IDs, per-object geometry, editable transforms and grid keys. Never persist a flattened preview in their place.

## Cache decisions

`PrepareBlockTiles` checks eligibility and isolation for each draw. `ClassifyBlockTileChange` and `CanReuseBlockTiles` in `Direct2DStageRenderer.BlockTileInvalidation.cs` own reuse for the editor and shot renderer.

| Change | Required behavior |
| --- | --- |
| Pan or zoom with the same content key | Compare the key and update the view. Avoid scanning placements, rebuilding terrain or uploading textures. Preserve periodic source probes and stationary refresh. |
| Replacement underlay or artwork Cel, pose or color | Verify host membership or `DescribeShotLayers` including ordered terrain identity, active exposure, masks and pass boundaries. Rebind only after source validation. Draw ordinary artwork in its actual layer order. Use `WithPoseOverrides` for sparse parallax. |
| Changed block appearance, placement, grid, layer structure, sampling or device | Revalidate affected passes. Transfer resources only after exact descriptor comparisons. Release device resources on reset. Use the full renderer for unsupported content. |

Keep new cache dependencies in the key by default. Prove equivalence before allowing reuse. Preserve texture filtering, alpha, lighting, clipping, depth, both camera workspace modes, export and software fallback.

## Acceptance

Follow the root regression rules and [suite map](../../vector2d-validate-change/references/suite-map.md). Include `Minecraft` for these paths. Run `test-agent-workflow.ps1` for static architecture checks. `invoke-validation.ps1` checks actual metrics against [independent limits](../../vector2d-validate-change/scripts/assert-bitmap-regression.ps1). Keep the warm-up separate, count the first measured interaction and report all failed budgets. Add cases for newly supported combinations, including both reuse and forced invalidation.
