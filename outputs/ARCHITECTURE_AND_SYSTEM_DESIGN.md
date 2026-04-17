# ScreenStudio Windows - Architecture and System Design

## Document Purpose

This document describes the implemented architecture of the repository after the completed post-V2 program through Phase 14B.

It focuses on:

- subsystem boundaries
- session persistence contracts
- recording/runtime flow
- session loading and compatibility behavior
- preview/export reconstruction
- export-engine-v2 staging and concurrency

It is written from code-backed repository state, not roadmap intent.

## Current Baseline

The system now consists of:

- a WinUI 3 desktop shell in `ScreenStudio.App`
- a capture, session, editing, preview, export, and compositing core in `ScreenStudio.Core`
- a folder-backed session model that supports legacy sessions plus additive runtime/media manifests
- a unified recording path that now supports imported-video sessions, true region recording, segmented pause/resume runtime, and staged/concurrent export

The implemented baseline includes:

- V1 foundation through Phase 6
- V2 work through Phase 11E
- V3 work through Phase 14B

## Architectural Principles

### 1. Session artifacts are the source of truth

The application records or imports media into a session folder, then reloads that folder for preview and export. Final rendering does not depend on transient in-memory recording state.

### 2. Capture and presentation remain deliberately separate

The recording path captures source media and telemetry:

- primary screen media
- optional webcam media
- optional system audio and microphone audio
- cursor, click, and keyboard telemetry

The preview/export path decides presentation:

- layout
- zoom
- cursor behavior
- click behavior
- webcam framing
- audio shaping and timing
- output dimensions and crop

### 3. Preview and export share one mental model

Preview and export both:

- load through the same session contracts
- compile the same timeline state
- map edited time back to source time through the same logic
- resolve the same authored documents and settings
- composite through the same render model

This is why the repository could add preview audio, segmented pause/resume support, and export concurrency without inventing separate truth models.

### 4. New capabilities are usually additive documents, not migrations

The repository favors small additive JSON contracts over destructive session migrations. Examples now include:

- `initial_export_settings.json`
- `recording_lifecycle.json`
- `recording_runtime.json`
- `session_capabilities.json`
- `media_sources.json`

Older sessions remain readable even when those files do not exist.

### 5. Concurrency follows explicit ownership

The export-engine-v2 work did not start by “just adding threads.” It first made decode/composite/encode ownership explicit, then layered concurrent worker execution on top of that stage model.

## Top-Level System Model

```mermaid
flowchart TD
    UI["WinUI Shell<br/>ScreenStudio.App"] --> MW["MainWindow"]
    UI --> EW["ExportWindow"]
    MW --> TRAY["SystemTrayController"]
    MW --> PAL["CommandPaletteDialog"]
    MW --> LIB["SessionLibraryDiscoveryService"]
    MW --> RS["RecordingSession"]
    MW --> PICK["RegionPickerWindow"]

    RS --> SC["ScreenCaptureEngine"]
    RS --> WC["WebcamCapture"]
    RS --> AUDIO["System / Mic Audio Capture"]
    RS --> INPUT["Cursor / Click / Keyboard Tracking"]
    RS --> WRITER["SessionOutputWriter + Session artifacts"]

    WRITER --> SESSION["Session Folder"]

    SESSION --> LOAD["SessionLoader"]
    LOAD --> PREVIEW["PreviewFrameRenderer + PreviewPlaybackSession"]
    LOAD --> EXPORT["ExportPipeline"]

    PREVIEW --> AUDIOPREV["PreviewAudioMixCache + PreviewAudioSession"]
    PREVIEW --> EDITS["Timeline + authored documents"]
    EXPORT --> EDITS
    EXPORT --> AUDIOPLAN["AudioExportPlanBuilder"]
    EDITS --> RESOLVE["Resolvers + render settings"]
    RESOLVE --> COMP["FrameCompositor"]
    EXPORT --> STAGES["Decode / Composite / Encode stages"]
    STAGES --> OUT["MP4 / GIF output"]
    AUDIOPLAN --> OUT
```

## Solution Structure

