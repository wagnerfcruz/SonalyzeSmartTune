import { useEffect, useMemo, useRef, useState } from 'react';
import './finetune.css';
import { wizardApi } from '../../api/client';
import type { AlignAtCursorDto, ChannelConfig, JunctionEvaluationDto, VariantDto } from '../../api/types';
import { DEFAULT_SESSION_TARGET, evaluateTargetDb } from '../../measurement/targetCurves';
import type { SessionTargetCurve } from '../../measurement/targetCurves';
import type { MeasurementRecord } from '../../measurement/types';
import { Button } from '../../components/ui/Button';
import {
<<<<<<< HEAD
  clampTicks,
  delayMarks,
  delayMsOf,
  formatDelayMs,
  formatDistanceCm,
  maxDelayTicks,
  parseDelayInput,
  SPEED_OF_SOUND_CM_PER_MS,
  ticksNearest
=======
  clampTicks, delayMarks, formatDelayMs, maxDelayTicks, parseDelayInput
>>>>>>> main
} from './deviceGridInput';
import type { DelayGrid, DelayMark } from './deviceGridInput';
import {
  additionalCeilingTicks, additionalTicksFromTotal, baseChannel, hasBaseChannels, variantChannels
} from './variant';

/** The live-sum debounce: the sum is recomputed 80 ms after the last change, not on every drag step (Req. 22.4). */
export const LIVE_SUM_DEBOUNCE_MS = 80;

const DEFAULT_GRID: DelayGrid & { gainMinDb: number; gainMaxDb: number; gainStepDb: number } = {
  delayStepMs: 0.01,
  maxDelayMs: 20,
  gainMinDb: -12,
  gainMaxDb: 0,
  gainStepDb: 0.1
};

const NUM_BINS = 320;
const F_MIN = 20.0;
const F_MAX = 20000.0;
const PLOT_LEFT = 56;
const PLOT_RIGHT = 884;
const PLOT_WIDTH = PLOT_RIGHT - PLOT_LEFT;

const FREQS: readonly number[] = Array.from({ length: NUM_BINS }, (_, i) =>
  F_MIN * Math.pow(F_MAX / F_MIN, i / (NUM_BINS - 1))
);

const LOG_TICKS = [31.5, 63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000] as const;

type Complex = [number, number];

function cAdd(a: Complex, b: Complex): Complex {
  return [a[0] + b[0], a[1] + b[1]];
}
function cMul(a: Complex, b: Complex): Complex {
  return [a[0] * b[0] - a[1] * b[1], a[0] * b[1] + a[1] * b[0]];
}
function cDiv(a: Complex, b: Complex): Complex {
  const d = b[0] * b[0] + b[1] * b[1] + 1e-30;
  return [(a[0] * b[0] + a[1] * b[1]) / d, (a[1] * b[0] - a[0] * b[1]) / d];
}
function cAbs(a: Complex): number {
  return Math.hypot(a[0], a[1]);
}
function cArgDeg(a: Complex): number {
  return (Math.atan2(a[1], a[0]) * 180) / Math.PI;
}
function cPolar(mag: number, rad: number): Complex {
  return [mag * Math.cos(rad), mag * Math.sin(rad)];
}

function bw2LowPass(f: number, fc: number): Complex {
  const w = f / fc;
  return cDiv([1, 0], [1 - w * w, Math.SQRT2 * w]);
}
function bw2HighPass(f: number, fc: number): Complex {
  const w = f / fc;
  return cDiv([-w * w, 0], [1 - w * w, Math.SQRT2 * w]);
}
function lr24LowPass(f: number, fc: number): Complex {
  const h = bw2LowPass(f, fc);
  return cMul(h, h);
}
function lr24HighPass(f: number, fc: number): Complex {
  const h = bw2HighPass(f, fc);
  return cMul(h, h);
}

function angleDiffDeg(a: Complex, b: Complex): number {
  let d = cArgDeg(a) - cArgDeg(b);
  while (d > 180) d -= 360;
  while (d < -180) d += 360;
  return d;
}

function freqToX(f: number): number {
  const t = Math.log(f / F_MIN) / Math.log(F_MAX / F_MIN);
  return PLOT_LEFT + Math.max(0, Math.min(1, t)) * PLOT_WIDTH;
}

function xToFreq(x: number): number {
  const t = Math.max(0, Math.min(1, (x - PLOT_LEFT) / PLOT_WIDTH));
  return F_MIN * Math.pow(F_MAX / F_MIN, t);
}

function fmtPt(val: number, decimals = 2): string {
  return val.toFixed(decimals).replace('.', ',');
}

function fmtFreq(hz: number): string {
  if (hz >= 1000) return `${fmtPt(hz / 1000, 2)} kHz`;
  return `${fmtPt(hz, hz < 100 ? 1 : 0)} Hz`;
}

interface ScenarioDef {
  id: string;
  label: string;
  fcLabel: string;
  lowName: string;
  highName: string;
  fc: number;
  physicalFlightDiffMs: number;
  leaderDelayMs: number;
  leaderGainDb: number;
  leaderInverted: boolean;
  defaultBandLow: number;
  defaultBandHigh: number;
  validMinHz: number;
  validMaxHz: number;
  subtitle: string;
  lowTrace?: MeasurementRecord;
  highTrace?: MeasurementRecord;
}

const BUILTIN_SCENARIOS: readonly ScenarioDef[] = [
  {
    id: 'sub',
    label: 'Subwoofer ↔ Midbass',
    fcLabel: '(70 Hz LR24)',
    lowName: 'Subwoofer',
    highName: 'Midbass',
    fc: 70.0,
    physicalFlightDiffMs: 2.4,
    leaderDelayMs: 2.4,
    leaderGainDb: 0.0,
    leaderInverted: false,
    defaultBandLow: 50.0,
    defaultBandHigh: 100.0,
    validMinHz: 34.0,
    validMaxHz: 11800.0,
    subtitle: 'Subwoofer fixo em 0,00 ms · Atrasando Midbass L/R'
  },
  {
    id: 'mid',
    label: 'Midbass ↔ Midrange',
    fcLabel: '(300 Hz LR24)',
    lowName: 'Midbass',
    highName: 'Midrange',
    fc: 300.0,
    physicalFlightDiffMs: 1.45,
    leaderDelayMs: 1.45,
    leaderGainDb: -0.5,
    leaderInverted: false,
    defaultBandLow: 210.0,
    defaultBandHigh: 420.0,
    validMinHz: 68.0,
    validMaxHz: 16400.0,
    subtitle: 'Midbass fixo em 0,00 ms · Atrasando Midrange L/R'
  }
];

function interpolateCurve(points: readonly [number, number | null][] | undefined, f: number): number | null {
  if (!points || points.length === 0) return null;
  if (f <= points[0][0]) return points[0][1];
  const last = points[points.length - 1];
  if (f >= last[0]) return last[1];
  let lo = 0;
  let hi = points.length - 1;
  while (hi - lo > 1) {
    const mid = (lo + hi) >> 1;
    if (points[mid][0] <= f) lo = mid;
    else hi = mid;
  }
  const [f0, v0] = points[lo];
  const [f1, v1] = points[hi];
  if (v0 === null || v1 === null) return v0 ?? v1;
  const t = (f - f0) / Math.max(1e-9, f1 - f0);
  return v0 + t * (v1 - v0);
}

function buildHistoryScenarios(history: readonly MeasurementRecord[]): ScenarioDef[] {
  const visible = history.filter((h) => h.visible && h.magnitude.length > 0);
  if (visible.length < 2) return [];

  const findTrace = (pred: (h: MeasurementRecord) => boolean) => visible.find(pred);
  const sub = findTrace((h) => h.suggestedRole === 'Subwoofer' || /sub/i.test(h.name));
  const mbL = findTrace((h) => (h.suggestedRole === 'Midbass' || /mbl|midbass/i.test(h.name)) && h.suggestedSide !== 'Right');
  const mbR = findTrace((h) => (h.suggestedRole === 'Midbass' || /mbr/i.test(h.name)) && h.suggestedSide === 'Right');
  const mrL = findTrace((h) => (h.suggestedRole === 'Midrange' || /mrl|midrange/i.test(h.name)) && h.suggestedSide !== 'Right');
  const twL = findTrace((h) => (h.suggestedRole === 'Tweeter' || /twl|tweeter/i.test(h.name)) && h.suggestedSide !== 'Right');

  const pairs: Array<{ low: MeasurementRecord; high: MeasurementRecord; fc: number; band: [number, number] }> = [];
  if (sub && mbL) pairs.push({ low: sub, high: mbL, fc: 80, band: [55, 115] });
  if (sub && mbR) pairs.push({ low: sub, high: mbR, fc: 80, band: [55, 115] });
  if (mbL && mrL) pairs.push({ low: mbL, high: mrL, fc: 450, band: [300, 650] });
  if (mrL && twL) pairs.push({ low: mrL, high: twL, fc: 3800, band: [2600, 5400] });

  if (pairs.length === 0) {
    pairs.push({ low: visible[0], high: visible[1], fc: 80, band: [55, 120] });
  }

  return pairs.map((p, idx) => {
    const diff = Math.max(0, Math.min(20, Number(Math.abs((p.low.peakMs || 0) - (p.high.peakMs || 0)).toFixed(2))));
    const leader = diff > 0 ? diff : 2.4;
    return {
      id: `hist-${idx}-${p.low.id}-${p.high.id}`,
      label: `${p.low.name} ↔ ${p.high.name}`,
      fcLabel: `(${p.fc} Hz LR24)`,
      lowName: p.low.name,
      highName: p.high.name,
      fc: p.fc,
      physicalFlightDiffMs: leader,
      leaderDelayMs: leader,
      leaderGainDb: 0,
      leaderInverted: false,
      defaultBandLow: p.band[0],
      defaultBandHigh: p.band[1],
      validMinHz: 28,
      validMaxHz: 15500,
      subtitle: `${p.low.name} fixo em 0,00 ms · Atrasando ${p.high.name}`,
      lowTrace: p.low,
      highTrace: p.high
    };
  });
}

interface BinEval {
  f: number;
  low: Complex;
  high: Complex;
  sum: Complex;
  coh: number;
}

interface AutoPhaseCandidate {
  rank: number;
  matchPct: number;
  delayMs: number;
  inverted: boolean;
  isCycleSkip: boolean;
}

