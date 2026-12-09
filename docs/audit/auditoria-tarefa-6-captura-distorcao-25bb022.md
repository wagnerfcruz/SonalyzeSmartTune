# Native capture, harmonic distortion, and filtered-IR analysis

The merged Tarefa 6 delivery moves native capture behind an injected audio backend, stores harmonic analysis with the capture, exposes distortion and filtered-IR endpoints, and adds the two analysis views. The implementation uses the transfer-function IR for loopback-referenced capture while retaining sweep deconvolution for ESS harmonic packets, and the filtered IR applies a zero-phase spectral mask before returning a signed, loopback-referenced time axis. The main acceptance gap is in the property-test checkpoint: the distortion property is deliberately limited to 20 runs rather than the required 100, and the full backend suite did not complete within 30 minutes in this audit. **Watch for: [confirmed][high] the Marco A checkpoint cannot be accepted until the distortion property meets its required run count and the complete backend suite completes successfully.**

**Verdict**: NEEDS_CHANGES

## High-level view

`NativeCaptureService` centralizes sweep generation, device-session ownership, loopback-relative transfer estimation, clipping status, and capture persistence inputs. Its static gate prevents concurrent sweeps, and the injected `IAudioBackend` plus fake backend make the hardware path testable without audio hardware.

The distortion path separates the transfer IR from ESS analysis appropriately: it runs harmonic decomposition from the microphone sweep, records fundamental, HD2, HD3, THD, and noise-floor curves, and carries unavailable bands as nulls. Its required randomized validation has been reduced below the plan's mandated 100 executions.

The filtered-IR endpoint validates the selected capture, center frequency, and the three supported widths before applying the zero-phase bandpass and returning a decimated signed-time curve. The frontend consumes the problem contract, shows the REW-specific no-distortion message, and aborts stale requests when the selection changes.

<details>
<summary>Issues (2)</summary>

1. **[high][confirmed] Distortion property runs 20 cases, not 100** — `DistortionAnalyzer_RecoversTheKnownHarmonicLevels` sets `MaxTest` from a constant of 20. Raise it to at least 100, then adjust the fixture or test design so that it remains practical without weakening the 1 dB independent oracle.
2. **[high][confirmed] Marco A backend checkpoint is not reproducibly green** — `~/.dotnet/dotnet test backend/Resonalyze.Tests --no-restore` produced no pass/fail result before the 30-minute audit timeout. Profile and fix the slow suite, then record a complete successful run of the required backend command before marking 6.9 complete.

</details>

<details>
<summary>Details</summary>

## Property 12 falls short of the required randomized coverage

**Severity: high. Confidence: confirmed.** `backend/Resonalyze.Tests/Tuning/DistortionPropertyTests.cs:17-28` explicitly defines `Properties = 20` and applies it to Property 12. Tarefa 6.7 and the common task rules require at least 100 FsCheck iterations for every property. Property 13 correctly specifies `MaxTest = 100` at `:80-83`, so the shortfall is isolated to distortion recovery rather than an intentional suite-wide convention.

This property is the only randomized assertion that generated HD2 and HD3 levels are recovered to within 1 dB above the measured noise floor. It does use an independent expected value from the requested harmonic level and rejects cases with too few judged bins at `:45-77`; those are good oracle and no-silent-return safeguards. Reducing the number of generated cases still leaves the required frequency, harmonic-level, and fixture variations under-sampled.

Reproduction: run `~/.dotnet/dotnet test backend/Resonalyze.Tests --no-restore --filter FullyQualifiedName~DistortionPropertyTests`, then inspect the property attribute or its FsCheck output. The test must run at least 100 generated cases. Keep the direct comparison against the input `hd2`/`hd3` rather than calculating the expected result with `DistortionAnalyzer` helpers.

## Marco A has no completed backend-suite evidence

**Severity: high. Confidence: confirmed.** Tarefa 6.9 requires `dotnet test backend/Resonalyze.Tests` to finish green alongside the frontend checks. In this audit, `~/.dotnet/dotnet test backend/Resonalyze.Tests --no-restore` compiled all four projects and began VSTest, but did not report a completed test result before the 1,800-second timeout. The slow property uses a three-second, 48 kHz sweep for each randomized case (`DistortionPropertyTests.cs:21-43`); the source itself documents 20 runs as the performance compromise (`:17-19`).

This blocks the claimed checkpoint even if every focused assertion is logically valid, because the acceptance gate requires a completed full suite and because correcting the run count from 20 to 100 will make the performance problem larger. Reproduce with `~/.dotnet/dotnet test backend/Resonalyze.Tests --no-restore` and retain the terminal summary. Profile the slow test path, reduce fixture size or reuse precomputed independent fixtures where mathematically valid, and rerun the whole suite at `MaxTest = 100`.