```text
src/
  ScreenStudio.App/
    MainWindow.xaml(.cs)
    ExportWindow.xaml(.cs)
    RegionPickerWindow.xaml(.cs)
    CommandPalette/
    Interop/
    Shell/

  ScreenStudio.Core/
    Audio/
    Capture/
    Clock/
    Compositing/
    Cursor/
    Editing/
    Encoding/
    Export/
    Models/
    PostProcessing/
    Presets/
    Session/

tests/
  ScreenStudio.Core.Tests/
```

## App Shell Architecture

## `MainWindow`

`MainWindow` is the recording-side shell and session-entry surface.

Its current responsibilities include:

- capture-target selection
- pre-record project settings
- region-pick launch and handoff
- session-library browsing and reopen flows
- import existing video
- export/import package entry points
- global recording command routing
- tray integration and close-to-tray behavior
- command-palette actions for shell/session/recording flows

Important files:

- [MainWindow.xaml.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.App\MainWindow.xaml.cs)
- [MainWindow.xaml](C:\Coding\screenstudio-windows\src\ScreenStudio.App\MainWindow.xaml)

### MainWindow design constraints

- tray actions, hotkeys, buttons, and command palette reuse the same guarded recording/open/export flows
- the shell does not maintain a second recording subsystem
- session library truthfulness is derived from loader/discovery/session-state rules, not optimistic UI assumptions

## `RegionPickerWindow`

The region picker is a bounded pre-record UX seam rather than a separate capture engine.

Important files:

- [RegionPickerWindow.xaml](C:\Coding\screenstudio-windows\src\ScreenStudio.App\RegionPickerWindow.xaml)
- [RegionPickerWindow.xaml.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.App\RegionPickerWindow.xaml.cs)
- [DisplayMonitorCatalog.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.App\DisplayMonitorCatalog.cs)

Current behavior:

- MainWindow is temporarily excluded from capture
- the app captures a frozen desktop snapshot
- the picker renders that snapshot with a dim overlay
- the selected region is persisted as capture intent and later consumed by the capture engine

This avoids trying to build a transparent always-live recording overlay while still giving the user a direct on-screen region workflow.

## `ExportWindow`

`ExportWindow` is the post-record authoring surface.

Its current responsibilities include:

- session bootstrap from `SessionLoader`
- preview playback and seeking
- preview audio and waveform display
- export-settings mutation
- timeline editing
- manual zoom authoring
- webcam layout authoring
- cursor visibility authoring
- segment-volume authoring
- typing-burst suggestion review
- reusable preset flows
- copy-current-frame
- export orchestration and status display
- command-palette actions for preview/export workflows

Important files:

- [ExportWindow.xaml.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.App\ExportWindow.xaml.cs)
- [ExportWindow.xaml](C:\Coding\screenstudio-windows\src\ScreenStudio.App\ExportWindow.xaml)

## Session Model

## Legacy and additive session artifacts

The repository still supports legacy sessions centered on fixed file names such as:

- `screen.mp4`
- `webcam.mp4`
- `system_audio.wav`
- `mic_audio.wav`

Newer capabilities are expressed through additive documents:

- `initial_export_settings.json`
- `recording_lifecycle.json`
- `recording_runtime.json`
- `session_capabilities.json`
- `media_sources.json`

Supporting files:

- [SessionProjectSettingsDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\SessionProjectSettingsDocument.cs)
- [RecordingRuntimeDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\RecordingRuntimeDocument.cs)
- [SessionCapabilitiesDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\SessionCapabilitiesDocument.cs)
- [SessionMediaSourcesDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\SessionMediaSourcesDocument.cs)

### Compatibility rules

- older sessions still open without migration
- missing newer files degrade capability only
- corrupt newer runtime metadata should not destroy older-session readability
- imported sessions and packaged sessions are normalized back into the same folder-backed session model

## Recording Architecture

## `RecordingSession`

`RecordingSession` remains the main recording orchestrator.

Important file:

- [RecordingSession.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\RecordingSession.cs)

It coordinates:

- session-folder creation
- capture-engine lifetime
- optional webcam lifetime
- audio capture lifetime
- input telemetry capture
- encode finalization
- runtime/media artifact persistence

### Runtime evolution through V3

The current recording architecture now supports four meaningful shapes without splitting into different products:

1. legacy single-span continuous sessions
2. imported-video sessions
3. true region-bounded sessions
4. segmented pause/resume sessions