export interface JunctionFineTuneProps {
<<<<<<< HEAD
  grid?: DelayGrid & { gainMinDb: number; gainMaxDb: number; gainStepDb: number };
  roundId?: string | null;
  baseConfigVersionId?: string | null;
  channelIds?: { sub: string; left: string; right: string } | null;
  initial?: { frontShiftTicks: number; subInvert: boolean; subLevelDb: number; rotationDegrees: number | null };
  candidateMarks?: { ticks: number; label: string }[];
=======
  /** The device's own grid, from `Setup.profile.grid` and the profile's gain facts. */
  grid: DelayGrid & { gainMinDb: number; gainMaxDb: number; gainStepDb: number };
  /** The round the junction is read from; null when the project has none. */
  roundId: string | null;
  /** The version the tool's "Salvar variante" derives from (Req. 22.7). */
  baseConfigVersionId: string | null;
  /** The channel ids the variant is recorded with; the subwoofer and the two midbasses. */
  channelIds: { sub: string; left: string; right: string } | null;
  /**
   * The channels the base version dials, exactly as the project stores them. The variant starts from these and changes
   * only the controls the tool edits, so the crossover, the PEQ bank and the declared filters survive a polarity flip
   * (Req. 22.7).
   */
  baseChannels?: ChannelConfig[] | null;
  /**
   * The candidate the tool opens on, when the caller has one. Everything it leaves out is read from the base version's
   * own channels, so the controls start where the configuration under test actually is instead of at a hardcoded zero.
   */
  initial?: {
    frontShiftTicks?: number;
    subInvert?: boolean;
    subLevelDb?: number;
    rotationDegrees?: number | null;
  };
  /** The engine's candidates for the delay control's marks (Req. 22.2); empty when there are none. */
  candidateMarks?: { ticks: number; label: string }[];
  /**
   * The microphone point the sheet was read at, when the tool was opened from it. Without it the API reads the first
   * point the sub and the midbass share, which is not necessarily the one the sheet's numbers came from.
   */
  pointId?: string | null;
  /** The candidate the sheet was applied from, so the evaluation reports the configuration it actually scored. */
  candidateId?: string | null;
  /** Called with the saved variant, so the owner can show it or hand it to the A/B. */
>>>>>>> main
  onVariantSaved?: (variant: VariantDto) => void;
  /** Optional active session measurements (REW .txt / 10-ch demo / live captures). */
  history?: MeasurementRecord[];
  /** Optional callback to apply the tuned delay back to the session trace. */
  onApplySessionDelay?: (traceId: number, delayMs: number) => void;
  /** Active DSP profile name; avoids hardcoding any single brand. */
  deviceName?: string;
  /** Session target curve driving the dashed target line and Vale metric. */
  targetCurve?: SessionTargetCurve;
}

