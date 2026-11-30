# ScreenStudio Windows

Windows-native screen recorder, session-based editor, and exporter built around a non-destructive pipeline.

## Current Status

The implemented repository baseline is complete through:

- V1 foundation through Phase 6
- V2 work through Phase 11E
- V3 work through Phase 14B

The current codebase includes:

- screen recording with optional webcam, system audio, and microphone audio
- session-backed non-destructive editing
- shared preview/export rendering
- imported-video sessions
- portable `.sspkg` session packaging
- preview audio and waveforms
- Windows tray and command palette workflows
- true region-bounded recording
- true pause/resume recording with segmented runtime persistence
- staged and concurrent export-engine-v2 execution

This README is intended to describe implemented repository state only.

## Product Model

ScreenStudio Windows records source media and interaction telemetry into a session folder, then reconstructs presentation at preview/export time instead of baking effects into capture.

At a high level:

1. record screen, optional webcam, and optional audio
2. persist cursor, click, keyboard, and session metadata as JSON artifacts
3. author edits through small persisted documents instead of rewriting source media
4. reload the session through the shared loader
5. render preview and final export from the same session truth

## Tech Stack

### Application Stack

| Layer | Technology |
| --- | --- |
| Desktop UI | WinUI 3 |
| App model | Unpackaged Windows desktop app |
| App runtime | .NET 10 |
| Core library runtime | .NET 9 |
| Screen capture | Windows Graphics Capture |
| Webcam capture | WinRT `MediaCapture` / `MediaFrameReader` |
| Audio capture/playback | WASAPI via `NAudio` |
| Offline compositing | `SkiaSharp` |
| D3D interop | `Vortice.Direct3D11` and `Vortice.DXGI` |
| Encode / decode / mux | Bundled `ffmpeg.exe` plus process orchestration |

### Windows APIs And Platform Features Used

The current implementation relies on these Windows-native APIs and platform behaviors:

- Windows Graphics Capture for display/window capture
- `GraphicsCapturePicker` for capture target selection
- Direct3D 11 / DXGI interop for frame handling
- WinRT `MediaCapture` and `MediaFrameReader` for webcam capture
- WASAPI loopback and microphone capture
- low-level mouse and keyboard hooks for cursor, click, keyboard HUD, and typing telemetry
- Per-Monitor V2 DPI awareness for cursor alignment
- Win32 hotkey registration and tray/shell integration
- `WDA_EXCLUDEFROMCAPTURE` during frozen-desktop region-picker launch

## Runtime Packages And Versions

### App Project

| Package | Version | Purpose |
| --- | --- | --- |
| `Microsoft.WindowsAppSDK` | `1.7.250401001` | WinUI 3 desktop runtime and tooling |
| `Microsoft.Windows.SDK.BuildTools` | `10.0.26100.1742` | Windows SDK build support |

### Core Project

| Package | Version | Purpose |
| --- | --- | --- |
| `Vortice.Direct3D11` | `3.8.3` | D3D11 devices, textures, and frame interop |
| `Vortice.DXGI` | `3.8.3` | DXGI adapter/interoperability support |
| `NAudio` | `2.3.0` | WASAPI system-audio and microphone capture |
| `FFMpegCore` | `5.1.0` | ffmpeg process orchestration helpers |
| `SkiaSharp` | `3.119.2` | Offline compositing, overlays, and render output |

### Bundled External Assets

| Dependency | Location | Purpose |
| --- | --- | --- |
| `ffmpeg.exe` | `src/ScreenStudio.App/Assets/ffmpeg/ffmpeg.exe` | Encode, decode, mux, GIF transcode, and audio graph execution |
| `click-default.wav` | `src/ScreenStudio.App/Assets/audio/click-default.wav` | Export-only click sound default asset |
| `icon.ico` | `src/ScreenStudio.App/Assets/icon/icon.ico` | App and tray icon asset |

## What Is Implemented Now

### Recording and session workflow

- full-display recording through Windows Graphics Capture
- optional webcam recording as a separate stream
- system audio and microphone capture as separate tracks
- cursor, click, and keyboard telemetry capture
- session library over the local session root
- truthful interrupted-session detection and discard flow
- pre-record project defaults persisted into the session
- additive runtime-v2 session artifacts
- true screenshot-backed region selection before recording
- true bounded region capture through the existing capture engine
- true pause/resume with segmented runtime/media persistence

### Editing and preview/export parity

