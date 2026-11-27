/**
 * Types of the electrical-fingerprint panel (Req. 12.1, 12.2, 12.6), matching `FingerprintEndpoints` on the API: the sheet
 * of settings to dial, one electrical capture, and the outcome of a fit.
 */

/** What a fingerprint setting measures. */
export type FingerprintTestKind = 'Bypass' | 'Filter' | 'Rotation' | 'AllPass';

/** Which edge of a crossover a filter test dials. */
export type FingerprintFilterEdge = 'HighPass' | 'LowPass';

/** One configuration of the sheet, in Portuguese and ready to show. */
export interface FingerprintStep {
  id: string;
  title: string;
  kind: FingerprintTestKind;
  /** The entry whose capture this one is compared against. */
  baselineId: string;
  factKey: string;
  filter: { family: string; slopeDbPerOctave: number; frequencyHz: number } | null;
  edge: FingerprintFilterEdge | null;
  degrees: number | null;
  referenceHz: number;
}

/** The sheet to dial, with the wiring instruction the panel shows first. */
export interface FingerprintPlan {
  presetId: string;
  wiring: string;
  sweepLowHz: number;
  sweepHighHz: number;
  steps: FingerprintStep[];
}

/** The error of a fit over the band where the response is above −30 dB. */
export interface FingerprintFitError {
  magnitudeRmsDb: number;
  magnitudeMaxDb: number;
  phaseRmsDeg: number;
  phaseMaxDeg: number;
}

/** One fitted setting. */
export interface FingerprintFit {
  testId: string;
  factKey: string;
  /** The model that best explains the capture, in Portuguese. */
  hypothesis: string;
  error: FingerprintFitError;
  verified: boolean;
  message: string;
}

/** What one electrical capture produced. */
export interface FingerprintCapture {
  captureId: string;
  stepId: string;
  sampleRateHz: number;
  peakDbfs: number;
  quality: { overall: 'Passed' | 'Warning' | 'Failed' | 'NotEvaluated'; checks: unknown[] };
}

/** The outcome of a fingerprint run. */
export interface FingerprintFitResult {
  profile: unknown;
  fits: FingerprintFit[];
  messages: string[];
  missingStepIds: string[];
}

/** The tone a step's badge takes: the bypass is neutral, the rest wait for a capture. */
export function stepBadgeTone(kind: FingerprintTestKind): 'ok' | 'warn' | 'fail' | 'info' | 'neutral' {
  return kind === 'Bypass' ? 'info' : 'neutral';
}

/** A captured step's verdict tone, from the gate's overall status. */
export function captureBadgeTone(
  overall: 'Passed' | 'Warning' | 'Failed' | 'NotEvaluated' | undefined
): 'ok' | 'warn' | 'fail' | 'info' | 'neutral' {
  switch (overall) {
    case 'Passed':
      return 'ok';
    case 'Warning':
      return 'warn';
    case 'Failed':
      return 'fail';
    default:
      return 'neutral';
  }
}

/** The error as the user reads it: "0,21 dB RMS · 1,4° RMS". */
export function formatFitError(error: FingerprintFitError): string {
  const number = (value: number, decimals: number) =>
    value.toFixed(decimals).replace('.', ',');
  return `${number(error.magnitudeRmsDb, 2)} dB RMS · ${number(error.phaseRmsDeg, 1)}° RMS`;
}

/**
 * The steps still to measure, in plan order: every step without a capture yet. A step whose baseline is missing is
 * included too, because its capture could not be fitted even if it were taken.
 */
export function missingSteps(plan: FingerprintPlan, captures: readonly FingerprintCapture[]): FingerprintStep[] {
  const measured = new Set(captures.map((capture) => capture.stepId));
  return plan.steps.filter((step) => !measured.has(step.id));
}

/** True when every step of the sheet has a capture, so a fit can run over the whole plan. */
export function isPlanComplete(plan: FingerprintPlan, captures: readonly FingerprintCapture[]): boolean {
  return missingSteps(plan, captures).length === 0;
}
