# ScreenStudio Windows

Windows-native screen recorder, editor, and export tool inspired by Screen Studio, built around a non-destructive pipeline.

## Current Status

This repository reflects a completed V1 baseline through Phase 6. The product can:

- record screen video
- optionally record webcam video in parallel
- capture cursor, click, and keyboard metadata separately
- capture system audio and microphone audio
- preview and export through a shared presentation pipeline
- apply timeline edits non-destructively
- export MP4 or GIF
- apply destination-aware layouts and platform presets
- persist reusable export presets
- author focus-region spotlighting and content masking

The implementation is real and code-backed. The current documentation set is intended to describe what is actually in the repository, not a speculative future architecture.

## V1 Capabilities

### Recording

- Screen capture is handled through Windows Graphics Capture with a D3D11-backed pipeline.
- Cursor pixels are intentionally not captured by WGC; cursor presentation is reconstructed from telemetry.
- Screen frames are encoded to `screen.mp4`.
- Optional webcam capture is recorded independently to `webcam.mp4`.
- System audio and microphone audio are captured into separate WAV files.
- Cursor, click, and keyboard events are persisted as JSON session artifacts.

### Editing and Export

- Timeline edits are stored as metadata in `timeline_edits.json`.
- Preview and export both map edited time back to source time.
- Export composition is performed offline with SkiaSharp.
- Export supports MP4 and GIF.
- Audio export is timeline-aware and supports track selection, gain controls, and polish modes.
- Output layout planning supports horizontal and explicit vertical `9:16` composition.
- Platform presets are applied as runtime defaults over output and layout settings.

### Presentation Controls

- Cursor smoothing and click indicators
- Auto zoom
- Motion blur during zoom transitions
- Keyboard shortcut HUD
- Webcam PiP with reactive layout behavior
- Cursor idle hiding
- Focus-region spotlighting
- Content masking
- Reusable export presets

## Architecture Overview

The system is organized around a deliberate separation between capture-time data collection and export-time presentation:

1. Recording captures media streams and interaction metadata with minimal visual baking.
2. Session artifacts are stored in a folder that becomes the source of truth for later editing and export.
3. Preview and export reload those artifacts, compile any timeline edits, and reconstruct the final presentation frame-by-frame.
4. The compositor applies layout, zoom, overlays, webcam, focus tools, and other presentation effects offline.

In practical terms, the product is closer to a recording-plus-rendering system than a traditional destructive editor.

For the full system walkthrough, see [outputs/ARCHITECTURE_AND_SYSTEM_DESIGN.md](outputs/ARCHITECTURE_AND_SYSTEM_DESIGN.md).

## Repository Layout

```text
ScreenStudio.slnx
src/
  ScreenStudio.App/          WinUI 3 desktop application
  ScreenStudio.Core/         Capture, session, editing, export, compositing logic
tests/
  ScreenStudio.Core.Tests/   Core validation suite
plans/                       Working context and roadmap documents
outputs/                     Phase completions and generated project documentation
```

## Core Projects

- `src/ScreenStudio.App/ScreenStudio.App.csproj`
- `src/ScreenStudio.Core/ScreenStudio.Core.csproj`
- `tests/ScreenStudio.Core.Tests/ScreenStudio.Core.Tests.csproj`

Target frameworks:

- App: `net10.0-windows10.0.19041.0`
- Core: `net9.0-windows10.0.19041.0`
- Tests: `net9.0-windows10.0.19041.0;net10.0-windows10.0.19041.0`

## Tech Stack

### Application Stack

| Layer | Technology |
| --- | --- |
| Desktop UI | WinUI 3 |
| App model | Unpackaged Windows desktop app |
| App runtime | .NET 10 |
| Core library runtime | .NET 9 |
| Tests | xUnit on .NET 9 and .NET 10 |
| Screen capture | Windows Graphics Capture |
| Webcam capture | WinRT `MediaCapture` and `MediaFrameReader` |
| Audio capture | WASAPI via NAudio |
| Offline compositing | SkiaSharp |
| D3D interop | Vortice Direct3D11 and DXGI |
| Encode/decode/mux | Bundled `ffmpeg.exe` via ffmpeg process orchestration |

### Windows APIs and Platform Features Used

The current implementation depends on a set of Windows-native APIs and platform behaviors:

- Windows Graphics Capture for screen capture
- `GraphicsCapturePicker` for target selection
- Direct3D 11 / DXGI interop for screen-frame handling
- WinRT `MediaCapture` for webcam capture
- WASAPI loopback and microphone capture
- low-level mouse and keyboard hooks for click and shortcut telemetry
- Per-Monitor V2 DPI awareness for cursor-to-frame alignment

### NuGet Packages and External Dependencies

#### App project packages

| Package | Version | Purpose |
| --- | --- | --- |
| `Microsoft.WindowsAppSDK` | `1.7.250401001` | WinUI 3 desktop app runtime and tooling |
| `Microsoft.Windows.SDK.BuildTools` | `10.0.26100.1742` | Windows SDK build tasks |

#### Core project packages

