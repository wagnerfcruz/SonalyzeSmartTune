import type { CurvePoint } from '../charts/transforms';
import type { MeasurementRecord } from './types';

export interface ParsedRewMeasurement {
  name: string;
  magnitude: CurvePoint[];
  phase: CurvePoint[];
  phaseWrapped: CurvePoint[];
  coherence: CurvePoint[];
  groupDelay: CurvePoint[];
  impulse: CurvePoint[];
  peakMs: number;
  acousticDistanceMeters?: number;
  sampleRate: number;
  isRta: boolean;
  suggestedRole?: string;
  suggestedSide?: string;
  suggestedZone?: string;
  qualityWarnings: string[];
}

function inferChannelHints(name: string): {
  suggestedRole?: string;
  suggestedSide?: string;
  suggestedZone?: string;
} {
  const upper = name.toUpperCase();
  if (upper.includes('SUB')) {
    return { suggestedRole: 'Subwoofer', suggestedSide: 'Mono', suggestedZone: 'Sub' };
  }
  if (upper.startsWith('MBL') || upper.includes('MIDBASS L')) {
    return { suggestedRole: 'Midbass', suggestedSide: 'Left', suggestedZone: 'Front' };
  }
  if (upper.startsWith('MBR') || upper.includes('MIDBASS R')) {
    return { suggestedRole: 'Midbass', suggestedSide: 'Right', suggestedZone: 'Front' };
  }
  if (upper.startsWith('MRL') || upper.includes('MIDRANGE L')) {
    return { suggestedRole: 'Midrange', suggestedSide: 'Left', suggestedZone: 'Front' };
  }
  if (upper.startsWith('MRR') || upper.includes('MIDRANGE R')) {
    return { suggestedRole: 'Midrange', suggestedSide: 'Right', suggestedZone: 'Front' };
  }
  if (upper.startsWith('TWL') || upper.includes('TWEETER L')) {
    return { suggestedRole: 'Tweeter', suggestedSide: 'Left', suggestedZone: 'Front' };
  }
  if (upper.startsWith('TWR') || upper.includes('TWEETER R')) {
    return { suggestedRole: 'Tweeter', suggestedSide: 'Right', suggestedZone: 'Front' };
  }
  return {};
}

/** Downsamples ultra-dense linear-step REW exports (> 2400 pts) onto ~96 ppo log bins so charts stay crisp and fast. */
function logDownsample(
  freqs: number[],
  mags: number[],
  phases: (number | null)[],
  targetPoints = 960
): { freqs: number[]; mags: number[]; phases: (number | null)[] } {
  if (freqs.length <= 2400) {
    return { freqs, mags, phases };
  }
  const minF = Math.max(10, freqs[0]);
  const maxF = freqs[freqs.length - 1];
  const logMin = Math.log10(minF);
  const logMax = Math.log10(maxF);

  const outF: number[] = [];
  const outM: number[] = [];
  const outP: (number | null)[] = [];

  let cursor = 0;
  for (let i = 0; i < targetPoints; i += 1) {
    const binEdge = 10 ** (logMin + ((i + 1) / targetPoints) * (logMax - logMin));
    let sumF = 0;
    let sumM = 0;
    let sumSin = 0;
    let sumCos = 0;
    let count = 0;
    let phaseCount = 0;

    while (cursor < freqs.length && freqs[cursor] <= binEdge) {
      sumF += freqs[cursor];
      sumM += mags[cursor];
      const p = phases[cursor];
      if (p !== null && Number.isFinite(p)) {
        const rad = (p * Math.PI) / 180;
        sumSin += Math.sin(rad);
        sumCos += Math.cos(rad);
        phaseCount += 1;
      }
      count += 1;
      cursor += 1;
    }

    if (count > 0) {
      outF.push(sumF / count);
      outM.push(sumM / count);
      outP.push(phaseCount > 0 ? (Math.atan2(sumSin, sumCos) * 180) / Math.PI : null);
    }
  }

  return { freqs: outF, mags: outM, phases: outP };
}

function unwrapPhase(wrapped: (number | null)[]): (number | null)[] {
  const out: (number | null)[] = [];
  let offset = 0;
  let prev: number | null = null;
  for (const deg of wrapped) {
    if (deg === null || !Number.isFinite(deg)) {
      out.push(null);
      continue;
    }
    if (prev !== null) {
      const diff = deg - prev;
      if (diff > 180) offset -= 360;
      else if (diff < -180) offset += 360;
    }
    out.push(deg + offset);
    prev = deg;
  }
  return out;
}

function computeGroupDelayMs(freqs: number[], unwrapped: (number | null)[]): CurvePoint[] {
  const gd: CurvePoint[] = [];
  for (let i = 0; i < freqs.length; i += 1) {
    if (i === 0 || i === freqs.length - 1) {
      gd.push([freqs[i], null]);
      continue;
    }
    const pPrev = unwrapped[i - 1];
    const pNext = unwrapped[i + 1];
    if (pPrev === null || pNext === null) {
      gd.push([freqs[i], null]);
      continue;
    }
    const dPhiDeg = pNext - pPrev;
    const dFreqHz = freqs[i + 1] - freqs[i - 1];
    if (dFreqHz <= 0) {
      gd.push([freqs[i], null]);
      continue;
    }
    const delayMs = -(dPhiDeg / (360 * dFreqHz)) * 1000;
    gd.push([freqs[i], Number.isFinite(delayMs) ? delayMs : null]);
  }
  return gd;
}