This is enabled by:

- [RecordingCaptureIntentContract.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\RecordingCaptureIntentContract.cs)
- [RecordingRuntimeDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\RecordingRuntimeDocument.cs)
- [SessionMediaSourcesDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\SessionMediaSourcesDocument.cs)

### Recording lifecycle and truthfulness

The runtime now persists:

- session-owned export defaults at start
- lifecycle marker truth during start/record/finalize
- runtime-v2 logical span truth
- incremental media/capability/runtime state while recording

That allows the session library to distinguish:

- cleanly finalized sessions
- incomplete or interrupted sessions
- newer segmented sessions that are missing required artifacts

## Capture Architecture

## `ScreenCaptureEngine`

Important file:

- [ScreenCaptureEngine.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Capture\ScreenCaptureEngine.cs)

Key characteristics:

- Windows Graphics Capture over D3D11
- reusable staging textures and preview callback path
- source frame-rate gating and gap-fill behavior
- cursor is not captured from pixels; it is reconstructed from telemetry
- region recording is applied inside the existing engine path rather than through a second capture subsystem

## `WebcamCapture`

Important file:

- [WebcamCapture.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Capture\WebcamCapture.cs)

The webcam path remains parallel to, but separate from, primary screen capture:

- optional independent media role
- recorded as its own stream
- later resolved by layout and compositor logic instead of being baked into primary media

## Session Loading And Compatibility

## `SessionLoader`

Important file:

- [SessionLoader.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\SessionLoader.cs)

Loader responsibilities now include:

- loading legacy sessions
- loading imported sessions
- loading newer runtime-v2 and segmented sessions
- synthesizing media topology when additive manifests are absent
- rejecting unsupported segmented shapes truthfully when required
- keeping degraded or older sessions openable where safe

## `SessionMediaSourceResolver`

Important file:

- [SessionMediaSourceResolver.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\SessionMediaSourceResolver.cs)

This resolver is the compatibility seam between:

- legacy fixed artifact names
- additive media topology
- imported primary media
- segmented media spans

It lets downstream preview/export paths consume one resolved model instead of branching everywhere on session format.

## `SessionLibraryDiscoveryService`

Important file:

- [SessionLibraryDiscoveryService.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\SessionLibraryDiscoveryService.cs)

Its role is not just listing folders. It classifies session truth:

- openable
- incomplete
- interrupted
- unsupported newer shape

This classification became more important after runtime-v2, region capture, and pause/resume introduced richer session shapes.

## Editing And Authored Documents

The repository continues to treat authored behavior as small documents layered onto stable media.

Important files:

- [TimelineEditDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\TimelineEditDocument.cs)
- [CompiledTimeline.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\CompiledTimeline.cs)
- [ManualZoomDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\ManualZoomDocument.cs)
- [WebcamLayoutDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\WebcamLayoutDocument.cs)
- [CursorVisibilityDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\CursorVisibilityDocument.cs)
- [SegmentVolumeDocument.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Editing\SegmentVolumeDocument.cs)

The compiled timeline remains the central time model for:

- preview frame selection
- export frame selection
- source-time mapping
- segmented audio placement
- preview-audio waveform projection

## Preview Architecture

## Visual preview

Important files:

- [PreviewFrameRenderer.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\PreviewFrameRenderer.cs)
- [PreviewPlaybackSession.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\PreviewPlaybackSession.cs)

The visual preview path:

- loads the same session/media model as export
- maps edited time back to source time
- resolves zoom, layout, cursor, webcam, and overlays
- composites through the same render model used by export

## Preview audio and waveforms

Important files:

- [PreviewAudioMixCache.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\PreviewAudioMixCache.cs)
- [PreviewAudioSession.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\PreviewAudioSession.cs)
- [WaveformEnvelopeCache.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\WaveformEnvelopeCache.cs)
- [WaveformProjectionBuilder.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\WaveformProjectionBuilder.cs)

This path deliberately reuses export-side audio truth:

- preview audio is built from the same audio-planning seam used by export
- edited-time waveform projection respects authored timing and volume changes
- failures degrade by disabling audio/waveform capability rather than blocking session open

## Compositing And Presentation Resolution

Important files:

