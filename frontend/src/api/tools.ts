import { request } from './client';
import type { ChannelConfig } from './types';

/** Clients of the routes behind the Ajustar and Analisar tools: AI copilot, MMM, EQ, envelope, refinement, export, reviews. */

type Curve = [number, number | null][];
const get = <T>(path: string, signal: AbortSignal) => request<T>(path, signal);
const send = <T>(path: string, body: unknown, signal: AbortSignal, method: 'POST' | 'PUT' = 'POST') =>
  request<T>(path, signal, JSON.stringify(body), 'application/json', method);
const id = encodeURIComponent;

// ---- AI copilot ----
export type CopilotMode = 'Offline' | 'Copilot' | 'CopilotWithReviewer';
export type CopilotRole = 'Primary' | 'Reviewer';
export interface CopilotSeatInput { providerId: string; model: string; endpoint: string | null }
export interface CopilotSeat extends CopilotSeatInput { role: CopilotRole; requiresCredential: boolean; hasCredential: boolean }
export interface CopilotConfig {
  mode: CopilotMode; modeLabel: string; primary: CopilotSeat; reviewer: CopilotSeat | null; acceptedOpinions: number;
}
export interface CopilotQuantity { key: string; label: string; value: number | null; unit: string; reason: string | null }
export interface CopilotEvidence { evidenceId: string; kind: string; pointId: string | null; readings: CopilotQuantity[]; summary: string }
export interface CopilotContext {
  sessionRevisionId: string; baseId: string | null; evidence: CopilotEvidence[]; values: CopilotQuantity[];
  prompt: string; messages: string[];
}
export interface AcceptedOpinion {
  opinion: {
    hypothesis: string; discriminatingTest: string;
    observations: { evidenceId: string; quantity: CopilotQuantity }[];
    uncertainties: { key: string; description: string }[];
    provenance: { model: string; createdUtc: string };
  };
  review: { verdict: string; verdictLabel: string; reasoning: string; discriminatingTest: string | null } | null;
  acceptedUtc: string;
}
export interface CopilotAnswer {
  accepted: AcceptedOpinion; promptTokens: number | null; completionTokens: number | null; latencyMs: number; messages: string[];
}
export const copilotApi = {
  config: (signal: AbortSignal) => get<CopilotConfig>('/copilot/config', signal),
  saveConfig: (body: { mode: CopilotMode; primary: CopilotSeatInput; reviewer: CopilotSeatInput | null }, signal: AbortSignal) =>
    send<CopilotConfig>('/copilot/config', body, signal, 'PUT'),
  saveKey: (seat: CopilotSeatInput, secret: string, signal: AbortSignal) =>
    send<{ hasCredential: boolean }>('/copilot/credential', { providerId: seat.providerId, endpoint: seat.endpoint, secret }, signal, 'PUT'),
  test: (role: CopilotRole, signal: AbortSignal) =>
    send<{ status: string; latencyMs: number | null; message: string }>('/copilot/test', { role }, signal),
  context: (signal: AbortSignal) => get<CopilotContext>('/copilot/context', signal),
  ask: (question: string, signal: AbortSignal) => send<CopilotAnswer>('/copilot/ask', { question }, signal),
  opinions: (signal: AbortSignal) => get<AcceptedOpinion[]>('/copilot/opinions', signal),
  comparison: (signal: AbortSignal) => get<{ messages: string[]; rendered: string }>('/copilot/comparison', signal)
};

// ---- MMM ----
export interface MmmObservation {
  id: string; roundId: string; channelId: string; region: string; quantity: string; unit: string; calibrationState: string;
  acceptedFrames: number; excludedFrames: number; dropouts: unknown[]; meanDb: Curve; uncertaintyDb: Curve;
  levelSeries: { timeSeconds: number; levelDbfs: number | null; levelDb: number | null; continuous: boolean }[]; createdUtc: string;
  /** Valid windows per band of `meanDb`; absent in older projects. A null mean with windows is silence; with none, never measured. */
  validFrameCountsByBand?: number[] | null;
}
export interface MmmObserveInput {
  roundId: string; channelId: string; region: string; samplesFloat32Base64: string; sampleRateHz: number;
  baseSplDb?: number | null; baseOrigin: 'Measured' | 'Nominal' | 'Unknown'; unit?: string;
}
export const mmmApi = {
  observe: (body: MmmObserveInput, signal: AbortSignal) => send<MmmObservation>('/mmm/observe', body, signal),
  list: (signal: AbortSignal) => get<MmmObservation[]>('/mmm/observations', signal)
};

