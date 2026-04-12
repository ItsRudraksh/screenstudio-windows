# ScreenStudio Windows - Architecture and System Design

## Document Purpose

This document describes how the current codebase works under the hood. It is written from the implemented repository state, not from aspirational design notes.

The focus is:

- major subsystems
- runtime flow
- data flow
- timing model
- preview/export reconstruction
- layout and compositing behavior
- where major responsibilities live in source

The intended readers are:

- future implementation sessions
- maintainers onboarding into the codebase
- anyone trying to understand how recording, editing, and export fit together

## High-Level System Model

The repository is built around a non-destructive session pipeline:

1. Record source media and interaction metadata.
2. Persist everything into a session folder.
3. Reload that session for preview and export.
4. Reconstruct the final presentation frame-by-frame offline.

The important architectural point is that the project does not try to bake the final polished presentation during capture. It captures enough information to rebuild that presentation later with more control.

## Top-Level Subsystems

```mermaid
flowchart TD
    UI["WinUI Desktop App\nScreenStudio.App"] --> SESSION["RecordingSession"]
    SESSION --> CAPTURE["Capture Subsystem"]
    SESSION --> INPUT["Input Telemetry Subsystem"]
    SESSION --> AUDIO["Audio Subsystem"]
    SESSION --> WRITER["SessionOutputWriter"]

    CAPTURE --> SCREEN["ScreenCaptureEngine"]
    CAPTURE --> WEBCAM["WebcamCapture"]

    INPUT --> CURSOR["CursorTracker"]
    INPUT --> CLICK["ClickTracker"]
    INPUT --> KEYBOARD["KeyboardTracker"]

    AUDIO --> SYSTEMAUDIO["SystemAudioCapture"]
    AUDIO --> MICAUDIO["MicrophoneCapture"]

    WRITER --> SESSIONFOLDER["Session Folder"]

    SESSIONFOLDER --> LOADER["SessionLoader"]
    LOADER --> EDITING["Timeline Editing Layer"]
    LOADER --> PREVIEW["PreviewFrameRenderer"]
    LOADER --> EXPORT["ExportPipeline"]

    EDITING --> MAPPER["TimelineMapper / CompiledTimeline"]

    PREVIEW --> LAYOUT["Render Planning and Layout"]
    EXPORT --> LAYOUT

    LAYOUT --> PRESENT["Presentation Resolvers"]
    PRESENT --> COMPOSITOR["FrameCompositor"]
    COMPOSITOR --> OUTPUT["MP4 or GIF Output"]
```

## Solution Structure

```text
src/
  ScreenStudio.App/
    MainWindow.xaml(.cs)
    ExportWindow.xaml(.cs)

  ScreenStudio.Core/
    Audio/
    Capture/
    Clock/
    Compositing/
    Cursor/
    Editing/
    Encoding/
    Export/
    Interop/
    Models/
    PostProcessing/
    Presets/
    Session/

tests/
  ScreenStudio.Core.Tests/
```

## Main Source-of-Truth Files

The most important files for understanding the current architecture are:

- `src/ScreenStudio.Core/Session/RecordingSession.cs`
- `src/ScreenStudio.Core/Capture/ScreenCaptureEngine.cs`
- `src/ScreenStudio.Core/Capture/WebcamCapture.cs`
- `src/ScreenStudio.Core/Session/SessionOutputWriter.cs`
- `src/ScreenStudio.Core/Session/SessionMetadata.cs`
- `src/ScreenStudio.Core/Export/SessionLoader.cs`
- `src/ScreenStudio.Core/Export/PreviewFrameRenderer.cs`
- `src/ScreenStudio.Core/Export/ExportPipeline.cs`
- `src/ScreenStudio.Core/Editing/TimelineEditDocument.cs`
- `src/ScreenStudio.Core/Editing/TimelineMapper.cs`
- `src/ScreenStudio.Core/Export/ExportRenderPlan.cs`
- `src/ScreenStudio.Core/Export/OutputLayoutPlan.cs`
- `src/ScreenStudio.Core/Export/OutputLayoutResolver.cs`
- `src/ScreenStudio.Core/Compositing/FrameCompositor.cs`
- `src/ScreenStudio.Core/Models/ExportSettings.cs`
- `src/ScreenStudio.Core/Presets/ExportPresetStore.cs`
- `src/ScreenStudio.App/MainWindow.xaml.cs`
- `src/ScreenStudio.App/ExportWindow.xaml.cs`