## Capture, DSP, API, and UI boundary review

The injected capture service takes the `IAudioBackend` through DI (`backend/Resonalyze.Api/Program.cs:41-42`; `backend/Resonalyze.Api/Services/NativeCaptureService.cs:112-118`) and the fake backend synthesizes a shared-latency loopback/microphone pair with deterministic noise seed 17 (`backend/Resonalyze.Tests/Generators/FakeAudioBackend.cs:109-142`). The capture gate is released in `finally` (`NativeCaptureService.cs:124-136`), avoiding a stuck busy state after a failed device session.

For loopback capture, `NativeCaptureService` obtains the stored acoustic IR through `ComputeAveragedRelativeIr` and separately derives distortion from the microphone sweep (`:242-290`). The analyzer receives the actual deconvolution peak and sweep geometry, masks transition-band readings, and converts non-finite values to JSON-safe nulls (`backend/Resonalyze.Tuning/Distortion/DistortionAnalyzer.cs:84-159`). That separation avoids treating a transfer-function IR as an ESS harmonic packet.

`POST /api/analysis/filtered-ir` rejects missing IDs, non-finite/non-positive center frequencies, unsupported widths, unknown measurements, and centers above Nyquist (`backend/Resonalyze.Api/Endpoints/AnalysisEndpoints.cs:183-230`). `FilteredImpulse.Compute` additionally validates its direct-call inputs and performs a forward FFT, zero-phase mask, inverse FFT, signed-lag conversion, chronological ordering, and display decimation (`backend/Resonalyze.Tuning/Curves/FilteredImpulse.cs:62-133`). The frontend encodes measurement IDs, uses an abort controller for selection changes, retains null curve gaps, and presents the API's Portuguese REW distinction (`frontend/src/areas/AnalyzeArea.tsx:137-238`; `frontend/src/components/DistortionView.tsx:20-44`).

## Validation performed

`git diff --check` returned clean for the working tree and the Tarefa 6 comparison. The task diff from `28a0735^` to merge `25bb022` is restricted to capture/analysis services, tests, and the analysis UI, except for the merge follow-up change to `frontend/src/charts/option.ts`; that follow-up is directly related to chart support.

`npm --prefix frontend test`, `npm --prefix frontend run typecheck`, and `npm --prefix frontend run build` passed: 8 test files and 68 tests passed, type checks passed, and Vite produced a build. Vite reported the existing production bundle-size warning of 1.45 MB (478.83 kB gzip); it is non-blocking for this task. The backend full suite timed out after 30 minutes as described above, so it is not reported as passing.

The checkout was already dirty before this audit: `.kiro/specs/car-audio-alignment-wizard/tasks.md` and `.kiro/specs/car-audio-alignment-wizard/tasks.meta.json` were modified, and `semantic-review/` was untracked. No application or spec file was changed by this audit; this report is the requested review artifact.

</details>

<details>
<summary>File map</summary>

- `backend/Resonalyze.Api/Services/NativeCaptureService.cs` — injected capture pipeline, transfer IR, distortion invocation, and lifecycle gate.
- `backend/Resonalyze.Tuning/Distortion/DistortionAnalyzer.cs` — ESS decomposition, reliability masks, and stored distortion curves.
- `backend/Resonalyze.Tuning/Curves/FilteredImpulse.cs` — zero-phase bandpass and signed-time IR serialization source.
- `backend/Resonalyze.Api/Endpoints/AnalysisEndpoints.cs` — distortion retrieval and filtered-IR HTTP validation/DTOs.
- `backend/Resonalyze.Tuning/Synthetic/SyntheticCabin.cs` — known-harmonic synthetic capture generator.
- `backend/Resonalyze.Tests/Generators/FakeAudioBackend.cs` — deterministic hardware-free audio backend.
- `backend/Resonalyze.Tests/Tuning/NativeCaptureExampleTests.cs` — end-to-end native-capture examples.
- `backend/Resonalyze.Tests/Tuning/DistortionPropertyTests.cs` — distortion and filtered-IR property coverage; source of both findings.
- `frontend/src/areas/AnalyzeArea.tsx` — analysis-view fetch lifecycle and selection UI.
- `frontend/src/components/DistortionView.tsx` — distortion/REW-state presentation.
- `frontend/src/components/FilteredIrView.tsx` — filtered-IR controls and chart presentation.
- `frontend/src/charts/distortionSpec.ts`, `frontend/src/charts/filteredIrSpec.ts`, and `frontend/src/charts/distortionSpec.test.ts` — chart data contracts and frontend examples.

Full diff reviewed: `git diff 28a0735^ 25bb022`.

</details>
