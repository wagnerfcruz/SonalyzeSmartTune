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

/** In-place Radix-2 Cooley-Tukey FFT (`inverse = true` computes unscaled IFFT divided by N). */
function fftRadix2(re: Float64Array, im: Float64Array, inverse: boolean): void {
  const n = re.length;
  let j = 0;
  for (let i = 1; i < n; i += 1) {
    let bit = n >> 1;
    while (j & bit) {
      j ^= bit;
      bit >>= 1;
    }
    j ^= bit;
    if (i < j) {
      const tr = re[i];
      re[i] = re[j];
      re[j] = tr;
      const ti = im[i];
      im[i] = im[j];
      im[j] = ti;
    }
  }

  const sign = inverse ? 1 : -1;
  for (let len = 2; len <= n; len <<= 1) {
    const half = len >> 1;
    const ang = (sign * 2 * Math.PI) / len;
    const wLenR = Math.cos(ang);
    const wLenI = Math.sin(ang);
    for (let i = 0; i < n; i += len) {
      let wR = 1;
      let wI = 0;
      for (let k = 0; k < half; k += 1) {
        const uR = re[i + k];
        const uI = im[i + k];
        const vR = re[i + k + half] * wR - im[i + k + half] * wI;
        const vI = re[i + k + half] * wI + im[i + k + half] * wR;
        re[i + k] = uR + vR;
        im[i + k] = uI + vI;
        re[i + k + half] = uR - vR;
        im[i + k + half] = uI - vI;
        const nextWR = wR * wLenR - wI * wLenI;
        wI = wR * wLenI + wI * wLenR;
        wR = nextWR;
      }
    }
  }

  if (inverse) {
    for (let i = 0; i < n; i += 1) {
      re[i] /= n;
      im[i] /= n;
    }
  }
}

function interpolateLogMagDb(freqs: number[], mags: number[], targetHz: number): number {
  if (freqs.length === 0) return -60;
  if (targetHz <= freqs[0]) {
    // Gentle sub-20Hz rolloff below first measured bin
    const ratio = Math.max(0.05, targetHz / Math.max(1, freqs[0]));
    return mags[0] + 24 * Math.log2(ratio);
  }
  const lastIdx = freqs.length - 1;
  if (targetHz >= freqs[lastIdx]) {
    const ratio = targetHz / Math.max(1, freqs[lastIdx]);
    return mags[lastIdx] - 24 * Math.log2(Math.max(1, ratio));
  }
  let lo = 0;
  let hi = lastIdx;
  while (hi - lo > 1) {
    const mid = (lo + hi) >> 1;
    if (freqs[mid] <= targetHz) lo = mid;
    else hi = mid;
  }
  const f0 = freqs[lo];
  const f1 = freqs[hi];
  const t = Math.log(targetHz / f0) / Math.max(1e-9, Math.log(f1 / f0));
  return mags[lo] + t * (mags[hi] - mags[lo]);
}

/**
 * Synthesizes a causal 2,048-sample time-domain Impulse Response (via 4,096-pt real-cepstrum minimum-phase IFFT
 * shifted to `peakMs`) from REW Frequency+SPL exports so both `Analisar -> Impulso` and `Resonalyze.Dsp` receive
 * a true multi-sample acoustic waveform preserving the driver's real frequency response and loopback flight time.
 */
export function synthesizeCausalImpulseFromMagnitude(
  freqs: number[],
  mags: number[],
  peakMs: number,
  sampleRate: number
): CurvePoint[] {
  const sr = sampleRate > 0 ? sampleRate : 48000;
  const nFft = 4096;
  const half = nFft >> 1;
  const outSamples = 2048;

  let maxDb = -Infinity;
  for (const m of mags) {
    if (Number.isFinite(m) && m > maxDb) maxDb = m;
  }
  // Keep relative levels when dBu (~ -30..-45) or SPL (~ 75..90) while keeping linear peak <= 1.0 for ResolveForDsp
  const refOffsetDb = maxDb > 20 ? -95 : maxDb < -15 ? 25 : -maxDb - 3;

  const cepRe = new Float64Array(nFft);
  const cepIm = new Float64Array(nFft);
  for (let k = 0; k <= half; k += 1) {
    const f = (k * sr) / nFft;
    const db = Math.max(-120, Math.min(0, interpolateLogMagDb(freqs, mags, Math.max(10, f)) + refOffsetDb));
    const lnMag = (db / 20) * Math.LN10;
    cepRe[k] = lnMag;
    if (k > 0 && k < half) {
      cepRe[nFft - k] = lnMag;
    }
  }

  // Real cepstrum = IFFT(ln|H(k)|)
  fftRadix2(cepRe, cepIm, true);

  // Causal minimum-phase fold in cepstral domain
  cepIm.fill(0);
  for (let n = 1; n < half; n += 1) {
    cepRe[n] *= 2;
  }
  for (let n = half + 1; n < nFft; n += 1) {
    cepRe[n] = 0;
  }

  // Minimum-phase log spectrum = FFT(folded cepstrum)
  fftRadix2(cepRe, cepIm, false);

  const safePeakMs = Math.max(0, Number.isFinite(peakMs) ? peakMs : 0);
  const startMs = safePeakMs <= 25 ? 0 : safePeakMs - 3;
  const localDelaySec = (safePeakMs - startMs) / 1000;

  const specRe = new Float64Array(nFft);
  const specIm = new Float64Array(nFft);
  for (let k = 0; k <= half; k += 1) {
    const f = (k * sr) / nFft;
    const mag = Math.exp(cepRe[k]);
    const minPhase = cepIm[k];
    const totalPhase = minPhase - 2 * Math.PI * f * localDelaySec;
    const re = mag * Math.cos(totalPhase);
    const im = mag * Math.sin(totalPhase);
    specRe[k] = re;
    specIm[k] = k === 0 || k === half ? 0 : im;
    if (k > 0 && k < half) {
      specRe[nFft - k] = re;
      specIm[nFft - k] = -im;
    }
  }

  fftRadix2(specRe, specIm, true);

  const points: CurvePoint[] = new Array(outSamples);
  for (let i = 0; i < outSamples; i += 1) {
    const tMs = startMs + (i * 1000) / sr;
    // Apply smooth tail taper over the final 15% so truncation never introduces ringing
    const taper =
      i > outSamples * 0.85 ? 0.5 * (1 + Math.cos((Math.PI * (i - outSamples * 0.85)) / (outSamples * 0.15))) : 1;
    points[i] = [Number(tMs.toFixed(4)), Number((specRe[i] * taper).toFixed(6))];
  }
  return points;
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

  const impulse: CurvePoint[] = isRta
    ? []
    : synthesizeCausalImpulseFromMagnitude(sampled.freqs, sampled.mags, peakMs, sampleRate);

  return {
    name: baseName,
    magnitude,
    phase,
    phaseWrapped,
    coherence,
    groupDelay,
    impulse,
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