## Architectural Principles

## 1. Non-Destructive by Default

Session recordings are not rewritten during editing. Instead:

- source media files stay intact
- interaction metadata stays intact
- timeline edits are stored separately
- export-time reconstruction interprets everything at render time

This is why `timeline_edits.json`, presets, focus regions, and content masks all fit the existing architecture cleanly.

## 2. Media and Presentation Are Separated

The capture pipeline records:

- media streams
- interaction metadata

The export pipeline decides how those inputs should look in the final output.

That separation is visible everywhere:

- cursor capture is disabled in WGC and reconstructed later
- webcam is an independent stream rather than pre-baked into the screen capture
- layout is resolved during preview/export
- focus and mask tools are resolved during preview/export

## 3. Preview and Export Share the Same Mental Model

The project increasingly routes preview and export through the same render logic:

- same session loading model
- same timeline mapping model
- same layout planning model
- same presentation resolution model
- same compositor

This is one of the most important architectural strengths in the repository.

## Recording Architecture

## Main Orchestrator: `RecordingSession`

`RecordingSession` is the central runtime coordinator for capture.

Its responsibilities include:

- creating the session output folder
- initializing screen capture
- initializing input trackers
- initializing audio capture
- initializing the encoder path
- initializing optional webcam capture
- managing preview state vs recording state
- starting and stopping the recording clock
- finalizing artifacts and metadata

### Recording Lifecycle

```mermaid
sequenceDiagram
    participant UI as MainWindow
    participant RS as RecordingSession
    participant SC as ScreenCaptureEngine
    participant WC as WebcamCapture
    participant AT as Audio Capture
    participant IT as Input Trackers
    participant EN as Encoder
    participant SW as SessionOutputWriter

    UI->>RS: InitializeAsync(...)
    RS->>RS: Create session folder
    RS->>SC: Initialize screen capture
    RS->>IT: Initialize cursor/click/keyboard trackers
    RS->>AT: Initialize system audio and mic capture
    RS->>EN: Initialize encoder
    RS->>WC: Initialize webcam if enabled
    RS->>SC: Start preview mode

    UI->>RS: StartRecordingAsync()
    RS->>WC: Start webcam first if enabled
    RS->>RS: Start shared high-resolution clock
    RS->>EN: Start encoder consumer task
    RS->>SC: Switch into encoding mode
    RS->>IT: Start trackers
    RS->>AT: Start audio capture

    UI->>RS: StopRecordingAsync()
    RS->>IT: Stop trackers
    RS->>AT: Stop audio capture
    RS->>SC: Stop producing frames
    RS->>WC: Stop webcam and tail-fill if needed
    RS->>EN: Drain frame queue and finalize MP4
    RS->>RS: Stop clock
    RS->>SW: Write metadata and event JSON
```

## Screen Capture Path

## `ScreenCaptureEngine`

`ScreenCaptureEngine` is the main screen-frame producer.

### Confirmed Characteristics

- uses Windows Graphics Capture
- uses D3D11
- uses a free-threaded frame pool
- explicitly disables cursor capture in WGC
- supports preview mode and encoding mode
- applies output-frame-rate gating with `_nextFrameTicks`
- performs gap-fill frame repetition using the most recent encoded pixels
- produces preview frames at a lower callback cadence than raw frame arrival

### Why the Cursor Is Not Captured in Pixels

This is a deliberate architectural choice.

The system records cursor position and related input data separately so that export can later decide:

- whether to smooth it
- whether to hide it while idle
- how to render the shape
- how to apply clicks around it

If the cursor were baked into `screen.mp4`, later presentation logic would be more limited.

### Screen Capture Flow

```mermaid
flowchart TD
    FRAME["WGC Frame Arrives"] --> COPY["Copy surface into staging texture"]
    COPY --> MODE{"Encoding mode?"}
    MODE -- No --> PREVIEW["Publish preview frame"]
    MODE -- Yes --> GATE["Check _nextFrameTicks"]
    GATE --> EARLY{"Too early?"}
    EARLY -- Yes --> DROP["Skip frame for rate gating"]
    EARLY -- No --> PIXELS["Map texture and read BGRA pixels"]
    PIXELS --> GAP["Repeat last frame when slots were missed"]
    GAP --> QUEUE["Enqueue FrameData for encoder"]
    QUEUE --> PREVIEW2["Publish preview every second delivered frame"]
```