| Package | Version | Purpose |
| --- | --- | --- |
| `Vortice.Direct3D11` | `3.8.3` | D3D11 device and texture interop |
| `Vortice.DXGI` | `3.8.3` | DXGI interop support |
| `NAudio` | `2.3.0` | WASAPI system audio and mic capture |
| `FFMpegCore` | `5.1.0` | ffmpeg process orchestration helpers |
| `SkiaSharp` | `3.119.2` | Offline compositing and overlay rendering |

#### Test project packages

| Package | Version | Purpose |
| --- | --- | --- |
| `coverlet.collector` | `6.0.4` | Test coverage integration |
| `Microsoft.NET.Test.Sdk` | `17.14.1` | Test host/runtime support |
| `xunit` | `2.9.3` | Test framework |
| `xunit.runner.visualstudio` | `3.1.4` | Visual Studio test runner integration |

#### External binary dependency

| Dependency | Location | Purpose |
| --- | --- | --- |
| `ffmpeg.exe` | `src/ScreenStudio.App/Assets/ffmpeg/ffmpeg.exe` | Screen encoding, decoding, muxing, audio graph execution, and GIF transcoding |

## Supported OS and Platform

### Current Platform Target

- Architecture target: `x64`
- Runtime identifier: `win-x64`
- App packaging mode: unpackaged desktop app

### Supported Windows Versions

The current repository state indicates:

- the app manifest explicitly declares Windows 10 and Windows 11 support
- the app project sets `TargetPlatformMinVersion` to `10.0.17763.0`
- the app project targets `net10.0-windows10.0.19041.0`
- the core and test projects are built against `windows10.0.19041.0`

### Practical Interpretation

The safest implementation-backed statement is:

- supported desktop OS family: Windows 10 and Windows 11
- supported architecture: x64
- practical code baseline: modern Windows 10/11 environments with the Windows APIs needed by Windows Graphics Capture, D3D11 interop, WinRT media capture, and WinUI 3

Because the core library and tests target `windows10.0.19041.0`, the repository's practical development and verification baseline is closer to Windows 10 2004+ and Windows 11 than to older Windows 10 releases, even though the app project carries a lower platform minimum declaration.

## Minimum Hardware and Runtime Requirements

The repository does not currently include benchmark-based minimum hardware certification. There is no measured "lowest supported machine" matrix checked into source control.

What the implementation does clearly imply is the following practical minimum environment:

| Requirement Area | Practical Requirement |
| --- | --- |
| CPU architecture | 64-bit CPU, because the app targets `win-x64` and `x64` |
| GPU / graphics | A Direct3D 11-capable Windows system able to use Windows Graphics Capture |
| Display | A capturable desktop, window, or display target supported by Windows Graphics Capture |
| RAM | No formal benchmarked minimum documented in repo; enough memory for WinUI, frame capture, Skia composition, and ffmpeg-based encode/decode workloads |
| Storage | Enough free disk space for session artifacts such as MP4 and WAV files; larger recordings will grow quickly because raw session folders can contain multiple media tracks plus JSON metadata |
| Audio devices | Optional for silent video export, but system audio and microphone features assume usable Windows audio devices |
| Webcam | Optional overall, but required for webcam recording and PiP features |

### Conservative Practical Setup

For a real user or developer machine, the current implementation is best matched to:

- Windows 10 or Windows 11 x64 desktop or laptop
- D3D11-capable GPU and up-to-date graphics drivers
- at least one normal display capture target
- enough local storage for recorded sessions and exported outputs

That is intentionally phrased as a practical requirement set, not a performance guarantee or marketing-style minimum spec claim.

## Main Runtime Flow

### Record Flow

1. The WinUI app selects a capture target through `GraphicsCapturePicker`.
2. `RecordingSession` initializes capture engines, trackers, encoders, and audio capture.
3. Preview starts before recording is committed.
4. When recording begins, the session clock starts, the encoder consumer runs, and capture switches into encoding mode.
5. On stop, the session drains and finalizes output files plus metadata/event artifacts.

### Export Flow

1. `SessionLoader` loads a previously recorded session folder.
2. The timeline edit document is loaded or defaulted.
3. Preview and export compile the edited timeline and map edited time to source time.
4. Output layout and render-plan settings are resolved from `ExportSettings`.
5. Screen and optional webcam frames are decoded through ffmpeg-backed readers.
6. `FrameCompositor` builds the final output frame.
7. Export writes a composited intermediate video, then either muxes final MP4 with audio or transcodes to GIF.

## Session Artifact Model

A recorded session folder is expected to contain some or all of the following:

| Artifact | Purpose |
| --- | --- |
| `screen.mp4` | Primary captured screen video |
| `webcam.mp4` | Optional webcam recording |
| `system_audio.wav` | Optional system audio capture |
| `mic_audio.wav` | Optional microphone audio capture |
| `cursor_events.json` | Cursor positions and related samples |
| `click_events.json` | Click events and timing |
| `keyboard_events.json` | Keyboard shortcut-oriented telemetry |
| `session_metadata.json` | Session dimensions, timing, and capture summary |
| `timeline_edits.json` | Non-destructive edit metadata |

## Important Source Areas

