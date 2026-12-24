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
/** How far a channel's PEQ bank is known (Req. 11.11). `Unknown` is never the same as `ConfirmedEmpty`. */
export type PeqDeclarationState = 'Unknown' | 'ConfirmedEmpty' | 'Known';

/** One PEQ slot as declared for a channel (Req. 11.11). */
export interface DeclaredPeqSlot {
  slot: number;
  type: string;
  frequencyHz: number;
  gainDb: number;
  q: number;
  convention: string;
  bypassed: boolean;
  declarationSource: string;
}

/** A channel's declared PEQ bank: the state that says whether it is known at all, and the slots in device order. */
export interface DeclaredPeqBank {
  state: PeqDeclarationState;
  slots: DeclaredPeqSlot[];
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
  /** The declared PEQ bank; null when the channel carries none, which is NOT the same as a confirmed-empty bank. */
  peqBank?: DeclaredPeqBank | null;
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
  /** The channels the current version dials; null when the project has no version yet. */
  currentChannels: ChannelConfig[] | null;
  /** The round the captures belong to: the current version's when it has one, otherwise the raw v0's. */
  round: Round | null;
  /** The v0 round, where the initial captures were taken; null before the baseline is declared. */
  rawRound?: Round | null;
  /** Every round of the project, so a screen can offer the one the applied version belongs to. */
  rounds?: Round[];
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
  /** The backend's own verdict for this sum: every band it covers was readable, each at or under 1 dB, none displaced. */
  passed: boolean;
  /** The junctions this sum covers that the capture could not be read in. */
  unreadableBands: string[];
  /** False when the capture covers fewer junctions than the sum claims: missing data, not a measured failure. */
  coverageComplete: boolean;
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

/** One requested sum the backend refused to compare, with the reason in Portuguese. */
export interface VerificationRefusalDto {
  measurementId: string;
  key: string | null;
  pointId: string | null;
  reason: string;
  code: string;
  message: string;
  missingChannelIds?: string[] | null;
}

/** The verification's whole answer (Req. 23.1–23.4). */
export interface VerifyDto {
  passed: boolean;
  context: VerificationContextDto;
  sums: SumComparisonDto[];
  causes: CauseDto[];
  ab: AbVariantDto[];
  /** Sums that could not be compared; any of them prevents the approval. */
  refusals?: VerificationRefusalDto[] | null;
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

/** One metric of the structured result: unit, value, or the reason it is unavailable (Req. 21.10). */
export interface SheetMetricDto {
  key: string;
  label: string;
  unit: string | null;
  value: number | null;
  reason: string | null;
  /** The value already formatted in Brazilian Portuguese, or "indisponível". */
  display: string;
  /** A stable English code naming why the reading is unavailable: "LAW_NOT_VERIFIED" when the profile's own law is
   * unverified, "NOT_PROPOSED" when it is verified but nothing was proposed; null when there is a reading. A screen
   * branches on this rather than parsing the Portuguese reason (Req. 21.5). */
  reasonCode: string | null;
}

/** The structured result behind the sheet (Req. 21.10). */
export interface SheetContextDto {
  intent: string;
  presetConfigVersionId: string | null;
  baseConfigVersionId: string | null;
  candidateId: string | null;
  profileRevision: string;
  solutionId: string | null;
  roundId: string;
  pointId: string;
  channelOrGroupId: string | null;
  quantity: string;
  metrics: SheetMetricDto[];
}

/** One sheet line as the API shows it (Req. 21.5). */
export interface DspSheetRowDto {
  channelId: string;
  channelName: string;
  delayMs: number;
  delayCm: number;
  polarityDegrees: number;
  rotationDegrees: number | null;
  allPass: { order: number; frequencyHz: number; q: number } | null;
  highPass: Filter | null;
  lowPass: Filter | null;
  gainDb: number;
  /** The delay in ms with two decimals, Brazilian decimal comma. */
  delayMsText: string;
  /** The delay in cm with two decimals. */
  delayCmText: string;
  /** The gain in dB with two decimals. */
  gainText: string;
}

/** The Folha_STEG as the API shows it. */
export interface DspSheetDto {
  context: SheetContextDto;
  rows: DspSheetRowDto[];
}

/** What `POST /api/wizard/export` answers (Req. 21.7). */
export interface ExportSheetDto {
  solutionId: string;
  presetKind: string;
  configVersionId: string;
  configVersionSequence: number;
  json: string;
  csv: string;
  jsonFileName: string;
  csvFileName: string;
  sheet: DspSheetDto;
}

/** What `POST /api/wizard/export` sends. */
export interface ExportSheetRequest {
  roundId?: string;
  presetKind?: 'Driver' | 'Both';
  intent?: string;
  presetConfigVersionId?: string | null;
  includeRearFill?: boolean;
  subAdjustDb?: number;
  /** The candidate the user applied, by rank; null exports the best candidate's sheet. */
  candidateId?: string | null;
  /** The confirmation the applied candidate's Salto_de_Ciclo label needed (Req. 21.3). */
  confirmCycleSkip?: boolean;
}

/** What `POST /api/wizard/apply-candidate` sends (Req. 21.3). */
export interface ApplyCandidateRequest {
  candidateId: string | null;
  confirmCycleSkip: boolean;
  presetKind?: 'Driver' | 'Both';
  roundId?: string;
}

/** What `POST /api/wizard/apply-candidate` answers. */
export interface ApplyCandidateDto {
  status: 'Applied' | 'AppliedWithConfirmation' | 'ConfirmationRequired' | 'PresetUnavailable' | 'CandidateUnavailable';
  message: string;
  cycles: number;
  subLate: boolean;
  sheet: DspSheetDto | null;
}

/** One subwoofer candidate as the solve answer carries it (Req. 21.2). */
export interface SubCandidateDto {
  frontShiftTicks: number;
  frontShiftMs: number;
  frontShiftCm: number;
  subInvert: boolean;
  subLevelDb: number;
  subGainDb: number;
  frontGainDb: number;
  marginOct: number;
  worstWidthOct: number;
  medianWidthOct: number;
  worstLossDb: number;
  medianLossDb: number;
  medianDipDb: number;
  meetsDipLimit: boolean;
  requiresConfirmation: boolean;
  crossingHz: number | null;
  cycleSkips: { isCycleSkip: boolean; cycles: number; subLate: boolean; message: string }[];
  predictedSum: [number, number | null][];
}

/** One crossover candidate as the solve answer carries it (Req. 21.1). */
export interface CrossoverCandidateDto {
  rank: number;
  junction: string;
  lowerLowPass: Filter;
  upperHighPass: Filter;
  crossingHz: number;
  worstMarginOct: number;
  medianWidthOct: number;
  worstLossDb: number;
  medianLossDb: number;
  predictedSum: [number, number | null][];
}

/** One junction's candidates as the solve answer carries them. */
export interface JunctionCandidatesDto {
  junction: string;
  name: string;
  top: CrossoverCandidateDto[];
}

/** The wizard's answer as the API shows it, reduced to what the results and sheet screens read. */
export interface SolveDto {
  solutionId: string;
  status: string;
  presets: {
    kind: string;
    sheet: { channelId: string; channelName: string; delayMs: number; delayCm: number; gainDb: number }[];
    junctions: { junction: string; name: string; crossingHz: number }[];
    driverLoss: { junction: string; marginLossOct: number; sumLossDeltaDb: number }[] | null;
  }[];
  subCandidates: SubCandidateDto[];
  crossovers: JunctionCandidatesDto[];
  warnings: { code: string; severity: string; message: string; junction: string | null }[];
  blocking: { channelId: string; pointId: string; reason: string; code: string }[];
  decisionLog: string;
  intent: string;
  baseConfigVersionId: string | null;
  roundConfigVersionId: string | null;
}

/** One harmonic component behind a distortion or vibration finding (Req. 19.14): the order, the fundamental it was
 * measured at and the frequency it irradiates, n·f. */
export interface HarmonicToneDto {
  order: number;
  fundamentalHz: number;
  irradiatedHz: number;
  ratioPercent: number;
}

/** One finding of the trunk-bass diagnosis as the API shows it (Req. 19.11, 19.12). */
export interface DiagnosisFindingDto {
  cause: string;
  priority: number;
  severity: number;
  title: string;
  detail: string;
  action: string;
  harmonics: HarmonicToneDto[];
}

/** The trunk-bass diagnosis as the API shows it (Req. 19). */
export interface TrunkBassDiagnosisDto {
  findings: DiagnosisFindingDto[];
  /** "RobustJunctionPredicted", "FrontalConfirmedByListening" or "Undetermined" (Req. 19.14). */
  location: string;
  locationStatement: string;
  residualGroupDelayMs: number | null;
  residualGroupDelayReason: string | null;
  leakCrossingHz: number | null;
}

/** What `POST /api/wizard/diagnose-trunk-bass` sends. */
export interface DiagnoseTrunkBassRequest {
  roundId?: string;
  subChannelId?: string | null;
  leftMidbassChannelId?: string | null;
  rightMidbassChannelId?: string | null;
  subAdjustDb?: number;
  /** The user's own listening report for THIS configuration (Req. 19.14). */
  frontalConfirmedByListening?: boolean;
}

/** What `POST /api/wizard/solve` sends. */
export interface SolveRequest {
  roundId?: string;
  intent?: 'NewTuning' | 'ExistingPreset';
  presetConfigVersionId?: string | null;
  includeRearFill?: boolean;
  subAdjustDb?: number;
}

/** What `POST /api/wizard/junction/evaluate` sends (Req. 22.4, 22.5, 22.8). */
export interface EvaluateJunctionRequest {
  roundId?: string | null;
  subChannelId?: string | null;
  leftMidbassChannelId?: string | null;
  rightMidbassChannelId?: string | null;
  junctionClass?: string | null;
  frontShiftTicks: number;
  subInvert?: boolean;
  subLevelDb?: number;
  /** The rotation dialled; only when `rotationOffered` is true (Req. 22.6). */
  rotationDegrees?: number | null;
  cursorHz?: number | null;
  pointId?: string | null;
  intent?: 'NewTuning' | 'ExistingPreset';
  presetConfigVersionId?: string | null;
  candidateId?: string | null;
  solutionId?: string | null;
  includeFilteredIr?: boolean;
}

/** The junction evaluation as the API answers it (Req. 22.4, 22.5, 22.8, 21.10). */
export interface JunctionEvaluationDto {
  context: SheetContextDto;
  frontShiftTicks: number;
  frontShiftMs: number;
  subInvert: boolean;
  subLevelDb: number;
  subGainDb: number;
  frontGainDb: number;
  rotationDegrees: number | null;
  cursorHz: number;
  crossingHz: number | null;
  marginOct: number | null;
  width30Oct: number | null;
  lossDb: number | null;
  dipDb: number | null;
  meetsDipLimit: boolean;
  robustNullDb: number | null;
  /** True when the profile's rotation law is verified, so the control may be offered (Req. 22.6). */
  rotationOffered: boolean;
  /** The device ticks a Salto_de_Ciclo lands on, counted from the dialled shift (Req. 22.2). */
  cycleSkipMarks: number[];
  predictedSum: [number, number | null][];
  lowerFilteredIr: [number, number | null][];
  upperFilteredIr: [number, number | null][];
}

/** What `POST /api/wizard/junction/align-at-cursor` sends (Req. 22.3). */
export interface AlignAtCursorRequest {
  roundId?: string | null;
  subChannelId?: string | null;
  midbassChannelId?: string | null;
  cursorHz: number;
  pointId?: string | null;
}

/** The alignment as the API answers it (Req. 22.3). `ticks` is the front's delay relative to the subwoofer. */
export interface AlignAtCursorDto {
  rawDelayMs: number;
  ticks: number;
  delayMs: number;
  isFeasible: boolean;
  isUsable: boolean;
  coefficient: number;
  invertPolarity: boolean;
  edgePinned: boolean;
  cursorHz: number;
  bandLowHz: number;
  bandHighHz: number;
  pointId: string | null;
  reason: string | null;
}

/** The round a verification runs in, as `POST /api/verify/round` answers it (Req. 23.1). */
export interface VerificationRoundDto {
  round: Round;
  configVersionId: string;
  /** True when this call created it; false when the version already had one and it was reused. */
  created: boolean;
}

/** What `POST /api/variants` sends (Req. 22.7). */
export interface SaveVariantRequest {
  name?: string | null;
  baseConfigVersionId: string;
  channels: ChannelConfig[];
  origin?: string | null;
}

/** The saved variant as the API answers it (Req. 22.7). */
export interface VariantDto {
  id: string;
  name: string;
  baseConfigVersionId: string;
  origin: string;
  channels: ChannelConfig[];
}

/** One saved project as `GET /api/project` lists it (Req. 4.7). */
export interface ProjectListing {
  projectId: string;
  lastWriteUtc: string;
}

/** What `POST /api/project/save` answers once the project is written (Req. 4.2). */
export interface SaveProjectResponse {
  projectId: string;
  name: string;
  createdUtc: string;
  updatedUtc: string;
  currentConfigVersionId: string | null;
  captureCount: number;
}

/** The open project as `POST /api/project/load` and `GET /api/project/current` answer it (Req. 4.2, 4.7). */
export interface CurrentProjectDto {
  projectId: string | null;
  name: string;
  createdUtc: string | null;
  updatedUtc: string | null;
  profileId: string;
  currentConfigVersion: { id: string; sequence: number; kind: string } | null;
  configVersions: { id: string; sequence: number; kind: string }[];
  rounds: Round[];
  variants: VariantDto[];
  totalCaptures: number;
}