## Webcam Capture Path

## `WebcamCapture`

The webcam is treated as its own recorded stream rather than a live overlay permanently baked into the screen capture.

### Confirmed Characteristics

- uses WinRT `MediaCapture`
- uses `MediaFrameReader`
- writes `webcam.mp4`
- tracks `StartOffsetTicks`
- repeats the last available frame when needed to fill timing gaps
- continues tail-filling until the session stop time on shutdown

### Why Webcam Is Independent

Recording webcam separately gives the export pipeline later control over:

- whether the webcam should appear at all
- where it should appear
- how large it should appear
- whether its layout should react to zoom/output settings

That choice is what enabled later PiP, reactive layout, and vertical layout work without redoing the recording model.

## Input Telemetry Architecture

Input telemetry is collected under `src/ScreenStudio.Core/Cursor/`.

### Main Components

- `CursorTracker`
- `ClickTracker`
- `KeyboardTracker`

### Persisted Models

- `CursorSample`
- `ClickEvent`
- `KeyboardEvent`

### Roles

`CursorTracker`

- records cursor motion samples with timestamps

`ClickTracker`

- records click timing, position, and button information

`KeyboardTracker`

- records shortcut-oriented keyboard state
- intentionally focuses on modifier-based and shortcut-relevant interactions rather than all typed text

### Why This Matters

The cursor, click, and keyboard overlays shown during preview/export are not raw capture artifacts. They are reconstructed presentation decisions derived from this telemetry layer.

## Audio Architecture

### Components

- `SystemAudioCapture`
- `MicrophoneCapture`

### Characteristics

- system audio uses WASAPI loopback
- microphone audio is captured independently
- system audio includes a silence keep-alive strategy so loopback capture does not stall on silence

### Export-Time Audio Model

Later phases introduced:

- `AudioExportPlan`
- `AudioExportPlanBuilder`
- `AudioEditGraphBuilder`

This means audio is not just blindly muxed. It is planned against the edited timeline so that trim/cut/speed behavior aligns with the rendered video.

## Session Persistence Model

## `SessionOutputWriter` and `SessionMetadata`

At recording stop, the session is materialized into a folder of explicit artifacts.

### Artifact Set

```mermaid
flowchart TD
    SESSION["Recording Session"] --> SCREEN["screen.mp4"]
    SESSION --> WEBCAM["webcam.mp4 (optional)"]
    SESSION --> SYSA["system_audio.wav (optional)"]
    SESSION --> MICA["mic_audio.wav (optional)"]
    SESSION --> CUR["cursor_events.json"]
    SESSION --> CLK["click_events.json"]
    SESSION --> KEY["keyboard_events.json"]
    SESSION --> META["session_metadata.json"]
    SESSION --> EDITS["timeline_edits.json (later editing)"]
```

### `session_metadata.json`

The metadata model includes session-level facts such as:

- screen width and height
- target FPS
- total frame count
- dropped frame count
- session duration
- audio capture flags and offsets
- webcam captured flag
- webcam dimensions
- webcam FPS
- webcam start offset ticks

This file is critical because the export system does not infer everything from media files alone.

## Session Loading Architecture

## `SessionLoader`

`SessionLoader` is the bridge between the recording world and the editing/export world.

It loads:

- `screen.mp4`
- optional audio tracks
- optional `webcam.mp4`
- `session_metadata.json`
- `timeline_edits.json`
- cursor/click/keyboard JSON

Its output is a typed `RecordingSessionData` object used by preview and export.

### Why This Matters

The session folder is not a loose bag of files. It is a versioned, structured input package for the render pipeline.

## Editing Architecture

## Timeline Model

The editing model lives under `src/ScreenStudio.Core/Editing/`.

Main files:

- `TimelineEditDocument.cs`
- `TimelineSegment.cs`
- `CompiledTimeline.cs`
- `TimelineValidator.cs`
- `TimelineMapper.cs`

