# ScreenStudio Windows — Unified Phase 14 Completion

**Date:** 2026-04-18  
**Scope:** Phase 14A through Phase 14B  
**Repository State Reflected:** Current source tree after the staged export foundation and the concurrent export-worker implementation

## Summary

Phase 14 is implemented in the repository for the currently intended scope of `14A` through `14B`.

This phase does not add a new product surface in the same way that earlier phases did. Instead, it upgrades the export engine from a coarse, mostly serial post-processing loop into an explicit staged pipeline and then into a true concurrent bounded-worker export path:

- explicit staged export ownership and progress reporting
- logical frame-length-safe pooled buffer handling
- preserved full-attempt hardware fallback from frame `0`
- concurrent decode, composite, and encode workers over bounded queues
- thread-safe export progress updates under concurrent stage execution
- explicit pending-packet disposal and teardown ownership

Phase 14 stays aligned with the repository’s existing constraints:

- legacy and newer sessions still open through the same loader/session paths
- no new session artifact contract was introduced for export concurrency
- hardware fallback behavior remains the same bounded full-retry contract from 14A
- the export-window status surface stays truthful to the active pipeline stage
- the repo does not fork into separate “serial export” and “parallel export” subsystems

## What Phase 14 Added

### Phase 14A — Export Pipeline Staging And Progress Architecture

Phase 14A established the bounded export-engine-v2 foundation by making stage ownership explicit before true concurrency was introduced.

Key files:

- [ExportPipeline.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ExportPipeline.cs)
- [ExportPipelineStageModel.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ExportPipelineStageModel.cs)
- [ExportPipelineProgressTracker.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ExportPipelineProgressTracker.cs)
- [ExportOwnedBuffer.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ExportOwnedBuffer.cs)
- [FrameData.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Capture\FrameData.cs)
- [FFmpegEncoder.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Encoding\FFmpegEncoder.cs)
- [RawFrameEncoder.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Encoding\RawFrameEncoder.cs)
- [ExportWindow.xaml.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.App\ExportWindow.xaml.cs)
- [ExportPipelineHardwareFallbackTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\ExportPipelineHardwareFallbackTests.cs)
- [ExportPipelineProgressTrackerTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\ExportPipelineProgressTrackerTests.cs)

What the feature does:

- replaces one opaque serial export loop with explicit staged ownership for `decode -> composite -> encode -> finalize`
- adds bounded stage handoff types so frame ownership is explicit rather than implicit
- introduces a dedicated progress tracker that reports stage-aware completion instead of one coarse frame percentage
- preserves the existing hardware-fallback contract:
  - hardware failure deletes the temp video
  - the full attempt restarts from frame `0`
  - software H.264 becomes the retry path
- hardens pooled-buffer correctness by introducing logical frame `ByteCount`
- ensures encoders write only the logical frame payload length instead of the entire rented backing-array length
- updates export-window status text so retry attempts and stage state are reflected truthfully

Important architectural detail:

- 14A is the staging/foundation pass, not yet the true concurrent pipeline
- its value is making handoff ownership, progress semantics, and fallback behavior explicit enough that 14B could build on them without rewriting export from scratch

### Phase 14B — Multi-Threaded / Pipelined Export Implementation

Phase 14B completes the code-side concurrency pass by running decode, composite, and encode as bounded concurrent workers over the 14A stage model.

Key files:

- [ExportPipeline.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ExportPipeline.cs)
- [ExportPipelineProgressTracker.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ExportPipelineProgressTracker.cs)
- [ExportPipelineStageModel.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ExportPipelineStageModel.cs)
- [ExportPipelineProgressTrackerTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\ExportPipelineProgressTrackerTests.cs)
- [ExportPipelineStageQueueTests.cs](C:\Coding\screenstudio-windows\tests\ScreenStudio.Core.Tests\ExportPipelineStageQueueTests.cs)

What the feature does:

- runs decode, composite, and encode as three concurrent worker loops instead of a publish-then-immediate-take serial handoff
- upgrades stage queues from the 14A bounded ownership model into bounded concurrent handoff queues with capacity `2`
- keeps queue ownership explicit and disposes unread packets during teardown so failed or canceled attempts do not leak pending stage buffers
- makes stage-progress reporting thread-safe under concurrent worker updates
- preserves the same bounded full-attempt hardware fallback contract introduced in 14A
- keeps export-window stage messaging and retry-attempt labeling aligned with actual pipeline state

Important architectural detail:

- 14B extends the existing 14A export-engine-v2 design instead of introducing a second export architecture
- decode, composite, and encode become concurrent, but final output correctness, fallback semantics, and session compatibility still route through the same export subsystem

