# ScreenStudio Windows — Unified Phase 7 Completion

**Date:** 2026-04-12  
**Scope:** Phase 7A through Phase 7D  
**Repository State Reflected:** Current source tree after the completed Phase 7 preview, manual-zoom, and spatial-crop work, including the edited-duration manual-zoom follow-up fix and the current `build-app.ps1` app-build path

## Summary

Phase 7 is complete for the currently intended scope of `7A` through `7D`.

This phase turns the project from an export-driven adjustment workflow into a substantially more editor-like desktop workflow with:

- continuous in-app preview playback
- persistent manual zoom data
- manual zoom authoring inside the export window
- first-class spatial crop editing

Phase 7 remains aligned with the project’s existing architecture:

- edits stay non-destructive
- session-owned authoring data remains separate from recorded source media
- preview and export continue to share the same render path wherever possible
- new authored state is resolved into the existing compositor/export pipeline instead of creating parallel rendering systems

## What Phase 7 Added

### Phase 7A — Continuous Preview Playback

Phase 7A added real timeline playback to the export/editor workflow instead of relying only on one-frame refreshes.

Key files:

- [PreviewPlaybackSession.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\PreviewPlaybackSession.cs)
- [PreviewFrameRenderer.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\PreviewFrameRenderer.cs)
- [ExportWindow.xaml](C:\Coding\screenstudio-windows\src\ScreenStudio.App\ExportWindow.xaml)
- [ExportWindow.xaml.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.App\ExportWindow.xaml.cs)
- [PreviewPlaybackSessionTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\PreviewPlaybackSessionTests.cs)

What the feature does:

- adds play/pause behavior to the export window
- advances the preview playhead over edited timeline time instead of only rendering on demand
- uses `DispatcherTimer` for UI-friendly ticking and `Stopwatch` as the authoritative playback clock
- reuses the existing preview compositing path instead of adding a second renderer
- stops safely at the edited timeline end and invalidates playback when timeline or preview-affecting state changes

Important architectural detail:

- playback is wall-clock-driven rather than frame-step-driven
- preview parity is preserved because playback still routes through the same preview render/compositor path already used for static preview refresh

### Phase 7B — Manual Zoom Keyframe Data Model

Phase 7B introduced a first-class manual zoom document and merged it into the existing zoom-resolution path.

Key files:

- [ManualZoomDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomDocument.cs)
- [ManualZoomRegion.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomRegion.cs)
- [ManualZoomValidator.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomValidator.cs)
- [ManualZoomWindowCompiler.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\PostProcessing\ManualZoomWindowCompiler.cs)
- [ZoomWindowData.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\PostProcessing\ZoomWindowData.cs)
- [ZoomKeyframeGenerator.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\PostProcessing\ZoomKeyframeGenerator.cs)
- [TimelineMapper.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\TimelineMapper.cs)
- [SessionLoader.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\SessionLoader.cs)
- [ExportPipeline.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ExportPipeline.cs)
- [PreviewPlaybackSession.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\PreviewPlaybackSession.cs)
- [ManualZoomIntegrationTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\ManualZoomIntegrationTests.cs)

What the feature does:

- adds a session-owned `manual_zoom_regions.json` document
- stores manual zoom windows in edited timeline time instead of raw source time
- stores zoom framing as normalized source-space rectangles
- compiles manual windows into the shared zoom runtime model
- merges manual and auto-generated zoom behavior through the existing zoom keyframe path
- makes manual zoom take precedence while a manual region is active, while leaving auto zoom active outside manual overlap

Important architectural detail:

- manual zoom is not a UI-only overlay feature; it is part of the preview/export render contract
- `TimelineMapper` is used so click-derived auto zoom remains correctly aligned after trim/cut/speed editing

### Phase 7C — Manual Zoom Authoring UI

Phase 7C added the editing UI required to author manual zoom regions directly in the app.

Key files:

- [ExportWindow.xaml](C:\Coding\screenstudio-windows\src\ScreenStudio.App\ExportWindow.xaml)
- [ExportWindow.xaml.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.App\ExportWindow.xaml.cs)
- [ManualZoomEditOperations.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomEditOperations.cs)
- [ManualZoomAuthoringMath.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomAuthoringMath.cs)
- [ManualZoomDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomDocument.cs)
- [ManualZoomValidator.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomValidator.cs)
- [PreviewFrameRenderer.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\PreviewFrameRenderer.cs)
- [PreviewPlaybackSession.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\PreviewPlaybackSession.cs)
- [ManualZoomEditOperationsTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\ManualZoomEditOperationsTests.cs)
- [ManualZoomIntegrationTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\ManualZoomIntegrationTests.cs)

What the feature does:

- supports add/select/move/resize/delete/clear operations for manual zoom regions
- adds preview-overlay editing so the zoom target region can be moved and resized directly
- keeps geometry constrained to source aspect ratio so authored framing matches actual render behavior
- invalidates and refreshes preview through the shared path instead of introducing a special editing renderer

Important hardening detail:

- the follow-up fix added `EditedDurationMs` to [ManualZoomDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomDocument.cs)
- last-region move and end-resize clamping now use edited duration instead of source duration
- [ManualZoomValidator.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomValidator.cs) defaults missing or zero `EditedDurationMs` to `SourceDurationMs`, preserving compatibility with older `manual_zoom_regions.json`
- [SessionLoader.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\SessionLoader.cs) now initializes the document with real compiled edited duration

This keeps the authoring contract correct whenever slowed or otherwise extended edited timelines diverge from the raw source duration.

### Phase 7D — Spatial Crop Editing

Phase 7D added true crop authoring as an export-time and preview-time composition operation.

Key files:

- [CropRegionSettings.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Models\CropRegionSettings.cs)
- [ExportSettings.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Models\ExportSettings.cs)
- [SourceViewportMapper.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\SourceViewportMapper.cs)
- [OutputLayoutPlan.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\OutputLayoutPlan.cs)
- [OutputLayoutResolver.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\OutputLayoutResolver.cs)
- [FocusRegionResolver.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\FocusRegionResolver.cs)
- [ContentMaskResolver.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ContentMaskResolver.cs)
- [FrameCompositor.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Compositing\FrameCompositor.cs)
- [ExportWindow.xaml](C:\Coding\screenstudio-windows\src\ScreenStudio.App\ExportWindow.xaml)
- [ExportWindow.xaml.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.App\ExportWindow.xaml.cs)
- [MainWindow.xaml.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.App\MainWindow.xaml.cs)
- [FrameCompositorCropTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\FrameCompositorCropTests.cs)

What the feature does:

- adds a normalized full-source crop-region model on export settings
- resolves crop as a real source viewport before compositing
- makes output-layout planning crop-aware
- keeps focus-region and content-mask mapping aligned with the cropped viewport
- supports still preview, playback preview, MP4 export, and GIF export through the same crop-aware contract
- exposes crop enable/reset/numeric editing plus preview-overlay drag/resize authoring in the export window

Important architectural detail:

- crop is static export-time authoring state, not timeline-authored camera motion
- crop is not implemented as a late mask; it changes source sampling and layout resolution
- this preserves correct downstream behavior for overlays and further layout-aware features

Important hardening detail:

- the follow-up stabilization pass addressed invalid startup/reset crop values
- still-preview requests were coalesced to reduce repeated refresh lag during crop/focus/content-mask changes
- webcam capture/session rebind behavior was improved when selection state changed before recording start

## Cross-Cutting Phase 7 Wiring

Phase 7 is best understood as the point where the app gained a real authoring loop instead of relying on repeated export iterations.

### 1. Shared Preview Becomes a Real Editing Surface

[PreviewPlaybackSession.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\PreviewPlaybackSession.cs) turns the preview from a one-shot inspection tool into a stateful session that can:

- play the edited timeline continuously
- stop at timeline boundaries
- invalidate itself when edits change
- remain aligned with the existing compositor/render path

This matters because all later Phase 7 authoring work depends on seeing the result in motion without exporting.

### 2. Session-Owned Manual Camera Intent

[ManualZoomDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomDocument.cs) and related editing/post-processing types add a dedicated authoring layer for manual zoom intent.

That authoring layer is:

- persisted in session data
- expressed in edited-time windows
- resolved through the same zoom engine used by preview and export

This means manual zoom is now first-class project state rather than temporary UI state.

### 3. Source Viewport Control Becomes Explicit

[CropRegionSettings.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Models\CropRegionSettings.cs) and [SourceViewportMapper.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\SourceViewportMapper.cs) add explicit control over what part of the source frame is sampled before layout and compositing.

That is a deeper architectural step than spotlighting or masking because it changes:

- the active source viewport
- the fitted screen mapping
- the coordinate basis used by later overlay resolution

## Output Architecture After Phase 7

After Phase 7, the high-level editing/export model now looks like this:

1. load session metadata and recorded media
2. load or create `timeline_edits.json`
3. load or create `manual_zoom_regions.json`
4. compile edited timeline and establish edited-to-source time mapping
5. load export settings, reusable presets, and crop/focus/mask state
6. resolve output layout and active source viewport
7. resolve cursor presentation, webcam behavior, manual-plus-auto zoom, focus region, and content masks
8. render either:
   - static preview frame
   - continuous playback preview frame
   - export frame sequence
9. composite through the shared compositor path
10. encode final MP4 or GIF with the existing audio/export planning model

This keeps the architecture cohesive:

- Phase 4 still owns edited-time mapping
- Phase 5 still owns destination-aware layout
- Phase 6 still owns preset/focus/mask authoring
- Phase 7 adds preview playback, manual zoom authorship, and source viewport control on top of those existing layers

## UI Additions in Phase 7

[ExportWindow.xaml](C:\Coding\screenstudio-windows\src\ScreenStudio.App\ExportWindow.xaml) and [ExportWindow.xaml.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.App\ExportWindow.xaml.cs) now include:

- play/pause preview controls
- timeline-driven preview playback state wiring
- manual zoom region creation, selection, deletion, clearing, and editing
- direct preview-overlay move/resize interactions for manual zoom framing
- crop enable/reset controls
- crop numeric editing controls
- direct preview-overlay crop editing

Important UX detail:

- preview-affecting edits continue to invalidate the shared preview path instead of diverging into separate editing-only behavior
- the current crop and manual zoom authoring tools are intentionally constrained rather than exposing advanced curve or freeform camera editors

## Key Files Added or Materially Extended in Phase 7

### Phase 7A

- [PreviewPlaybackSession.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\PreviewPlaybackSession.cs)
- [PreviewPlaybackSessionTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\PreviewPlaybackSessionTests.cs)

### Phase 7B and 7C

- [ManualZoomDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomDocument.cs)
- [ManualZoomRegion.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomRegion.cs)
- [ManualZoomValidator.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomValidator.cs)
- [ManualZoomEditOperations.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomEditOperations.cs)
- [ManualZoomAuthoringMath.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomAuthoringMath.cs)
- [ManualZoomWindowCompiler.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\PostProcessing\ManualZoomWindowCompiler.cs)
- [ZoomWindowData.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\PostProcessing\ZoomWindowData.cs)
- [ManualZoomEditOperationsTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\ManualZoomEditOperationsTests.cs)
- [ManualZoomIntegrationTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\ManualZoomIntegrationTests.cs)

### Phase 7D

- [CropRegionSettings.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Models\CropRegionSettings.cs)
- [SourceViewportMapper.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\SourceViewportMapper.cs)
- [FrameCompositorCropTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\FrameCompositorCropTests.cs)

### Cross-Phase Modifications

- [ExportWindow.xaml](C:\Coding\screenstudio-windows\src\ScreenStudio.App\ExportWindow.xaml)
- [ExportWindow.xaml.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.App\ExportWindow.xaml.cs)
- [PreviewFrameRenderer.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\PreviewFrameRenderer.cs)
- [ExportPipeline.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ExportPipeline.cs)
- [ZoomKeyframeGenerator.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\PostProcessing\ZoomKeyframeGenerator.cs)
- [OutputLayoutResolver.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\OutputLayoutResolver.cs)
- [FrameCompositor.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Compositing\FrameCompositor.cs)
- [ExportSettings.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Models\ExportSettings.cs)

## Validation Surface

Relevant tests touched or added across this phase:

- [PreviewPlaybackSessionTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\PreviewPlaybackSessionTests.cs)
- [ManualZoomEditOperationsTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\ManualZoomEditOperationsTests.cs)
- [ManualZoomIntegrationTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\ManualZoomIntegrationTests.cs)
- [FrameCompositorCropTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\FrameCompositorCropTests.cs)
- [OutputLayoutResolverTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\OutputLayoutResolverTests.cs)
- [FocusRegionResolverTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\FocusRegionResolverTests.cs)
- [ContentMaskResolverTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\ContentMaskResolverTests.cs)
- [ExportPresetStoreTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\ExportPresetStoreTests.cs)
- [ExportAudioPlanBuilderTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\ExportAudioPlanBuilderTests.cs)

Verification results recorded for the current Phase 7 baseline:

- `dotnet build src\ScreenStudio.Core\ScreenStudio.Core.csproj -c Debug --nologo` passed
- `dotnet test tests\ScreenStudio.Core.Tests\ScreenStudio.Core.Tests.csproj -v minimal` passed
- passing tests: `252/252` on `net9.0-windows10.0.19041.0`
- passing tests: `252/252` on `net10.0-windows10.0.19041.0`

App verification status:

- app build verification now runs through [build-app.ps1](C:\Coding\screenstudio-windows\build-app.ps1)
- [build_test_verification_commands.txt](C:\Coding\screenstudio-windows\build_test_verification_commands.txt) now defines the expected verification sequence as:
  - core build
  - `.\build-app.ps1`
  - full core test run
- manual runtime verification in Visual Studio / real app execution still remains the final acceptance path for WinUI interaction behavior

## Phase 7 Status

**Phase 7A through Phase 7D are complete in implementation and reflected in the current codebase.**

This means the project now has:

- continuous composited preview playback
- persisted manual zoom project data
- manual zoom authoring inside the app
- spatial crop authoring with crop-aware preview/export parity

For the currently accepted scope, Phase 7 can be treated as complete through `7D`.

`7E` remains deferred and is now the next planned roadmap item rather than part of this completion milestone.

## What Phase 7 Unlocks Next

With Phase 7 complete through 7D, the app now has the core editor-like control surfaces needed to support the next layer of product work.

Most importantly, Phase 7 unlocks:

- imported-video workflows without requiring a recording-origin-only assumption
- later performance work on a more realistic editor/export pipeline
- more advanced authored presentation controls on top of a now-stable preview and viewport model

That is why the next roadmap item can focus on existing video import rather than continuing to backfill basic editing interaction.