### Core Editing Decision

The project uses a segment-based non-destructive edit model, not a general-purpose timeline graph.

Each segment stores:

- source start
- source end
- speed factor

From there, the system compiles a derived edited timeline with explicit edited-time ranges.

### Timeline Flow

```mermaid
flowchart TD
    DOC["timeline_edits.json"] --> VALIDATE["TimelineValidator"]
    VALIDATE --> NORMALIZE["Normalize and merge segments"]
    NORMALIZE --> COMPILED["CompiledTimeline"]
    COMPILED --> MAP1["MapEditedToSource(...)"]
    COMPILED --> MAP2["MapSourceToEdited(...)"]
    MAP1 --> PREVIEW["PreviewFrameRenderer"]
    MAP1 --> EXPORT["ExportPipeline"]
    MAP1 --> AUDIO["AudioEditGraphBuilder"]
```

### Why This Matters

This model is simple enough to stay deterministic and testable, while still enabling:

- trims
- cuts
- speed changes
- reset

It is one of the reasons the repository has been able to add editing without destabilizing the renderer.

## Preview Architecture

## `PreviewFrameRenderer`

Preview is not an unrelated UI-only implementation. It is a render path that reuses the same core ideas as final export.

### Confirmed Preview Behavior

`PreviewFrameRenderer`:

- compiles the current timeline
- maps edited preview time to source time
- resolves render plan and layout
- decodes the screen frame for the mapped source time
- decodes webcam when available
- resolves cursor, zoom, click, keyboard HUD, and other presentation state
- invokes `FrameCompositor`

### Preview Flow

```mermaid
sequenceDiagram
    participant UI as ExportWindow
    participant PFR as PreviewFrameRenderer
    participant TL as TimelineMapper
    participant PLAN as Render/Layout Planning
    participant DECODE as Frame Readers
    participant COMP as FrameCompositor

    UI->>PFR: Render(playheadTime, exportSettings)
    PFR->>TL: Map edited time to source time
    PFR->>PLAN: Resolve render plan and layout
    PFR->>DECODE: Decode screen frame at source time
    PFR->>DECODE: Decode webcam frame if present
    PFR->>PFR: Resolve cursor/zoom/click/HUD/focus/mask state
    PFR->>COMP: Composite final preview frame
    COMP-->>UI: Bitmap for preview surface
```

### Immediate Preview Refresh in Phase 6B

`ExportWindow.xaml.cs` contains a narrow refresh path so that focus-region and content-mask controls update preview immediately without turning every setting mutation into a preview rerender.

This is an intentional UX-performance compromise rather than an inconsistency.

## Export Architecture

## `ExportPipeline`

`ExportPipeline` is the main offline renderer/exporter.

### Confirmed Responsibilities

- load session data
- compile the edited timeline
- build cursor presentation and zoom state machinery
- resolve render plan and output layout
- iterate edited output frames
- map each edited timestamp to source time
- decode screen and optional webcam frames
- composite through `FrameCompositor`
- encode an intermediate composited video
- finish as either:
  - MP4 with timeline-aware audio
  - GIF via transcode

### Export Sequence

```mermaid
sequenceDiagram
    participant UI as ExportWindow
    participant EP as ExportPipeline
    participant SL as SessionLoader
    participant TL as TimelineMapper
    participant PLAN as Render/Layout Planning
    participant FR as Frame Readers
    participant FC as FrameCompositor
    participant ENC as Intermediate Encoder
    participant AUD as Audio Plan
    participant OUT as Final Output

    UI->>EP: ExportAsync(sessionPath, settings, outputPath)
    EP->>SL: Load session data
    EP->>TL: Compile timeline edits
    EP->>PLAN: Resolve render plan and output layout
    loop For each edited output frame
        EP->>TL: Map edited time to source time
        EP->>FR: Decode screen frame
        EP->>FR: Decode webcam frame if needed
        EP->>EP: Resolve cursor/zoom/click/HUD/focus/mask state
        EP->>FC: Composite frame
        FC-->>ENC: BGRA frame
    end
    EP->>ENC: Finalize intermediate video
    alt MP4
        EP->>AUD: Build timeline-aware audio plan
        AUD-->>OUT: Final MP4 mux
    else GIF
        EP->>OUT: GIF transcode via palette workflow
    end
```