- [FrameCompositor.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Compositing\FrameCompositor.cs)
- [CursorPresentationResolver.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\PostProcessing\CursorPresentationResolver.cs)
- [CursorVisibilityTimelineResolver.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\PostProcessing\CursorVisibilityTimelineResolver.cs)
- [WebcamRenderer.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Compositing\WebcamRenderer.cs)
- [ExportSettings.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Models\ExportSettings.cs)

Current responsibilities include:

- mapping destination layout
- rendering region/full-display/imported sessions consistently
- cursor smoothing, hiding, and re-entry fade
- webcam PiP/Hidden/FullScreen layout and framing refinement
- platform presets, crop, output size, background, and motion settings

## Imported Media And Packaging

## Imported-video sessions

Important file:

- [SessionVideoImportService.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\SessionVideoImportService.cs)

Imported media is normalized into a normal session folder:

- imported file copied under `media\primary.<ext>`
- metadata and capability files authored
- missing telemetry stays absent
- preview/export/session-library flows remain the same as recorded sessions

## Portable packaging

Important files:

- [SessionPackageManifest.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\SessionPackageManifest.cs)
- [SessionPackageValidator.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\SessionPackageValidator.cs)
- [SessionPackageExportService.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\SessionPackageExportService.cs)
- [SessionPackageImportService.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Session\SessionPackageImportService.cs)

Packaging preserves the same architecture:

- sessions are exported as `.sspkg`
- imported packages are validated, extracted, and restored into ordinary session folders
- there is no package-only session execution path

## Export Engine V2

## Why it changed

Before Phase 14, export behaved mainly like one orchestrated serial loop with coarse progress.

Phase 14 made two changes:

1. explicit staged ownership
2. concurrent worker execution over those stages

## Stage model

Important files:

- [ExportPipeline.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ExportPipeline.cs)
- [ExportPipelineStageModel.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ExportPipelineStageModel.cs)
- [ExportOwnedBuffer.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ExportOwnedBuffer.cs)

The export path is now modeled as:

```text
decode -> composite -> encode -> finalize
```

Ownership is explicit at each boundary so buffers, packets, cancellation, and teardown semantics are clear.

## Logical frame length safety

Important files:

- [FrameData.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Capture\FrameData.cs)
- [FFmpegEncoder.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Encoding\FFmpegEncoder.cs)
- [RawFrameEncoder.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Encoding\RawFrameEncoder.cs)

`ByteCount` separates:

- backing-array length
- actual logical frame payload length

This prevents oversized rented buffers from being written past their logical frame content.

## Concurrent worker model

Phase 14B extends the stage model into:

- concurrent decode worker
- concurrent composite worker
- concurrent encode worker
- bounded capacity-2 handoff queues
- explicit disposal of unread packets during cancellation/teardown

The design goal was to improve throughput and responsiveness without introducing a second export subsystem.

## Progress reporting and fallback

Important file:

- [ExportPipelineProgressTracker.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ExportPipelineProgressTracker.cs)

Current progress semantics track:

- active stage
- current attempt
- stage-completion progress
- retry/fallback state

Hardware fallback behavior remains intentionally conservative:

- on hardware failure, temp video is deleted
- export retries from frame `0`
- software H.264 becomes the full-attempt retry path

This behavior did not split into a separate “fast path” and “safe path.” It remains one export subsystem with bounded retry semantics.

## Key Architectural Outcomes After Phase 14B

By the end of the current baseline:

- one session model now spans legacy, imported, packaged, region-bounded, and segmented pause/resume sessions
- preview and export share both visual and audio truth
- the recording runtime is explicit enough to represent interrupted, finalized, and multi-span sessions truthfully
- region recording and pause/resume landed without parallel recording subsystems
- export concurrency landed without a parallel exporter

## Verification Snapshot

Latest reported repository-wide validation for the current baseline:

- `dotnet build src\ScreenStudio.Core\ScreenStudio.Core.csproj -c Debug --nologo`
- `dotnet test tests\ScreenStudio.Core.Tests\ScreenStudio.Core.Tests.csproj -v minimal`
- `.\build-app.ps1`

Latest reported test totals:

- `363` passing tests on `net9.0-windows10.0.19041.0`
- `363` passing tests on `net10.0-windows10.0.19041.0`
