export type Role = 'Tweeter' | 'Midrange' | 'Midbass' | 'Rear' | 'Subwoofer';
export type Side = 'Left' | 'Right' | 'Mono';
export type Listening = 'Driver' | 'Both';
export interface Channel {
  channelId: string;
  displayName: string;
  dspOutput: number;
  role: Role;
  side: Side;
  tapeDistanceCm: number | null;
}
export interface Car {
  channels: Channel[];
  listeningPosition: Listening;
  steering: 'Lhd' | 'Rhd';
}
export interface ProfileFact {
  key: string;
  label: string;
  unit: string | null;
  value: unknown;
  status: 'Unverified' | 'UserProvided' | 'Verified';
  statusLabel: string;
}
export interface Profile {
  id: string;
  displayName: string;
  facts: ProfileFact[];
  grid: { delayStepMs: number; maxDelayMs: number };
}
export interface ProfileSelection {
  presetId: string;
  edits: Record<string, unknown>;
}
export interface Filter {
  family: string;
  slopeDbPerOctave: number;
  frequencyHz: number;
}
export interface ChannelConfig {
  channelId: string;
  delayMs: number;
  gainDb: number;
  invert: boolean;
  highPass: Filter | null;
  lowPass: Filter | null;
  rotationDegrees: number | null;
  allPass: { order: number; frequencyHz: number; q: number } | null;
  filtersDeclared: boolean;
}
export interface TargetPoint { frequencyHz: number; levelDb: number }
export interface Parametric { lfCornerHz: number; lfBoostDb: number; tiltDbPerDecade: number }
export type Target = { kind: 'Parametric'; name: string; parametric: Parametric; points: [] }
  | { kind: 'Imported'; name: string; points: TargetPoint[]; parametric: null };

export type Status = 'Passed' | 'Warning' | 'Failed' | 'NotEvaluated';
export interface Verdict { overall: Status; checks: { code: string; status: Status; message: string }[] }
export interface Capture {
  id: string;
  channelId: string;
  pointId: string;
  quality: Verdict | null;
}
export interface Round { id: string; configVersionId: string; sampleRateHz: number }
export interface Setup {
  projectId: string | null;
  car: Car;
  profile: Profile;
  target: Target | null;
  baseline: { id: string; kind: string; note: string | null; channels: ChannelConfig[] } | null;
  currentVersion: string | null;
  round: Round | null;
  captures: Capture[];
}
export interface BaselineRequest {
  projectId: string | null;
  car: Car;
  profile: ProfileSelection;
  target: Target;
  channels: ChannelConfig[];
  sampleRateHz: number;
  noSubsonicConfirmed: boolean;
}

/** One junction band of one compared sum (Req. 23.1). A null error is a band with no reading, never 0 dB. */
export interface SumBandDto {
  junction: string;
  rmsErrorDb: number | null;
  predictedDipDb: number | null;
  measuredDipDb: number | null;
  bins: number;
  /** The common arrival shift of this band, in ms; null when it could not be read. */
  arrivalDifferenceMs: number | null;
}

/** One compared sum: the prediction against the capture of the same channels playing together (Req. 23.1, 23.5). */
export interface SumComparisonDto {
  kind: string | null;
  channelOrGroupId: string | null;
  memberChannelIds: string[];
  pointId: string;
  bands: SumBandDto[];
  worstRmsErrorDb: number | null;
  measuredArrivalMs: number | null;
  measurementId: string;
  /** The backend's own verdict for this sum: every readable band at or under 1 dB AND none displaced past 0,10 ms. */
  passed: boolean;
}

/** One suspected cause, best first (Req. 23.3). */
export interface CauseDto {
  kind: string;
  channelId: string | null;
  description: string;
  explainedFraction: number;
  errorBeforeDb: number;
  errorAfterDb: number;
}

/** One variant levelled for A/B listening (Req. 23.4). */
export interface AbVariantDto {
  variantId: string;
  name: string;
  baseConfigVersionId: string;
  levelDb: number;
  trimDb: number;
  residualDb: number;
  /** True when the cut needed is deeper than the profile's gain range, so the residual is larger than half the step. */
  clamped: boolean;
}

/** The five references the report echoes back, kept apart (Req. 16.9, 21.10, 23.5). */
export interface VerificationContextDto {
  intent: string;
  presetConfigVersionId: string | null;
  roundId: string;
  roundConfigVersionId: string | null;
  appliedConfigVersionId: string | null;
  baseConfigVersionId: string | null;
}

/** The verification's whole answer (Req. 23.1–23.4). */
export interface VerifyDto {
  passed: boolean;
  context: VerificationContextDto;
  sums: SumComparisonDto[];
  causes: CauseDto[];
  ab: AbVariantDto[];
}

/** The A/B alone, with the messages a client shows when there is nothing to compare (Req. 23.4, 25.6). */
export interface AbDto {
  context: VerificationContextDto;
  variants: AbVariantDto[];
  messages: string[];
}

/** What `POST /api/verify` sends (Req. 23.1). */
export interface VerifyRequest {
  roundId: string;
  appliedConfigVersionId: string;
  measurementIds?: string[];
}