- non-destructive timeline speed editing
- shared preview/export layout and compositing path
- manual zoom authoring
- spatial crop authoring
- focus-region spotlighting
- content masking
- typing-burst detection from keyboard telemetry
- per-suggestion typing review with `Jump to`, `Apply`, and `Dismiss`
- current-frame copy from the shared visible preview path
- preview audio transport aligned to edited time
- waveform support for supported source-continuous tracks

### Presentation and export controls

- hardware encoder capability detection
- hardware-accelerated export with preserved software fallback
- image backgrounds
- motion and zoom polish controls
- cursor smoothing, scale, click style, and custom cursor image support
- dynamic webcam layout and bounded webcam framing refinement
- timeline-bounded cursor visibility
- export-only background music and click-sound layering
- per-segment source-audio volume editing
- custom output width and height
- MP4 and GIF export
- stage-aware export progress messaging
- concurrent decode/composite/encode export workers

### Workflow and shell improvements

- global hotkeys for show/start/stop
- Windows-native tray entrypoint
- close-to-tray behavior
- bounded shared `Ctrl+K` command palette

### Import, presets, and portability

- reusable local export presets
- preset import/export/update/delete flows
- existing local video import into normal session folders
- portable `.sspkg` session export/import with validation and duplicate-import suffixing

## Session Artifacts

A modern session can include any combination of these artifacts depending on how it was recorded or imported:

| Artifact | Purpose |
| --- | --- |
| `screen.mp4` | legacy primary captured screen video |
| `webcam.mp4` | legacy optional webcam recording |
| `system_audio.wav` | legacy optional system audio track |
| `mic_audio.wav` | legacy optional microphone track |
| `cursor_events.json` | cursor telemetry |
| `click_events.json` | click telemetry |
| `keyboard_events.json` | keyboard telemetry |
| `session_metadata.json` | capture dimensions, durations, offsets, and media flags |
| `timeline_edits.json` | non-destructive timeline edit document |
| `manual_zoom_events.json` | manual zoom authoring document |
| `webcam_layout_events.json` | edited-time webcam layout document |
| `cursor_hidden_ranges.json` | edited-time cursor visibility document |
| `segment_volume_ranges.json` | edited-time source-audio gain document |
| `initial_export_settings.json` | session-owned snapshot of recording-start defaults |
| `recording_lifecycle.json` | transient lifecycle marker for interrupted-session classification |
| `recording_runtime.json` | additive runtime-v2 logical span/finalize contract |
| `session_capabilities.json` | additive capability flags |
| `media_sources.json` | additive media topology document |
| `media\primary.<ext>` | imported primary media for imported-video sessions |
| `media\...` | segmented primary/webcam/audio media for newer runtime-v2 sessions |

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
bugs/                        gap-analysis and planning support docs
```

## Supported Platform

### Current Targeting

- app target framework: `net10.0-windows10.0.19041.0`
- core target framework: `net9.0-windows10.0.19041.0`
- runtime identifier: `win-x64`
- platform target: `x64`
- packaging mode: unpackaged desktop app

### Practical OS Interpretation

The repository is aimed at modern Windows 10 / Windows 11 x64 desktops using WinUI 3, Windows Graphics Capture, Direct3D 11 interop, and WinRT media capture.

## Minimum Hardware And Runtime Requirements

This repository does not currently ship a benchmarked or formally certified support matrix. The safest implementation-backed statement is the practical requirement set below.

| Requirement Area | Practical Requirement |
| --- | --- |
| CPU architecture | 64-bit CPU, because the app targets `win-x64` and `x64` |
| GPU / graphics | A Direct3D 11-capable Windows system that supports Windows Graphics Capture |
| Display capture | At least one capturable window or display target supported by Windows Graphics Capture |
| RAM | No benchmarked minimum is documented in-repo; enough memory for WinUI, D3D capture, Skia compositing, ffmpeg-based encode/decode, optional webcam, and optional multi-track audio |
| Storage | Enough free local disk space for session folders, segmented media, preview cache, packages, and exported outputs |
| Audio devices | Optional overall, but required for system-audio and microphone features |
| Webcam | Optional overall, but required for webcam recording and webcam-layout features |

### Conservative Practical Setup

For actual use or development, the current repository state is best matched to:

- Windows 10 or Windows 11 x64
- a D3D11-capable GPU with working drivers
- at least one normal desktop/display capture target
- sufficient local disk space for multi-track sessions and exports
- optional but standard Windows audio and webcam devices if those features are used

## Main Runtime Areas

### App shell

- `src/ScreenStudio.App/MainWindow.xaml.cs`
- `src/ScreenStudio.App/ExportWindow.xaml.cs`
- `src/ScreenStudio.App/RegionPickerWindow.xaml.cs`

### Recording and session persistence

- `src/ScreenStudio.Core/Session/RecordingSession.cs`
- `src/ScreenStudio.Core/Session/RecordingRuntimeDocument.cs`
- `src/ScreenStudio.Core/Session/SessionProjectSettingsDocument.cs`
- `src/ScreenStudio.Core/Export/SessionLoader.cs`

### Preview, export, and compositing

- `src/ScreenStudio.Core/Export/PreviewFrameRenderer.cs`
- `src/ScreenStudio.Core/Export/PreviewPlaybackSession.cs`
- `src/ScreenStudio.Core/Export/PreviewAudioMixCache.cs`
- `src/ScreenStudio.Core/Export/ExportPipeline.cs`
- `src/ScreenStudio.Core/Compositing/FrameCompositor.cs`

### Editing and authored metadata

- `src/ScreenStudio.Core/Editing/TimelineEditDocument.cs`
- `src/ScreenStudio.Core/Editing/WebcamLayoutDocument.cs`
- `src/ScreenStudio.Core/Editing/CursorVisibilityDocument.cs`
- `src/ScreenStudio.Core/Editing/SegmentVolumeDocument.cs`
- `src/ScreenStudio.Core/Editing/TypingBurstSuggestionEngine.cs`

### Session/media topology

- `src/ScreenStudio.Core/Session/SessionCapabilitiesDocument.cs`
- `src/ScreenStudio.Core/Session/SessionMediaSourcesDocument.cs`
- `src/ScreenStudio.Core/Session/SessionMediaSourceResolver.cs`

## Build And Verification

Canonical verification commands:

```powershell
dotnet build src\ScreenStudio.Core\ScreenStudio.Core.csproj -c Debug --nologo
dotnet test tests\ScreenStudio.Core.Tests\ScreenStudio.Core.Tests.csproj -v minimal
.\build-app.ps1
```

`build-app.ps1` restores NuGet packages and builds the WinUI app. It packages an installed `ffmpeg.exe` into the app's output. On a fresh clone, add FFmpeg to `PATH` or use `.\build-app.ps1 -FFmpegPath 'C:\path\to\ffmpeg.exe'`.

Latest reported repository-wide validation baseline:

- `363` passing tests on `net9.0-windows10.0.19041.0`
- `363` passing tests on `net10.0-windows10.0.19041.0`

Use [build_test_verification_commands.txt](C:\Coding\screenstudio-windows\build_test_verification_commands.txt) if you specifically need the canonical command list file.

## Documentation Map

- [plans/screenstudio-windows-context.md](C:\Coding\screenstudio-windows\plans\screenstudio-windows-context.md): current implemented baseline
- [plans/post_v2_roadmap.md](C:\Coding\screenstudio-windows\plans\post_v2_roadmap.md): completed post-V2 roadmap record
- [outputs/V1_COMPLETION.md](C:\Coding\screenstudio-windows\outputs\V1_COMPLETION.md): Phase 1 through Phase 6 summary
- [outputs/V2_COMPLETION.md](C:\Coding\screenstudio-windows\outputs\V2_COMPLETION.md): Phase 7A through Phase 11E summary
- [outputs/PHASE_12_COMPLETION.md](C:\Coding\screenstudio-windows\outputs\PHASE_12_COMPLETION.md): Phase 12 summary
- [outputs/PHASE_13_COMPLETION.md](C:\Coding\screenstudio-windows\outputs\PHASE_13_COMPLETION.md): Phase 13 summary
- [outputs/PHASE_14_COMPLETION.md](C:\Coding\screenstudio-windows\outputs\PHASE_14_COMPLETION.md): Phase 14 summary
- [outputs/V3_COMPLETION.md](C:\Coding\screenstudio-windows\outputs\V3_COMPLETION.md): unified Phase 12A through Phase 14B summary
- [outputs/ARCHITECTURE_AND_SYSTEM_DESIGN.md](C:\Coding\screenstudio-windows\outputs\ARCHITECTURE_AND_SYSTEM_DESIGN.md): deeper subsystem walkthrough