## Render Planning and Output Layout

## `ExportRenderPlan`

`ExportRenderPlan` holds render-level decisions derived from output settings.

Its purpose is to answer questions like:

- what output size should be used
- what format branch applies
- what rules should govern the current export

## `OutputLayoutPlan`

`OutputLayoutPlan` is more specific about geometry.

It includes data such as:

- `ScreenRect`
- `WebcamSafeRect`
- `KeyboardHudSafeRect`
- `ScreenScale`

## `OutputLayoutResolver`

`OutputLayoutResolver` turns requested output settings into concrete layout geometry.

This is where the product becomes destination-aware.

### Layout Planning Flow

```mermaid
flowchart TD
    SETTINGS["ExportSettings"] --> FORMAT["ExportRenderPlan"]
    SETTINGS --> PRESET["PlatformExportPresetResolver"]
    PRESET --> LAYOUT["OutputLayoutResolver"]
    FORMAT --> LAYOUT
    LAYOUT --> PLAN["OutputLayoutPlan"]
    PLAN --> SCREENRECT["ScreenRect"]
    PLAN --> WEBCAMSAFE["WebcamSafeRect"]
    PLAN --> KEYBOARDSAFE["KeyboardHudSafeRect"]
    PLAN --> SCALE["ScreenScale"]
```

### Why This Matters

Before explicit layout planning, overlays and screen fit tend to drift into assumptions tied to one canvas model.

With the current design:

- vertical output is explicit
- safe areas are explicit
- the compositor receives geometry rather than guessing geometry

## Platform Presets vs Reusable Presets

This repository now has two different preset concepts.

## Platform Presets

Implemented through `PlatformExportPresetResolver`.

These are thin runtime defaults that adapt layout and output settings for destinations.

Examples of what they influence:

- output aspect ratio intent
- vertical layout defaults
- destination-specific sizing behavior

## Reusable Presets

Implemented through:

- `ExportPresetDocument`
- `ExportPresetStore`

These persist real user-configured export state to JSON.

### Preset Model

```mermaid
flowchart TD
    USERSETTINGS["Current ExportSettings"] --> CLONE["Clone full settings state"]
    CLONE --> DOC["ExportPresetDocument"]
    DOC --> STORE["ExportPresetStore JSON persistence"]
    STORE --> LOAD["Load preset later"]
    LOAD --> WINDOW["ExportWindow applies preset"]
    WINDOW --> PREVIEW["Preview reflects restored state"]
    WINDOW --> EXPORT["Export uses restored state"]
```

### Why Both Exist

Platform presets answer:

- "What should the app default to for this destination?"

Reusable presets answer:

- "What exact state do I want to save and reapply later?"

That separation is appropriate and already reflected in the codebase.

## Presentation Resolvers

Several features resolve render-time state from session data plus export settings.

### Examples

- cursor presentation resolution
- zoom state generation
- focus region resolution
- content mask resolution
- reactive webcam layout resolution

The common pattern is:

- store authoring settings in stable models
- resolve them against current time and current layout
- feed the resolved result into `FrameCompositor`

This keeps the compositor focused on drawing rather than on interpreting user input or persisted configuration.

## Focus Region and Content Mask Architecture

## Models

- `FocusRegionSettings`
- `ContentMaskSettings`
- both wired into `ExportSettings`

## Resolvers

- `FocusRegionResolver`
- `ContentMaskResolver`

## Rendering

- `FocusRegionRenderer`
- `ContentMaskRenderer`
- integrated into `FrameCompositor`

### Coordinate System Decision

Focus and mask data are stored in normalized source coordinates rather than output-canvas coordinates.

This is important because the same source recording may be rendered into different output layouts. By storing intent relative to the source and resolving later, the tool remains layout-aware.

### Focus and Mask Flow

```mermaid
flowchart TD
    SETTINGS["ExportSettings.FocusRegion / ContentMask"] --> NORMALIZED["Normalized source-space bounds"]
    NORMALIZED --> RESOLVE["Resolve against current ScreenRect and source dimensions"]
    RESOLVE --> CANVASRECT["Canvas-space rects for current output layout"]
    CANVASRECT --> MASK["ContentMaskRenderer"]
    CANVASRECT --> FOCUS["FocusRegionRenderer"]
    MASK --> COMPOSITOR["FrameCompositor"]
    FOCUS --> COMPOSITOR
```