/**
 * Parses a REW `.txt` measurement export (`Freq(Hz) SPL/dBu Phase(degrees)`), extracting `DELAY ms (m)`
 * from the REW `* Note:` header, detecting RTA-only exports, and inferring car-audio channel roles.
 */
export function parseRewTextExport(text: string, fileName: string): ParsedRewMeasurement {
  const lines = text.split(/\r?\n/);
  const rawFreqs: number[] = [];
  const rawMags: number[] = [];
  const rawPhases: (number | null)[] = [];
  let sampleRate = 48000;
  let peakMs = 0;
  let acousticDistanceMeters: number | undefined;
  let isRta = false;
  let hasAnyPhaseColumn = false;

  for (const raw of lines) {
    const line = raw.trim();
    if (!line) continue;

    if (line.startsWith('*') || line.startsWith('#')) {
      const rateMatch = line.match(/(\d{5,6})\s*Hz/i);
      if (rateMatch) {
        const parsedRate = Number(rateMatch[1]);
        if (parsedRate >= 44100 && parsedRate <= 192000) {
          sampleRate = parsedRate;
        }
      }
      if (/\bRTA\b/i.test(line)) {
        isRta = true;
      }
      const delayMatch = line.match(/DELAY\s+([+-]?\d+(?:\.\d+)?)\s*ms\s*\(([+-]?\d+(?:\.\d+)?)\s*(mm|m)\b/i);
      if (delayMatch) {
        const ms = Number(delayMatch[1]);
        const rawDist = Number(delayMatch[2]);
        const unit = delayMatch[3].toLowerCase();
        if (Number.isFinite(ms)) peakMs = ms;
        if (Number.isFinite(rawDist)) {
          acousticDistanceMeters = unit === 'mm' ? rawDist / 1000 : rawDist;
        }
      }
      continue;
    }

    const parts = line.split(/[\s;\t]+/).filter(Boolean);
    if (parts.length < 2) continue;

    const freq = Number(parts[0].replace(',', '.'));
    const spl = Number(parts[1].replace(',', '.'));
    if (!Number.isFinite(freq) || !Number.isFinite(spl) || freq <= 0) continue;

    rawFreqs.push(freq);
    rawMags.push(spl);

    if (parts.length >= 3) {
      const deg = Number(parts[2].replace(',', '.'));
      if (Number.isFinite(deg)) {
        hasAnyPhaseColumn = true;
        rawPhases.push(deg);
      } else {
        rawPhases.push(null);
      }
    } else {
      rawPhases.push(null);
    }
  }

  if (rawFreqs.length === 0) {
    throw new Error(`O arquivo "${fileName}" não contém pontos válidos de frequência/SPL do REW.`);
  }

  if (!hasAnyPhaseColumn) {
    isRta = true;
  }

  const sampled = logDownsample(rawFreqs, rawMags, rawPhases);
  const unwrapped = hasAnyPhaseColumn ? unwrapPhase(sampled.phases) : sampled.phases;

  const magnitude: CurvePoint[] = sampled.freqs.map((f, i) => [f, sampled.mags[i]]);
  const phaseWrapped: CurvePoint[] = sampled.freqs.map((f, i) => [f, sampled.phases[i]]);
  const phase: CurvePoint[] = sampled.freqs.map((f, i) => [f, unwrapped[i]]);
  const coherence: CurvePoint[] = sampled.freqs.map((f) => [f, hasAnyPhaseColumn ? 1 : null]);
  const groupDelay: CurvePoint[] = hasAnyPhaseColumn ? computeGroupDelayMs(sampled.freqs, unwrapped) : [];

  const baseName = fileName.replace(/\.txt$/i, '').trim() || 'Medição REW';
  const hints = inferChannelHints(baseName);
  const qualityWarnings: string[] = [];
  if (isRta) {
    qualityWarnings.push('Medição RTA (sem fase/tempo): útil para EQ tonal, não para alinhamento de delay.');
  }

  return {
    name: baseName,
    magnitude,
    phase,
    phaseWrapped,
    coherence,
    groupDelay,
    impulse: [[peakMs, 1]],
    peakMs,
    acousticDistanceMeters,
    sampleRate,
    isRta,
    ...hints,
    qualityWarnings
  };
}

export function toRewMeasurementRecord(
  parsed: ParsedRewMeasurement,
  id: number,
  color: string
): MeasurementRecord {
  return {
    id,
    name: parsed.name,
    impulse: parsed.impulse,
    magnitude: parsed.magnitude,
    coherence: parsed.coherence,
    phase: parsed.phase,
    phaseWrapped: parsed.phaseWrapped,
    groupDelay: parsed.groupDelay,
    peakMs: parsed.peakMs,
    acousticArrivalMs: parsed.peakMs,
    acousticDistanceMeters: parsed.acousticDistanceMeters,
    suggestedRole: parsed.suggestedRole,
    suggestedSide: parsed.suggestedSide,
    suggestedZone: parsed.suggestedZone,
    qualityWarnings: parsed.qualityWarnings,
    sampleRate: parsed.sampleRate,
    color,
    visible: true
  };
}