### App

- `src/ScreenStudio.App/MainWindow.xaml.cs`
- `src/ScreenStudio.App/ExportWindow.xaml.cs`

### Session and Capture

- `src/ScreenStudio.Core/Session/RecordingSession.cs`
- `src/ScreenStudio.Core/Session/SessionMetadata.cs`
- `src/ScreenStudio.Core/Session/SessionOutputWriter.cs`
- `src/ScreenStudio.Core/Capture/ScreenCaptureEngine.cs`
- `src/ScreenStudio.Core/Capture/WebcamCapture.cs`

### Export and Editing

- `src/ScreenStudio.Core/Export/SessionLoader.cs`
- `src/ScreenStudio.Core/Export/PreviewFrameRenderer.cs`
- `src/ScreenStudio.Core/Export/ExportPipeline.cs`
- `src/ScreenStudio.Core/Editing/TimelineEditDocument.cs`
- `src/ScreenStudio.Core/Editing/TimelineMapper.cs`

### Layout, Compositing, and Presets

- `src/ScreenStudio.Core/Export/ExportRenderPlan.cs`
- `src/ScreenStudio.Core/Export/OutputLayoutPlan.cs`
- `src/ScreenStudio.Core/Export/OutputLayoutResolver.cs`
- `src/ScreenStudio.Core/Export/PlatformExportPresetResolver.cs`
- `src/ScreenStudio.Core/Compositing/FrameCompositor.cs`
- `src/ScreenStudio.Core/Presets/ExportPresetStore.cs`
- `src/ScreenStudio.Core/Models/ExportSettings.cs`

## Build and Verification

Project verification guidance is currently documented in `build_test_verification_commands.txt`.

### Core Build

```powershell
dotnet build src\ScreenStudio.Core\ScreenStudio.Core.csproj -c Debug --nologo
```

### App Build

```powershell
.\build-app.ps1
```

Important note:

- The repository uses [build-app.ps1](C:\Coding\screenstudio-windows\build-app.ps1) as the canonical app-build path.
- The script uses the Visual Studio MSBuild toolchain so app verification does not depend on the old plain-`dotnet` PRI-failure path.
- Visual Studio/manual runtime verification is still important for validating actual WinUI interaction behavior.

### Test Suite

```powershell
dotnet test tests\ScreenStudio.Core.Tests\ScreenStudio.Core.Tests.csproj -v minimal
```

### Latest Verified Baseline

As reflected by the current context and Phase 7 completion state:

- Core build passes.
- App build verification is expected to run through `.\build-app.ps1`.
- Test suite passes with `252/252` tests on `net9.0-windows10.0.19041.0`.
- Test suite passes with `252/252` tests on `net10.0-windows10.0.19041.0`.

## Dependencies

### Core

- `Vortice.Direct3D11`
- `Vortice.DXGI`
- `NAudio`
- `FFMpegCore`
- `SkiaSharp`

### App

- `Microsoft.WindowsAppSDK`
- `Microsoft.Windows.SDK.BuildTools`

The app project also bundles `Assets\ffmpeg\ffmpeg.exe` into output.

## Documentation Index

### Core project documents

- [outputs/V1_COMPLETION.md](outputs/V1_COMPLETION.md)
- [outputs/ARCHITECTURE_AND_SYSTEM_DESIGN.md](outputs/ARCHITECTURE_AND_SYSTEM_DESIGN.md)
- [plans/screenstudio-windows-context.md](plans/screenstudio-windows-context.md)

### Phase completion history

- [outputs/PHASE_1_COMPLETION.md](outputs/PHASE_1_COMPLETION.md)
- [outputs/PHASE_2_COMPLETION.md](outputs/PHASE_2_COMPLETION.md)
- [outputs/PHASE_3_COMPLETION.md](outputs/PHASE_3_COMPLETION.md)
- [outputs/PHASE_4_COMPLETION.md](outputs/PHASE_4_COMPLETION.md)
- [outputs/PHASE_5_COMPLETION.md](outputs/PHASE_5_COMPLETION.md)
- [outputs/PHASE_6_COMPLETION.md](outputs/PHASE_6_COMPLETION.md)

## Known Limitations

- Plain `dotnet build src\ScreenStudio.App\ScreenStudio.App.csproj` should not be treated as the repository's canonical app verification path; use `.\build-app.ps1` instead.
- Visual Studio/manual runtime checks remain the meaningful acceptance path for the desktop app shell and interactive WinUI behavior.
- The current editing model is intentionally segment-based and non-destructive, not a full multi-track NLE.
- Motion blur is implemented as a zoom-driven Gaussian blur, not a directional motion-vector blur.
- Cursor presentation is metadata-reconstructed rather than pixel-captured from WGC.

## What V1 Means Here

V1 does not mean "feature complete compared to the original macOS product." It means the Windows implementation has reached a coherent, documented, and verified first full product milestone with:

- real capture
- real session persistence
- real non-destructive editing
- real preview/export parity
- real presentation tooling
- real preset persistence
- real automated test coverage in the core pipeline

That is the baseline documented by the V1 and architecture documents in `outputs/`.
