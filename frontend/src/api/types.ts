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
