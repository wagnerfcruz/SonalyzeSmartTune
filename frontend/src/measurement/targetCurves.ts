import type { Target } from '../api/types';

export interface ParametricTargetParams {
  lfBoostDb: number;
  lfCornerHz: number;
  tiltDbPerDecade: number;
}

export interface SessionTargetCurve {
  id: string;
  name: string;
  kind: 'points' | 'parametric';
  /** Breakpoints `[freqHz, levelDb]` normalized so `1000 Hz = 0 dB`. */
  points?: [number, number][];
  parametric?: ParametricTargetParams;
}

export const BUILTIN_TARGET_PRESETS: readonly SessionTargetCurve[] = [
  {
    id: 'flat',
    name: 'Flat (0 dB)',
    kind: 'parametric',
    parametric: { lfBoostDb: 0, lfCornerHz: 100, tiltDbPerDecade: 0 }
  },
  {
    id: 'emma-aya',
    name: 'EMMA / AYA',
    kind: 'parametric',
    parametric: { lfBoostDb: 6.0, lfCornerHz: 95, tiltDbPerDecade: -0.8 }
  },
  {
    id: 'harman-car',
    name: 'Harman Automotiva',
    kind: 'parametric',
    parametric: { lfBoostDb: 7.5, lfCornerHz: 105, tiltDbPerDecade: -1.0 }
  },
  {
    id: 'audiofrog',
    name: 'Audiofrog',
    kind: 'points',
    points: [
      [20, 10],
      [31.5, 10],
      [40, 10],
      [50, 9.2],
      [63, 7.8],
      [80, 6.2],
      [100, 4.6],
      [125, 3.0],
      [160, 1.4],
      [200, 0],
      [500, 0],
      [1000, 0],
      [2000, -0.5],
      [4000, -1.0],
      [8000, -1.5],
      [16000, -2.0],
      [20000, -2.2]
    ]
  },
  {
    id: 'raw-cat',
    name: 'RAW-Cat',
    kind: 'points',
    points: [
      [20, 24.0],
      [25, 22.0],
      [31.5, 19.5],
      [40, 17.0],
      [50, 14.5],
      [63, 12.0],
      [80, 9.5],
      [100, 7.0],
      [125, 5.0],
      [160, 3.0],
      [200, 1.5],
      [250, 0.5],
      [315, 0.2],
      [400, 0.1],
      [500, 0.0],
      [1000, 0.0],
      [2000, 0.0],
      [5000, 0.0],
      [10000, 0.0],
      [20000, 0.0]
    ]
  },
  {
    id: 'resonix-2026',
    name: 'ResoNix 2026',
    kind: 'points',
    points: [
      [20, 13.6],
      [25, 13.35],
      [31.5, 12.92],
      [40, 12.2],
      [50, 11.22],
      [63, 9.91],
      [80, 8.02],
      [100, 6.1],
      [125, 4.44],
      [160, 2.35],
      [200, 1.15],
      [250, 0.47],
      [315, 0.23],
      [400, 0.2],
      [500, 0.2],
      [630, 0.2],
      [800, 0.16],
      [1000, 0.0],
      [1250, -0.37],
      [1600, -1.42],
      [2000, -3.95],
      [2500, -6.48],
      [3150, -6.31],
      [4000, -4.89],
      [5000, -3.4],
      [6300, -2.12],
      [8000, -2.14],
      [10000, -2.65],
      [12500, -2.99],
      [16000, -3.0],
      [20000, -3.0]
    ]
  },
  {
    id: 'socket',
    name: 'Socket',
    kind: 'points',
    points: [
      [20, 21.91],
      [25, 20.55],
      [31.5, 17.93],
      [40, 16.2],
      [50, 15.59],
      [63, 14.63],
      [80, 12.85],
      [100, 10.86],
      [125, 8.87],
      [160, 6.54],
      [200, 4.96],
      [250, 3.71],
      [315, 2.76],
      [400, 2.42],
      [500, 2.17],
      [630, 1.82],
      [800, 1.15],
      [1000, 0.0],
      [1250, -1.21],
      [1600, -1.87],
      [2000, -2.29],
      [2500, -2.56],
      [3150, -2.56],
      [4000, -2.39],
      [5000, -2.1],
      [6300, -1.61],
      [8000, -1.06],
      [10000, -0.6],
      [12500, -0.19],
      [16000, 0.17],
      [20000, 0.31]
    ]
  }
];

export const DEFAULT_SESSION_TARGET: SessionTargetCurve = BUILTIN_TARGET_PRESETS[1]; // EMMA / AYA

/** Second-order analog low-shelf magnitude (dB) with slope S = 1 (Q = 1/sqrt(2)), matching TargetCurve.cs. */
function rawParametricDb(params: ParametricTargetParams, freqHz: number): number {
  const boost = params.lfBoostDb;
  const corner = Math.max(10, params.lfCornerHz);
  const tilt = params.tiltDbPerDecade;

  let shelfDb = 0;
  if (Math.abs(boost) > 1e-9) {
    const A = Math.pow(10, boost / 40);
    const w = freqHz / corner;
    const w2 = w * w;
    // Analog prototype: H(s) = A * (s^2 + (sqrt(A)/Q)s + A) / (A*s^2 + (sqrt(A)/Q)s + 1), s = jw, Q = 1/sqrt(2)
    const sq2A = Math.sqrt(2 * A);
    const numRe = A * (A - w2);
    const numIm = A * sq2A * w;
    const denRe = 1 - A * w2;
    const denIm = sq2A * w;
    const mag = Math.hypot(numRe, numIm) / Math.max(1e-30, Math.hypot(denRe, denIm));
    shelfDb = 20 * Math.log10(Math.max(1e-30, mag));
  }

  return shelfDb + tilt * Math.log10(freqHz / 1000);
}