## Compositing Architecture

## `FrameCompositor`

`FrameCompositor` is where the final visual frame is assembled.

It is one of the most important files in the repository because it defines actual layer order.

### Confirmed Layer Order

The current compositor order is:

1. background
2. optional zoom matrix
3. shadow
4. clipped screen bitmap, optionally blurred
5. content mask inside the clipped screen layer
6. focus region spotlight inside the clipped screen layer
7. cursor
8. click indicators
9. restore zoom transform
10. webcam PiP in canvas space
11. keyboard HUD in canvas space

### Why This Order Matters

This ordering encodes several important product decisions:

- screen content can zoom, but webcam does not zoom with it
- content masking hides underlying screen content before focus and pointer overlays
- the focus spotlight affects the clipped screen layer, not the whole canvas
- cursor and click feedback remain visible after focus/mask processing
- webcam and keyboard HUD are fixed canvas overlays

### Compositor Layer Diagram

```mermaid
flowchart TD
    BG["1. Background"] --> ZOOM["2. Apply zoom transform if active"]
    ZOOM --> SHADOW["3. Draw screen shadow"]
    SHADOW --> SCREEN["4. Draw clipped screen bitmap"]
    SCREEN --> MASK["5. Draw content mask inside screen layer"]
    MASK --> SPOT["6. Draw focus spotlight inside screen layer"]
    SPOT --> CURSOR["7. Draw cursor"]
    CURSOR --> CLICKS["8. Draw click indicators"]
    CLICKS --> RESTORE["9. Restore zoom transform"]
    RESTORE --> WEBCAM["10. Draw webcam PiP in canvas space"]
    WEBCAM --> HUD["11. Draw keyboard HUD in canvas space"]
```

## Motion Blur

Motion blur exists inside the compositor, but its current implementation should be described precisely:

- it is driven by zoom scale delta
- it uses Gaussian blur
- it is not directional motion-vector blur

That distinction matters because it affects performance expectations and future extension work.

## Webcam Rendering Architecture

## `WebcamRenderer`

Webcam frames are rendered after zoom restoration, so they stay anchored to the output canvas.

### Confirmed Behavior

- the webcam stream is center-cropped to square before fitting into PiP geometry
- the shape can be circular or rounded-rectangle
- in vertical layouts the webcam is constrained to resolved safe areas
- reactive webcam behavior is layout-constrained

### Consequence

The webcam behaves like a presenter overlay, not like part of the captured screen plane.

That is consistent with how the rest of the system treats destination-aware composition.

## Keyboard HUD Architecture

## `KeyboardHudRenderer`

The keyboard HUD is also rendered in canvas space after zoom restoration.

This means:

- it does not zoom with the screen
- it follows its own safe-area layout rules
- it is resolved from keyboard event metadata at the currently mapped source time

## MainWindow Runtime Architecture

## `MainWindow.xaml.cs`

The main application window is responsible for the live recording workflow.

### MainWindow Responsibilities

- target selection
- camera enumeration and selection
- preview display
- start/stop recording
- export launch

### MainWindow Interaction Flow

```mermaid
sequenceDiagram
    participant User
    participant MW as MainWindow
    participant Picker as GraphicsCapturePicker
    participant RS as RecordingSession
    participant EW as ExportWindow

    User->>MW: Pick capture target
    MW->>Picker: Show picker
    Picker-->>MW: GraphicsCaptureItem
    MW->>RS: Create and initialize recording session
    RS-->>MW: Preview frames

    User->>MW: Start recording
    MW->>RS: StartRecordingAsync()

    User->>MW: Stop recording
    MW->>RS: StopRecordingAsync()

    User->>MW: Export
    MW->>EW: Open export window for session folder
```

## ExportWindow Runtime Architecture

## `ExportWindow.xaml.cs`

The export window is the authoring surface for preview and export settings.

### Confirmed Responsibilities

- load session data
- render preview frames
- apply timeline edits
- save and load reusable presets
- apply platform presets
- mutate export settings
- trigger final export through `ExportPipeline`