// ---- Product EQ ----
export interface EqBand { slot: number; type: string; frequencyHz: number; gainDb: number; q: number; convention: string; bypassed: boolean }
export interface EqProposal {
  channelId: string; changed: boolean; reason: string | null; bands: EqBand[]; totalEqDb: Curve; maxGainMaskDb: Curve;
  rmsErrorBeforeDb: number | null; rmsErrorAfterDb: number | null; highestBoostDb: number | null; slotCount: number; warnings: string[];
}
export interface EqPair { left: EqProposal; right: EqProposal; differenceBeforeDb: number | null; differenceAfterDb: number | null; warnings: string[] }
export interface EqBank { channelId: string; configVersionId: string | null; junctionsToReverify: string[] | null; slots: EqBand[] }
export const eqApi = {
  review: (channelId: string, pairedChannelId: string | null, boostPolicy: string, signal: AbortSignal) =>
    send<EqProposal | EqPair>('/eq/review', { channelId, pairedChannelId, boostPolicy }, signal),
  saveBank: (channelId: string, slots: EqBand[], expectedConfigVersionId: string | null, source: string, signal: AbortSignal) =>
    send<EqBank>(`/eq/${id(channelId)}/bank`, { slots, declarationSource: source, expectedConfigVersionId }, signal, 'PUT')
};

// ---- Operating envelope ----
export interface EnvelopeLimit { value: number | null; origin: string; originLabel: string }
export interface ChannelEnvelope {
  channelId: string; digitalHeadroomDb: EnvelopeLimit; electricalHeadroomDb: EnvelopeLimit; maxGainCeilingDb: EnvelopeLimit;
  compressionOnsetDb: EnvelopeLimit; clippingOnsetDb: EnvelopeLimit; testedRangeDb: EnvelopeLimit;
}
export interface Envelope { channels: ChannelEnvelope[]; mapRevision: string | null }
export interface DriverStage { channelId: string; name: string; nominalPowerW: number | null; impedanceOhms: number | null; fsHz: number | null }
export interface GainMap {
  sourceName: string; dspInputs: unknown[]; dspOutputs: { outputNumber: number; channelId: string }[]; amplifiers: unknown[];
  drivers: DriverStage[]; controls: { controlId: string; displayName: string; kind: string; shared: boolean; channels?: string[] | null }[];
  mapRevision: string | null;
}
export interface JunctionLimits {
  junction: string; name: string; thdWarnPercent: number;
  minSafeHighPassHzByChannel: Record<string, number>; fsHzByChannel: Record<string, number>; thdCrossingHzByChannel: Record<string, number>;
}
export const envelopeApi = {
  get: (signal: AbortSignal) => get<Envelope>('/envelope', signal),
  map: (signal: AbortSignal) => get<GainMap>('/envelope/map', signal),
  junctions: (signal: AbortSignal) => get<JunctionLimits[]>('/envelope/junctions', signal),
  saveMap: (body: unknown, signal: AbortSignal) => send<GainMap>('/envelope/map', body, signal, 'PUT'),
  trial: (body: unknown, signal: AbortSignal) => send<Envelope>('/envelope/trials', body, signal),
  invalidate: (controlId: string, signal: AbortSignal) =>
    send<{ channels: string[]; invalidatedConfigVersionIds: string[]; invalidatedVariantIds: string[] }>(
      `/envelope/controls/${id(controlId)}/invalidate`, {}, signal)
};

