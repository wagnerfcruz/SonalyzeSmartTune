import { fetch as tauriFetch } from '@tauri-apps/api/http';
import type { MeasurementDto } from '../measurement/mapping';
import type { AudioSelection, SweepSettings } from '../measurement/sweepSettings';
import { CAR_SPEAKER_SEQUENCE } from '../measurement/speakerSequence';
import { buildCaptureRequest } from '../measurement/sweepSettings';
import type {
  AbDto, AlignAtCursorDto, AlignAtCursorRequest, ApplyCandidateDto, ApplyCandidateRequest, BaselineRequest, Channel,
  CurrentProjectDto, DiagnoseTrunkBassRequest, EvaluateJunctionRequest, ExportSheetDto, ExportSheetRequest,
  JunctionEvaluationDto, Profile, ProfileSelection, ProjectListing, Round, SaveProjectResponse, SaveVariantRequest,
  Setup, SolveDto, SolveRequest, Target, TrunkBassDiagnosisDto, VariantDto, Verdict, VerificationRoundDto,
  VerifyDto, VerifyRequest
} from './types';

const base = 'http://127.0.0.1:5050/api';

/** The zone the API's project model gives a channel's role. */
function ProjectZoneOf(role: string): string {
  return role === 'Rear' ? 'Rear' : role === 'Subwoofer' ? 'Sub' : 'Front';
}

/** The problem details the API answers with: the reason in Portuguese and the stable code to branch on. */
type Problem = { codigo?: string; mensagem?: string; detail?: string; message?: string; title?: string };

/**
 * A refusal from the API, with everything the response carried: the HTTP status, the stable `codigo` and the reason in
 * Portuguese. The screen shows the reason; a caller that has to branch on the cause reads the code.
 */
export class ApiError extends Error {
  /** The HTTP status the API answered with. */
  readonly status: number;

  /** The stable `codigo` of the problem, or null when the response carried none. */
  readonly code: string | null;

  constructor(status: number, code: string | null, message: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
  }
}

export function problem(status: number, body: Problem | null) {
  // The reason is the API's own, in Portuguese; `detail` is the ProblemDetails field a response without the extension
  // members still carries, and the status is the last resort.
  const message = body?.mensagem || body?.detail || body?.message || body?.title || `A API respondeu com HTTP ${status}.`;
  return new ApiError(status, body?.codigo ?? null, message);
}

export async function request<T>(
  path: string, signal: AbortSignal, body?: BodyInit, contentType = 'application/json', method = 'POST'
): Promise<T> {
  const url = base + path;
  signal.throwIfAborted();
  // Tauri v1 has no AbortSignal. Only reads can safely fall back after an ambiguous transport failure.
  // A sweep, upload or baseline is sent exactly once, using the cancellable WebView transport.
  if (body === undefined) {
    let native;
    try {
      native = await tauriFetch<T>(url, { method: 'GET', timeout: 5 });
    } catch {
      signal.throwIfAborted();
    }
    if (native) {
      signal.throwIfAborted();
      if (!native.ok) throw problem(native.status, native.data as Problem);
      return native.data;
    }
  }
  const response = await fetch(url, {
    method: body === undefined ? 'GET' : method, body, signal,
    headers: body === undefined ? undefined : { 'Content-Type': contentType },
  });
  if (!response.ok) throw problem(response.status, await response.json().catch(() => null));
  return response.json() as Promise<T>;
}