/** Evaluates a target curve at `freqHz` in dB, normalized to `0 dB` at `1000 Hz`. */
export function evaluateTargetDb(curve: SessionTargetCurve, freqHz: number): number {
  if (!Number.isFinite(freqHz) || freqHz <= 0) return 0;

  if (curve.kind === 'parametric' && curve.parametric) {
    const atF = rawParametricDb(curve.parametric, freqHz);
    const at1k = rawParametricDb(curve.parametric, 1000);
    return atF - at1k;
  }

  const pts = curve.points;
  if (!pts || pts.length === 0) return 0;
  if (freqHz <= pts[0][0]) return pts[0][1];
  if (freqHz >= pts[pts.length - 1][0]) return pts[pts.length - 1][1];

  let lo = 0;
  let hi = pts.length - 1;
  while (hi - lo > 1) {
    const mid = (lo + hi) >> 1;
    if (pts[mid][0] <= freqHz) lo = mid;
    else hi = mid;
  }

  const [f0, v0] = pts[lo];
  const [f1, v1] = pts[hi];
  const ln0 = Math.log(f0);
  const ln1 = Math.log(f1);
  const t = (Math.log(freqHz) - ln0) / Math.max(1e-12, ln1 - ln0);
  return v0 + t * (v1 - v0);
}

/** Samples `curve` across a 120-point logarithmic grid from 20 Hz to 20 kHz, shifted by `offsetDb`. */
export function sampleTargetCurve(curve: SessionTargetCurve, offsetDb = 0): [number, number][] {
  const count = 120;
  const minHz = 20;
  const maxHz = 20000;
  const out: [number, number][] = [];
  for (let i = 0; i < count; i += 1) {
    const f = minHz * Math.pow(maxHz / minHz, i / (count - 1));
    out.push([Number(f.toFixed(2)), Number((evaluateTargetDb(curve, f) + offsetDb).toFixed(3))]);
  }
  return out;
}

/** Parses a REW / Nono Tuning Tool target `.txt` file (`*` or `#` headers) and normalizes `1000 Hz = 0 dB`. */
export function parseRewTargetText(text: string, fileName: string): SessionTargetCurve {
  const rawPoints: [number, number][] = [];
  let explicitName: string | null = null;

  for (const rawLine of text.split(/\r?\n/)) {
    const line = rawLine.trim();
    if (!line) continue;

    if (line.startsWith('*') || line.startsWith('#')) {
      const nameMatch = line.match(/^(?:#\s*NTT:\s*Name\s*-\s*|\*\s*Measurement:\s*)(.+)$/i);
      if (nameMatch?.[1]) {
        explicitName = nameMatch[1].trim();
      }
      continue;
    }

    const parts = line.split(/[\s;\t]+/).filter(Boolean);
    if (parts.length < 2) continue;

    const freq = Number(parts[0].replace(',', '.'));
    const level = Number(parts[1].replace(',', '.'));
    if (!Number.isFinite(freq) || !Number.isFinite(level) || freq <= 0) continue;

    rawPoints.push([freq, level]);
  }

  if (rawPoints.length < 2) {
    throw new Error(`O arquivo "${fileName}" precisa ter pelo menos 2 pontos válidos de frequência e dB.`);
  }

  rawPoints.sort((a, b) => a[0] - b[0]);

  // Normalize so 1000 Hz (or nearest point to 1000 Hz) sits at 0 dB
  let refPoint = rawPoints[0];
  let bestDist = Infinity;
  for (const pt of rawPoints) {
    const d = Math.abs(Math.log(pt[0] / 1000));
    if (d < bestDist) {
      bestDist = d;
      refPoint = pt;
    }
  }
  const refDb = refPoint[1];
  const normalized: [number, number][] = rawPoints.map(([f, v]) => [f, Number((v - refDb).toFixed(3))]);

  const fallbackName = fileName.replace(/\.txt$/i, '').trim() || 'Curva importada';
  return {
    id: 'imported',
    name: explicitName || fallbackName,
    kind: 'points',
    points: normalized
  };
}

/** Converts any `SessionTargetCurve` preset into the backend Wizard `Target` DTO. */
export function toWizardTarget(curve: SessionTargetCurve): Target {
  if (curve.kind === 'parametric' && curve.parametric) {
    return {
      kind: 'Parametric',
      name: curve.name,
      parametric: { ...curve.parametric },
      points: []
    };
  }
  const pts = (curve.points ?? [[20, 0], [1000, 0], [20000, 0]]).map(([frequencyHz, levelDb]) => ({
    frequencyHz,
    levelDb
  }));
  return {
    kind: 'Imported',
    name: curve.name,
    points: pts,
    parametric: null
  };
}