// ---- Refinement ----
export interface RefinementSum { key: string; pointId: string; worstRmsErrorDb: number | null; measuredArrivalMs: number | null; passed: boolean; coverageComplete: boolean }
export interface BaseCheck { passed: boolean; sums: RefinementSum[]; missing: string[]; guidance: string; worstRmsErrorDb: number | null }
export interface RefinementCandidate {
  deltaId: string; kind: string; changes: { channelId: string; kind: string; before: string; after: string }[];
  comparison: { gainDb: number | null; withinRepeatability: boolean }; recommended: boolean; preserved: boolean; reason: string; summary: string;
}
export interface RefinementEvaluation { candidates: RefinementCandidate[]; recommendedDeltaId: string; preservedBase: boolean; justification: string }
export interface RefinementSession {
  id: string; roundId: string; currentSlot: string; appliedDeltaId: string | null; onBase: boolean;
  candidates: RefinementCandidate[]; createdUtc: string;
}
export interface RefinementAction { session: RefinementSession; channels: ChannelConfig[]; message: string }
type RefinementInput = { roundId: string; appliedConfigVersionId: string | null; pointId?: string };
export const refinementApi = {
  baseCheck: (body: RefinementInput, signal: AbortSignal) => send<BaseCheck>('/refinement/base-check', body, signal),
  evaluate: (body: RefinementInput, signal: AbortSignal) => send<RefinementEvaluation>('/refinement/evaluate', body, signal),
  sessions: (signal: AbortSignal) => get<RefinementSession[]>('/refinement/sessions', signal),
  create: (body: RefinementInput, signal: AbortSignal) => send<RefinementAction>('/refinement/sessions', body, signal),
  apply: (sessionId: string, deltaId: string, signal: AbortSignal) =>
    send<RefinementAction>(`/refinement/sessions/${id(sessionId)}/apply`, { deltaId }, signal),
  goBack: (sessionId: string, signal: AbortSignal) =>
    send<RefinementAction>(`/refinement/sessions/${id(sessionId)}/return`, {}, signal)
};

// ---- DSP export ----
export interface ExportFormat { id: string; name: string; extension: string; canExport: boolean; hasRoundTripReader: boolean; manualFields: string[] }
export interface DspExport {
  id: string; configVersionId: string; formatName: string; extension: string; slot: string; roundTripVerdict: string; createdUtc: string;
  files: { channelId: string; suggestedFileName: string; roundTripVerdict: string; roundTripNote: string | null; divergences: { code: string; message: string }[] }[];
  contents: Record<string, string>;
  sheet: { rows: {
    channelId: string; channelName: string; dspOutput: number; delayMs: number; delayCm: number; invert: boolean; gainDb: number;
    highPass: string | null; lowPass: string | null; rotationDegrees: number | null; allPass: string | null; preampDb: number;
  }[] };
}
export const exportApi = {
  formats: (signal: AbortSignal) => get<ExportFormat[]>('/export/formats', signal),
  list: (signal: AbortSignal) => get<DspExport[]>('/export', signal),
  create: (body: { formatId: string; refinementSessionId?: string | null; confirmMissingHighPass: boolean }, signal: AbortSignal) =>
    send<DspExport>('/export', body, signal),
  verify: (exportId: string, channelId: string, content: string, signal: AbortSignal) =>
    send<DspExport>(`/export/${id(exportId)}/verify-roundtrip`, { channelId, content }, signal)
};

// ---- REW bridge ----
export interface RewStatus { reachable: boolean; host: string; port: number; applicationVersion: string | null; canImport: boolean; message: string | null }
export interface RewMeasurement {
  uuid: string; index: number | null; name: string | null; hasImpulseResponse: boolean; isStatisticalMagnitudeOnly: boolean;
  sampleRateHz: number | null; timingReference: string | null;
}
export interface RewImportItem { measurementUuid: string; channelId: string; pointId: string; roundId: string }
export interface RewImportResult {
  items: { measurementUuid: string; captureId: string | null; channelId: string | null; pointId: string | null; failureMessage: string | null }[];
  importedCount: number; refusedCount: number; message: string | null;
}
export const rewApi = {
  status: (signal: AbortSignal) => get<RewStatus>('/rew/status', signal),
  measurements: (signal: AbortSignal) => get<{ measurements: RewMeasurement[] }>('/rew/measurements', signal),
  import: (items: RewImportItem[], signal: AbortSignal) => send<RewImportResult>('/rew/import', { items }, signal)
};