## Phase 14 Architecture Impact

Phase 14 is the export-side equivalent of the deeper runtime programs from Phase 13: it converts an implicit, mostly serial execution model into an explicit staged engine with bounded ownership and then into true concurrent workers without invalidating prior behavior.

### 1. Export Ownership Became Explicit

Before 14A, export behaved more like one large orchestration loop with coarse milestones than a pipeline with clear ownership.

Phase 14 now makes these boundaries explicit:

- decoded source frame ownership
- composited frame ownership
- encoded frame consumption ownership
- finalize-stage progress ownership
- retry-attempt state ownership

That matters because concurrency is only safe once the code can say exactly who owns each frame buffer at each step.

### 2. Pooled Buffer Safety Was Tightened Before Concurrency Expanded

The `ByteCount` change in [FrameData.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Capture\FrameData.cs) is a critical enabling fix, not just an incidental cleanup.

Phase 14 now separates:

- backing-array size
- actual logical frame payload size

That removes the risk of writing extra bytes from oversized rented arrays when the export path moves more aggressively through pooled memory.

### 3. Progress Reporting Now Reflects Pipeline Reality

Before 14A, progress was comparatively coarse.

Phase 14 now tracks:

- active stage
- attempt index
- decoded frame completion
- composited frame completion
- encoded frame completion
- finalize progress
- whether the current attempt is the software fallback attempt

That makes the export UI more truthful under both staged serial work and concurrent worker execution.

### 4. Concurrency Landed Without a Parallel Export Subsystem

A major success condition for this phase was avoiding a split between an “old serial exporter” and a “new concurrent exporter.”

The delivered state keeps:

- the same [ExportPipeline.cs](C:\Coding\screenstudio-windows\src\ScreenStudio.Core\Export\ExportPipeline.cs) orchestrator
- the same fallback contract
- the same export-session loading path
- the same output-finalization path
- the same export-window status surface

while replacing the internal stage execution model with bounded concurrent workers.

### 5. The Remaining Gap Is Validation Depth, Not Missing Core Architecture

As reflected in the current roadmap/context docs, the main remaining 14B follow-up is no longer architectural churn. It is proof:

- representative-session benchmark baselines
- repeatable before/after measurements
- manual responsiveness and correctness signoff across session shapes

That is the right remaining gap for this phase.

## Verification

Reported code-path verification for the current Phase 14 state:

- `dotnet test tests/ScreenStudio.Core.Tests/ScreenStudio.Core.Tests.csproj --filter "ExportPipeline|FFmpegEncoder"` passed on both `net9.0-windows10.0.19041.0` and `net10.0-windows10.0.19041.0`
- `.\build-app.ps1` passed

Phase 14 test coverage specifically includes:

- hardware-fallback behavior
- stage-progress monotonicity
- concurrent tracker updates
- pending-queue disposal for unread packets

## Manual Validation

Manual validation was also reported for the 14B implementation.

Observed on the reported machine/session:

- a `49` second export with multiple pause/resume spans completed in roughly `03:55` to `04:00`
- export progress remained live and stage-aware during the run
- the app did not enter a “Not Responding” state during export
- Task Manager diagnostics were observed for CPU, GPU, and memory activity during the run

These are useful practical signs that the concurrency pass is doing real work:

- the UI remained responsive
- progress remained truthful enough to follow
- the process showed actual hardware/resource engagement under load

But these should still be interpreted as manual confidence signals, not the final representative-session benchmark program that the original 14B exit criteria called for.

## Residual Gap

Phase 14 is implemented in code, but one explicit validation gap remains relative to the original 14B exit criteria:

- representative-session benchmark-based proof of export-time improvement

What is already covered well enough to consider the architecture delivered:

- staged ownership
- bounded concurrent worker execution
- thread-safe stage progress tracking
- pending-packet teardown behavior
- preserved full-attempt hardware fallback
- manual responsiveness/correctness smoke validation

What still deserves a repeatable close-out pass:

- benchmark runs across multiple representative session shapes
- before/after timing comparison against the pre-14B path where possible
- repeatable reporting of elapsed export time, responsiveness, and resource utilization under comparable conditions

## Final State

The current repository baseline now includes both parts of Phase 14:

- `14A` delivered the staged export foundation and logical frame-length safety
- `14B` delivered the true bounded concurrent decode/composite/encode worker model on top of that foundation

The repo is no longer waiting on another export-architecture rewrite. The remaining Phase 14 work is validation depth and benchmark proof, not missing core implementation.