### ExportWindow Interaction Flow

```mermaid
sequenceDiagram
    participant User
    participant EW as ExportWindow
    participant SL as SessionLoader
    participant PFR as PreviewFrameRenderer
    participant EPS as ExportPresetStore
    participant EP as ExportPipeline

    EW->>SL: Load session folder
    SL-->>EW: RecordingSessionData

    User->>EW: Change playhead or settings
    EW->>PFR: Render current preview frame
    PFR-->>EW: Preview bitmap

    User->>EW: Save preset
    EW->>EPS: Persist current ExportSettings

    User->>EW: Apply preset
    EW->>EPS: Load preset
    EW->>PFR: Re-render preview

    User->>EW: Export
    EW->>EP: ExportAsync(...)
```

## End-to-End Data Model

From a systems perspective, the project revolves around four data categories:

## 1. Source Media

- `screen.mp4`
- `webcam.mp4`
- `system_audio.wav`
- `mic_audio.wav`

## 2. Interaction Metadata

- cursor samples
- click events
- keyboard events

## 3. Session Metadata

- dimensions
- frame counts
- durations
- flags
- offsets

## 4. Authoring Metadata

- `timeline_edits.json`
- reusable preset documents
- focus-region settings
- content-mask settings
- output format/layout settings

These categories combine during preview/export to produce the final rendered output.

## Design Consequences of the Current Architecture

## Strengths

### Shared Preview/Export Model

Because preview and export use the same core render logic, the system avoids an entire class of bugs where the preview lies about what export will do.

### Non-Destructive Session Model

The project can continue to add new presentation tooling without invalidating previously recorded sessions, because raw source artifacts remain stable and interpretation happens later.

### Clear Separation of Responsibility

- capture produces data
- editing remaps time
- layout resolves geometry
- resolvers interpret state
- compositor draws pixels
- export packages output

That is a healthy architectural split.

## Current Tradeoffs

### Not a General-Purpose NLE

The timeline model is intentionally constrained. That keeps it simple and deterministic, but it also means the editor is not modeled as a multi-track graph.

### Desktop Build Verification Is Environment-Sensitive

The core architecture is validated in build/tests, but the app shell still depends on the practical realities of WinUI and Windows App SDK tooling.

### Some Presentation Effects Are Intentionally First-Generation

Examples:

- motion blur is Gaussian, not directional
- cursor rendering is telemetry-driven rather than from raw captured pixels

These are reasonable tradeoffs for the current architecture, but they should be documented honestly.

## Test and Verification Architecture

The test suite is concentrated in `tests/ScreenStudio.Core.Tests/`.

The current repository history shows targeted test coverage around:

- timeline editing
- audio edit graph planning
- audio export planning
- GIF export settings
- cursor presentation
- reactive webcam layout
- webcam PiP
- motion blur
- keyboard HUD
- output layout resolution
- preset persistence
- focus-region resolution
- content-mask resolution
- compositor behavior for focus and mask layers

## Current Verification Snapshot

As documented in the latest repository context:

- core build passes
- tests pass with 95 tests on `net9.0-windows10.0.19041.0`
- tests pass with 95 tests on `net10.0-windows10.0.19041.0`
- app CLI build remains blocked by the known `MSB4062` PRI tooling issue
- Visual Studio remains the meaningful WinUI verification path

## Practical Mental Model for Future Work

When changing this codebase, the most useful way to think about it is:

- `RecordingSession` owns capture orchestration
- session artifacts define replayable truth
- `SessionLoader` turns that truth into typed runtime data
- timeline editing changes time, not media files
- layout planning changes geometry
- presentation resolvers change interpretation
- `FrameCompositor` changes final pixels
- export packaging changes output format and audio handling

If new work preserves that structure, it will likely fit the system cleanly.

## Final Architecture Summary

ScreenStudio Windows is now a layered recording-and-reconstruction system:

- WinUI starts and manages recording sessions
- capture components record media and metadata into a session folder
- editing metadata remaps time non-destructively
- preview and export both reload the session and reconstruct presentation state
- layout planning resolves how the output should be composed
- the compositor assembles the final frame in a precise layer order
- the export pipeline packages the rendered result as MP4 or GIF

That is the current real architecture of the repository.