// ---- C# x Python and guided decision ----
export interface PythonReview {
  status: string; message: string | null; divergence: string | null; elapsedMs: number;
  criterion: { cSharpChosen: string | null; pythonChosen: string | null; agrees: boolean; compared: boolean };
  positions: { position: string; cSharpChosen: string | null; pythonChosen: string | null; agrees: boolean; withinTolerance: boolean }[];
  calculation: { key: string; withinTolerance: boolean }[];
}
export interface GuidedDecision {
  id: string; candidateKey: string; finalizedUtc: string | null; verdict: string;
  plan: {
    trialNeeded: boolean; reason: string; requiresListening: boolean; candidateKeys: string[];
    steps: { id: string; description: string; required: boolean }[];
  };
  outcome: { verdict: string; explanation: string; recommendedCandidateKey: string | null; missingSteps: string[] } | null;
}
export interface GuidedMeasurementInput { stepId: string; levelDb: number; widthOct: number | null; lossDb: number | null; dipDb: number | null }
export const reviewApi = {
  python: (roundId: string | null, signal: AbortSignal) => send<PythonReview>('/review/python/t10', { roundId }, signal),
  guided: (signal: AbortSignal) => get<GuidedDecision[]>('/review/guided', signal),
  benchmark: (signal: AbortSignal) => get<{ conclusion: string }>('/review/guided/benchmark', signal),
  plan: (body: { roundId: string | null; repeatabilityDb: number; repeatabilityWidthOct: number }, signal: AbortSignal) =>
    send<GuidedDecision>('/review/guided/plan', body, signal),
  decide: (decisionId: string, measurements: GuidedMeasurementInput[],
    ab: { preferredCandidateKey: string | null; comparisons: number } | null, signal: AbortSignal) =>
    send<GuidedDecision>(`/review/guided/${id(decisionId)}/decide`, { measurements, ab }, signal)
};

// ---- Blind listening ----
export interface ListeningSession {
  id: string; name: string; disclaimer: string; isRevealed: boolean; noOfficialScoreStatement: string; createdUtc: string;
  presets: { token: string; kind: string | null; presetId: string | null; trimDb: number | null; orderIndex: number }[];
  entries: { id: string; trackName: string; excerpt: string; round: number }[];
  summary: { attributes: { attribute: string; label: string; tallies: { token: string; wins: number }[]; ties: number; inconclusive: number }[]; messages: string[] };
}
export interface Rubric { id: string; name: string; disclaimer: string; criteria: { criterionId: string; name: string; attribute: string; attributeLabel: string; guidance: string }[] }
export interface ListeningPreset { kind: 'ConfigVersion' | 'Variant'; presetId: string; appliedConfigVersionId?: string; trimDb?: number | null; residualDb?: number | null; trimClamped?: boolean }
export const listeningApi = {
  rubrics: (signal: AbortSignal) => get<Rubric[]>('/perceptual/rubrics', signal),
  sessions: (signal: AbortSignal) => get<ListeningSession[]>('/perceptual/sessions', signal),
  create: (body: { name: string; rubricId: string; seat: string; season: string; presets: ListeningPreset[] }, signal: AbortSignal) =>
    send<ListeningSession>('/perceptual/sessions', body, signal),
  addEntry: (sessionId: string, body: unknown, signal: AbortSignal) =>
    send<ListeningSession>(`/perceptual/sessions/${id(sessionId)}/entries`, body, signal),
  reveal: (sessionId: string, signal: AbortSignal) =>
    send<ListeningSession>(`/perceptual/sessions/${id(sessionId)}/reveal`, {}, signal)
};
