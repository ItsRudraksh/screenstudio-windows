# ScreenStudio Windows - Architecture and System Design

## Document Purpose

This document describes the implemented architecture of the repository after the post-V1 work completed through Phase 11E.

It focuses on:

- subsystem boundaries
- runtime and data flow
- session persistence contracts
- preview/export reconstruction
- post-V1 editing and shell features

It is written from code-backed repository state, not from roadmap intent.

## Current Baseline

The system now consists of:

- a WinUI 3 desktop shell in `ScreenStudio.App`
- a capture, session, editing, export, and compositing core in `ScreenStudio.Core`
- a non-destructive session model where recorded media stays stable and authored behavior is layered on through persisted JSON documents and export settings

The implemented baseline includes the V1 foundation plus post-V1 work through:

- Phase 7A-7D
- Phase 8A-8E
- Phase 9A-9E
- Phase 10A-10E
- Phase 11A-11E

## Architectural Principles

### 1. Session artifacts are the source of truth

The system records media and telemetry into a session folder, then reloads that folder later for preview and export. The app does not rely on in-memory-only recording state for final rendering.

### 2. Capture and presentation are deliberately separate

The recording path captures:

- screen video
- optional webcam video
- audio tracks
- input telemetry

The export path decides:

- layout
- cursor behavior
- click behavior
- zoom behavior
- webcam mode
- audio shaping
- output size and framing

### 3. Preview and export share the same mental model

Preview and export both:

- load the same session contracts
- map edited time to source time
- resolve the same authored metadata
- render through the same compositing model

This is the main reason post-V1 features were added without creating a separate preview-only implementation.

### 4. New editing features are added as small documents

Rather than mutating recorded media, the repository adds narrow persisted documents for new authored behavior. Post-V1 examples include:

- manual zoom
- webcam layout ranges
- cursor-hidden ranges
- segment volume ranges

That keeps features composable and reduces migration risk for older sessions.

## Top-Level System Model

```mermaid
flowchart TD
    UI["WinUI Shell<br/>ScreenStudio.App"] --> MW["MainWindow"]
    UI --> EW["ExportWindow"]

    MW --> RS["RecordingSession"]
    MW --> LIB["SessionLibraryDiscoveryService"]
    MW --> HOTKEY["GlobalHotkeyService"]
    MW --> TRAY["SystemTrayController"]

    RS --> SC["ScreenCaptureEngine"]
    RS --> WC["WebcamCapture"]
    RS --> AUDIO["SystemAudioCapture / MicrophoneCapture"]
    RS --> INPUT["CursorTracker / ClickTracker / KeyboardTracker"]
    RS --> WRITER["Session artifact writers"]

    WRITER --> SESSION["Session Folder"]

    SESSION --> LOADER["SessionLoader"]
    LOADER --> PREVIEW["PreviewFrameRenderer / PreviewPlaybackSession"]
    LOADER --> EXPORT["ExportPipeline"]

    PREVIEW --> EDITS["Timeline + authored documents"]
    EXPORT --> EDITS

    EDITS --> RESOLVE["Layout / presentation / audio resolvers"]
    RESOLVE --> COMP["FrameCompositor"]
    EXPORT --> AUDIOPLAN["AudioExportPlanBuilder / AudioEditGraphBuilder"]
    COMP --> OUT["MP4 / GIF output"]
    AUDIOPLAN --> OUT
```

## Solution Structure

