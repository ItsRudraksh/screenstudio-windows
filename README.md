# ScreenStudio Windows

Windows-native screen recorder, editor, and exporter built around a non-destructive session pipeline.

## Current Status

The implemented repository baseline is complete through:

- V1 foundation through Phase 6
- post-V1 work through Phase 11E

The current codebase includes real recording, real session persistence, non-destructive editing, shared preview/export rendering, hardware-aware export, session-library workflow improvements, and post-record presentation tooling layered on top of the same core session model.

The documentation in this repository is intended to describe the implemented state only.

## What Is Implemented Now

### Recording and session workflow

- full-display recording through Windows Graphics Capture
- optional webcam recording as an independent stream
- system audio and microphone capture as separate tracks
- cursor, click, and keyboard telemetry capture as session artifacts
- bounded partial-screen workflow that still records the full selected display and persists a recording-region bootstrap for export crop
- pre-record project defaults that are captured into each session as `initial_export_settings.json`
- recording lifecycle markers used to classify interrupted sessions more truthfully

### Editing and preview/export parity

- non-destructive timeline speed editing
- shared preview/export path for layout, cursor, webcam, audio, and presentation state
- manual zoom authoring
- spatial crop authoring
- focus-region spotlighting
- content masking
- typing-burst detection from keyboard telemetry
- per-suggestion typing review with `Jump to`, `Apply`, and `Dismiss`
- current-frame copy from the shared visible preview path

### Presentation and export controls

- hardware encoder capability detection and hardware-accelerated export path integration
- image background selection with fit behavior
- motion and zoom polish controls
- cursor smoothing toggle
- cursor scale control
- click-style selection
- custom cursor image and hotspot settings
- dynamic webcam layout with `PictureInPicture`, `Hidden`, and `FullScreen` modes
- webcam layout authoring on an edited-time range lane
- timeline-bounded cursor visibility authoring
- export-only background music and click-sound layers
- per-segment source-audio volume editing
- bounded custom output width and height authoring
- MP4 and GIF export

### Workflow and shell improvements

- in-app session library over the existing session root
- latest-session selection restore and lazy thumbnail generation
- `Open`, `Reveal`, `Reuse Settings`, `Refresh`, and interrupted-session discard flows
- quick-access global hotkeys for start, stop, and show
- Windows-native system tray entry point with truthful recording actions
- close-to-tray behavior instead of forced full shutdown

### Presets and portability

- reusable local export presets
- preset import preview and validation
- duplicate-name conflict handling on import
- overwrite confirmation on preset export to file
- imported platform presets normalized back to local `Custom`

## Architecture Summary

The application is built around a stable separation between capture-time truth and export-time presentation:

1. record source media and interaction telemetry into a session folder
2. persist authored metadata as small JSON documents instead of rewriting media
3. reload the session through `SessionLoader`
4. map edited time back to source time for preview and export
5. resolve layout, overlays, cursor, webcam, audio, and presentation state at render time
6. composite offline and package the final MP4 or GIF

This is why new post-V1 features were able to land without replacing the recording model.

For a full subsystem walkthrough, see [outputs/ARCHITECTURE_AND_SYSTEM_DESIGN.md](outputs/ARCHITECTURE_AND_SYSTEM_DESIGN.md).

## Session Artifacts

A modern session can include the following persisted artifacts:

| Artifact | Purpose |
| --- | --- |
| `screen.mp4` | primary captured screen video |
| `webcam.mp4` | optional webcam recording |
| `system_audio.wav` | optional system audio track |
| `mic_audio.wav` | optional microphone track |
| `cursor_events.json` | cursor telemetry |
| `click_events.json` | click telemetry |
| `keyboard_events.json` | keyboard telemetry used by HUD and typing suggestions |
| `session_metadata.json` | capture dimensions, durations, offsets, and media flags |
| `timeline_edits.json` | non-destructive timeline edit document |
| `manual_zoom_events.json` | manual zoom authoring document |
| `webcam_layout_events.json` | edited-time webcam layout document |
| `cursor_hidden_ranges.json` | edited-time cursor visibility document |
| `segment_volume_ranges.json` | edited-time source-audio gain document |
| `initial_export_settings.json` | session-owned snapshot of recording-start project/export defaults |
| `recording_lifecycle.json` | transient lifecycle marker for interrupted-session recovery state |