export function JunctionFineTune({
<<<<<<< HEAD
  grid = DEFAULT_GRID,
  roundId = null,
  baseConfigVersionId = null,
  channelIds = null,
  initial = { frontShiftTicks: 240, subInvert: false, subLevelDb: 0, rotationDegrees: null },
  candidateMarks = [],
  onVariantSaved,
  history = [],
  onApplySessionDelay,
  deviceName = 'Perfil DSP Ativo',
  targetCurve = DEFAULT_SESSION_TARGET
}: JunctionFineTuneProps) {
  const scenarios = useMemo(() => {
    const fromHistory = buildHistoryScenarios(history);
    return [...fromHistory, ...BUILTIN_SCENARIOS];
  }, [history]);

  const [scenarioId, setScenarioId] = useState<string>(() => scenarios[0]?.id ?? 'sub');
  const scenario = useMemo(
    () => scenarios.find((s) => s.id === scenarioId) ?? scenarios[0] ?? BUILTIN_SCENARIOS[0],
    [scenarios, scenarioId]
  );

  const ceiling = maxDelayTicks(grid);
  const [frontShiftTicks, setFrontShiftTicks] = useState(() =>
    clampTicks(initial.frontShiftTicks || ticksNearest(scenario.leaderDelayMs, grid), grid)
  );
  const [subInvert, setSubInvert] = useState(initial.subInvert);
  const [subLevelDb, setSubLevelDb] = useState(initial.subLevelDb);
  const [rotationDegrees, setRotationDegrees] = useState<number | null>(initial.rotationDegrees);
  const [delayText, setDelayText] = useState(() => formatDelayMs(frontShiftTicks, grid));
=======
  grid,
  roundId,
  baseConfigVersionId,
  channelIds,
  baseChannels = null,
  initial,
  candidateMarks = [],
  pointId = null,
  candidateId = null,
  onVariantSaved
}: JunctionFineTuneProps) {
  // The base channel of a role: what the version under test already dials. The tool edits only what the user touches, so
  // everything else — the crossover, the PEQ bank, the polarity and the gain of each side — is read from here.
  const baseSub = channelIds ? baseChannel(baseChannels, channelIds.sub) : null;
  const baseReady = hasBaseChannels(baseChannels, channelIds);
  // The additional shift's own ceiling: the device's ceiling less the delay the front block already dials.
  const ceiling = useMemo(
    () => additionalCeilingTicks(baseChannels, channelIds, grid),
    [baseChannels, channelIds, grid]
  );
  // The delay the side being aligned already dials, and the delay the SUBWOOFER already dials: the correlation reads the
  // block's total relative to the sub, so both are taken out — once, for the side the alignment was run on.
  const alignedSide = channelIds?.left ?? null;
  const alignedBaseMs = alignedSide ? baseChannel(baseChannels, alignedSide)?.delayMs ?? 0 : 0;
  const subBaseMs = baseSub?.delayMs ?? 0;

  // `frontShiftTicks` is the ADDITIONAL shift on top of the base version: zero keeps the delays the version dials, and a
  // position is the base's own delay plus this shift. Reading it as the whole delay made the initial position of a
  // version with 2,00 ms on the left and 3,00 ms on the right evaluate at 0,00/0,00.
  const [frontShiftTicks, setFrontShiftTicks] = useState(() => clampTicks(initial?.frontShiftTicks ?? 0, grid));
  const [subInvert, setSubInvert] = useState(initial?.subInvert ?? baseSub?.invert ?? false);
  const [subLevelDb, setSubLevelDb] = useState(initial?.subLevelDb ?? baseSub?.gainDb ?? 0);
  // The rotation starts where the base version's subwoofer actually is: a version that dials 90° must not open the tool at
  // "no rotation", because saving a variant after a polarity flip would then record 0° over the angle the car has.
  const [rotationDegrees, setRotationDegrees] = useState<number | null>(
    initial?.rotationDegrees ?? baseSub?.rotationDegrees ?? null);
  // The gains are the base's until the user moves the level control: the tool's level is the subwoofer's RELATIVE level,
  // and applying it to both sides would overwrite the individual gain each channel dials. An initial level from the
  // caller is a starting position, not an edit — only a change of the control rewrites a gain.
  const [levelEdited, setLevelEdited] = useState(false);
  const [delayText, setDelayText] = useState(() => formatDelayMs(clampTicks(initial?.frontShiftTicks ?? 0, grid), grid));
>>>>>>> main
  const [delayError, setDelayError] = useState<string | null>(null);

  const [bandLowHz, setBandLowHz] = useState(scenario.defaultBandLow);
  const [bandHighHz, setBandHighHz] = useState(scenario.defaultBandHigh);
  const [hoverFreqHz, setHoverFreqHz] = useState(scenario.fc);
  const [eqOnMag, setEqOnMag] = useState(true);
  const [draggingHandle, setDraggingHandle] = useState<'low' | 'high' | null>(null);
  const [qualityTip, setQualityTip] = useState<{ leftPx: number; freqHz: number; coh: number; valid: boolean } | null>(
    null
  );
  const [autoPhaseResults, setAutoPhaseResults] = useState<AutoPhaseCandidate[]>([]);

  const [evaluation, setEvaluation] = useState<JunctionEvaluationDto | null>(null);
  const [alignment, setAlignment] = useState<AlignAtCursorDto | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [variantName, setVariantName] = useState('Variante v1 (Ajuste Fino)');
  const [savedVariant, setSavedVariant] = useState<VariantDto | null>(null);
  const [appliedSessionMsg, setAppliedSessionMsg] = useState<string | null>(null);

<<<<<<< HEAD
  const activeRequest = useRef<AbortController | null>(null);
  const phaseSvgRef = useRef<SVGSVGElement | null>(null);
  const magSvgRef = useRef<SVGSVGElement | null>(null);
  const qBarRef = useRef<SVGSVGElement | null>(null);
=======
  const active = useRef<AbortController | null>(null);
  const gains = useMemo(() => gainSteps(grid), [grid]);

  // The configuration the evaluation is asked with. Every control the user moves changes it, so the effect below is the
  // one place a request is made.
  const configuration = useMemo(
    () => ({ frontShiftTicks, subInvert, subLevelDb, rotationDegrees, cursorHz }),
    [frontShiftTicks, subInvert, subLevelDb, rotationDegrees, cursorHz]
  );
>>>>>>> main

  // Switch scenario cleanly when scenarios change (e.g. REW traces just imported)
  useEffect(() => {
    if (!scenarios.some((s) => s.id === scenarioId) && scenarios.length > 0) {
      selectScenario(scenarios[0]);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [scenarios]);

  function selectScenario(sc: ScenarioDef) {
    setScenarioId(sc.id);
    const nextTicks = clampTicks(ticksNearest(sc.leaderDelayMs, grid), grid);
    setFrontShiftTicks(nextTicks);
    setDelayText(formatDelayMs(nextTicks, grid));
    setDelayError(null);
    setSubLevelDb(sc.leaderGainDb);
    setSubInvert(sc.leaderInverted);
    setBandLowHz(sc.defaultBandLow);
    setBandHighHz(sc.defaultBandHigh);
    setHoverFreqHz(sc.fc);
    setAutoPhaseResults([]);
    setAppliedSessionMsg(null);
  }

  const cursorHz = useMemo(() => Math.round(Math.sqrt(bandLowHz * bandHighHz)), [bandLowHz, bandHighHz]);
  const delayMs = delayMsOf(frontShiftTicks, grid);

  // Backend evaluation with 80 ms debounce when roundId is active (Req. 22.4)
  useEffect(() => {
    if (roundId === null) return;
    const timer = setTimeout(() => {
      activeRequest.current?.abort();
      const controller = new AbortController();
      activeRequest.current = controller;
      setBusy(true);
      setError(null);
      void wizardApi
        .evaluateJunction(
          {
            roundId,
            junctionClass: 'Bass',
<<<<<<< HEAD
            frontShiftTicks,
            subInvert,
            subLevelDb,
            rotationDegrees,
            cursorHz
=======
            frontShiftTicks: configuration.frontShiftTicks,
            subInvert: configuration.subInvert,
            subLevelDb: configuration.subLevelDb,
            rotationDegrees: configuration.rotationDegrees,
            cursorHz: configuration.cursorHz,
            pointId,
            candidateId
>>>>>>> main
          },
          controller.signal
        )
        .then((result) => {
          if (!controller.signal.aborted) setEvaluation(result);
        })
        .catch((cause: unknown) => {
          if (!controller.signal.aborted) {
            setError(cause instanceof Error ? cause.message : 'A avaliação da junção falhou.');
          }
        })
        .finally(() => {
          if (!controller.signal.aborted) setBusy(false);
        });
    }, LIVE_SUM_DEBOUNCE_MS);

    return () => clearTimeout(timer);
<<<<<<< HEAD
  }, [roundId, frontShiftTicks, subInvert, subLevelDb, rotationDegrees, cursorHz]);
=======
  }, [roundId, configuration, pointId, candidateId]);
>>>>>>> main

  useEffect(() => () => activeRequest.current?.abort(), []);

  // Pre-normalize real trace curves around fc so real REW measurements integrate seamlessly with the 60-FPS acoustic engine
  const realTraceNormOffset = useMemo(() => {
    if (!scenario.lowTrace || !scenario.highTrace) return { lowOffset: 0, highOffset: 0 };
    const lowAtFc = interpolateCurve(scenario.lowTrace.magnitude, scenario.fc) ?? 0;
    const highAtFc = interpolateCurve(scenario.highTrace.magnitude, scenario.fc) ?? 0;
    const refLevel = (lowAtFc + highAtFc) / 2;
    return { lowOffset: -refLevel, highOffset: -refLevel };
  }, [scenario]);

  const coherenceAt = (f: number, sc: ScenarioDef): number => {
    if (sc.lowTrace?.coherence?.length && sc.highTrace?.coherence?.length) {
      const cL = interpolateCurve(sc.lowTrace.coherence, f);
      const cH = interpolateCurve(sc.highTrace.coherence, f);
      if (cL !== null && cH !== null) {
        // Only trust real coherence if not synthetic constant 1.0 across extremes
        const base = Math.min(cL, cH);
        if (f < sc.validMinHz || f > sc.validMaxHz) return Math.min(base, 0.48);
        return base;
      }
    }
    let coh = 0.98;
    if (f < sc.validMinHz) {
      coh -= Math.min(0.68, Math.pow((sc.validMinHz - f) / sc.validMinHz, 1.3) * 0.85);
    }
    if (f > sc.validMaxHz) {
      coh -= Math.min(0.72, Math.pow((f - sc.validMaxHz) / (F_MAX - sc.validMaxHz), 1.1) * 0.8);
    }
    const notchFreq = sc.fc < 150 ? 192 : 1180;
    const distOct = Math.abs(Math.log2(f / notchFreq));
    if (distOct < 0.14) {
      coh -= (1 - distOct / 0.14) * 0.42;
    }
    return Math.max(0.18, Math.min(0.99, coh));
  };

<<<<<<< HEAD
  const evaluateBin = (
    i: number,
    dMs: number,
    gainDb: number,
    inverted: boolean,
    applyEq: boolean,
    sc: ScenarioDef
  ): BinEval => {
    const f = FREQS[i];
    let plantLow: Complex;
    let plantHigh: Complex;

    if (sc.lowTrace && sc.highTrace) {
      const magLDb = (interpolateCurve(sc.lowTrace.magnitude, f) ?? -30) + realTraceNormOffset.lowOffset;
      const magHDb = (interpolateCurve(sc.highTrace.magnitude, f) ?? -30) + realTraceNormOffset.highOffset;
      const degL = interpolateCurve(sc.lowTrace.phaseWrapped ?? sc.lowTrace.phase, f) ?? 0;
      const degH = interpolateCurve(sc.highTrace.phaseWrapped ?? sc.highTrace.phase, f) ?? 0;
      plantLow = cPolar(Math.pow(10, magLDb / 20), (degL * Math.PI) / 180);
      plantHigh = cPolar(Math.pow(10, magHDb / 20), (degH * Math.PI) / 180);
    } else {
      const modalLow = 1 + 0.08 * Math.sin(Math.log2(f / 30) * Math.PI * 1.4);
      const modalHigh = 1 + 0.07 * Math.cos(Math.log2(f / 120) * Math.PI * 1.6);
      plantLow = cPolar(modalLow, -2 * Math.PI * f * (sc.physicalFlightDiffMs / 1000));
      plantHigh = [modalHigh, 0];
    }

    const coh = coherenceAt(f, sc);
    if (!applyEq) {
      return { f, low: plantLow, high: plantHigh, sum: cAdd(plantLow, plantHigh), coh };
    }

    const lp = sc.lowTrace ? ([1, 0] as Complex) : lr24LowPass(f, sc.fc);
    const hp = sc.highTrace ? ([1, 0] as Complex) : lr24HighPass(f, sc.fc);
    const dspDelay = cPolar(1.0, -2 * Math.PI * f * (dMs / 1000));
    const rotRad = rotationDegrees ? (rotationDegrees * Math.PI) / 180 : 0;
    const rotPhasor = cPolar(1.0, rotRad);
    const linGain = Math.pow(10, gainDb / 20) * (inverted ? -1 : 1);

    const lowFiltered = cMul(cMul(plantLow, lp), rotPhasor);
    const highFiltered = cMul(cMul(plantHigh, hp), [dspDelay[0] * linGain, dspDelay[1] * linGain]);
    return { f, low: lowFiltered, high: highFiltered, sum: cAdd(lowFiltered, highFiltered), coh };
  };

  const computed = useMemo(() => {
    const bins = FREQS.map((_, i) => evaluateBin(i, delayMs, subLevelDb, subInvert, true, scenario));
    const rawBins = eqOnMag
      ? bins
      : FREQS.map((_, i) => evaluateBin(i, delayMs, subLevelDb, subInvert, false, scenario));

    const calcWidth = (arr: readonly BinEval[]) => {
      let best = 0;
      let start: number | null = null;
      for (const b of arr) {
        const magLow = 20 * Math.log10(cAbs(b.low) + 1e-12);
        const magHigh = 20 * Math.log10(cAbs(b.high) + 1e-12);
        if (b.coh >= 0.65 && magLow >= -24 && magHigh >= -24 && Math.abs(angleDiffDeg(b.low, b.high)) <= 30.0) {
          if (start === null) start = b.f;
          best = Math.max(best, Math.log2(b.f / start));
        } else {
          start = null;
        }
      }
      return best;
    };

    const larguraOct = evaluation?.width30Oct ?? calcWidth(bins);
    const binsMinus = FREQS.map((_, i) =>
      evaluateBin(i, Math.max(0, delayMs - 0.1), subLevelDb, subInvert, true, scenario)
    );
    const binsPlus = FREQS.map((_, i) =>
      evaluateBin(i, Math.min(grid.maxDelayMs, delayMs + 0.1), subLevelDb, subInvert, true, scenario)
    );
    const marginOct = evaluation?.marginOct ?? Math.min(calcWidth(binsMinus), calcWidth(binsPlus));

    let sumLossAcc = 0;
    let validInBand = 0;
    let matchAcc = 0;
    let worstDipDb = 0;
    let firstValidHz: number | null = null;
    let lastValidHz: number | null = null;

    for (const b of bins) {
      if (b.coh >= 0.65) {
        if (firstValidHz === null) firstValidHz = b.f;
        lastValidHz = b.f;
      }
      if (b.f < bandLowHz || b.f > bandHighHz || b.coh < 0.65) continue;
      const magA = cAbs(b.low);
      const magB = cAbs(b.high);
      const magSum = cAbs(b.sum);
      matchAcc += (1 + Math.cos((angleDiffDeg(b.low, b.high) * Math.PI) / 180)) / 2;
      if (magA + magB > 1e-9) {
        const loss = 20 * Math.log10((magA + magB) / Math.max(magSum, 1e-12));
        sumLossAcc += Math.max(0, loss);
        validInBand += 1;
      }
      const sumDb = 20 * Math.log10(magSum + 1e-12);
      const diff = sumDb - evaluateTargetDb(targetCurve, b.f);
      if (diff < worstDipDb) worstDipDb = diff;
    }

    const avgLossDb = evaluation?.lossDb ?? (validInBand > 0 ? sumLossAcc / validInBand : 0);
    const phaseMatchPct = validInBand > 0 ? Math.round((matchAcc / validInBand) * 100) : 0;
    const dipDb = evaluation?.dipDb ?? worstDipDb;

    const periodMs = 1000.0 / scenario.fc;
    const deltaFromLeader = delayMs - scenario.leaderDelayMs;
    const cycles = Math.round(deltaFromLeader / periodMs);
    const isCycleSkip = cycles !== 0 && Math.abs(deltaFromLeader - cycles * periodMs) <= 0.25 * periodMs;

    return {
      bins,
      displayBins: rawBins,
      larguraOct,
      marginOct,
      avgLossDb,
      phaseMatchPct,
      dipDb,
      isCycleSkip,
      cycles,
      periodMs,
      validRange: [firstValidHz ?? scenario.validMinHz, lastValidHz ?? scenario.validMaxHz] as [number, number]
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [delayMs, subLevelDb, subInvert, eqOnMag, bandLowHz, bandHighHz, scenario, evaluation, rotationDegrees, targetCurve]);

  // HUD readout at hoverFreqHz
  const hud = useMemo(() => {
    let bestIdx = 0;
    let bestDiff = Infinity;
    for (let i = 0; i < FREQS.length; i += 1) {
      const d = Math.abs(Math.log(FREQS[i] / hoverFreqHz));
      if (d < bestDiff) {
        bestDiff = d;
        bestIdx = i;
      }
    }
    const b = computed.displayBins[bestIdx];
    const sumDb = 20 * Math.log10(cAbs(b.sum) + 1e-12);
    const dPhase = Math.abs(angleDiffDeg(b.low, b.high));
    return {
      freqText: fmtFreq(b.f),
      sumText: `${sumDb >= 0 ? '+' : ''}${fmtPt(sumDb, 1)} dB`,
      phaseText: `${fmtPt(dPhase, 1)}°`,
      cohPct: Math.round(b.coh * 100),
      cohValid: b.coh >= 0.65
    };
  }, [computed.displayBins, hoverFreqHz]);

  // SVG paths for Impulse, Quality Bar, Phase, and Magnitude
  const impulseSvg = useMemo(() => {
    const tMin = -5.0;
    const tMax = 25.0;
    const tToX = (t: number) => PLOT_LEFT + ((t - tMin) / (tMax - tMin)) * PLOT_WIDTH;
    const midY = 68;
    const tLow = scenario.physicalFlightDiffMs;
    const tHigh = delayMs;

    const pulseWave = (t: number, tPeak: number, freq: number, amp: number, inv: boolean) => {
      const dt = t - tPeak;
      if (dt < -1.2) return 0;
      const env =
        dt < 0
          ? Math.exp(-Math.pow(dt / 0.35, 2))
          : Math.exp(-dt * (freq / 160)) * (1 - Math.exp(-dt * 4.5));
      return (inv ? -1 : 1) * amp * env * Math.cos(2 * Math.PI * (freq / 1000) * dt);
    };

    let pathLow = '';
    let pathHigh = '';
    const steps = 360;
    for (let i = 0; i <= steps; i += 1) {
      const t = tMin + (i / steps) * (tMax - tMin);
      const x = tToX(t);
      const impulseFreq = Math.min(400, scenario.fc);
      const yL = midY - pulseWave(t, tLow, impulseFreq * 1.15, 44, false);
      const yH = midY - pulseWave(t, tHigh, impulseFreq * 1.55, 44, subInvert);
      pathLow += i === 0 ? `M${x.toFixed(1)},${yL.toFixed(1)}` : ` L${x.toFixed(1)},${yL.toFixed(1)}`;
      pathHigh += i === 0 ? `M${x.toFixed(1)},${yH.toFixed(1)}` : ` L${x.toFixed(1)},${yH.toFixed(1)}`;
    }

    const xLow = tToX(tLow);
    const xHigh = tToX(tHigh);
    const deltaMs = Math.abs(tHigh - tLow);
    const deltaCm = deltaMs * SPEED_OF_SOUND_CM_PER_MS;
    const rulerMidX = Math.max(PLOT_LEFT + 75, Math.min(PLOT_RIGHT - 75, (xLow + xHigh) / 2));
    const ticks = [-5, 0, 5, 10, 15, 20, 25].map((t) => ({ t, x: tToX(t) }));

    return { pathLow, pathHigh, xLow, xHigh, tLow, tHigh, deltaMs, deltaCm, rulerMidX, midY, ticks };
  }, [scenario, delayMs, subInvert]);

  const phaseAndMagSvg = useMemo(() => {
    const Hp = 185;
    const Hm = 235;
    const degToY = (deg: number) => 86 - (deg / 180) * 72;
    const dbToY = (db: number) => {
      const clamped = Math.max(-24, Math.min(12, db));
      return 12 + ((12 - clamped) / 36) * 198;
    };

    let pathPhaseLow = '';
    let pathPhaseHigh = '';
    let prevDegL: number | null = null;
    let prevDegH: number | null = null;
    let pathMagLow = '';
    let pathMagHigh = '';
    let pathMagSum = '';
    let pathTarget = '';
    const greenRects: Array<{ x: number; w: number }> = [];

    const arr = computed.displayBins;
    for (let i = 0; i < arr.length; i += 1) {
      const b = arr[i];
      const x = freqToX(b.f);
      const degL = cArgDeg(b.low);
      const degH = cArgDeg(b.high);
      const yPL = degToY(degL);
      const yPH = degToY(degH);

      const breakL = prevDegL !== null && Math.abs(degL - prevDegL) > 180;
      const breakH = prevDegH !== null && Math.abs(degH - prevDegH) > 180;
      pathPhaseLow += i === 0 || breakL ? `M${x.toFixed(1)},${yPL.toFixed(1)}` : ` L${x.toFixed(1)},${yPL.toFixed(1)}`;
      pathPhaseHigh += i === 0 || breakH ? `M${x.toFixed(1)},${yPH.toFixed(1)}` : ` L${x.toFixed(1)},${yPH.toFixed(1)}`;
      prevDegL = degL;
      prevDegH = degH;

      if (b.f >= bandLowHz && b.f <= bandHighHz && Math.abs(angleDiffDeg(b.low, b.high)) <= 30.0) {
        const nextX = i < arr.length - 1 ? freqToX(arr[i + 1].f) : x + 2;
        greenRects.push({ x, w: Math.max(1.5, nextX - x) });
      }

      const magL = 20 * Math.log10(cAbs(b.low) + 1e-12);
      const magH = 20 * Math.log10(cAbs(b.high) + 1e-12);
      const magS = 20 * Math.log10(cAbs(b.sum) + 1e-12);
      const tgt = evaluateTargetDb(targetCurve, b.f);

      pathMagLow += `${i === 0 ? 'M' : 'L'}${x.toFixed(1)},${dbToY(magL).toFixed(1)} `;
      pathMagHigh += `${i === 0 ? 'M' : 'L'}${x.toFixed(1)},${dbToY(magH).toFixed(1)} `;
      pathMagSum += `${i === 0 ? 'M' : 'L'}${x.toFixed(1)},${dbToY(magS).toFixed(1)} `;
      pathTarget += `${i === 0 ? 'M' : 'L'}${x.toFixed(1)},${dbToY(tgt).toFixed(1)} `;
    }

    return {
      Hp,
      Hm,
      degToY,
      dbToY,
      pathPhaseLow,
      pathPhaseHigh,
      pathMagLow,
      pathMagHigh,
      pathMagSum,
      pathTarget,
      greenRects,
      x1: freqToX(bandLowHz),
      x2: freqToX(bandHighHz),
      xHover: freqToX(hoverFreqHz)
    };
  }, [computed.displayBins, bandLowHz, bandHighHz, hoverFreqHz, targetCurve]);

  function stepDelayTicks(nextTicks: number) {
    const clamped = clampTicks(nextTicks, grid);
    setFrontShiftTicks(clamped);
    setDelayText(formatDelayMs(clamped, grid));
    setDelayError(null);
  }

  function nudgeDelayMs(deltaMs: number) {
    stepDelayTicks(ticksNearest(delayMs + deltaMs, grid));
  }

  function commitDelayText(text: string) {
=======
  /** The refusal of a position that would take a side past the device's ceiling, or null when it fits. */
  function ceilingRefusal(ticks: number): string | null {
    if (ticks <= ceiling) {
      return null;
    }
    // The base already dials most of the device's delay: only the difference is left for the additional shift, and a
    // position above it would take a side past the ceiling the engine refuses.
    return `O deslocamento passa do que resta do teto do aparelho: ${formatDelayMs(ceiling, grid)} ms ` +
      `de ${formatDelayMs(maxDelayTicks(grid), grid)} ms, porque a base já diala o resto.`;
  }

  function commitDelay(text: string) {
>>>>>>> main
    setDelayText(text);
    const parsed = parseDelayInput(text, grid);
    if ('reason' in parsed) {
      setDelayError(parsed.reason);
      return;
    }
    const refusal = ceilingRefusal(parsed.ticks);
    if (refusal !== null) {
      setDelayError(refusal);
      return;
    }
    setDelayError(null);
    setFrontShiftTicks(parsed.ticks);
  }

<<<<<<< HEAD
  function handleGraphPointerDown(svg: SVGSVGElement | null, clientX: number, pointerId: number) {
    if (!svg) return;
    const rect = svg.getBoundingClientRect();
    if (rect.width <= 0) return;
    const svgX = ((clientX - rect.left) / rect.width) * 900;
    if (Math.abs(svgX - phaseAndMagSvg.x1) <= 18) {
      setDraggingHandle('low');
      svg.setPointerCapture?.(pointerId);
    } else if (Math.abs(svgX - phaseAndMagSvg.x2) <= 18) {
      setDraggingHandle('high');
      svg.setPointerCapture?.(pointerId);
    }
  }

  function handleGraphPointerMove(svg: SVGSVGElement | null, clientX: number) {
    if (!svg) return;
    const rect = svg.getBoundingClientRect();
    if (rect.width <= 0) return;
    const svgX = ((clientX - rect.left) / rect.width) * 900;
    const f = xToFreq(svgX);
    if (draggingHandle === 'low') {
      setBandLowHz(Math.max(F_MIN, Math.min(f, bandHighHz * 0.85)));
    } else if (draggingHandle === 'high') {
      setBandHighHz(Math.min(F_MAX, Math.max(f, bandLowHz * 1.18)));
    } else {
      setHoverFreqHz(f);
    }
  }

  // Ranked Auto Phase search in [bandLowHz, bandHighHz] (like Pro pi Auto Phase Results video_05 / video_06)
  function runAutoAlignInWindow() {
    if (roundId !== null) {
      activeRequest.current?.abort();
      const controller = new AbortController();
      activeRequest.current = controller;
      setError(null);
      void wizardApi
        .alignAtCursor({ roundId, cursorHz }, controller.signal)
        .then((result) => {
          if (controller.signal.aborted) return;
          setAlignment(result);
          if (result.isUsable) {
            stepDelayTicks(result.ticks);
          }
        })
        .catch((cause: unknown) => {
          if (!controller.signal.aborted) {
            setError(cause instanceof Error ? cause.message : 'O alinhamento no cursor falhou.');
          }
        });
    }

    const periodMs = 1000.0 / scenario.fc;
    const scored: Array<{ delayMs: number; inverted: boolean; matchPct: number; score: number }> = [];

    for (const inv of [false, true]) {
      for (let d = 0; d <= grid.maxDelayMs; d += 0.05) {
        let matchAcc = 0;
        let count = 0;
        for (let i = 0; i < FREQS.length; i += 1) {
          const f = FREQS[i];
          if (f < bandLowHz || f > bandHighHz) continue;
          const b = evaluateBin(i, d, subLevelDb, inv, true, scenario);
          if (b.coh < 0.65) continue;
          const diffRad = (angleDiffDeg(b.low, b.high) * Math.PI) / 180;
          matchAcc += (1 + Math.cos(diffRad)) / 2;
          count += 1;
        }
        const matchPct = count > 0 ? (matchAcc / count) * 100 : 0;
        const score = matchPct - d * 0.12;
        scored.push({ delayMs: Number(d.toFixed(2)), inverted: inv, matchPct, score });
      }
    }

    scored.sort((a, b) => b.score - a.score);
    const distinct: AutoPhaseCandidate[] = [];
    for (const cand of scored) {
      if (
        distinct.some(
          (existing) => existing.inverted === cand.inverted && Math.abs(existing.delayMs - cand.delayMs) < 0.6
        )
      ) {
        continue;
      }
      // Refine in 0,01 ms steps around cand.delayMs
      let bestD = cand.delayMs;
      let bestPct = cand.matchPct;
      for (let d = Math.max(0, cand.delayMs - 0.05); d <= Math.min(grid.maxDelayMs, cand.delayMs + 0.05); d += 0.01) {
        let acc = 0;
        let cnt = 0;
        for (let i = 0; i < FREQS.length; i += 1) {
          const f = FREQS[i];
          if (f < bandLowHz || f > bandHighHz) continue;
          const b = evaluateBin(i, d, subLevelDb, cand.inverted, true, scenario);
          if (b.coh < 0.65) continue;
          acc += (1 + Math.cos((angleDiffDeg(b.low, b.high) * Math.PI) / 180)) / 2;
          cnt += 1;
        }
        const pct = cnt > 0 ? (acc / cnt) * 100 : 0;
        if (pct > bestPct) {
          bestPct = pct;
          bestD = Number(d.toFixed(2));
        }
      }
      const deltaLeader = bestD - scenario.leaderDelayMs;
      const cyc = Math.round(deltaLeader / periodMs);
      const isSkip = cyc !== 0 && Math.abs(deltaLeader - cyc * periodMs) <= 0.25 * periodMs;
      distinct.push({
        rank: distinct.length + 1,
        matchPct: Math.round(bestPct),
        delayMs: bestD,
        inverted: cand.inverted,
        isCycleSkip: isSkip
=======
  function stepDelay(ticks: number) {
    const requested = Math.round(ticks);
    const refusal = ceilingRefusal(requested);
    if (refusal !== null) {
      // The control does not move and the reason is shown: the position is not one the device can take.
      setDelayError(refusal);
      return;
    }
    const clamped = clampTicks(requested, grid);
    setFrontShiftTicks(clamped);
    setDelayText(formatDelayMs(clamped, grid));
    setDelayError(null);
  }

  function alignAtCursor() {
    if (roundId === null) return;
    active.current?.abort();
    const controller = new AbortController();
    active.current = controller;
    setError(null);
    void wizardApi
      .alignAtCursor({ roundId, cursorHz, midbassChannelId: alignedSide, pointId }, controller.signal)
      .then((result) => {
        if (controller.signal.aborted) return;
        setAlignment(result);
        if (!result.isUsable) {
          return;
        }

        // The correlation reads the block's WHOLE delay RELATIVE TO THE SUBWOOFER, and the control holds the additional
        // shift on top of the base. Both the side's own delay and the subwoofer's are taken out, in ONE conversion: a
        // reading of 2,00 ms for a side that dials 3,00 ms against a sub at 1,00 ms is zero additional ticks. Applying
        // the conversion twice would halve the delay the user asked for.
        const additional = additionalTicksFromTotal(result.ticks, alignedBaseMs - subBaseMs, grid);

        // The reading is validated BEFORE it moves the control. Clamping it to the device's raw ceiling let a position
        // past what the base leaves be dialled and then saved, taking a side above the ceiling the engine refuses; and a
        // negative reading (the front would have to be advanced) is not a position this control can hold at all.
        if (additional < 0) {
          setDelayError(
            `O alinhamento no cursor pede ${formatDelayMs(additional, grid)} ms: o bloco frontal teria de ser ` +
            'adiantado, e este controle só acrescenta delay. Ajuste a base ou o cursor.');
          return;
        }

        const refusal = ceilingRefusal(additional);
        if (refusal !== null) {
          setDelayError(refusal);
          return;
        }

        setFrontShiftTicks(additional);
        setDelayText(formatDelayMs(additional, grid));
        setDelayError(null);
      })
      .catch((cause: unknown) => {
        if (controller.signal.aborted) return;
        setError(cause instanceof Error ? cause.message : 'O alinhamento no cursor falhou.');
>>>>>>> main
      });
      if (distinct.length >= 3) break;
    }

    setAutoPhaseResults(distinct);
    const safest = distinct.find((c) => !c.isCycleSkip) ?? distinct[0];
    if (safest) {
      setSubInvert(safest.inverted);
      stepDelayTicks(ticksNearest(safest.delayMs, grid));
    }
  }

  function saveVariant() {
    if (baseConfigVersionId === null || channelIds === null) return;
<<<<<<< HEAD
    const channels: ChannelConfig[] = [
      {
        channelId: channelIds.sub,
        delayMs: 0,
        gainDb: evaluation?.subGainDb ?? subLevelDb,
        invert: subInvert,
        highPass: null,
        lowPass: null,
        rotationDegrees,
        allPass: null,
        filtersDeclared: false
      },
      ...[channelIds.left, channelIds.right].map((channelId) => ({
        channelId,
        delayMs,
        gainDb: evaluation?.frontGainDb ?? 0,
        invert: false,
        highPass: null,
        lowPass: null,
        rotationDegrees: null,
        allPass: null,
        filtersDeclared: false
      }))
    ];
=======

    // The variant is the base version's chain with ONLY the tool's own controls changed — never a chain rebuilt from
    // nothing. Rebuilding it dropped the subwoofer's low-pass, the declared PEQ bank and the filters' declaration, so a
    // variant saved after a polarity flip described a car with no crossover at all (Req. 22.7).
    const channels = variantChannels({
      base: baseChannels,
      channelIds,
      grid,
      additionalTicks: frontShiftTicks,
      subInvert,
      rotationDegrees,
      subGainDb: evaluation?.subGainDb ?? null,
      frontGainDb: evaluation?.frontGainDb ?? null,
      levelEdited
    });

    // A base the project did not hand over is a refusal, not an empty configuration: saving one would record a car with
    // no crossover, no PEQ and 0 ms on both sides.
    if (channels === null) {
      setError('Os canais da versão base não estão disponíveis; atualize o projeto antes de salvar a variante.');
      return;
    }
>>>>>>> main

    const controller = new AbortController();
    setError(null);
    void wizardApi
      .saveVariant({ name: variantName, baseConfigVersionId, channels, origin: 'ajuste fino' }, controller.signal)
      .then((variant) => {
        setSavedVariant(variant);
        onVariantSaved?.(variant);
      })
      .catch((cause: unknown) => {
        setError(cause instanceof Error ? cause.message : 'A variante não pôde ser salva.');
      });
  }

  const marks: DelayMark[] = useMemo(
    () => delayMarks(candidateMarks, evaluation?.cycleSkipMarks ?? []),
    [candidateMarks, evaluation]
  );

  const periodMs = 1000.0 / scenario.fc;
  const skipMarkerMs = Math.min(grid.maxDelayMs, scenario.leaderDelayMs + periodMs);
  const rotationOffered = evaluation?.rotationOffered ?? false;
  const okLargura = computed.larguraOct >= 0.75;
  const okMargem = computed.marginOct >= 0.6;
  const okVale = computed.dipDb >= -3.5;

  return (
    <div className="jft-cockpit">
      {/* CABEÇALHO TÉCNICO */}
      <header className="jft-header">
        <div className="jft-header-brand">
          <div className="jft-header-icon" aria-hidden="true">
            <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
              <path d="M2 12h3l2.5-7 4 14 3.5-10 2 3H22" strokeLinecap="round" strokeLinejoin="round" />
            </svg>
          </div>
          <div>
            <div className="jft-title-row">
              <h3 className="jft-title">
                SonalyzeSmartTune <span style={{ color: '#64748b', fontWeight: 400 }}>·</span>{' '}
                <span className="jft-title-accent">Ajuste Fino de Junção</span>
              </h3>
              <span className="jft-badge-proto">Cockpit Acústico · 60 FPS</span>
              {busy && <span className="jft-badge-proto">Recalculando…</span>}
            </div>
            <p className="jft-subtitle jft-mono">
              Perfil: <strong>{deviceName}</strong> · Grade{' '}
              <span className="jft-sky">{fmtPt(grid.delayStepMs, 2)} ms</span> · Teto{' '}
              <span className="jft-sky">{fmtPt(grid.maxDelayMs, 2)} ms</span> · c ={' '}
              <span className="jft-sky">343 m/s</span> (34,3 cm/ms)
            </p>
          </div>
        </div>

        <div className="jft-header-actions">
          <div className="jft-scenario-group" role="tablist" aria-label="Pares de junção disponíveis">
            {scenarios.map((sc) => (
              <button
                key={sc.id}
                type="button"
                role="tab"
                aria-selected={sc.id === scenario.id}
                className={`jft-scenario-btn ${sc.id === scenario.id ? 'is-active' : ''}`}
                onClick={() => selectScenario(sc)}
              >
                {sc.label} <span className="jft-mono" style={{ opacity: 0.8 }}>{sc.fcLabel}</span>
              </button>
            ))}
          </div>

          <button
            type="button"
            className="jft-leader-btn"
            onClick={() => selectScenario(scenario)}
            title="Restaurar parâmetros do candidato líder recomendado"
          >
            ↺ Candidato Líder
          </button>
        </div>
      </header>

      {/* CONTEÚDO PRINCIPAL: 2 COLUNAS (8 / 4) */}
      <div className="jft-grid">
        {/* COLUNA ESQUERDA: GRÁFICOS ACÚSTICOS SINCRONIZADOS */}
        <section className="jft-col-left">
          {/* HUD DE TELEMETRIA + SWITCH EQ ON MAG */}
          <div className="jft-hud-bar">
            <div className="jft-hud-items jft-mono">
              <span className="jft-hud-item">
                <span className="jft-dot jft-dot-slate" />
                <span style={{ color: '#94a3b8' }}>Cursor:</span>
                <strong style={{ color: '#ffffff' }}>{hud.freqText}</strong>
              </span>
              <span className="jft-hud-item">
                <span className="jft-dot jft-dot-emerald" />
                <span style={{ color: '#94a3b8' }}>Soma:</span>
                <strong style={{ color: '#6ee7b7' }}>{hud.sumText}</strong>
              </span>
              <span className="jft-hud-item">
                <span className="jft-dot jft-dot-sky" />
                <span style={{ color: '#94a3b8' }}>|Δφ|:</span>
                <strong style={{ color: '#7dd3fc' }}>{hud.phaseText}</strong>
              </span>
              <span className="jft-hud-item">
                <span className={`jft-dot ${hud.cohValid ? 'jft-dot-emerald' : 'jft-dot-rose'}`} />
                <span style={{ color: '#94a3b8' }}>Coerência:</span>
                <strong style={{ color: hud.cohValid ? '#6ee7b7' : '#fda4af' }}>{hud.cohPct} %</strong>
              </span>
            </div>

            <label className="jft-eq-switch">
              <input type="checkbox" checked={eqOnMag} onChange={(e) => setEqOnMag(e.target.checked)} />
              <span className="jft-eq-track" />
              <span>
                Pré-visualizar filtros/ganhos <strong className="jft-mono" style={{ color: '#34d399' }}>(EQ on MAG)</strong>
              </span>
            </label>
          </div>

          {/* 1. RESPOSTA AO IMPULSO FILTRADA COM RÉGUA DUPLA ms + cm */}
          <div className="jft-panel">
            <div className="jft-chart-head">
              <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                <span className="jft-chart-title">1. Resposta ao Impulso Filtrada (IR_Filtrada)</span>
                <span className="jft-mono" style={{ fontSize: 11, color: '#64748b' }}>Janela da junção</span>
              </div>
              <div className="jft-chart-legend jft-mono">
                <span style={{ color: '#67e8f9' }}>
                  ── {scenario.lowName} ({fmtPt(impulseSvg.tLow, 2)} ms)
                </span>
                <span style={{ color: '#fcd34d' }}>
                  ── {scenario.highName} ({fmtPt(impulseSvg.tHigh, 2)} ms)
                </span>
                <span className="jft-ruler-pill">
                  Δ {fmtPt(impulseSvg.deltaMs, 2)} ms · {fmtPt(impulseSvg.deltaCm, 1)} cm
                </span>
              </div>
            </div>

            <svg viewBox="0 0 900 135" className="jft-svg-block" style={{ height: 135 }}>
              <rect x={PLOT_LEFT} y={12} width={PLOT_WIDTH} height={102} fill="#080d17" rx={4} />
              {impulseSvg.ticks.map((tk) => (
                <g key={tk.t}>
                  <line
                    x1={tk.x}
                    y1={12}
                    x2={tk.x}
                    y2={114}
                    stroke={tk.t === 0 ? '#475569' : '#1e293b'}
                    strokeWidth={tk.t === 0 ? 1.2 : 1}
                  />
                  <text x={tk.x} y={128} fill="#64748b" fontSize={10} textAnchor="middle">
                    {tk.t} ms
                  </text>
                </g>
              ))}
              <line x1={PLOT_LEFT} y1={impulseSvg.midY} x2={PLOT_RIGHT} y2={impulseSvg.midY} stroke="#1e293b" strokeWidth={1} />
              <path d={impulseSvg.pathLow} fill="none" stroke="#22d3ee" strokeWidth={2} opacity={0.9} />
              <path d={impulseSvg.pathHigh} fill="none" stroke="#fbbf24" strokeWidth={2} opacity={0.95} />

              <line x1={impulseSvg.xLow} y1={16} x2={impulseSvg.xLow} y2={112} stroke="#22d3ee" strokeWidth={1} strokeDasharray="3 3" />
              <line x1={impulseSvg.xHigh} y1={16} x2={impulseSvg.xHigh} y2={112} stroke="#fbbf24" strokeWidth={1} strokeDasharray="3 3" />
              <line x1={impulseSvg.xLow} y1={26} x2={impulseSvg.xHigh} y2={26} stroke="#facc15" strokeWidth={2} />
              <circle cx={impulseSvg.xLow} cy={26} r={3} fill="#22d3ee" />
              <circle cx={impulseSvg.xHigh} cy={26} r={3} fill="#fbbf24" />

              <g transform={`translate(${impulseSvg.rulerMidX}, 18)`}>
                <rect x={-74} y={-11} width={148} height={16} rx={4} fill="#1c1917" stroke="#eab308" strokeWidth={1} />
                <text x={0} y={0} fill="#fde047" fontSize={10} fontWeight={600} textAnchor="middle">
                  Δ {fmtPt(impulseSvg.deltaMs, 2)} ms · {fmtPt(impulseSvg.deltaCm, 1)} cm
                </text>
              </g>
            </svg>
          </div>

          {/* BARRA HORIZONTAL DE QUALIDADE ESPECTRAL (IR FILTER / COERÊNCIA) */}
          <div className="jft-panel" role="region" aria-label="Qualidade Espectral (IR Filter)">
            <div className="jft-chart-head">
              <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                <span className="jft-ir-pill">● Qualidade Espectral (IR Filter)</span>
                <span className="jft-mono" style={{ fontSize: 12, color: '#e2e8f0', fontWeight: 500 }}>
                  Faixa válida: {fmtFreq(computed.validRange[0])} ↔ {fmtFreq(computed.validRange[1])}
                </span>
              </div>
              <div className="jft-chart-legend" style={{ color: '#94a3b8' }}>
                <span>
                  <span style={{ color: '#10b981' }}>■</span> Coerente / Válida
                </span>
                <span>
                  <span style={{ color: '#f43f5e' }}>■</span> SNR baixo / Reflexão / Null (ignorada)
                </span>
              </div>
            </div>

            <div className="jft-quality-wrap">
              <svg
                ref={qBarRef}
                viewBox="0 0 900 28"
                className="jft-svg-block"
                style={{ height: 28, cursor: 'crosshair' }}
                onPointerMove={(e) => {
                  const el = qBarRef.current;
                  if (!el) return;
                  const rect = el.getBoundingClientRect();
                  const relX = e.clientX - rect.left;
                  const svgX = (relX / Math.max(1, rect.width)) * 900;
                  const f = xToFreq(svgX);
                  const coh = coherenceAt(f, scenario);
                  setHoverFreqHz(f);
                  setQualityTip({
                    leftPx: Math.max(8, Math.min(relX - 90, rect.width - 240)),
                    freqHz: f,
                    coh,
                    valid: coh >= 0.65
                  });
                }}
                onPointerLeave={() => setQualityTip(null)}
              >
                <rect x={PLOT_LEFT} y={4} width={PLOT_WIDTH} height={20} rx={4} fill="#0f172a" stroke="#334155" strokeWidth={1} />
                {computed.bins.slice(0, -1).map((b, idx) => {
                  const x = freqToX(b.f);
                  const nextX = freqToX(computed.bins[idx + 1].f);
                  const w = Math.max(1.5, nextX - x + 0.5);
                  const valid = b.coh >= 0.65;
                  return (
                    <rect
                      key={idx}
                      x={x}
                      y={4}
                      width={w}
                      height={20}
                      fill={valid ? '#10b981' : '#f43f5e'}
                      opacity={valid ? 0.45 + b.coh * 0.45 : 0.78}
                    />
                  );
                })}
                <rect
                  x={phaseAndMagSvg.x1}
                  y={2}
                  width={Math.max(2, phaseAndMagSvg.x2 - phaseAndMagSvg.x1)}
                  height={24}
                  fill="none"
                  stroke="#f59e0b"
                  strokeWidth={2}
                  rx={2}
                />
                {/* Frequency pill on hover (like 814 Hz in Pro pi video_01 / video_07) */}
                {qualityTip && (
                  <g transform={`translate(${Math.max(PLOT_LEFT + 28, Math.min(PLOT_RIGHT - 28, freqToX(qualityTip.freqHz)))}, 14)`}>
                    <rect x={-26} y={-8} width={52} height={16} rx={3} fill="#f59e0b" />
                    <text x={0} y={3} fill="#090d16" fontSize={9.5} fontWeight={700} textAnchor="middle">
                      {fmtFreq(qualityTip.freqHz)}
                    </text>
                  </g>
                )}
              </svg>
              {qualityTip && (
                <div className="jft-quality-tooltip jft-mono" style={{ left: qualityTip.leftPx }}>
                  <span style={{ color: qualityTip.valid ? '#34d399' : '#fb7185', fontWeight: 600 }}>
                    ● {qualityTip.valid ? 'Válida' : 'Ignorada pelo motor'}
                  </span>{' '}
                  · {fmtFreq(qualityTip.freqHz)} · Coerência {Math.round(qualityTip.coh * 100)}%
                </div>
              )}
            </div>
          </div>

          {/* 2. FASE (°) + 3. MAGNITUDE E SOMA COERENTE (dB) COM ALÇAS ARRASTÁVEIS DIRETO NO GRÁFICO */}
          <div className="jft-panel">
            <div className="jft-chart-head">
              <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                <span className="jft-chart-title">2. Fase na Junção (°)</span>
                <span className="jft-ir-pill jft-mono">Janela |Δφ| ≤ 30° ativa</span>
              </div>
              <span style={{ fontSize: 11, color: '#fcd34d', fontWeight: 500 }}>
                ⇄ Arraste as alças laranja para delimitar a banda da junção
              </span>
            </div>

            <svg
              ref={phaseSvgRef}
              viewBox="0 0 900 185"
              className="jft-svg-block"
              style={{ height: 185 }}
              onPointerDown={(e) => handleGraphPointerDown(phaseSvgRef.current, e.clientX, e.pointerId)}
              onPointerMove={(e) => handleGraphPointerMove(phaseSvgRef.current, e.clientX)}
              onPointerUp={() => setDraggingHandle(null)}
              onPointerCancel={() => setDraggingHandle(null)}
            >
              <rect x={PLOT_LEFT} y={10} width={PLOT_WIDTH} height={155} fill="#080d17" rx={4} />
              {LOG_TICKS.map((f) => {
                const x = freqToX(f);
                return (
                  <g key={f}>
                    <line x1={x} y1={8} x2={x} y2={165} stroke="#1e293b" strokeWidth={1} />
                    <text x={x} y={179} fill="#64748b" fontSize={10} textAnchor="middle">
                      {f >= 1000 ? `${f / 1000}k` : f}
                    </text>
                  </g>
                );
              })}
              {[180, 90, 0, -90, -180].map((deg) => {
                const y = phaseAndMagSvg.degToY(deg);
                return (
                  <g key={deg}>
                    <line
                      x1={PLOT_LEFT}
                      y1={y}
                      x2={PLOT_RIGHT}
                      y2={y}
                      stroke={deg === 0 ? '#334155' : '#182234'}
                      strokeWidth={deg === 0 ? 1.2 : 1}
                    />
                    <text x={PLOT_LEFT - 8} y={y + 3} fill="#64748b" fontSize={10} textAnchor="end">
                      {deg}°
                    </text>
                  </g>
                );
              })}
              {phaseAndMagSvg.greenRects.map((r, idx) => (
                <rect key={idx} x={r.x} y={10} width={r.w} height={155} fill="#10b981" opacity={0.14} />
              ))}
              <path d={phaseAndMagSvg.pathPhaseLow} fill="none" stroke="#22d3ee" strokeWidth={1.9} />
              <path d={phaseAndMagSvg.pathPhaseHigh} fill="none" stroke="#fbbf24" strokeWidth={1.9} />

              {/* Janela e alças na Fase + Phase Match % (estilo Pro pi video_05 / video_06) */}
              <rect
                x={phaseAndMagSvg.x1}
                y={10}
                width={Math.max(2, phaseAndMagSvg.x2 - phaseAndMagSvg.x1)}
                height={155}
                fill="#f59e0b"
                opacity={0.08}
              />
              {phaseAndMagSvg.x2 - phaseAndMagSvg.x1 > 34 && (
                <text
                  x={(phaseAndMagSvg.x1 + phaseAndMagSvg.x2) / 2}
                  y={92}
                  fill="#6ee7b7"
                  fontSize={13}
                  fontWeight={700}
                  textAnchor="middle"
                  opacity={0.92}
                >
                  {computed.phaseMatchPct}%
                </text>
              )}
              <line
                x1={phaseAndMagSvg.xHover}
                y1={10}
                x2={phaseAndMagSvg.xHover}
                y2={165}
                stroke="#94a3b8"
                strokeWidth={1}
                strokeDasharray="2 3"
                opacity={0.65}
              />
              <g className="jft-handle-cursor">
                <line x1={phaseAndMagSvg.x1} y1={10} x2={phaseAndMagSvg.x1} y2={165} stroke="#f59e0b" strokeWidth={2} />
                <rect x={phaseAndMagSvg.x1 - 32} y={14} width={64} height={18} rx={4} fill="#f59e0b" />
                <text x={phaseAndMagSvg.x1} y={26} fill="#090d16" fontSize={10} fontWeight={700} textAnchor="middle">
                  {fmtFreq(bandLowHz)}
                </text>
                <rect x={phaseAndMagSvg.x1 - 5} y={72} width={10} height={28} rx={3} fill="#fbbf24" stroke="#090d16" strokeWidth={1.5} />
              </g>
              <g className="jft-handle-cursor">
                <line x1={phaseAndMagSvg.x2} y1={10} x2={phaseAndMagSvg.x2} y2={165} stroke="#f59e0b" strokeWidth={2} />
                <rect x={phaseAndMagSvg.x2 - 32} y={14} width={64} height={18} rx={4} fill="#f59e0b" />
                <text x={phaseAndMagSvg.x2} y={26} fill="#090d16" fontSize={10} fontWeight={700} textAnchor="middle">
                  {fmtFreq(bandHighHz)}
                </text>
                <rect x={phaseAndMagSvg.x2 - 5} y={72} width={10} height={28} rx={3} fill="#fbbf24" stroke="#090d16" strokeWidth={1.5} />
              </g>
            </svg>

            <div className="jft-divider" />

            <div className="jft-chart-head">
              <span className="jft-chart-title">3. Magnitude e Soma Coerente (dB)</span>
              <div className="jft-chart-legend jft-mono">
                <span style={{ color: '#67e8f9' }}>── {scenario.lowName}</span>
                <span style={{ color: '#fcd34d' }}>── {scenario.highName}</span>
                <span style={{ color: eqOnMag ? '#6ee7b7' : '#94a3b8', fontWeight: 600 }}>
                  ━━ {eqOnMag ? 'Soma Prevista' : 'Soma Bruta (v0)'}
                </span>
                <span style={{ color: '#f0abfc' }}>- - Alvo: {targetCurve.name}</span>
              </div>
            </div>

            <svg
              ref={magSvgRef}
              viewBox="0 0 900 235"
              className="jft-svg-block"
              style={{ height: 235 }}
              onPointerDown={(e) => handleGraphPointerDown(magSvgRef.current, e.clientX, e.pointerId)}
              onPointerMove={(e) => handleGraphPointerMove(magSvgRef.current, e.clientX)}
              onPointerUp={() => setDraggingHandle(null)}
              onPointerCancel={() => setDraggingHandle(null)}
            >
              <rect x={PLOT_LEFT} y={10} width={PLOT_WIDTH} height={205} fill="#080d17" rx={4} />
              {LOG_TICKS.map((f) => {
                const x = freqToX(f);
                return (
                  <g key={f}>
                    <line x1={x} y1={8} x2={x} y2={215} stroke="#1e293b" strokeWidth={1} />
                    <text x={x} y={229} fill="#64748b" fontSize={10} textAnchor="middle">
                      {f >= 1000 ? `${f / 1000}k` : f}
                    </text>
                  </g>
                );
              })}
              {[6, 0, -6, -12, -18, -24].map((db) => {
                const y = phaseAndMagSvg.dbToY(db);
                return (
                  <g key={db}>
                    <line
                      x1={PLOT_LEFT}
                      y1={y}
                      x2={PLOT_RIGHT}
                      y2={y}
                      stroke={db === 0 ? '#334155' : '#182234'}
                      strokeWidth={db === 0 ? 1.2 : 1}
                    />
                    <text x={PLOT_LEFT - 8} y={y + 3} fill="#64748b" fontSize={10} textAnchor="end">
                      {db === 0 ? '0 dB' : db > 0 ? `+${db}` : db}
                    </text>
                  </g>
                );
              })}
              <path d={phaseAndMagSvg.pathTarget} fill="none" stroke="#e879f9" strokeWidth={1.5} strokeDasharray="5 4" opacity={0.85} />
              <path d={phaseAndMagSvg.pathMagLow} fill="none" stroke="#22d3ee" strokeWidth={1.7} opacity={0.85} />
              <path d={phaseAndMagSvg.pathMagHigh} fill="none" stroke="#fbbf24" strokeWidth={1.7} opacity={0.85} />
              <path d={phaseAndMagSvg.pathMagSum} fill="none" stroke={eqOnMag ? '#34d399' : '#94a3b8'} strokeWidth={2.6} />

              <rect
                x={phaseAndMagSvg.x1}
                y={10}
                width={Math.max(2, phaseAndMagSvg.x2 - phaseAndMagSvg.x1)}
                height={205}
                fill="#f59e0b"
                opacity={0.08}
              />
              <line
                x1={phaseAndMagSvg.xHover}
                y1={10}
                x2={phaseAndMagSvg.xHover}
                y2={215}
                stroke="#94a3b8"
                strokeWidth={1}
                strokeDasharray="2 3"
                opacity={0.65}
              />
              <g className="jft-handle-cursor">
                <line x1={phaseAndMagSvg.x1} y1={10} x2={phaseAndMagSvg.x1} y2={215} stroke="#f59e0b" strokeWidth={2} />
                <rect x={phaseAndMagSvg.x1 - 5} y={96} width={10} height={28} rx={3} fill="#fbbf24" stroke="#090d16" strokeWidth={1.5} />
              </g>
              <g className="jft-handle-cursor">
                <line x1={phaseAndMagSvg.x2} y1={10} x2={phaseAndMagSvg.x2} y2={215} stroke="#f59e0b" strokeWidth={2} />
                <rect x={phaseAndMagSvg.x2 - 5} y={96} width={10} height={28} rx={3} fill="#fbbf24" stroke="#090d16" strokeWidth={1.5} />
              </g>
            </svg>
          </div>
        </section>

        {/* COLUNA DIREITA: CONTROLES DSP & MÉTRICAS AO VIVO */}
        <aside className="jft-col-right">
          {/* CARTÕES DE MÉTRICAS 2x2 */}
          <div className="jft-panel">
            <div className="jft-chart-head" style={{ marginBottom: 10 }}>
              <span className="jft-chart-title">Métricas da Junção (Ao Vivo)</span>
              <span className="jft-ruler-pill jft-mono" style={{ fontSize: 11 }}>
                Banda: {fmtFreq(bandLowHz)} – {fmtFreq(bandHighHz)}
              </span>
            </div>

            <div className="jft-metrics-grid">
              <div className={`jft-metric-card ${okLargura ? 'is-ok' : 'is-warn'}`}>
                <div className="jft-metric-top">
                  <span>Largura_30 (|Δφ| ≤ 30°)</span>
                  <span className={`jft-dot ${okLargura ? 'jft-dot-emerald' : 'jft-dot-rose'}`} />
                </div>
                <div className={`jft-metric-val jft-mono ${okLargura ? 'is-ok' : 'is-warn'}`}>
                  {fmtPt(computed.larguraOct, 2)} oct
                </div>
                <div className="jft-metric-goal jft-mono">Meta: ≥ 0,75 oct contígua</div>
              </div>

              <div className={`jft-metric-card ${okMargem ? 'is-ok' : 'is-warn'}`}>
                <div className="jft-metric-top">
                  <span>Margem (±0,10 ms)</span>
                  <span className={`jft-dot ${okMargem ? 'jft-dot-emerald' : 'jft-dot-rose'}`} />
                </div>
                <div className={`jft-metric-val jft-mono ${okMargem ? 'is-ok' : 'is-warn'}`}>
                  {fmtPt(computed.marginOct, 2)} oct
                </div>
                <div className="jft-metric-goal jft-mono">Estabilidade de posição</div>
              </div>

              <div className="jft-metric-card is-ok">
                <div className="jft-metric-top">
                  <span>Perda de Soma</span>
                  <span className="jft-dot jft-dot-emerald" />
                </div>
                <div className="jft-metric-val jft-mono">{fmtPt(computed.avgLossDb, 2)} dB</div>
                <div className="jft-metric-goal jft-mono">Média na janela das alças</div>
              </div>

              <div className={`jft-metric-card ${okVale ? 'is-ok' : 'is-fail'}`}>
                <div className="jft-metric-top">
                  <span>Vale vs. Curva_Alvo</span>
                  <span className={`jft-dot ${okVale ? 'jft-dot-emerald' : 'jft-dot-rose'}`} />
                </div>
                <div className={`jft-metric-val jft-mono ${okVale ? 'is-ok' : 'is-fail'}`}>
                  {fmtPt(computed.dipDb, 1)} dB
                </div>
                <div className="jft-metric-goal jft-mono">Limite: ≥ -3,5 dB</div>
              </div>
            </div>
          </div>

          {/* CONTROLE DE ATRASO (DELAY) COM DISPLAY DUPLO GRANDE ms + cm */}
          <div className="jft-panel" style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
            <div className="jft-chart-head" style={{ marginBottom: 0 }}>
              <div>
                <div className="jft-chart-title">Atraso da Via Superior (Frente)</div>
                <div style={{ fontSize: 11, color: '#94a3b8', marginTop: 2 }}>{scenario.subtitle}</div>
              </div>
              <span className="jft-badge-proto jft-mono">Passo {fmtPt(grid.delayStepMs, 2)} ms</span>
            </div>

            <div className="jft-dual-display jft-mono">
              <div>
                <div className="jft-dual-label">Tempo no DSP</div>
                <div className="jft-dual-ms">
                  {formatDelayMs(frontShiftTicks, grid)} <span className="jft-dual-unit">ms</span>
                </div>
              </div>
              <div className="jft-dual-sep" />
              <div style={{ textAlign: 'right' }}>
                <div className="jft-dual-label">Distância Física (343 m/s)</div>
                <div className="jft-dual-cm">
                  {formatDistanceCm(delayMs).replace(' cm', '')} <span className="jft-dual-unit">cm</span>
                </div>
              </div>
            </div>

            <div>
              <input
                id="finetune-delay-range"
                type="range"
                className="jft-dsp-slider"
                min={0}
                max={ceiling}
                step={1}
                value={frontShiftTicks}
                onChange={(e) => stepDelayTicks(Number(e.target.value))}
                aria-label="Delay do bloco frontal em passos da grade do DSP"
              />
              <div className="jft-markers-track">
                <button
                  type="button"
                  className="jft-marker-btn"
                  style={{ left: `${(scenario.leaderDelayMs / grid.maxDelayMs) * 100}%` }}
                  onClick={() => {
                    setSubInvert(scenario.leaderInverted);
                    stepDelayTicks(ticksNearest(scenario.leaderDelayMs, grid));
                  }}
                  title={`Saltar para Candidato Líder (${fmtPt(scenario.leaderDelayMs, 2)} ms · ${formatDistanceCm(scenario.leaderDelayMs)})`}
                >
                  <span className="jft-marker-diamond is-leader" />
                  <span className="jft-marker-text is-leader jft-mono">
                    Líder {fmtPt(scenario.leaderDelayMs, 2)} ms
                  </span>
                </button>

                <button
                  type="button"
                  className="jft-marker-btn"
                  style={{ left: `${(skipMarkerMs / grid.maxDelayMs) * 100}%` }}
                  onClick={() => stepDelayTicks(ticksNearest(skipMarkerMs, grid))}
                  title={`Testar ponto de Salto de Ciclo +1T (${fmtPt(skipMarkerMs, 2)} ms · ${formatDistanceCm(skipMarkerMs)})`}
                >
                  <span className="jft-marker-diamond is-cycle" />
                  <span className="jft-marker-text is-cycle jft-mono">
                    +1T ({fmtPt(skipMarkerMs, 2)} ms)
                  </span>
                </button>

                {marks.map((mark) => (
                  <button
                    key={`${mark.kind}-${mark.ticks}`}
                    type="button"
                    className="jft-marker-btn"
                    style={{ left: `${(mark.ticks / ceiling) * 100}%` }}
                    onClick={() => stepDelayTicks(mark.ticks)}
                    title={`${mark.label} · ${formatDelayMs(mark.ticks, grid)} ms (${formatDistanceCm(delayMsOf(mark.ticks, grid))})`}
                  >
                    <span className={`jft-marker-diamond ${mark.kind === 'cycle' ? 'is-cycle' : 'is-leader'}`} />
                  </button>
                ))}
              </div>
            </div>

            <div className="jft-nudge-grid jft-mono">
              <button
                type="button"
                className="jft-nudge-btn"
                disabled={frontShiftTicks <= 0}
                onClick={() => nudgeDelayMs(-0.1)}
              >
                -0,10 ms
              </button>
              <button
                type="button"
                className="jft-nudge-btn is-primary"
                disabled={frontShiftTicks <= 0}
                onClick={() => stepDelayTicks(frontShiftTicks - 1)}
              >
                -0,01 ms
              </button>
              <button
                type="button"
                className="jft-nudge-btn is-primary"
                disabled={frontShiftTicks >= ceiling}
                onClick={() => stepDelayTicks(frontShiftTicks + 1)}
              >
                +0,01 ms
              </button>
              <button
                type="button"
                className="jft-nudge-btn"
                disabled={frontShiftTicks >= ceiling}
                onClick={() => nudgeDelayMs(0.1)}
              >
                +0,10 ms
              </button>
            </div>

            <div className="jft-exact-input-row">
              <label htmlFor="jft-delay-exact">Digitar valor exato na grade (ms):</label>
              <input
                id="jft-delay-exact"
                type="text"
                inputMode="decimal"
                className="jft-exact-input jft-mono"
                value={delayText}
                onChange={(e) => commitDelayText(e.target.value)}
                aria-invalid={delayError !== null}
              />
            </div>
            {delayError && (
              <p style={{ margin: 0, fontSize: 11, color: '#fda4af' }} role="alert">
                {delayError}
              </p>
            )}

            {computed.isCycleSkip && (
              <div className="jft-cycle-alert" role="alert">
                <span style={{ fontSize: 16 }}>⚠️</span>
                <div>
                  <strong style={{ color: '#fda4af' }}>
                    Salto de Ciclo detectado ({computed.cycles > 0 ? '+' : ''}
                    {computed.cycles}T ≈ {fmtPt(computed.cycles * computed.periodMs, 2)} ms)
                  </strong>
                  <p style={{ margin: '3px 0 0', fontSize: 11, lineHeight: 1.4 }}>
                    A fase parece alinhada em regime permanente, mas a via grave chegará 1 ciclo inteiro deslocada em
                    relação ao líder. Exige confirmação explícita na Folha do DSP.
                  </p>
                </div>
              </div>
            )}

            <button type="button" className="jft-align-btn" onClick={runAutoAlignInWindow}>
              ⊕ Alinhar no Cursor (Janela das Alças: {fmtFreq(bandLowHz)} – {fmtFreq(bandHighHz)})
            </button>

            {autoPhaseResults.length > 0 && (
              <div className="jft-autophase-box jft-mono" role="region" aria-label="Ranking Auto Phase">
                <div style={{ display: 'flex', justifyContent: 'space-between', color: '#7dd3fc', fontWeight: 600 }}>
                  <span>Resultados Auto Phase ({fmtFreq(bandLowHz)}–{fmtFreq(bandHighHz)})</span>
                  <span>Clique p/ testar</span>
                </div>
                <table className="jft-autophase-table">
                  <thead>
                    <tr style={{ color: '#94a3b8' }}>
                      <th>#</th>
                      <th>Match</th>
                      <th>Delay</th>
                      <th>Pol</th>
                      <th>Ciclo</th>
                    </tr>
                  </thead>
                  <tbody>
                    {autoPhaseResults.map((cand) => (
                      <tr
                        key={`${cand.rank}-${cand.delayMs}-${cand.inverted}`}
                        className="jft-autophase-row"
                        onClick={() => {
                          setSubInvert(cand.inverted);
                          stepDelayTicks(ticksNearest(cand.delayMs, grid));
                        }}
                      >
                        <td>{cand.rank}</td>
                        <td style={{ color: '#6ee7b7', fontWeight: 600 }}>{cand.matchPct}%</td>
                        <td>
                          {fmtPt(cand.delayMs, 2)} ms ({formatDistanceCm(cand.delayMs)})
                        </td>
                        <td>{cand.inverted ? '180° Inv' : '0° Norm'}</td>
                        <td style={{ color: cand.isCycleSkip ? '#fda4af' : '#6ee7b7' }}>
                          {cand.isCycleSkip ? '⚠️ +1T' : 'OK'}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}

            {alignment !== null && (
              <p style={{ margin: 0, fontSize: 11, color: '#94a3b8' }} role="status">
                {alignment.isUsable
                  ? `Motor C#: ${formatDelayMs(alignment.ticks, grid)} ms (${formatDistanceCm(delayMsOf(alignment.ticks, grid))}, coef. ${alignment.coefficient.toFixed(3).replace('.', ',')}).`
                  : alignment.reason ?? 'O alinhamento não pôde ser dialado.'}
              </p>
            )}
          </div>

<<<<<<< HEAD
          {/* CONTROLE DE GANHO (SÓ DE CORTE ≤ 0 dB), POLARIDADE E VARIANTES */}
          <div className="jft-panel" style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
            <div>
              <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: 4 }}>
                <span className="jft-chart-title">Ganho Relativo (Só de Corte)</span>
                <span className="jft-mono" style={{ fontSize: 13, fontWeight: 700, color: '#fcd34d' }}>
                  {fmtPt(subLevelDb, 1)} dB
                </span>
              </div>
              <input
                type="range"
                className="jft-dsp-slider jft-gain-slider"
                min={grid.gainMinDb}
                max={Math.min(0, grid.gainMaxDb)}
                step={grid.gainStepDb}
                value={subLevelDb}
                onChange={(e) => setSubLevelDb(Math.min(0, Number(e.target.value)))}
                aria-label="Ganho relativo só de corte"
              />
              <div className="jft-mono" style={{ display: 'flex', justifyContent: 'space-between', fontSize: 10, color: '#64748b', marginTop: 3 }}>
                <span>{fmtPt(grid.gainMinDb, 1)} dB</span>
                <span>Trava anti-clipping: ≤ 0,0 dB</span>
                <span>0,0 dB</span>
              </div>
            </div>
=======
          <div className="finetune-field">
            <label htmlFor="finetune-gain">Ganho do sub</label>
            <select
              id="finetune-gain"
              value={subLevelDb}
              onChange={(event) => {
                setLevelEdited(true);
                setSubLevelDb(Number(event.target.value));
              }}
            >
              {gains.map((gain) => (
                <option key={gain} value={gain}>{gain.toFixed(1).replace('.', ',')} dB</option>
              ))}
            </select>
          </div>
>>>>>>> main

            <div className="jft-divider" style={{ margin: 0 }} />

            <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8 }}>
              <div>
                <div className="jft-chart-title">Polaridade da Via</div>
                <div style={{ fontSize: 11, color: '#64748b' }}>Inversão elétrica no canal DSP</div>
              </div>
              <div className="jft-pol-group jft-mono">
                <button
                  type="button"
                  className={`jft-pol-btn ${!subInvert ? 'is-normal' : ''}`}
                  onClick={() => setSubInvert(false)}
                >
                  0° Normal
                </button>
                <button
                  type="button"
                  className={`jft-pol-btn ${subInvert ? 'is-inv' : ''}`}
                  onClick={() => setSubInvert(true)}
                >
                  180° Inv
                </button>
              </div>
            </div>

            {rotationOffered ? (
              <div className="jft-exact-input-row">
                <label htmlFor="jft-rot">Rotação de fase verificada:</label>
                <select
                  id="jft-rot"
                  className="jft-exact-input jft-mono"
                  value={rotationDegrees ?? 0}
                  onChange={(e) => {
                    const v = Number(e.target.value);
                    setRotationDegrees(v === 0 ? null : v);
                  }}
                >
                  {[0, 90, 180, 270].map((deg) => (
                    <option key={deg} value={deg}>
                      {deg}°
                    </option>
                  ))}
                </select>
              </div>
            ) : (
              <div className="jft-unverified-row">
                <span>Rotação de fase contínua / All-Pass</span>
                <span className="jft-mono" style={{ background: '#1e293b', padding: '2px 8px', borderRadius: 4, color: '#94a3b8' }}>
                  Bloqueado (Unverified)
                </span>
              </div>
            )}

            {/* Ações de sessão / variante */}
            {scenario.highTrace && onApplySessionDelay && (
              <Button
                variant="primary"
                onClick={() => {
                  onApplySessionDelay(scenario.highTrace!.id, delayMs);
                  setAppliedSessionMsg(
                    `Delay de ${fmtPt(delayMs, 2)} ms (${formatDistanceCm(delayMs)}) aplicado em "${scenario.highTrace!.name}".`
                  );
                }}
              >
                Aplicar {fmtPt(delayMs, 2)} ms em {scenario.highTrace.name}
              </Button>
            )}
            {appliedSessionMsg && (
              <p style={{ margin: 0, fontSize: 11, color: '#6ee7b7' }} role="status">
                {appliedSessionMsg}
              </p>
            )}

            {baseConfigVersionId !== null && channelIds !== null && (
              <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
                <input
                  type="text"
                  className="jft-exact-input"
                  style={{ flex: 1, textAlign: 'left' }}
                  value={variantName}
                  onChange={(e) => setVariantName(e.target.value)}
                  aria-label="Nome da variante"
                />
                <Button variant="primary" onClick={saveVariant}>
                  Salvar Variante
                </Button>
              </div>
            )}
            {savedVariant && (
              <p style={{ margin: 0, fontSize: 11, color: '#6ee7b7' }} role="status">
                Variante “{savedVariant.name}” salva ({savedVariant.baseConfigVersionId}).
              </p>
            )}
            {error && (
              <p style={{ margin: 0, fontSize: 11, color: '#fda4af' }} role="alert">
                {error}
              </p>
            )}
          </div>
<<<<<<< HEAD
        </aside>
      </div>
=======
        </div>
        {alignment !== null && (
          <p className="finetune-context" role="status">
            {alignment.isUsable
              ? `Correlação: ${formatDelayMs(alignment.ticks, grid)} ms (coeficiente ${alignment.coefficient.toFixed(3).replace('.', ',')}).`
              : alignment.reason ?? 'O alinhamento não pôde ser dialado.'}
          </p>
        )}
        {error !== null && <p className="finetune-error" role="alert">{error}</p>}
      </Card>

      <Card title="Soma prevista e métricas">
        <div className="finetune-metrics">
          <Metric label="Margem" value={evaluation?.marginOct} unit="oct" />
          <Metric label="Largura_30" value={evaluation?.width30Oct} unit="oct" />
          <Metric label="Perda" value={evaluation?.lossDb} unit="dB" />
          <Metric label="Vale" value={evaluation?.dipDb} unit="dB" />
          <Metric label="Nulo robusto" value={evaluation?.robustNullDb} unit="dB" />
          <Metric label="Cruzamento" value={evaluation?.crossingHz} unit="Hz" />
        </div>
        {evaluation !== null && evaluation.predictedSum.length > 0 && (
          <div className="finetune-chart">
            <AcousticChart
              height="240px"
              spec={{
                kind: 'sum',
                series: [{
                  id: 'predicted-sum',
                  name: 'Soma prevista',
                  color: '#00bcd4',
                  data: evaluation.predictedSum as CurvePoint[]
                }],
                yLabel: 'dB',
                xRangeHz: [20, 630]
              }}
            />
          </div>
        )}
      </Card>

      <Card title="IR_Filtrada das duas vias">
        {chart === null
          ? <p role="status">A IR filtrada aparece quando as capturas do ponto estiverem disponíveis.</p>
          : <div className="finetune-chart"><AcousticChart spec={chart} height="240px" /></div>}
      </Card>

      <Card title="Salvar variante">
        <div className="finetune-controls">
          <div className="finetune-field">
            <label htmlFor="finetune-variant-name">Nome da variante</label>
            <input
              id="finetune-variant-name"
              type="text"
              value={variantName}
              onChange={(event) => setVariantName(event.target.value)}
            />
          </div>
          <div className="finetune-field">
            <Button
              variant="primary"
              onClick={saveVariant}
              disabled={baseConfigVersionId === null || channelIds === null || !baseReady}
              title="Grava a configuração atual como variante, preservando a versão de configuração de onde ela parte."
            >
              Salvar variante
            </Button>
            <span className="finetune-context">
              Base: {baseConfigVersionId ?? 'sem versão de configuração'}
            </span>
          </div>
        </div>
        {savedVariant !== null && (
          <p role="status">
            Variante “{savedVariant.name}” salva a partir de {savedVariant.baseConfigVersionId}.
          </p>
        )}
      </Card>
>>>>>>> main
    </div>
  );
}
