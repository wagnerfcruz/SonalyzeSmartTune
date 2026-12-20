# Third-Party Notices

`Resonalyze.Tauri` is distributed under the MIT License (`License.md`) and incorporates the acoustic and digital signal processing engine (`Resonalyze.Dsp`) from upstream **DIMOSUS/Resonalyze** (`v0.8.8`, commit `4de20ec`, Copyright (c) 2023 dimosus, MIT License).

## 1. Upstream Origin & Attribution

- **Project**: [DIMOSUS/Resonalyze](https://github.com/DIMOSUS/Resonalyze)
- **Baseline Tag / Commit**: `v0.8.8` (`4de20ec8a5496c1f1190c20172f40df5a4cf9b52`)
- **Author**: Dmitry Budik (`dimosus`)
- **License**: MIT License (`License.md`)

## 2. Backend (.NET 8) Packages

| Package | Version | License | Copyright Notice |
|---------|---------|---------|------------------|
| MathNet.Numerics | 5.0.0 | MIT | Copyright (c) 2002-2022 Math.NET |
| PortAudioSharp2 | 1.0.6 | MIT | Copyright (c) PortAudioSharp Contributors / Ross Bencina & Phil Burk (PortAudio MIT) |
| Microsoft.AspNetCore.OpenApi | 8.0.25 | MIT | Copyright (c) .NET Foundation and Contributors |
| Swashbuckle.AspNetCore | 6.6.2 | MIT | Copyright (c) 2016 Richard Morris |
| .NET 8 Runtime (`Microsoft.NETCore.App`) | 8.0.x | MIT | Copyright (c) .NET Foundation and Contributors |

## 3. Frontend (React / TypeScript) & Desktop Shell (Tauri / Rust) Packages

| Package | Version | License | Copyright Notice |
|---------|---------|---------|------------------|
| React, React-DOM | ^18.2.0 | MIT | Copyright (c) Meta Platforms, Inc. and affiliates |
| Apache ECharts | ^6.1.0 | Apache-2.0 | Copyright (c) 2017-2025 The Apache Software Foundation |
| echarts-for-react | ^3.0.6 | MIT | Copyright (c) 2016 Hustcc |
| Lucide React | ^0.344.0 | ISC | Copyright (c) 2020 Lucide Contributors |
| @tauri-apps/api, @tauri-apps/cli | ^1.5.x | Apache-2.0 / MIT | Copyright (c) 2019-2024 Tauri Programme within The Commons Conservancy |
| Tauri Rust Crate (`tauri`) | 1.5 | Apache-2.0 / MIT | Copyright (c) 2019-2024 Tauri Programme within The Commons Conservancy |
| Serde / Serde_JSON | 1.0 | Apache-2.0 / MIT | Copyright (c) Erick Tryzelaar and David Tolnay |

### Frontend test-only packages (not bundled)

Referenced only by `frontend`'s automated tests (`npm --prefix frontend test`). They are not compiled into or shipped
with the application bundle.

| Package | Version | License | Copyright Notice |
|---------|---------|---------|------------------|
| Vitest | 3.2.x | MIT | Copyright (c) 2021-Present Vitest Team |
| fast-check | 3.23.x | MIT | Copyright (c) 2017 Nicolas Dubien |

## 4. Bundled Reference Data (Upstream `Resonalyze.Dsp`)

`backend/Resonalyze.Dsp/Data/GrasFreeFieldCorrections.csv` is an extract of the free-field and random-incidence correction table published by **GRAS Sound & Vibration A/S** ([GRAS_Free-field_and_Random_Incidence_Corrections.xlsx](https://www.grasacoustics.com/fileadmin-gras/downloads/GRAS_Free-field_and_Random_Incidence_Corrections.xlsx), SHA-256 `13ab5f3ccbbf1ab53774496cdcc9765e2d79180a99df50309188a7e502e7620b`). It carries the measured 0°/30°/60°/90° columns of the microphone families Resonalyze scales from; the remaining angles and the random-incidence column are not reproduced. The numbers are GRAS measurement data, used here to estimate the angular behaviour of a user's own microphone, and are neither modified nor presented as Resonalyze's own. GRAS is not affiliated with this project.

## 5. Upstream Windows-Only Packages (Not Bundled in macOS Build)

The upstream Windows WinForms application (`DIMOSUS/Resonalyze`) additionally references `NAudio` (2.3.0, MIT), `OxyPlot` (2.2.0, MIT), `SkiaSharp` / `HarfBuzzSharp` (2.88.8 / 7.3.0.2, MIT), `PDFsharp-GDI` (6.2.4, MIT), `YamlDotNet` (16.2.1, MIT), `NetSparkleUpdater` (3.0.1, MIT), and `Tracy-CSharp` (0.13.1, MIT/BSD-3-Clause in `Tracy` profile only). Those packages are not compiled or distributed in the macOS `Resonalyze.Tauri` binary.

## 6. Method and Protocol Credits

### Audited source revisions (T28)

The traceability audit in [docs/T28-SKILL-TCC-COVERAGE.md](docs/T28-SKILL-TCC-COVERAGE.md)
pins `ayukhno/autosound-tuning-skill` at `3eacb53e2becd6a2039d9a54941c94b3fc24c5d6`
(MIT code; CC BY-SA 4.0 documentation) and `ayukhno/autosound-tcc` at
`e0babdc4a954f5a3b4c82715c828de374f431541` (Apache-2.0; its Lucide assets have separate ISC notices).
The TCC pins the skill at `a7966a0bc468abdfcf7a5ef907633571d35bda8d`; both audited skill trees
pin their Resonalyze fork at `b0ce9fb685cfc7886d071c45c2b99a1c3b69eb48`. These are reference
revisions, not a claim that those repositories or assets are bundled. T28 adds only path/object metadata
and original traceability analysis; no third-party source, documentation text or asset is copied.
The fork pin is distinct from SmartTune's DIMOSUS baseline recorded in section 1.

Ideas, thresholds and procedures from the projects below were reimplemented in C# in `Resonalyze.Tuning` and the
corresponding UI flows. No source file is copied, and documentation released under a share-alike licence is only
paraphrased, never reproduced.

| Project | License | What was taken |
|---------|---------|----------------|
| autosound-tcc | Apache-2.0 | The idea of the summability rule: two captures may only be summed when they share a round, a configuration version, a sample rate and phase (`Resonalyze.Tuning/Quality/SummabilityRule.cs`, Req. 10.10). |
| autosound-tuning-skill | MIT (code) / CC BY-SA 4.0 (documentation, paraphrased) | The capture protocol — nine driver points for each front driver, at least three for the subwoofer, p5 for each rear door, optional passenger points — and the subwoofer sweep starting at 10 Hz (`Resonalyze.Tuning/Quality/CaptureProtocol.cs`, Req. 3.3, 11.1–11.3, 11.9), plus the forgotten-subsonic heuristic between 12 and 20 Hz (`Resonalyze.Tuning/Quality/ForgottenSubsonicDetector.cs`, Req. 11.7). |
| autosound-tuning-skill v3.3.3 (MIT code © 2026 ayukhno; documentation CC BY-SA 4.0, paraphrased) | MIT / CC BY-SA 4.0 | The junction-evaluation method reimplemented in `Resonalyze.Tuning/Junctions/`: the Largura_30 (`JunctionMetrics.Width30Oct`), the Margin (`JunctionMetrics.Margins`), the near-tie rule of `CandidateRanking`, the Nulo_Robusto (`JunctionMetrics.RobustWorstNullDb`), the subwoofer leak (`SubIntegrationSolver`), the three junction classes (`JunctionClass`), the coherent power sum (`JunctionMetrics.PowerSumDb`) and the arrival triangulation (`ArrivalTriangulation`). Nothing from HOLMImpulse is used: the reference application's own algorithms, code and resources are not part of this implementation. |
| autosound-tuning-skill v3.3.3 (junction constants) | MIT / CC BY-SA 4.0 | The method's constants, restated from the design's table in `JunctionConstants`: the ±30° phase window, the ±0.10/0.02 ms Margin reaches, the near-tie tolerances, the −3.5 dB dip limit, the −6…+12 dB sub level grid, the seven robust-null perturbations, the leak thresholds, the reading windows and the 0.15 ms triangulation spread. |
| RAW-CAt (YouTube channel, *How to choose crossovers for your drivers* and the *SQ Tuning Session* series) | Not incorporated as code or data; thresholds paraphrased from published video content | The per-junction THD limits (10 % for the subwoofer, 3 % for midbass↔mid, 2 % for mid↔tweeter) in `JunctionClass.ThdWarnPercent`; the widening of the bass low-pass window to 40–200 Hz for subs with an early natural roll-off; the Fs floor rule (2×Fs at 24 dB/oct, 3×Fs at 12 dB/oct, 4×Fs at 6 dB/oct) in `Resonalyze.Tuning/Envelope/DriverProtection.cs`; and the vented-box subsonic protection in `SubsonicProtection`. No video, audio, transcript or graphic is redistributed. |
| autosound-tuning-skill (MMM method, T21) | MIT (code) / CC BY-SA 4.0 (documentation, paraphrased) | The moving-microphone method (MMM) as a statistical magnitude: periodic noise streamed in overlapping windows, power accumulated per band, dropouts excluded whole, and the tonal mean reported with spatial dispersion and uncertainty instead of an impulse response (`Resonalyze.Dsp/MmmStreamingAccumulator.cs`, `Resonalyze.Tuning/Quality/MmmObservation.cs`). No source file is copied; the method is reimplemented in C#. |
| autosound-tuning-skill / RAW-CAt (product EQ rules, T22) | MIT (code) / CC BY-SA 4.0 (documentation, paraphrased) | The equalization practices restated in `Resonalyze.Tuning/Eq/`: correcting persistent resonances and left/right differences before the broad tonal shape; extending a way's EQ about one octave past its acoustic crossing so the ways are symmetric before they sum; never boosting a narrow null that does not react; the T20 envelope's ceiling as the boost limit; and re-running the delay and polarity search after any PEQ that moves a junction. No source file, curve or measurement is copied; the rules are reimplemented in C#. |

## 7. REW Interoperability (T24)

The bridge in `Resonalyze.Tuning/Import/Rew/` talks to the user's own **Room EQ Wizard** installation through its local
REST API. No REW code, binary, resource, measurement file or preset is redistributed with SmartTune; the REW is neither
bundled nor required, and the T7 text-export path keeps working with the REW closed.

| Material | Origin and version | Licence | What is used |
|---------|--------------------|---------|--------------|
| REW local API (HTTP protocol) | Room EQ Wizard, as documented in the API guide the user's installation serves at `localhost:4735` (`/doc.json`), and in the community `rew-mcp-server` project's transcription of it (`Docs/rew_api.md`, MIT) | REW is proprietary software by John Mulcahy, used here only through its published interface; no REW code is copied | The endpoint shapes the bridge calls (`/application`, `/application/commands`, `/doc.json`, `/measurements`, `/measurements/{id}`, `/measurements/{id}/impulse-response`), the command body shape (`{"command", "parameters"}`) and the documented array encoding — 32-bit floats, big-endian, base64 — reimplemented in C# in `RewApiClient.cs` and `RewJson.cs`. The bridge also reads the REW's own `/doc.json` at runtime to discover the version and the paths an installation actually offers, so no release's shape is hardcoded. |
| `rew-mcp-server` | Community Python MCP server for the REW API, read as documentation of the protocol only | MIT | The knowledge that the API answers a measurement list keyed by index, that the UUID is the stable identity and that the impulse response carries `startTime`, `sampleRate` and `sampleInterval`. No Python source is copied; the C# adapter is an independent implementation of the documented HTTP interface. |
| REW array-encoding worked example | The REW API guide's own example: `PgAAAD6AAAA+wAAAPwAAAA==` → `{0.125, 0.25, 0.375, 0.5}` | Test vector, reproduced verbatim as a fact of the protocol | `RewApiBridgeTests.TheRewArrayDecoderFollowsTheDocumentedBigEndianExample` asserts the C# decoder against this published example. |
| Carrier parity fixture (T24.1) | Written for this project (`backend/Resonalyze.Tests/Tuning/RewCarrierParityTests.cs`) | MIT (this project) | A synthetic Gaussian impulse written both as a T7 text export and as an API payload, with the tolerances documented in the fixture's own remarks. No REW measurement data is checked in. |
| Parity bench (T24.3) | Written for this project (`backend/Resonalyze.Tests/Tuning/RewParityBenchTests.cs`, `RewCultureIndependenceTests.cs`) | MIT (this project) | Four synthetic measurement shapes (subwoofer, midbass, tweeter, whole-sample arrival), each written both ways, compared sample by sample, in magnitude, in phase and in the derived metrics, with the tolerances and their reasons stated in the fixture. A deliberately perturbed response and a loosened-tolerance guard keep the bench from being vacuous. No REW measurement data, preset or impulse file is checked in. |
| REW measurement samples | None | — | SmartTune ships no REW measurement, export, preset or `.mdat` file. The fixtures are synthetic impulses generated in the tests. |

## 8. Perceptual Listening Panel (T26)

The blind listening panel in `Resonalyze.Tuning/Perceptual/` organises what the user reports about a system they hear.
**No EMMA or AYA material is redistributed**: no judging form, no trademark or logo, no regulation text, no score sheet
and no audio track, lyric or recording is bundled, copied or reproduced. The rubric shipped with the app
(`PerceptualRubrics.Neutral`) is written for this project: it names seven generic automotive-audio attributes — bass
attack localization, focus, height, width, depth, timbre and dynamics — in the app's own words, with no weight, score or
classification, and it states in every sheet and summary that it never estimates an official score.

| Material | Origin and version | Licence | What is used |
|---------|--------------------|---------|--------------|
| Perceptual rubric (`PerceptualCriteria.cs`) | Written for this project (T26) | MIT (this project) | The seven attribute names, the neutral guidance text and the non-estimation statement. No official form, criterion wording, weight or classification of EMMA or AYA is reproduced or referenced. |
| EMMA / AYA names | Used only as the subject the user is preparing for | Trademarks of their respective owners, not used as marks of this app | The names appear in documentation and in the non-estimation statement as the sanctioning bodies whose official score this app does **not** produce. No logo, badge or trade dress is used, and nothing suggests endorsement or affiliation. |
| User track identifiers (`trackId`, `trackName`, `excerpt`) | Supplied by the user at listening time | Belongs to the user | Stored as metadata only: an id, a name and an excerpt label such as "0:42–1:05". No audio file, waveform, lyric or album art is stored or transmitted. |
| Blind order generator (`PerceptualBlindPlanner.cs`) | Written for this project (T26) | MIT (this project) | A Fisher–Yates shuffle over a SplitMix64 stream, so a recorded seed reproduces the same order on any runtime. The algorithm is standard and no third-party implementation is copied. |
| Levelling reused for the trim | `Resonalyze.Tuning/Verification/VariantLeveler.cs` (T18, this project) | MIT (this project) | The trim and the residual each preset carries into a session are the ones the A/B levelling already computed; the panel reuses them and does not re-derive a level. |

## 9. Refinement over an Existing Preset (T23)

The refinement in `Resonalyze.Tuning/Refinement/` builds on the junction method of T10–12, the verification of T18 and the
product EQ of T22. **No source file, curve or measurement from a third party is copied or redistributed.** The
distinction the roadmap asks for is kept explicit below: the *code* of the tuning skill is MIT, and its *documentation and
case studies* are CC BY-SA 4.0 and are only paraphrased — never reproduced, and never quoted as text or as a measurement.

| Material | Origin and version | Licence | What is used |
|---------|--------------------|---------|--------------|
| The A/B delta workflow (base A, candidate B, empty delta reproduces A, a stale delta is refused, a tie inside the repeatability preserves A) | The design of this project (T23), informed by the practices described in `autosound-tuning-skill` v3.3.3 | MIT (code) / CC BY-SA 4.0 (documentation, paraphrased) | The workflow itself is written for this project in `RefinementDelta.cs`, `RefinementRevision.cs` and `RefinementCandidates.cs`. From the skill's documentation only the *practice* is taken — evaluate the current preset as its own candidate and keep it when a change is not measurable — paraphrased in this project's own words. No paragraph, checklist, table or case study of the documentation is reproduced. Any adaptation of that documentation that this project distributes remains under CC BY-SA 4.0, as its licence requires, and this notice is the attribution. |
| The repeatability used to preserve A (`RefinementRepeatability.GainDb`) | `JunctionConstants.NearTieLossDb` (this project, T10–12) | MIT (this project) | The 0.1 dB near-tie the junction method already uses for two candidates is reused as the refinement's repeatability, so the refinement is never more sensitive than the method that feeds it. No new threshold is introduced and no third-party number is copied. |
| The four candidates' readings (timbre, left/right symmetry, junction sum, change count) | `Resonalyze.Tuning/Verification/SumPredictor.cs` and `Junctions/JunctionMetrics.cs` (this project) | MIT (this project) | The predicted sums are the verification's own, read on the verification's shared grid by the same reader; the Vale is `JunctionMetrics.DipDb`. The refinement adds no metric of its own and re-derives nothing. |
| The retime and the structural alternative | `Resonalyze.Tuning/Junctions/SubIntegrationSolver.cs` and `Eq/ProductEqEngine.cs` (this project) | MIT (this project) | The retime is the bass junction solver's own best candidate; the structural alternative moves the crossover on the profile's grid and fits the product EQ against the predicted channel response. Nothing from a third-party optimiser is used. |
| Memory slots A and B | A convention of this project (T23) | MIT (this project) | Slot A is the backup and is never written; an accepted delta always lands in slot B and the flow can return to A. The names are this project's and describe the DSP's own memories, not a third-party preset bank. |

## 10. Copilot and Optional Audit (T27)

The optional copilot in `Resonalyze.Tuning/Copilot/` interprets what the deterministic engine and the listening panel
already produced. **No model, provider SDK, credential or prompt corpus is redistributed**: the engine computes every
applicable value, the copilot is off by default, and the offline mode finishes the adjustment without any external call.
The provider seam (`ICopilotProvider`) has an offline implementation and one generic HTTP adapter written for this
project; no vendor SDK is referenced.

| Material | Origin and version | Licence | What is used |
|---------|--------------------|---------|--------------|
| AgentBridge (Resonalyze upstream) | `DIMOSUS/Resonalyze` (`v0.8.8`, commit `4de20ec`), `source/Integration/AgentBridge/` | MIT | The *approach*: a JSON contract with stable ids, a package of evidence built for a model, a validator that refuses a proposal naming an id the package does not carry, and provenance recorded with every answer. Reimplemented in C# for this project (`CopilotEvidence.cs`, `CopilotOpinion.cs`, `CopilotOpinionValidator.cs`). No AgentBridge source file is copied, and the clipboard transport, the WinForms packaging and the vendor prompt text are not part of this implementation. |
| autosound-tuning-skill (review loop) | MIT (code) / CC BY-SA 4.0 (documentation, paraphrased) | MIT / CC BY-SA 4.0 | The *procedure* of a second reviewer answering the first model's divergences after a control measurement, and of judging an adopted change by trial rather than by confidence. Restated in `CopilotMode.cs`, `CopilotOpinionValidator.cs` and `CopilotComparison.cs`; no skill text, prompt or case study is reproduced. |
| autosound-tcc | Apache-2.0 | Apache-2.0 | The retained-case benchmark shape — confirmed hypotheses, re-measurements, time and cost per resolved case — as a way to decide whether a second review earns its cost. No code is copied; the aggregate in `CopilotComparisonBuilder` is a plain sum and ratio written here. |
| OpenAI-compatible chat protocol | The de-facto `POST {base}/chat/completions` request/response shape, documented publicly | Protocol, not code | The request body (`model`, `messages`, `temperature`) and the response fields the adapter reads (`choices[0].message.content`, `usage.prompt_tokens`, `usage.completion_tokens`) in `HttpCopilotProvider`. No SDK, no client library and no vendor resource is bundled; the endpoint and the model are the user's own configuration. |
| Provider names | Used only to label which model produced which opinion | Trademarks of their respective owners, not used as marks of this app | A provider id appears in a seat's configuration and in an opinion's provenance so the user can compare providers. No logo, badge or endorsement is implied, and no provider is bundled or required. |
| Credentials | Supplied by the user, stored in the operating system's keychain | Belongs to the user | `KeychainCopilotSecretStore` writes the key through the macOS `security` tool into the login keychain under `com.sonalyze.smarttune.copilot`, passes it to a provider per call, and never writes it to a project file, a log or a DTO — the API answers only whether a credential exists. On a platform without that keychain the store is in-memory and the key does not survive the process. |

## 11. DSP Export and Round-Trip Conference (T25)

The export in `Resonalyze.Tuning/Export/` writes the EQ profile files of the formats `Resonalyze.Dsp` already carries
(`IEqProfileFormat` and its implementations, inherited from upstream **DIMOSUS/Resonalyze** v0.8.8, MIT) and reads them
back through the same implementations' own readers. **No third-party codec, reader, preset sample or fixture is added
by T25**: the writers and readers are the project's own code, and the conference's tolerances are derived from the
device profile's own resolution.

| Material | Origin and version | Licence | What is used |
|---------|--------------------|---------|--------------|
| EQ profile formats (Equalizer APO text, REW filter settings, Generic CSV, EasyEffects JSON, CamillaDSP YAML, Audiotec-Fischer 30-band bank, miniDSP biquads, GraphicEQ) | `Resonalyze.Dsp` (upstream DIMOSUS/Resonalyze v0.8.8, commit `4de20ec`), already incorporated | MIT | The writers and readers themselves, unchanged: T25 only maps a channel's declared PEQ bank onto the curve each format carries, and reads it back through the same `TryImport`. No format grammar, codec or sample file is added or copied. |
| Device preset samples | None | — | SmartTune ships no manufacturer preset, no device-saved file and no third-party preset bank. The fixtures are synthetic banks built in the tests (`backend/Resonalyze.Tests/Tuning/DspExportTests.cs`, `DspExportPersistenceTests.cs`). |
| Round-trip tolerances | Written for this project (T25) | MIT (this project) | The frequency, gain, Q, preamp and cascade tolerances are derived from the profile's own grid and band gain step (`DspRoundTripVerifier`), so no third-party tolerance table is copied. |
| Q conventions (RBJ / symmetric / classic) | `Resonalyze.Dsp/PeqQConvention.cs`, already incorporated (upstream) | MIT | The exact, invertible Q rescale the export restates a band with and the conference converts back from. No new convention is introduced. |
| SHA-256 content hash | .NET BCL (`System.Security.Cryptography`) | MIT | The file's content hash, as the project file and the round-trip record identify the text that was written and the text that was read back. |

## 12. Backend Test-Only Packages (Not Bundled)

The packages below are referenced only by the automated test project `backend/Resonalyze.Tests` (property-based tests). They are not compiled into or distributed with the `Resonalyze.Tauri` application.

| Package | Version | License | Copyright Notice |
|---------|---------|---------|------------------|
| FsCheck, FsCheck.Xunit | 2.16.6 | BSD-3-Clause | Copyright (c) 2008-2014, Kurt Schelfthout |
| FSharp.Core (transitive dependency of FsCheck) | 4.2.3 | MIT | Copyright (c) Microsoft Corporation |

## 13. Python Review Bench (T29)

The dual-engine review in `Resonalyze.Tuning/Review/` runs the C# engine and an optional Python bench over the same
contract. **No third-party Python package is bundled, installed or imported**: the bench (`scripts/t29_python_review.py`)
uses only the Python standard library (`cmath`, `json`, `math`, `sys`, `functools`), so it runs on a machine where the
native C# flow already works, without installing anything. The bench is an independent implementation of the same
published method, not a port of the C# code: it reads no file of this repository, imports no module of it and calls no
C# code. The native flow never depends on it — a missing interpreter, a crash or a timeout is a state the report carries.

| Material | Origin and version | Licence | What is used |
|---------|--------------------|---------|--------------|
| Python bench (`scripts/t29_python_review.py`) | Written for this project (T29) | MIT (this project) | The biquad synthesis (RBJ cookbook, Butterworth/Linkwitz-Riley/Bessel/Chebyshev prototypes), the all-pass sections, the rotation law, the PEQ bands, the delay, the polarity and the gain, re-derived from the contract's own numbers; the junction metrics (Largura_30, Perda_de_Soma, Vale, Nulo_Robusto, the crossing column, the residual group delay) and the ordering rule. No C# source file is read, imported or called. |
| Shared origin of the formulas | `autosound-tuning-skill` v3.3.3 (MIT code © 2026 ayukhno; documentation CC BY-SA 4.0, paraphrased) | MIT / CC BY-SA 4.0 | Both engines follow the same published table of the method: the ±30° phase window, the 96-points-per-octave grid, the −3.5 dB dip limit, the seven robust-null perturbations, the near-tie tolerances and the ordering rule. The bench restates them in Python from the design's table; no skill text, prompt, table or case study is reproduced. Any adaptation of that documentation that this project distributes remains under CC BY-SA 4.0, as its licence requires, and this notice is the attribution. |
| Contract (`Resonalyze.Tuning/Review/PythonReviewContract.cs`) | Written for this project (T29) | MIT (this project) | The JSON both engines read: the plants on the decision grid, the profile's grid, the junction class, the resolved chains and the candidates. The chains are resolved by the solver's own `ChainsFor`, so the bench cannot re-derive a different chain from the request. |
| Runner (`Resonalyze.Tuning/Review/PythonReviewRunner.cs`) | Written for this project (T29) | MIT (this project) | The external process: the contract on stdin, the answer on stdout, a timeout and an explicit unavailable/failed state. No third-party process wrapper is used; the .NET BCL's `System.Diagnostics.Process` is the only dependency. |
| Report and tolerances (`Resonalyze.Tuning/Review/PythonReviewReport.cs`) | Written for this project (T29) | MIT (this project) | The two-stage comparison (the sum of the same adjustment first, the ordering of the same candidates second), the per-position result and the classification of a divergence as calculation or criterion. The tolerances are this project's own, stated once in `PythonReviewTolerances`. |
| Python interpreter | The user's own installation (`python3`, or `SONALYZE_PYTHON`) | Not bundled | The bench is run as an external process; no interpreter, wheel, virtual environment or package is shipped with SmartTune. |

## 14. Guided Decision Trial (T30)

The guided measurement that decides between the candidates lives in `Resonalyze.Tuning/Review/GuidedDecision*.cs`. It
adds **no third-party code and no third-party asset of any kind**: it reads the T29 report, the T18 verification's own
leveler and predictor, and the project's own records, and it writes nothing but its own records and its own Portuguese
text. Nothing is downloaded, embedded or copied at build time or at run time, and the endpoints run entirely in-process.

| Material | Origin and version | Licence | What is used |
|---------|--------------------|---------|--------------|
| Guided decision domain (`Resonalyze.Tuning/Review/GuidedDecisionModels.cs`, `GuidedMeasurementPlanner.cs`, `GuidedDecisionEvaluator.cs`, `GuidedDecisionBenchmark.cs`) | Written for this project (T30) | MIT (this project) | The prediction snapshot taken before the presets are applied, the planner's two-part rule (the divergence must exceed the measured repeatability AND move the choice), the first trial's steps, the verdict's rules and the retained cases' aggregate. No third-party algorithm, table or text is reproduced. |
| Reuse of T18 and T29 | This project's own code | MIT (this project) | The levelled A/B comes from `Resonalyze.Tuning/Verification/VariantLeveler.cs` and the measured sum from `VerificationService.cs` / `SumPredictor.cs`; the predictions come from `PythonReviewReport.cs`. The guided flow calls them and never re-implements a leveler, a predictor or a comparison. |
| Endpoints (`Resonalyze.Api/Endpoints/GuidedDecisionEndpoints.cs`) | Written for this project (T30) | MIT (this project) | The HTTP surface: the plan, the decision, the consultation and the benchmark. The only dependency is ASP.NET Core's own `Microsoft.AspNetCore.Http`. |

## MIT License

```text
Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in the
Software without restriction, including without limitation the rights to use, copy,
modify, merge, publish, distribute, sublicense, and/or sell copies of the Software,
and to permit persons to whom the Software is furnished to do so, subject to the
following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF
CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE
OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

## BSD 3-Clause License (FsCheck)

```text
Copyright (c) 2008-2014, Kurt Schelfthout
All rights reserved.

Redistribution and use in source and binary forms, with or without modification,
are permitted provided that the following conditions are met:

* Redistributions of source code must retain the above copyright notice, this
  list of conditions and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright notice, this
  list of conditions and the following disclaimer in the documentation and/or
  other materials provided with the distribution.

* Neither the name of FsCheck nor the names of its contributors may be used to
  endorse or promote products derived from this software without specific prior
  written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED.
IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT,
INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT
NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR
PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY,
WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE)
ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
POSSIBILITY OF SUCH DAMAGE.
```