type CaptureReceipt = { id: string; quality?: Verdict | null };
export const wizardApi = {
  measurement: async (id: string, signal: AbortSignal) => {
    const query = new URLSearchParams({ measurementId: id });
    const [measurement] = await request<MeasurementDto[]>('/measure/sessions?' + query, signal);
    return measurement;
  },
  setup: (signal: AbortSignal) => request<Setup>('/project/wizard-setup', signal),
  profiles: (signal: AbortSignal) => request<Profile[]>('/profiles', signal),
  previewProfile: (selection: ProfileSelection, signal: AbortSignal) =>
    request<Profile>('/project/wizard-profile', signal, JSON.stringify(selection)),
  importTarget: async (file: File, signal: AbortSignal) =>
    request<Target>('/project/wizard-target', signal, JSON.stringify({ name: file.name, text: await file.text() })),
  baseline: (input: BaselineRequest, signal: AbortSignal) =>
    request<Setup>('/project/baseline', signal, JSON.stringify(input)),
  measure: (ch: Channel, pointId: string, round: Round, audio: AudioSelection, settings: SweepSettings, signal: AbortSignal) => {
    const protection = ch.role === 'Tweeter' && settings.hpfType === 'Off'
      ? CAR_SPEAKER_SEQUENCE.find(preset => preset.role === 'Tweeter') : null;
    const sweepSettings = protection ? { ...settings, hpfType: protection.hpfType,
      hpfFreq: protection.hpfFreq, hpfSlope: protection.hpfSlope } : settings;
    const sweep = buildCaptureRequest(sweepSettings, { ...audio, sampleRate: round.sampleRateHz }, {
      name: `${ch.displayName} (${pointId})`, role: ch.role, side: ch.side, zone: ch.role === 'Rear' ? 'Rear' : ch.role === 'Subwoofer' ? 'Sub' : 'Front',
    });
    return request<CaptureReceipt & MeasurementDto>('/measure', signal, JSON.stringify({
      ...sweep, LowFrequencyHz: ch.role === 'Subwoofer' ? 10 : settings.lowFreq,
      Canal: ch.channelId, Ponto: pointId, Rodada: round.id,
    }));
  },
  solve: (input: SolveRequest, signal: AbortSignal) =>
    request<SolveDto>('/wizard/solve', signal, JSON.stringify(input)),
  exportSheet: (input: ExportSheetRequest, signal: AbortSignal) =>
    request<ExportSheetDto>('/wizard/export', signal, JSON.stringify(input)),
  applyCandidate: (input: ApplyCandidateRequest, signal: AbortSignal) =>
    request<ApplyCandidateDto>('/wizard/apply-candidate', signal, JSON.stringify(input)),
  diagnoseTrunkBass: (input: DiagnoseTrunkBassRequest, signal: AbortSignal) =>
    request<TrunkBassDiagnosisDto>('/wizard/diagnose-trunk-bass', signal, JSON.stringify(input)),
  verify: (input: VerifyRequest, signal: AbortSignal) =>
    request<VerifyDto>('/verify', signal, JSON.stringify(input)),
  /** The projects the repository holds, so the shell can offer the one to open (Req. 4.7). */
  projects: (signal: AbortSignal) => request<ProjectListing[]>('/project', signal),
  /** Writes the open project atomically (Req. 4.2). */
  saveProject: (projectId: string, name: string | null, signal: AbortSignal) =>
    request<SaveProjectResponse>('/project/save', signal, JSON.stringify({ projectId, name })),
  /** Opens a saved project into the session; a refusal leaves the open one intact (Req. 4.2, 4.8). */
  loadProject: (projectId: string, signal: AbortSignal) =>
    request<CurrentProjectDto>('/project/load', signal, JSON.stringify({ projectId })),
  /**
   * Opens — or reuses — the round the verification sums of an applied version are recorded in (Req. 23.1). A sheet is
   * exported as a new version, and its sums cannot go into the raw round, which measured the car before the sheet.
   */
  startVerificationRound: (configVersionId: string | null, signal: AbortSignal) =>
    request<VerificationRoundDto>('/verify/round', signal, JSON.stringify({ configVersionId })),
  /** The project the session holds right now, with its rounds and versions (Req. 4.7). */
  currentProject: (signal: AbortSignal) => request<CurrentProjectDto>('/project/current', signal),
  variantsAb: (roundId: string, appliedConfigVersionId: string, signal: AbortSignal) => {
    const query = new URLSearchParams({ roundId, appliedConfigVersionId });
    return request<AbDto>('/variants/ab?' + query, signal);
  },
  evaluateJunction: (input: EvaluateJunctionRequest, signal: AbortSignal) =>
    request<JunctionEvaluationDto>('/wizard/junction/evaluate', signal, JSON.stringify(input)),
  alignAtCursor: (input: AlignAtCursorRequest, signal: AbortSignal) =>
    request<AlignAtCursorDto>('/wizard/junction/align-at-cursor', signal, JSON.stringify(input)),
  saveVariant: (input: SaveVariantRequest, signal: AbortSignal) =>
    request<VariantDto>('/variants', signal, JSON.stringify(input)),
  importRew: (ch: Channel, pointId: string, round: Round, file: File, signal: AbortSignal) => {
    const query = new URLSearchParams({ channelId: ch.channelId, role: ch.role, side: ch.side, pointId, roundId: round.id });
    return request<CaptureReceipt>('/measure/import-rew?' + query, signal, file, 'text/plain');
  },
  /**
   * Imports a verification sum from the REW (Req. 23.1): the query names the sum and the channels that played together,
   * so the record is stored as the sum it is rather than as another channel's capture.
   */
  importRewSum: (
    sum: { kind: string; members: string[] },
    ch: Channel,
    pointId: string,
    round: Round,
    file: File,
    signal: AbortSignal
  ) => {
    const query = new URLSearchParams({
      channelId: ch.channelId, role: ch.role, side: ch.side, pointId, roundId: round.id,
      kind: 'VerificationSum', sum: sum.kind, members: sum.members.join(',')
    });
    return request<CaptureReceipt>('/measure/import-rew?' + query, signal, file, 'text/plain');
  },
  /** Captures a verification sum natively (Req. 23.1): every member plays together, at the chosen point. */
  measureSum: (
    sum: { kind: string; members: string[] },
    ch: Channel,
    pointId: string,
    round: Round,
    audio: AudioSelection,
    settings: SweepSettings,
    signal: AbortSignal
  ) => {
    const sweep = buildCaptureRequest(settings, { ...audio, sampleRate: round.sampleRateHz }, {
      name: `${sum.kind} (${pointId})`, role: ch.role, side: ch.side, zone: ProjectZoneOf(ch.role)
    });
    return request<CaptureReceipt & MeasurementDto>('/measure', signal, JSON.stringify({
      ...sweep, Kind: 'VerificationSum', Soma: sum.kind, Membros: sum.members,
      Canal: ch.channelId, Ponto: pointId, Rodada: round.id
    }));
  },
};