The exact set depends on how the session was recorded and edited.

## Repository Layout

```text
ScreenStudio.slnx
src/
  ScreenStudio.App/          WinUI 3 desktop shell
  ScreenStudio.Core/         capture, session, editing, export, compositing, presets
tests/
  ScreenStudio.Core.Tests/   core validation suite
plans/                       condensed current context and roadmap docs
outputs/                     milestone and architecture documentation
bugs/                        comparative gap analysis and roadmap guidance
```

## Main Runtime Areas

### App shell

- `src/ScreenStudio.App/MainWindow.xaml.cs`
- `src/ScreenStudio.App/ExportWindow.xaml.cs`

### Recording and session persistence

- `src/ScreenStudio.Core/Session/RecordingSession.cs`
- `src/ScreenStudio.Core/Session/SessionProjectSettingsDocument.cs`
- `src/ScreenStudio.Core/Session/RecordingLifecycleMarkerStore.cs`
- `src/ScreenStudio.Core/Export/SessionLoader.cs`

### Preview, export, and compositing

- `src/ScreenStudio.Core/Export/PreviewFrameRenderer.cs`
- `src/ScreenStudio.Core/Export/PreviewPlaybackSession.cs`
- `src/ScreenStudio.Core/Export/ExportPipeline.cs`
- `src/ScreenStudio.Core/Compositing/FrameCompositor.cs`

### Editing and authored metadata

- `src/ScreenStudio.Core/Editing/TimelineEditDocument.cs`
- `src/ScreenStudio.Core/Editing/WebcamLayoutDocument.cs`
- `src/ScreenStudio.Core/Editing/CursorVisibilityDocument.cs`
- `src/ScreenStudio.Core/Editing/SegmentVolumeDocument.cs`
- `src/ScreenStudio.Core/Editing/TypingBurstSuggestionEngine.cs`

### Presets and settings

- `src/ScreenStudio.Core/Models/ExportSettings.cs`
- `src/ScreenStudio.Core/Presets/ExportPresetStore.cs`
- `src/ScreenStudio.Core/Presets/PreRecordingProjectSettingsStore.cs`

## Build and Verification

Canonical verification commands for the current repository are:

```powershell
dotnet build src\ScreenStudio.Core\ScreenStudio.Core.csproj -c Debug --nologo
.\build-app.ps1
dotnet test tests\ScreenStudio.Core.Tests\ScreenStudio.Core.Tests.csproj -v minimal
```

### Latest Recorded Validation Snapshot

The current repo context records:

- core build passing
- app build passing through `.\build-app.ps1`
- `305` passing tests on `net9.0-windows10.0.19041.0`
- `305` passing tests on `net10.0-windows10.0.19041.0`

## Key Documents

- [plans/screenstudio-windows-context.md](plans/screenstudio-windows-context.md) — condensed current implementation baseline
- [outputs/V1_COMPLETION.md](outputs/V1_COMPLETION.md) — Phase 1 through Phase 6 milestone summary
- [outputs/V2_COMPLETION.md](outputs/V2_COMPLETION.md) — Phase 7A through Phase 11E milestone summary
- [outputs/ARCHITECTURE_AND_SYSTEM_DESIGN.md](outputs/ARCHITECTURE_AND_SYSTEM_DESIGN.md) — current architecture walkthrough
- [plans/post_v1_roadmap.md](plans/post_v1_roadmap.md) — post-V1 roadmap and delivered status

## Known Boundaries and Deferred Areas

The current post-V1 baseline is intentionally bounded. As of the implemented Phase 11E state:

- Phase 7E existing video import remains on hold
- full pause/resume recording is still deferred
- the bounded command-menu idea was deferred rather than folded into 11E
- additional camera crop/zoom refinement beyond the shipped 11E scope remains deferred
- the project remains a non-destructive desktop editor/exporter, not a cloud sharing platform or full multi-track NLE