```text
src/
  ScreenStudio.App/
    MainWindow.xaml(.cs)
    ExportWindow.xaml(.cs)
    Hotkeys/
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

`MainWindow` is the recording-side shell and now owns more than just target selection.

Its current responsibilities include:

- capture-target selection
- pre-record project settings state
- bounded recording-region authoring
- session-library browsing and session re-entry
- global start/stop/show command routing
- tray integration and close-to-tray behavior
- truthful status text and recording-state messaging
- launch into export for the active or selected openable session

### Key post-V1 shell additions

#### Pre-record defaults

Before recording starts, the shell keeps an in-memory pre-record state backed by:

- `PreRecordingProjectSettingsStore`
- `SessionProjectSettingsDocument`

At actual recording start, those defaults are snapshotted into the session as `initial_export_settings.json`.

#### Session library

The shell now uses:

- `SessionStoragePaths`
- `SessionLibraryDiscoveryService`
- `SessionLibraryThumbnailProvider`
- `SessionLibraryUiStateStore`

to browse the existing session root, remember selection, validate whether a session can be reopened, and expose `Open`, `Reveal`, `Reuse Settings`, `Refresh`, and interrupted-session discard actions.

#### Recording region workflow

Partial-screen recording is implemented as a bounded workflow:

- full selected display is still recorded through the existing WGC path
- the selected region is persisted as a recording-region contract
- export opens with crop pre-seeded from that region
- the full recording remains the source of truth

#### Global hotkeys and tray

Phase 10D and 10E added:

- global hotkeys for start, stop, and show
- truthfulness rules for when a hotkey should actually be advertised
- a Windows-native system tray entry point
- close-to-tray instead of full shutdown on ordinary close

The shell does not introduce a second recording command system. Tray actions and hotkeys route through the same guarded recording commands already used by the main UI.

## `ExportWindow`

`ExportWindow` is the authoring surface for post-record editing and export.

Its current responsibilities include:

- session bootstrap from `SessionLoader`
- still preview and playback preview coordination
- export settings mutation
- timeline edit authoring
- manual zoom authoring
- webcam layout authoring
- cursor visibility authoring
- segment volume authoring
- typing-suggestion review and apply flow
- export preset save/load/import/export
- copy-current-frame from the visible preview path
- final export orchestration

The export window uses the existing core model rather than introducing isolated UI-only subsystems for post-V1 features.

## Recording Architecture

## `RecordingSession`

`RecordingSession` remains the main recording orchestrator. It coordinates:

- session-folder creation
- screen capture
- optional webcam capture
- system audio and mic capture
- input telemetry capture
- encode finalization
- session artifact persistence

### Recording lifecycle

At runtime it moves through:

1. initialization
2. preview-ready state
3. recording start
4. active recording
5. finalization
6. clean shutdown

### New session-owned artifacts written at record time

Post-V1 recording now persists more than the original V1 artifact set:

- `initial_export_settings.json`
- optional recording-region contract inside the session settings document
- `recording_lifecycle.json` during `Starting`, `Recording`, and `Finalizing`
- `keyboard_events.json` with keyboard telemetry capture metadata

The lifecycle marker is deleted on clean completion and retained only to classify interrupted sessions after crashes or abnormal shutdown.

## Screen capture

## `ScreenCaptureEngine`

The screen recorder remains based on:

- Windows Graphics Capture
- D3D11/DXGI interop
- frame-rate gating
- preview delivery plus encoded output

The screen path still intentionally disables baked cursor capture so cursor behavior can be reconstructed later.

## Webcam capture

## `WebcamCapture`

The webcam is still recorded as its own media stream rather than composited during capture. This design is what enabled later export-time webcam layout modes and authored webcam ranges without changing the recording model.

## Input telemetry

The input pipeline records:

- cursor telemetry
- click telemetry
- keyboard telemetry

The keyboard telemetry layer now also supports typing-burst suggestion generation for post-record editing assistance.

## Audio capture

The recording path persists source audio as independent tracks:

- `system_audio.wav`
- `mic_audio.wav`

Post-V1 audio work happens at export time rather than by rewriting these sources.

## Session Artifact Model

The session folder is a structured replay package, not just loose files.

### Core source artifacts

| Artifact | Purpose |
| --- | --- |
| `screen.mp4` | primary screen recording |
| `webcam.mp4` | optional webcam recording |
| `system_audio.wav` | optional system audio |
| `mic_audio.wav` | optional microphone audio |
| `session_metadata.json` | capture dimensions, timing, offsets, and media flags |

### Input telemetry artifacts

| Artifact | Purpose |
| --- | --- |
| `cursor_events.json` | cursor samples |
| `click_events.json` | click events |
| `keyboard_events.json` | keyboard telemetry for HUD and typing suggestions |

### Authored metadata artifacts

| Artifact | Purpose |
| --- | --- |
| `timeline_edits.json` | timeline speed-edit document |
| `manual_zoom_events.json` | edited-time manual zoom events |
| `webcam_layout_events.json` | edited-time webcam layout ranges |
| `cursor_hidden_ranges.json` | edited-time cursor visibility ranges |
| `segment_volume_ranges.json` | edited-time source-audio gain ranges |

### Session bootstrap and recovery artifacts

| Artifact | Purpose |
| --- | --- |
| `initial_export_settings.json` | recording-start snapshot of export/project defaults |
| `recording_lifecycle.json` | transient recovery marker for interrupted recordings |

Not every session contains every file, but the loader knows how to default missing optional documents.

## Session Loading Architecture

## `SessionLoader`

`SessionLoader` is the single typed entry point from a persisted session folder into preview/export runtime.

It now loads:

- recorded media
- audio presence and offsets
- cursor/click/keyboard telemetry
- timeline edits
- manual zoom
- webcam layout
- cursor visibility
- segment volume
- session-owned initial export settings
- recording region contract

This keeps preview, export, and reuse-settings behavior aligned on one canonical session-read path.

## Editing and Authored Metadata Architecture

## Timeline editing

The core time model remains:

- `TimelineEditDocument`
- `TimelineValidator`
- `CompiledTimeline`
- `TimelineMapper`

The system maps edited time back to source time instead of destructively trimming media. All later authored layers are evaluated against this edited-time model.

## Manual zoom

Manual zoom authoring was added as its own edited-time document and preview/export resolver path, replacing the earlier purely click-driven zoom assumptions for bounded authoring scenarios.

## Webcam layout

Webcam layout is modeled through:

- `WebcamLayoutEvent`
- `WebcamLayoutDocument`
- `WebcamLayoutValidator`
- `WebcamLayoutTimelineResolver`
- `WebcamLayoutEditOperations`

The authored model is range-based, not point-in-time only. Each event range can drive:

- `PictureInPicture`
- `Hidden`
- `FullScreen`

outside the authored range, behavior falls back to default PiP when webcam output is otherwise enabled.

## Cursor visibility

Cursor visibility is modeled through:

- `CursorVisibilityRange`
- `CursorVisibilityDocument`
- `CursorVisibilityValidator`
- `CursorVisibilityEditOperations`
- `CursorVisibilityTimelineResolver`

This keeps cursor-hidden authoring independent from cursor smoothing, cursor scale, and click-style presentation settings.

## Segment volume

Per-segment source-audio gain is modeled through:

- `SegmentVolumeRange`
- `SegmentVolumeDocument`
- `SegmentVolumeValidator`
- `SegmentVolumeEditOperations`

These ranges affect recorded source audio only. Background music and click sounds remain separate export-only layers.

## Typing suggestions

Typing-burst review is intentionally lighter-weight than the persisted authoring documents above.

The system uses:

- `TypingBurstSuggestionEngine`
- `TypingBurstSuggestionReviewOperations`

to compute suggestions from keyboard telemetry and click-aware filtering, then allows the export window to:

- jump to a suggestion
- apply it as an ordinary timeline edit
- dismiss it in memory

Accepted suggestions become normal timeline edits through the existing edit path rather than a second persistent subsystem.

## Preview Architecture

## `PreviewFrameRenderer`

`PreviewFrameRenderer` is the shared still-preview renderer. At a high level it:

1. loads session-backed data
2. compiles the edited timeline
3. maps edited preview time to source time
4. resolves output layout and presentation state
5. decodes screen and optional webcam source frames
6. composites the final preview frame

### Shared preview inputs

The still preview now evaluates the same major authored layers as export:

- timeline edits
- manual zoom
- cursor presentation
- click indicators
- keyboard HUD
- webcam layout
- cursor visibility
- output size/layout settings
- background image settings
- crop bootstrap from recording region

## `PreviewPlaybackSession`

Playback preview is a distinct coordination layer over the same session/render model. It exists so the export editor can exercise timing-sensitive behavior without inventing a second representation of the session.

## Render Planning and Layout

Render planning resolves geometry before the compositor draws pixels.

### Main planning types

- `ExportRenderPlan`
- `OutputLayoutResolver`
- platform-preset resolution

### Current layout responsibilities

The layout layer resolves:

- output canvas size
- platform-preset defaults
- custom width/height output size
- crop and framing geometry
- screen rect
- safe areas for overlays such as webcam and keyboard HUD

Post-V1 output sizing work extends the existing layout system rather than bypassing it.

## Compositing and Presentation Architecture

## `FrameCompositor`

`FrameCompositor` is the final frame assembly point.

Post-V1 it now additionally handles:

- background image loading and caching
- custom cursor image loading and caching
- richer click indicator variants
- webcam layout modes beyond fixed PiP assumptions

### Current conceptual layer order

The compositor still follows a layered draw order:

1. background
2. zoom-space screen transform when active
3. framed/clipped screen content
4. source-space mask and focus effects
5. cursor and click presentation
6. canvas-space overlays such as webcam and keyboard HUD

### Important presentation consequences

- the screen is the zooming plane
- webcam and keyboard HUD remain canvas-space overlays
- cursor presentation is reconstructed from telemetry and authoring state
- cursor visibility and click style are render-time decisions
- background framing and output layout are resolved before compositing

## Cursor presentation

Cursor presentation is now influenced by:

- cursor telemetry
- smoothing enabled or disabled
- cursor scale
- custom cursor image and hotspot
- cursor-hidden edited ranges

This keeps cursor rendering flexible without changing the capture format.

## Webcam presentation

The webcam renderer and compositor now support:

- `PictureInPicture`
- `Hidden`
- `FullScreen`

`FullScreen` renders into the resolved screen rect with aspect-fill crop. `Hidden` skips webcam drawing entirely.

## Audio Export Architecture

Post-V1 audio export is no longer just a simple mux step.

### Main audio components

- `AudioExportPlan`
- `AudioExportPlanBuilder`
- `AudioEditGraphBuilder`

### Inputs considered by the audio pipeline

- recorded system audio
- recorded mic audio
- edited timeline mapping
- per-segment source-audio gain ranges
- looping background music
- one-shot click-sound layers

### Audio design principle

Recorded source tracks remain the source of truth. Export-only audio additions such as background music and click sounds are layered during export planning rather than being written back into the session.

## Export Pipeline Architecture

## `ExportPipeline`

`ExportPipeline` is the end-to-end offline renderer and packager.

At a high level it:

1. loads the session through `SessionLoader`
2. compiles the edited timeline
3. resolves the render plan and output layout
4. iterates edited-time frames
5. maps each output timestamp to source time
6. decodes required source media
7. renders through `FrameCompositor`
8. builds the final audio plan
9. packages MP4 or GIF output

### Post-V1 export changes carried by the same pipeline

The pipeline now handles:

- hardware encoder capability-aware export decisions
- hardware-accelerated integration when available
- image backgrounds
- richer cursor and click presentation
- webcam layout modes
- cursor-hidden ranges
- segment-volume ranges
- background music and click sounds
- custom output size

GIF behavior remains separate from audio-bearing MP4 behavior, and export-only audio layers stay within the MP4 path.

## Presets and Settings Architecture

## `ExportSettings`

`ExportSettings` has grown into the main cross-preview/export settings contract. Beyond earlier V1 controls, it now carries post-V1 fields for:

- background image and fit mode
- cursor smoothing
- cursor scale
- click indicator style
- custom cursor image and hotspot
- webcam reactive and PiP settings
- background music
- click sounds
- output width and height

## Reusable export presets

`ExportPresetStore` persists reusable export states. Phase 10C extended this system with:

- import preview and validation
- duplicate-name resolution
- overwrite confirmation on file export
- normalization of imported settings where unsupported fields need safe defaults

## Pre-record defaults

`PreRecordingProjectSettingsStore` is separate from reusable export presets. It stores the shell-side defaults used before a new recording starts, and those defaults are snapshotted into each session through `initial_export_settings.json`.

## Session Library, Recovery, and Workflow Re-entry

The shell-side session library is now a meaningful subsystem.

### Discovery and classification

`SessionLibraryDiscoveryService` classifies sessions based on actual artifact health, including:

- openable sessions
- incomplete sessions
- corrupt sessions
- interrupted sessions

This is backed by:

- validation of required artifacts
- lifecycle-marker inspection
- openable-session gating for export re-entry

### Reuse and recovery

The library also supports:

- reusing prior session settings
- thumbnail-backed browsing
- selection persistence
- discard of interrupted sessions that cannot be reopened safely

This work was intentionally kept file-based and compatible with the existing session-root model rather than adding a database-backed project system.

## Runtime Productivity Features

The current shell also includes lightweight productivity features built on the existing architecture:

- truthful hotkey advertisement
- global quick-access recording commands
- system tray menu with truthful primary action
- copy-current-frame from the live export preview surface
- bounded custom output sizing for one-off exports

These features reuse existing command seams and render paths rather than inventing parallel ones.

## Validation Snapshot

The latest repository context records the following verified baseline for the implemented 11E state:

```powershell
dotnet build src\ScreenStudio.Core\ScreenStudio.Core.csproj -c Debug --nologo
.\build-app.ps1
dotnet test tests\ScreenStudio.Core.Tests\ScreenStudio.Core.Tests.csproj -v minimal
```

Recorded results:

- core build passing
- app build passing
- `305` passing tests on `net9.0-windows10.0.19041.0`
- `305` passing tests on `net10.0-windows10.0.19041.0`

## Key Mental Model for Future Changes

The most useful way to reason about this codebase now is:

- `MainWindow` owns recording-entry workflow, shell affordances, and session re-entry
- `RecordingSession` owns capture orchestration and session artifact creation
- the session folder is replayable truth
- `SessionLoader` turns that truth into typed runtime data
- edited-time documents add behavior without rewriting source media
- `PreviewFrameRenderer` and `ExportPipeline` evaluate the same authored model
- layout and presentation are resolved before drawing
- `FrameCompositor` is the final pixel assembly point
- audio export is timeline-aware and layered at export time

If new work preserves those boundaries, it will fit the implemented system cleanly.

## Final Summary

ScreenStudio Windows is no longer just a V1 recorder/exporter. It is now a layered desktop recording and reconstruction system with:

- session-owned workflow bootstrap
- richer non-destructive authored metadata
- shared preview/export rendering
- expanded compositor and audio planning
- validated session-library re-entry and recovery
- shell productivity features such as hotkeys and tray access

All of that still sits on the same central architectural decision: capture source truth once, then rebuild presentation later.
