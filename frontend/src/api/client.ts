import { fetch as tauriFetch } from '@tauri-apps/api/http';
import type { MeasurementDto } from '../measurement/mapping';
import type { AudioSelection, SweepSettings } from '../measurement/sweepSettings';
import { CAR_SPEAKER_SEQUENCE } from '../measurement/speakerSequence';
import { buildCaptureRequest } from '../measurement/sweepSettings';
import type {
  AbDto, AlignAtCursorDto, AlignAtCursorRequest, ApplyCandidateDto, ApplyCandidateRequest, BaselineRequest, Channel,
  DiagnoseTrunkBassRequest, EvaluateJunctionRequest, ExportSheetDto, ExportSheetRequest, JunctionEvaluationDto, Profile,
  ProfileSelection, Round, SaveVariantRequest, Setup, SolveDto, SolveRequest, Target, TrunkBassDiagnosisDto, VariantDto,
  Verdict, VerifyDto, VerifyRequest
} from './types';

const base = 'http://127.0.0.1:5050/api';
type Problem = { mensagem?: string; detail?: string; message?: string };
function problem(status: number, body: Problem | null) {
  return new Error(body?.mensagem || body?.detail || body?.message || `A API respondeu com HTTP ${status}.`);
}

async function request<T>(path: string, signal: AbortSignal, body?: BodyInit, contentType = 'application/json'): Promise<T> {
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
    method: body === undefined ? 'GET' : 'POST', body, signal,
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
};
