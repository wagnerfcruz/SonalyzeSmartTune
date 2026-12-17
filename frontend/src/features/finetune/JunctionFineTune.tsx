import { useEffect, useMemo, useRef, useState } from 'react';
import './finetune.css';
import { wizardApi } from '../../api/client';
import type { AlignAtCursorDto, ChannelConfig, JunctionEvaluationDto, VariantDto } from '../../api/types';
import { DEFAULT_SESSION_TARGET, evaluateTargetDb } from '../../measurement/targetCurves';
import type { SessionTargetCurve } from '../../measurement/targetCurves';
import type { MeasurementRecord } from '../../measurement/types';
import {
  clampTicks,
  delayMarks,
  delayMsOf,
  formatDelayMs,
  formatDistanceCm,
  maxDelayTicks,
  parseDelayInput,
  SPEED_OF_SOUND_CM_PER_MS,
  ticksNearest
} from './deviceGridInput';
import type { DelayGrid, DelayMark } from './deviceGridInput';
import {
  additionalCeilingTicks,
  additionalTicksFromTotal,
  baseChannel,
  hasBaseChannels,
  variantChannels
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
const PLOT_LEFT = 48;
const PLOT_RIGHT = 882;
const PLOT_WIDTH = PLOT_RIGHT - PLOT_LEFT;

const FREQS: readonly number[] = Array.from({ length: NUM_BINS }, (_, i) =>
  F_MIN * Math.pow(F_MAX / F_MIN, i / (NUM_BINS - 1))
);

const LOG_MAJOR_TICKS: readonly { f: number; label: string }[] = [
  { f: 20, label: '20' },
  { f: 31.5, label: '31.5' },
  { f: 63, label: '63' },
  { f: 125, label: '125' },
  { f: 250, label: '250' },
  { f: 500, label: '500' },
  { f: 1000, label: '1k' },
  { f: 2000, label: '2k' },
  { f: 4000, label: '4k' },
  { f: 8000, label: '8k' },
  { f: 16000, label: '16k' },
  { f: 20000, label: '20k' }
];

const LOG_MINOR_FREQS: readonly number[] = [
  25, 40, 50, 80, 100, 160, 200, 315, 400, 630, 800, 1250, 1600, 2500, 3150, 5000, 6300, 10000, 12500
];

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
  if (hz >= 1000) {
    const khz = hz / 1000;
    return `${fmtPt(khz, khz >= 10 ? 1 : 2)} kHz`;
  }
  return `${fmtPt(hz, hz < 100 && Math.abs(hz - Math.round(hz)) >= 0.05 ? 1 : 0)} Hz`;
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
    label: 'Subwoofer ↔ Midbass F',
    fcLabel: '(80 Hz LR24)',
    lowName: 'Subwoofer',
    highName: 'Midbass F',
    fc: 70.0,
    physicalFlightDiffMs: 2.48,
    leaderDelayMs: 2.48,
    leaderGainDb: 0.0,
    leaderInverted: false,
    defaultBandLow: 60.0,
    defaultBandHigh: 120.0,
    validMinHz: 65.0,
    validMaxHz: 12400.0,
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
  if (sub && mbL) pairs.push({ low: sub, high: mbL, fc: 80, band: [60, 120] });
  if (sub && mbR) pairs.push({ low: sub, high: mbR, fc: 80, band: [60, 120] });
  if (mbL && mrL) pairs.push({ low: mbL, high: mrL, fc: 450, band: [300, 650] });
  if (mrL && twL) pairs.push({ low: mrL, high: twL, fc: 3800, band: [2600, 5400] });

  if (pairs.length === 0) {
    pairs.push({ low: visible[0], high: visible[1], fc: 80, band: [60, 120] });
  }

  return pairs.map((p, idx) => {
    const diff = Math.max(0, Math.min(20, Number(Math.abs((p.low.peakMs || 0) - (p.high.peakMs || 0)).toFixed(2))));
    const leader = diff > 0 ? diff : 2.48;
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
      validMinHz: 45,
      validMaxHz: 14800,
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

type QualityTier = 'valid' | 'warn' | 'bad';

interface QualitySegment {
  tier: QualityTier;
  xStart: number;
  xEnd: number;
}

export interface JunctionFineTuneProps {
  /** The device's own grid, from `Setup.profile.grid` and the profile's gain facts. */
  grid?: DelayGrid & { gainMinDb: number; gainMaxDb: number; gainStepDb: number };
  /** The round the junction is read from; null when the project has none. */
  roundId?: string | null;
  /** The version the tool's "Salvar variante" derives from (Req. 22.7). */
  baseConfigVersionId?: string | null;
  /** The channel ids the variant is recorded with; the subwoofer and the two midbasses. */
  channelIds?: { sub: string; left: string; right: string } | null;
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
  onVariantSaved?: (variant: VariantDto) => void;
  /** Optional active session measurements (REW .txt / 10-ch demo / live captures). */
  history?: MeasurementRecord[];
  /** Optional callback to apply the tuned delay back to the session trace. */
  onApplySessionDelay?: (traceId: number, delayMs: number) => void;
  /** Active DSP profile name; avoids hardcoding any single brand. */
  deviceName?: string;
  /** Optional junction pair label from project setup (e.g. "Subwoofer ↔ Midbass F"). */
  junctionLabel?: string;
  /** Session target curve driving the dashed target line and Vale metric. */
  targetCurve?: SessionTargetCurve;
}

export function JunctionFineTune({
  grid = DEFAULT_GRID,
  roundId = null,
  baseConfigVersionId = null,
  channelIds = null,
  baseChannels = null,
  initial,
  candidateMarks = [],
  pointId = null,
  candidateId = null,
  onVariantSaved,
  history = [],
  onApplySessionDelay,
  deviceName = 'Perfil DSP Ativo',
  junctionLabel,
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

  // The base channel of a role: what the version under test already dials.
  const baseSub = channelIds ? baseChannel(baseChannels, channelIds.sub) : null;
  const baseReady = hasBaseChannels(baseChannels, channelIds);
  // The additional shift's own ceiling: the device's ceiling less the delay the front block already dials.
  const ceiling = useMemo(
    () => additionalCeilingTicks(baseChannels, channelIds, grid),
    [baseChannels, channelIds, grid]
  );
  // The delay the side being aligned already dials, and the delay the SUBWOOFER already dials.
  const alignedSide = channelIds?.left ?? null;
  const alignedBaseMs = alignedSide ? baseChannel(baseChannels, alignedSide)?.delayMs ?? 0 : 0;
  const subBaseMs = baseSub?.delayMs ?? 0;

  // `frontShiftTicks` is the ADDITIONAL shift on top of the base version.
  const initialShiftTicks =
    roundId !== null || baseChannels !== null || initial?.frontShiftTicks !== undefined
      ? clampTicks(initial?.frontShiftTicks ?? 0, grid)
      : clampTicks(ticksNearest(scenario.leaderDelayMs, grid), grid);

  const [frontShiftTicks, setFrontShiftTicks] = useState(() => initialShiftTicks);
  const [subInvert, setSubInvert] = useState(initial?.subInvert ?? baseSub?.invert ?? false);
  const [subLevelDb, setSubLevelDb] = useState(initial?.subLevelDb ?? baseSub?.gainDb ?? 0);
  const [rotationDegrees, setRotationDegrees] = useState<number | null>(
    initial?.rotationDegrees ?? baseSub?.rotationDegrees ?? null
  );
  const [levelEdited, setLevelEdited] = useState(false);
  const [delayText, setDelayText] = useState(() => formatDelayMs(initialShiftTicks, grid));
  const [delayError, setDelayError] = useState<string | null>(null);

  const [bandLowHz, setBandLowHz] = useState(scenario.defaultBandLow);
  const [bandHighHz, setBandHighHz] = useState(scenario.defaultBandHigh);
  const [hoverFreqHz, setHoverFreqHz] = useState(scenario.fc);
  const [eqOnMag, setEqOnMag] = useState(true);
  const [draggingHandle, setDraggingHandle] = useState<'low' | 'high' | null>(null);
  const [qualityTip, setQualityTip] = useState<{ leftPx: number; freqHz: number; coh: number; tier: QualityTier } | null>(
    null
  );
  const [autoPhaseResults, setAutoPhaseResults] = useState<AutoPhaseCandidate[]>([]);

  const [evaluation, setEvaluation] = useState<JunctionEvaluationDto | null>(null);
  const [alignment, setAlignment] = useState<AlignAtCursorDto | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const variantName = `Variante ${baseConfigVersionId ?? 'v1'}`;
  const [savedVariant, setSavedVariant] = useState<VariantDto | null>(null);
  const [appliedSessionMsg, setAppliedSessionMsg] = useState<string | null>(null);

  const activeRequest = useRef<AbortController | null>(null);
  const phaseSvgRef = useRef<SVGSVGElement | null>(null);
  const magSvgRef = useRef<SVGSVGElement | null>(null);
  const qBarRef = useRef<SVGSVGElement | null>(null);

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

  function discardChanges() {
    if (roundId !== null || baseChannels !== null || initial !== undefined) {
      const resetTicks = clampTicks(initial?.frontShiftTicks ?? 0, grid);
      setFrontShiftTicks(resetTicks);
      setDelayText(formatDelayMs(resetTicks, grid));
      setSubInvert(initial?.subInvert ?? baseSub?.invert ?? false);
      setSubLevelDb(initial?.subLevelDb ?? baseSub?.gainDb ?? 0);
      setRotationDegrees(initial?.rotationDegrees ?? baseSub?.rotationDegrees ?? null);
      setLevelEdited(false);
      setDelayError(null);
      setError(null);
      setBandLowHz(scenario.defaultBandLow);
      setBandHighHz(scenario.defaultBandHigh);
      setAppliedSessionMsg(null);
      return;
    }
    selectScenario(scenario);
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
            frontShiftTicks,
            subInvert,
            subLevelDb,
            rotationDegrees,
            cursorHz,
            pointId,
            candidateId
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
  }, [roundId, frontShiftTicks, subInvert, subLevelDb, rotationDegrees, cursorHz, pointId, candidateId]);

  useEffect(() => () => activeRequest.current?.abort(), []);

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
        const base = Math.min(cL, cH);
        if (f < sc.validMinHz) return Math.min(base, 0.45);
        if (f > sc.validMaxHz * 1.25) return Math.min(base, 0.45);
        if (f > sc.validMaxHz) return Math.min(base, 0.7);
        return base;
      }
    }
    // Smooth acoustic spectral quality profile: LF noise rejection (< validMinHz), clean passband, HF transition & rejection
    if (f < sc.validMinHz) {
      return 0.42;
    }
    const hfRedStart = Math.min(F_MAX, sc.validMaxHz * 1.32);
    if (f >= hfRedStart) {
      return 0.45;
    }
    if (f > sc.validMaxHz) {
      return 0.68;
    }
    return 0.96;
  };

  const tierOfCoherence = (coh: number): QualityTier => {
    if (coh >= 0.75) return 'valid';
    if (coh >= 0.6) return 'warn';
    return 'bad';
  };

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
      const hfRolloff = f > 14000 ? Math.pow(14000 / f, 1.8) : 1;
      // Match synthetic plant voicing to the active target curve shelf so aligned sum hugs Alvo across presets
      const lowShelfLin = Math.pow(10, evaluateTargetDb(targetCurve, Math.min(f, sc.fc * 1.25)) / 20);
      const highTiltLin = Math.pow(10, evaluateTargetDb(targetCurve, Math.max(f, sc.fc * 1.15)) / 20);
      const dispersionLowSec = 0.00029;
      const dispersionHighSec = -0.00008;
      plantLow = cPolar(modalLow * lowShelfLin, -2 * Math.PI * f * ((sc.physicalFlightDiffMs / 1000) + dispersionLowSec));
      plantHigh = cPolar(modalHigh * highTiltLin * hfRolloff, -2 * Math.PI * f * dispersionHighSec);
    }

    const coh = coherenceAt(f, sc);
    const phaseRefPhasor = sc.lowTrace && sc.highTrace
      ? ([1, 0] as Complex)
      : cPolar(1.0, 2 * Math.PI * f * (sc.physicalFlightDiffMs / 1000));

    if (!applyEq) {
      const lowRef = cMul(plantLow, phaseRefPhasor);
      const highRef = cMul(plantHigh, phaseRefPhasor);
      return { f, low: lowRef, high: highRef, sum: cAdd(lowRef, highRef), coh };
    }

    const lp = sc.lowTrace ? ([1, 0] as Complex) : lr24LowPass(f, sc.fc);
    const hp = sc.highTrace ? ([1, 0] as Complex) : lr24HighPass(f, sc.fc);
    const dspDelay = cPolar(1.0, -2 * Math.PI * f * (dMs / 1000));
    const rotRad = rotationDegrees ? (rotationDegrees * Math.PI) / 180 : 0;
    const rotPhasor = cPolar(1.0, rotRad);
    const linGain = Math.pow(10, gainDb / 20) * (inverted ? -1 : 1);

    const lowFiltered = cMul(cMul(cMul(plantLow, lp), rotPhasor), phaseRefPhasor);
    const highFiltered = cMul(
      cMul(cMul(plantHigh, hp), [dspDelay[0] * linGain, dspDelay[1] * linGain]),
      phaseRefPhasor
    );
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
        if (b.coh >= 0.6 && magLow >= -24 && magHigh >= -24 && Math.abs(angleDiffDeg(b.low, b.high)) <= 30.0) {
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
    let peakSumInBandDb = -Infinity;
    let firstValidHz: number | null = null;
    let lastValidHz: number | null = null;

    // Build contiguous spectral quality segments along the logarithmic axis
    const qualitySegments: QualitySegment[] = [];
    for (let i = 0; i < bins.length; i += 1) {
      const b = bins[i];
      const tier = tierOfCoherence(b.coh);
      if (tier === 'valid') {
        if (firstValidHz === null) firstValidHz = b.f;
        lastValidHz = b.f;
      }
      const xStart = i === 0 ? PLOT_LEFT : freqToX(b.f);
      const xEnd = i < bins.length - 1 ? freqToX(bins[i + 1].f) : PLOT_RIGHT;
      const prev = qualitySegments[qualitySegments.length - 1];
      if (prev && prev.tier === tier) {
        prev.xEnd = xEnd;
      } else {
        qualitySegments.push({ tier, xStart, xEnd });
      }

      if (b.f < bandLowHz || b.f > bandHighHz || b.coh < 0.6) continue;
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
      if (sumDb > peakSumInBandDb) peakSumInBandDb = sumDb;
      const diff = sumDb - evaluateTargetDb(targetCurve, b.f);
      if (diff < worstDipDb) worstDipDb = diff;
    }

    const avgLossDb = evaluation?.lossDb ?? (validInBand > 0 ? sumLossAcc / validInBand : 0);
    const phaseMatchPct = validInBand > 0 ? Math.round((matchAcc / validInBand) * 100) : 0;
    const dipDb = evaluation?.dipDb ?? worstDipDb;
    const acousticGainDb = Number.isFinite(peakSumInBandDb) ? peakSumInBandDb : 0;

    const periodMs = 1000.0 / scenario.fc;
    const deltaFromLeader = delayMs - scenario.leaderDelayMs;
    const cycles = Math.round(deltaFromLeader / periodMs);
    const isCycleSkip = cycles !== 0 && Math.abs(deltaFromLeader - cycles * periodMs) <= 0.25 * periodMs;

    return {
      bins,
      displayBins: rawBins,
      qualitySegments,
      larguraOct,
      marginOct,
      avgLossDb,
      phaseMatchPct,
      dipDb,
      acousticGainDb,
      isCycleSkip,
      cycles,
      periodMs,
      validRange: [firstValidHz ?? scenario.validMinHz, lastValidHz ?? scenario.validMaxHz] as [number, number]
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [delayMs, subLevelDb, subInvert, eqOnMag, bandLowHz, bandHighHz, scenario, evaluation, rotationDegrees, targetCurve]);

  // Impulse Response SVG (-10 ms to +40 ms, matching prototype 00-prototipo-ajuste-fino-fase-2.jpg)
  const impulseSvg = useMemo(() => {
    const tMin = -10.0;
    const tMax = 40.0;
    const plotTop = 10;
    const plotBottom = 132;
    const midY = 74;
    const tToX = (t: number) => PLOT_LEFT + ((t - tMin) / (tMax - tMin)) * PLOT_WIDTH;

    // Effective arrival/cursor time: when editing an additional shift over a base version (`roundId !== null`),
    // show total effective front delay (`alignedBaseMs - subBaseMs + delayMs`) when non-zero, otherwise `delayMs` or leader peak.
    const effectiveDelayMs =
      roundId !== null || baseChannels !== null
        ? Math.max(0, alignedBaseMs - subBaseMs + delayMs)
        : delayMs;
    const peakMs = effectiveDelayMs > 0 ? effectiveDelayMs : scenario.physicalFlightDiffMs;

    const pulseWave = (t: number, tPeak: number, inv: boolean) => {
      if (t < 0) return 0;
      const dt = t - tPeak;
      if (dt < 0) {
        const onset = Math.exp(-Math.pow(dt / 0.45, 2));
        return (inv ? -1 : 1) * 9 * onset * Math.sin(2 * Math.PI * 1.15 * dt);
      }
      const mainSpike = 52 * Math.exp(-dt * 1.15) * Math.cos(2 * Math.PI * 0.78 * dt);
      const midRing = 16 * Math.exp(-dt * 0.28) * Math.sin(2 * Math.PI * 0.52 * dt);
      return (inv ? -1 : 1) * (mainSpike - midRing);
    };

    let pathPrimary = '';
    let pathSecondary = '';
    const steps = 560;

    if (evaluation?.upperFilteredIr && evaluation.upperFilteredIr.length > 4) {
      const pts = evaluation.upperFilteredIr;
      let maxAbs = 1e-9;
      for (const [, amp] of pts) {
        maxAbs = Math.max(maxAbs, Math.abs(amp));
      }
      pts.forEach(([timeMs, amp], idx) => {
        if (timeMs < tMin || timeMs > tMax) return;
        const x = tToX(timeMs);
        const y = midY - (amp / maxAbs) * 52;
        pathPrimary += `${pathPrimary === '' || idx === 0 ? 'M' : 'L'}${x.toFixed(1)},${y.toFixed(1)} `;
      });
      if (evaluation.lowerFilteredIr && evaluation.lowerFilteredIr.length > 4) {
        let lowMax = 1e-9;
        for (const [, amp] of evaluation.lowerFilteredIr) {
          lowMax = Math.max(lowMax, Math.abs(amp));
        }
        evaluation.lowerFilteredIr.forEach(([timeMs, amp], idx) => {
          if (timeMs < tMin || timeMs > tMax) return;
          const x = tToX(timeMs);
          const y = midY - (amp / lowMax) * 28;
          pathSecondary += `${pathSecondary === '' || idx === 0 ? 'M' : 'L'}${x.toFixed(1)},${y.toFixed(1)} `;
        });
      }
    }

    if (pathPrimary === '') {
      for (let i = 0; i <= steps; i += 1) {
        const t = tMin + (i / steps) * (tMax - tMin);
        const x = tToX(t);
        const yP = midY - pulseWave(t, peakMs, subInvert);
        pathPrimary += i === 0 ? `M${x.toFixed(1)},${yP.toFixed(1)}` : ` L${x.toFixed(1)},${yP.toFixed(1)}`;
      }
    }

    const xZero = tToX(0);
    const xPeak = tToX(Math.min(tMax, Math.max(tMin, peakMs)));
    const peakY = midY - (subInvert ? -52 : 52);
    const peakCm = peakMs * SPEED_OF_SOUND_CM_PER_MS;

    // Bottom horizontal bracket ruler anchored at 0 ms (matching 00-prototipo-ajuste-fino-fase-2.jpg)
    const bracketLeftX = xZero;
    const bracketRightX = Math.max(xPeak + 72, tToX(11.5));
    const bracketMidX = (bracketLeftX + bracketRightX) / 2;

    const ticks = [-10, -5, 0, 5, 10, 15, 20, 25, 30, 35, 40].map((t) => ({
      t,
      x: tToX(t),
      label: t > 0 ? `+${t} ms` : `${t} ms`
    }));
    const hGridYs = [26, 50, 74, 98, 122];

    return {
      pathPrimary,
      pathSecondary,
      plotTop,
      plotBottom,
      midY,
      xZero,
      xPeak,
      peakY,
      peakMs,
      peakCm,
      bracketLeftX,
      bracketRightX,
      bracketMidX,
      ticks,
      hGridYs
    };
  }, [scenario, delayMs, subInvert, evaluation, roundId, baseChannels, alignedBaseMs, subBaseMs]);

  const phaseAndMagSvg = useMemo(() => {
    // Phase SVG geometry: top strip y=2..24 for orange frequency pills, plot grid y=26..182
    const phaseTop = 26;
    const phaseBottom = 182;
    const phaseMidY = (phaseTop + phaseBottom) / 2;
    const phaseHalfH = (phaseBottom - phaseTop) / 2;
    const degToY = (deg: number) => phaseMidY - (Math.max(-180, Math.min(180, deg)) / 180) * (phaseHalfH - 4);

    // Magnitude SVG geometry: y=10..190 (-24 dB to +18 dB, 42 dB span)
    const magTop = 10;
    const magBottom = 190;
    const dbToY = (db: number) => {
      const clamped = Math.max(-24, Math.min(18, db));
      return magTop + ((18 - clamped) / 42) * (magBottom - magTop);
    };

    let pathPhaseLow = '';
    let pathPhaseHigh = '';
    let pathPhaseSum = '';
    let prevDegL: number | null = null;
    let prevDegH: number | null = null;
    let prevDegS: number | null = null;

    let pathMagLow = '';
    let pathMagHigh = '';
    let pathMagSum = '';
    let pathTarget = '';

    const arr = computed.displayBins;
    for (let i = 0; i < arr.length; i += 1) {
      const b = arr[i];
      const x = freqToX(b.f);
      const degL = cArgDeg(b.low);
      const degH = cArgDeg(b.high);
      const degS = cArgDeg(b.sum);

      const breakL = prevDegL !== null && Math.abs(degL - prevDegL) > 180;
      const breakH = prevDegH !== null && Math.abs(degH - prevDegH) > 180;
      const breakS = prevDegS !== null && Math.abs(degS - prevDegS) > 180;

      pathPhaseLow += i === 0 || breakL ? `M${x.toFixed(1)},${degToY(degL).toFixed(1)}` : ` L${x.toFixed(1)},${degToY(degL).toFixed(1)}`;
      pathPhaseHigh += i === 0 || breakH ? `M${x.toFixed(1)},${degToY(degH).toFixed(1)}` : ` L${x.toFixed(1)},${degToY(degH).toFixed(1)}`;
      pathPhaseSum += i === 0 || breakS ? `M${x.toFixed(1)},${degToY(degS).toFixed(1)}` : ` L${x.toFixed(1)},${degToY(degS).toFixed(1)}`;

      prevDegL = degL;
      prevDegH = degH;
      prevDegS = degS;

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
      phaseTop,
      phaseBottom,
      magTop,
      magBottom,
      degToY,
      dbToY,
      pathPhaseLow,
      pathPhaseHigh,
      pathPhaseSum,
      pathMagLow,
      pathMagHigh,
      pathMagSum,
      pathTarget,
      x1: freqToX(bandLowHz),
      x2: freqToX(bandHighHz),
      xHover: freqToX(hoverFreqHz)
    };
  }, [computed.displayBins, bandLowHz, bandHighHz, hoverFreqHz, targetCurve]);

  /** The refusal of a position that would take a side past the device's ceiling, or null when it fits. */
  function ceilingRefusal(ticks: number): string | null {
    if (ticks <= ceiling) {
      return null;
    }
    return (
      `O deslocamento passa do que resta do teto do aparelho: ${formatDelayMs(ceiling, grid)} ms ` +
      `de ${formatDelayMs(maxDelayTicks(grid), grid)} ms, porque a base já diala o resto.`
    );
  }

  function stepDelayTicks(nextTicks: number) {
    const requested = Math.round(nextTicks);
    const refusal = ceilingRefusal(requested);
    if (refusal !== null) {
      setDelayError(refusal);
      return;
    }
    const clamped = clampTicks(requested, grid);
    setFrontShiftTicks(clamped);
    setDelayText(formatDelayMs(clamped, grid));
    setDelayError(null);
  }

  function commitDelayText(text: string) {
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

  function handleGraphPointerDown(svg: SVGSVGElement | null, clientX: number, pointerId: number) {
    if (!svg) return;
    const rect = svg.getBoundingClientRect();
    if (rect.width <= 0) return;
    const svgX = ((clientX - rect.left) / rect.width) * 900;
    if (Math.abs(svgX - phaseAndMagSvg.x1) <= 20) {
      setDraggingHandle('low');
      svg.setPointerCapture?.(pointerId);
    } else if (Math.abs(svgX - phaseAndMagSvg.x2) <= 20) {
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

  // Backend correlation when a round is active; ranked offline Auto Phase search otherwise.
  function runAutoAlignInWindow() {
    if (roundId !== null) {
      activeRequest.current?.abort();
      const controller = new AbortController();
      activeRequest.current = controller;
      setError(null);
      void wizardApi
        .alignAtCursor({ roundId, cursorHz, midbassChannelId: alignedSide, pointId }, controller.signal)
        .then((result) => {
          if (controller.signal.aborted) return;
          setAlignment(result);
          if (!result.isUsable) {
            return;
          }

          const additional = additionalTicksFromTotal(result.ticks, alignedBaseMs - subBaseMs, grid);

          if (additional < 0) {
            setDelayError(
              `O alinhamento no cursor pede ${formatDelayMs(additional, grid)} ms: o bloco frontal teria de ser ` +
                'adiantado, e este controle só acrescenta delay. Ajuste a base ou o cursor.'
            );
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
          if (!controller.signal.aborted) {
            setError(cause instanceof Error ? cause.message : 'O alinhamento no cursor falhou.');
          }
        });
      return;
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
          if (b.coh < 0.6) continue;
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
      let bestD = cand.delayMs;
      let bestPct = cand.matchPct;
      for (let d = Math.max(0, cand.delayMs - 0.05); d <= Math.min(grid.maxDelayMs, cand.delayMs + 0.05); d += 0.01) {
        let acc = 0;
        let cnt = 0;
        for (let i = 0; i < FREQS.length; i += 1) {
          const f = FREQS[i];
          if (f < bandLowHz || f > bandHighHz) continue;
          const b = evaluateBin(i, d, subLevelDb, cand.inverted, true, scenario);
          if (b.coh < 0.6) continue;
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

  function applyToDspOrSession() {
    if (scenario.highTrace && onApplySessionDelay) {
      onApplySessionDelay(scenario.highTrace.id, delayMs);
      setAppliedSessionMsg(
        `Delay de ${fmtPt(delayMs, 2)} ms (${formatDistanceCm(delayMs)}) aplicado em "${scenario.highTrace.name}".`
      );
      return;
    }
    setAppliedSessionMsg(
      `Ajuste pronto para o DSP (${deviceName}): ${formatDelayMs(frontShiftTicks, grid)} ms (${formatDistanceCm(delayMs)}) · Polaridade ${subInvert ? '180°' : '0°'}.`
    );
  }

  function saveVariant() {
    if (baseConfigVersionId === null || channelIds === null) return;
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

    if (channels === null) {
      setError('Os canais da versão base não estão disponíveis; atualize o projeto antes de salvar a variante.');
      return;
    }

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
  const residualMs =
    roundId !== null || baseChannels !== null ? delayMs : delayMs - scenario.leaderDelayMs;
  const rotationOffered = evaluation?.rotationOffered ?? false;

  const okLargura = computed.larguraOct >= 0.8;
  const okPerda = computed.avgLossDb < 2.0;
  const okVale = evaluation?.meetsDipLimit ?? computed.dipDb >= -3.5;

  const lossDisplayText =
    computed.avgLossDb > 0.04 ? `-${fmtPt(computed.avgLossDb, 1)} dB` : '0,0 dB';
  const sumAcousticText = `${computed.acousticGainDb >= 0 ? '+' : ''}${fmtPt(computed.acousticGainDb, 1)} dB`;
  const pairTitle = junctionLabel ?? `${scenario.lowName} ↔ ${scenario.highName}`;

  // Positions for labels below the Spectral Quality Bar
  const firstBadSeg = computed.qualitySegments.find((s) => s.tier === 'bad' && s.xStart <= PLOT_LEFT + 4);
  const mainValidSeg = computed.qualitySegments.reduce<QualitySegment | null>(
    (best, seg) => (seg.tier === 'valid' && (!best || seg.xEnd - seg.xStart > best.xEnd - best.xStart) ? seg : best),
    null
  );

  // Banner geometry inside Phase junction window
  const windowCenterX = (phaseAndMagSvg.x1 + phaseAndMagSvg.x2) / 2;
  const windowBannerText = `JANELA DE JUNÇÃO: ${fmtFreq(bandLowHz).toUpperCase()} – ${fmtFreq(bandHighHz).toUpperCase()}`;
  const windowBannerWidth = Math.max(176, windowBannerText.length * 6.2);
  const clampedBannerX = Math.max(
    PLOT_LEFT + windowBannerWidth / 2 + 4,
    Math.min(PLOT_RIGHT - windowBannerWidth / 2 - 4, windowCenterX)
  );

  return (
    <div className="jft-cockpit">
      {/* CABEÇALHO SUPERIOR FIEL AO PROTÓTIPO */}
      <header className="jft-header">
        <div className="jft-header-brand">
          <div className="jft-header-icon" aria-hidden="true">
            <svg width="19" height="19" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.1">
              <path d="M2 12h3l2.5-7 4 14 3.5-10 2 3H22" strokeLinecap="round" strokeLinejoin="round" />
            </svg>
          </div>
          <div>
            <div className="jft-title-row">
              <h3 className="jft-title">SonalyzeSmartTune — Ajuste Fino de Junção</h3>
            </div>
            <p className="jft-subtitle">
              Módulo de Calibração · {deviceName} · {pairTitle}
            </p>
          </div>
        </div>

        <div className="jft-header-right">
          {scenarios.length > 1 && roundId === null && (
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
                  {sc.label}
                </button>
              ))}
            </div>
          )}

          <div className="jft-telemetry-status jft-mono">
            <span className="jft-status-dot" aria-hidden="true" />
            <span>
              {busy ? 'RECALCULANDO' : roundId ? 'CONECTADO' : 'ATIVO'} — {deviceName.toUpperCase()} · GRADE{' '}
              {fmtPt(grid.delayStepMs, 2)} ms · TETO {fmtPt(grid.maxDelayMs, 2)} ms
            </span>
          </div>
        </div>
      </header>

      {/* GRID PRINCIPAL 2 COLUNAS */}
      <div className="jft-grid">
        {/* ================================================================
            COLUNA ESQUERDA: 4 PAINÉIS ACÚSTICOS EMPILHADOS E SINCRONIZADOS
            ================================================================ */}
        <section className="jft-col-left">
          {/* 1. IMPULSE RESPONSE */}
          <div className="jft-panel" role="region" aria-label="Impulse Response">
            <div className="jft-chart-head" style={{ alignItems: 'flex-start' }}>
              <div>
                <div style={{ display: 'flex', alignItems: 'center', gap: 9, flexWrap: 'wrap' }}>
                  <span className="jft-chart-title">IMPULSE RESPONSE</span>
                  <span className="jft-cursor-pill jft-mono">
                    Cursor: {fmtPt(impulseSvg.peakMs, 2)} ms - {fmtPt(impulseSvg.peakCm, 1)} cm
                  </span>
                </div>
                <div className="jft-chart-subtitle">
                  {scenario.lowName} vs {scenario.highName}
                </div>
              </div>
            </div>

            <svg viewBox="0 0 900 152" className="jft-svg-block" style={{ height: 152 }}>
              <rect
                x={PLOT_LEFT}
                y={impulseSvg.plotTop}
                width={PLOT_WIDTH}
                height={impulseSvg.plotBottom - impulseSvg.plotTop}
                fill="#090e18"
                stroke="#182234"
                strokeWidth={1}
                rx={3}
              />
              {impulseSvg.hGridYs.map((gy) => (
                <line
                  key={gy}
                  x1={PLOT_LEFT}
                  y1={gy}
                  x2={PLOT_RIGHT}
                  y2={gy}
                  stroke={gy === impulseSvg.midY ? '#25354d' : '#131d2e'}
                  strokeWidth={gy === impulseSvg.midY ? 1.2 : 1}
                />
              ))}
              {impulseSvg.ticks.map((tk) => (
                <g key={tk.t}>
                  <line
                    x1={tk.x}
                    y1={impulseSvg.plotTop}
                    x2={tk.x}
                    y2={impulseSvg.plotBottom}
                    stroke={tk.t === 0 ? '#2b3d59' : '#131d2e'}
                    strokeWidth={tk.t === 0 ? 1.2 : 1}
                  />
                  <text x={tk.x} y={146} fill="#7c8da6" fontSize={10} className="jft-mono" textAnchor="middle">
                    {tk.label}
                  </text>
                </g>
              ))}

              {/* Traço secundário sutil e resposta principal ciano */}
              {impulseSvg.pathSecondary && (
                <path
                  d={impulseSvg.pathSecondary}
                  fill="none"
                  stroke="#38bdf8"
                  strokeWidth={1.1}
                  opacity={0.28}
                  strokeLinejoin="round"
                />
              )}
              <path
                d={impulseSvg.pathPrimary}
                fill="none"
                stroke="#38bdf8"
                strokeWidth={1.8}
                strokeLinecap="round"
                strokeLinejoin="round"
              />

              {/* Cursor vertical tracejado no pico + ponto luminoso */}
              <line
                x1={impulseSvg.xPeak}
                y1={impulseSvg.plotTop + 4}
                x2={impulseSvg.xPeak}
                y2={impulseSvg.plotBottom - 18}
                stroke="#67e8f9"
                strokeWidth={1.2}
                strokeDasharray="3 3"
              />
              <circle cx={impulseSvg.xPeak} cy={impulseSvg.peakY} r={5.5} fill="#38bdf8" opacity={0.25} />
              <circle cx={impulseSvg.xPeak} cy={impulseSvg.peakY} r={3} fill="#67e8f9" />

              {/* Régua horizontal em colchete na base (ms · cm) */}
              <g>
                <line
                  x1={impulseSvg.bracketLeftX}
                  y1={116}
                  x2={impulseSvg.bracketLeftX}
                  y2={124}
                  stroke="#38bdf8"
                  strokeWidth={1.4}
                />
                <line
                  x1={impulseSvg.bracketRightX}
                  y1={116}
                  x2={impulseSvg.bracketRightX}
                  y2={124}
                  stroke="#38bdf8"
                  strokeWidth={1.4}
                />
                <line
                  x1={impulseSvg.bracketLeftX}
                  y1={120}
                  x2={impulseSvg.bracketMidX - 54}
                  y2={120}
                  stroke="#38bdf8"
                  strokeWidth={1.2}
                />
                <line
                  x1={impulseSvg.bracketMidX + 54}
                  y1={120}
                  x2={impulseSvg.bracketRightX}
                  y2={120}
                  stroke="#38bdf8"
                  strokeWidth={1.2}
                />
                <text
                  x={impulseSvg.bracketMidX}
                  y={123.5}
                  fill="#67e8f9"
                  fontSize={10.5}
                  fontWeight={600}
                  className="jft-mono"
                  textAnchor="middle"
                >
                  {fmtPt(impulseSvg.peakMs, 2)} ms · {fmtPt(impulseSvg.peakCm, 1)} cm
                </text>
              </g>
            </svg>
          </div>

          {/* 2. QUALIDADE ESPECTRAL (IR FILTER) ENTRE IMPULSO E FASE */}
          <div className="jft-panel jft-panel-compact" role="region" aria-label="Qualidade Espectral (IR Filter)">
            <div className="jft-chart-head" style={{ marginBottom: 5 }}>
              <span className="jft-chart-title jft-mono">
                QUALIDADE ESPECTRAL (IR FILTER) — {fmtFreq(computed.validRange[0])} ↔ {fmtFreq(computed.validRange[1])}
              </span>
              {qualityTip && (
                <span className="jft-mono" style={{ fontSize: 11, color: '#cbd5e1' }}>
                  <span
                    style={{
                      color:
                        qualityTip.tier === 'valid'
                          ? '#4ade80'
                          : qualityTip.tier === 'warn'
                            ? '#fbbf24'
                            : '#f87171',
                      fontWeight: 600
                    }}
                  >
                    ●{' '}
                    {qualityTip.tier === 'valid'
                      ? 'Faixa Útil Válida'
                      : qualityTip.tier === 'warn'
                        ? 'Transição / Atenção'
                        : 'Rejeitado / Ruído'}
                  </span>{' '}
                  · {fmtFreq(qualityTip.freqHz)} · Coerência {Math.round(qualityTip.coh * 100)}%
                </span>
              )}
            </div>

            <div className="jft-quality-wrap">
              <svg
                ref={qBarRef}
                viewBox="0 0 900 32"
                className="jft-svg-block"
                style={{ height: 32, cursor: 'crosshair' }}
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
                    tier: tierOfCoherence(coh)
                  });
                }}
                onPointerLeave={() => setQualityTip(null)}
              >
                <defs>
                  <clipPath id="jft-ir-bar-clip">
                    <rect x={PLOT_LEFT} y={2} width={PLOT_WIDTH} height={11} rx={4} />
                  </clipPath>
                </defs>

                <rect x={PLOT_LEFT} y={2} width={PLOT_WIDTH} height={11} rx={4} fill="#111827" />
                <g clipPath="url(#jft-ir-bar-clip)">
                  {computed.qualitySegments.map((seg, idx) => {
                    const fill =
                      seg.tier === 'valid' ? '#22c55e' : seg.tier === 'warn' ? '#d97706' : '#dc2626';
                    return (
                      <rect
                        key={idx}
                        x={seg.xStart}
                        y={2}
                        width={Math.max(1, seg.xEnd - seg.xStart + 0.4)}
                        height={11}
                        fill={fill}
                      />
                    );
                  })}
                </g>

                {firstBadSeg && firstBadSeg.xEnd - firstBadSeg.xStart >= 36 && (
                  <text
                    x={Math.max(PLOT_LEFT + 38, (firstBadSeg.xStart + firstBadSeg.xEnd) / 2)}
                    y={26}
                    fill="#ef4444"
                    fontSize={10}
                    fontWeight={500}
                    textAnchor="middle"
                  >
                    Rejeitado / Ruído
                  </text>
                )}

                {mainValidSeg && (
                  <text
                    x={(mainValidSeg.xStart + mainValidSeg.xEnd) / 2}
                    y={26}
                    fill="#4ade80"
                    fontSize={10}
                    fontWeight={500}
                    className="jft-mono"
                    textAnchor="middle"
                  >
                    {fmtFreq(computed.validRange[0])} ↔ {fmtFreq(computed.validRange[1])} (Faixa Útil Válida)
                  </text>
                )}
              </svg>
            </div>
          </div>

          {/* 3. PHASE (deg) — PAINEL INDEPENDENTE COM ALÇAS LARANJA E BANNER DE JANELA */}
          <div className="jft-panel" role="region" aria-label="Phase (deg)">
            <div className="jft-chart-head" style={{ marginBottom: 2 }}>
              <span className="jft-chart-title">PHASE (deg)</span>
              <span className="jft-oct-badge jft-mono">1/6 Oct ⌄</span>
            </div>

            <svg
              ref={phaseSvgRef}
              viewBox="0 0 900 198"
              className="jft-svg-block"
              style={{ height: 198 }}
              onPointerDown={(e) => handleGraphPointerDown(phaseSvgRef.current, e.clientX, e.pointerId)}
              onPointerMove={(e) => handleGraphPointerMove(phaseSvgRef.current, e.clientX)}
              onPointerUp={() => setDraggingHandle(null)}
              onPointerCancel={() => setDraggingHandle(null)}
            >
              <rect
                x={PLOT_LEFT}
                y={phaseAndMagSvg.phaseTop}
                width={PLOT_WIDTH}
                height={phaseAndMagSvg.phaseBottom - phaseAndMagSvg.phaseTop}
                fill="#090e18"
                stroke="#182234"
                strokeWidth={1}
                rx={3}
              />

              {/* Subdivisões logarítmicas menores */}
              {LOG_MINOR_FREQS.map((f) => {
                const x = freqToX(f);
                return (
                  <line
                    key={f}
                    x1={x}
                    y1={phaseAndMagSvg.phaseTop}
                    x2={x}
                    y2={phaseAndMagSvg.phaseBottom}
                    stroke="#111a29"
                    strokeWidth={0.8}
                  />
                );
              })}

              {/* Ticks principais 20 .. 20k */}
              {LOG_MAJOR_TICKS.map((tk) => {
                const x = freqToX(tk.f);
                return (
                  <g key={tk.f}>
                    <line
                      x1={x}
                      y1={phaseAndMagSvg.phaseTop}
                      x2={x}
                      y2={phaseAndMagSvg.phaseBottom}
                      stroke="#182336"
                      strokeWidth={1}
                    />
                    <text x={x} y={195} fill="#7c8da6" fontSize={10} className="jft-mono" textAnchor="middle">
                      {tk.label}
                    </text>
                  </g>
                );
              })}

              {/* Grade vertical de graus (+180, +120, +60, 0, -60, -120, -180) */}
              {[180, 120, 60, 0, -60, -120, -180].map((deg) => {
                const y = phaseAndMagSvg.degToY(deg);
                const label = deg > 0 ? `+${deg}` : `${deg}`;
                return (
                  <g key={deg}>
                    <line
                      x1={PLOT_LEFT}
                      y1={y}
                      x2={PLOT_RIGHT}
                      y2={y}
                      stroke={deg === 0 ? '#2b3c56' : '#151f30'}
                      strokeWidth={deg === 0 ? 1.2 : 1}
                    />
                    <text x={PLOT_LEFT - 7} y={y + 3.5} fill="#7c8da6" fontSize={10} className="jft-mono" textAnchor="end">
                      {label}
                    </text>
                  </g>
                );
              })}

              {/* Sombreamento âmbar da Janela de Junção */}
              <rect
                x={phaseAndMagSvg.x1}
                y={phaseAndMagSvg.phaseTop}
                width={Math.max(2, phaseAndMagSvg.x2 - phaseAndMagSvg.x1)}
                height={phaseAndMagSvg.phaseBottom - phaseAndMagSvg.phaseTop}
                fill="#f59e0b"
                opacity={0.13}
              />

              {/* Curvas de Fase: Via Grave (Ciano), Via Superior (Verde-lima), Soma/Ref (Lilás) */}
              <path
                d={phaseAndMagSvg.pathPhaseLow}
                fill="none"
                stroke="#22d3ee"
                strokeWidth={1.75}
                strokeLinecap="round"
                strokeLinejoin="round"
              />
              <path
                d={phaseAndMagSvg.pathPhaseHigh}
                fill="none"
                stroke="#a3e635"
                strokeWidth={1.75}
                strokeLinecap="round"
                strokeLinejoin="round"
              />
              <path
                d={phaseAndMagSvg.pathPhaseSum}
                fill="none"
                stroke="#a855f7"
                strokeWidth={2.1}
                strokeLinecap="round"
                strokeLinejoin="round"
                opacity={0.92}
              />

              {/* Cursor sutil sincronizado */}
              <line
                x1={phaseAndMagSvg.xHover}
                y1={phaseAndMagSvg.phaseTop}
                x2={phaseAndMagSvg.xHover}
                y2={phaseAndMagSvg.phaseBottom}
                stroke="#64748b"
                strokeWidth={1}
                strokeDasharray="2 3"
                opacity={0.5}
              />

              {/* Linhas verticais laranja e pílulas superiores arrastáveis */}
              <g className="jft-handle-cursor">
                <line
                  x1={phaseAndMagSvg.x1}
                  y1={20}
                  x2={phaseAndMagSvg.x1}
                  y2={phaseAndMagSvg.phaseBottom}
                  stroke="#f59e0b"
                  strokeWidth={1.8}
                />
                <rect x={phaseAndMagSvg.x1 - 30} y={2} width={60} height={17} rx={4} fill="#f59e0b" />
                <text
                  x={phaseAndMagSvg.x1}
                  y={14}
                  fill="#090d16"
                  fontSize={9.5}
                  fontWeight={700}
                  className="jft-mono"
                  textAnchor="middle"
                >
                  ⇄ {fmtFreq(bandLowHz)}
                </text>
              </g>

              <g className="jft-handle-cursor">
                <line
                  x1={phaseAndMagSvg.x2}
                  y1={20}
                  x2={phaseAndMagSvg.x2}
                  y2={phaseAndMagSvg.phaseBottom}
                  stroke="#f59e0b"
                  strokeWidth={1.8}
                />
                <rect x={phaseAndMagSvg.x2 - 30} y={2} width={60} height={17} rx={4} fill="#f59e0b" />
                <text
                  x={phaseAndMagSvg.x2}
                  y={14}
                  fill="#090d16"
                  fontSize={9.5}
                  fontWeight={700}
                  className="jft-mono"
                  textAnchor="middle"
                >
                  ⇄ {fmtFreq(bandHighHz)}
                </text>
              </g>

              {/* Banner JANELA DE JUNÇÃO no topo interno da faixa */}
              <g transform={`translate(${clampedBannerX}, 38)`}>
                <rect
                  x={-windowBannerWidth / 2}
                  y={-9}
                  width={windowBannerWidth}
                  height={17}
                  rx={4}
                  fill="#291809"
                  fillOpacity={0.9}
                  stroke="#d97706"
                  strokeWidth={1}
                />
                <text
                  x={0}
                  y={3}
                  fill="#fbbf24"
                  fontSize={9.5}
                  fontWeight={700}
                  className="jft-mono"
                  textAnchor="middle"
                >
                  {windowBannerText}
                </text>
              </g>
            </svg>
          </div>

          {/* 4. MAGNITUDE (dB) — PAINEL INDEPENDENTE COM SOMA BRILHANTE E ALÇAS DUPLAS || */}
          <div className="jft-panel" role="region" aria-label="Magnitude (dB)">
            <div className="jft-chart-head">
              <span className="jft-chart-title">MAGNITUDE (dB)</span>
              <div style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
                <div className="jft-chart-legend">
                  <span className="jft-legend-item">
                    <span className="jft-legend-swatch" style={{ backgroundColor: '#22d3ee' }} />
                    <span>{scenario.lowName}</span>
                  </span>
                  <span className="jft-legend-item">
                    <span className="jft-legend-swatch" style={{ backgroundColor: '#a3e635' }} />
                    <span>{scenario.highName}</span>
                  </span>
                  <span className="jft-legend-item" style={{ color: '#f8fafc', fontWeight: 600 }}>
                    <span
                      className="jft-legend-swatch"
                      style={{
                        backgroundColor: eqOnMag ? '#f8fafc' : '#94a3b8',
                        boxShadow: eqOnMag ? '0 0 6px #38bdf8' : 'none'
                      }}
                    />
                    <span>{eqOnMag ? 'Soma Prevista' : 'Soma Bruta (v0)'}</span>
                  </span>
                  <span className="jft-legend-item">
                    <span className="jft-legend-swatch-dashed" />
                    <span>Alvo</span>
                  </span>
                </div>
                <span className="jft-oct-badge jft-mono">1/6 Oct ⌄</span>
              </div>
            </div>

            <svg
              ref={magSvgRef}
              viewBox="0 0 900 206"
              className="jft-svg-block"
              style={{ height: 206 }}
              onPointerDown={(e) => handleGraphPointerDown(magSvgRef.current, e.clientX, e.pointerId)}
              onPointerMove={(e) => handleGraphPointerMove(magSvgRef.current, e.clientX)}
              onPointerUp={() => setDraggingHandle(null)}
              onPointerCancel={() => setDraggingHandle(null)}
            >
              <defs>
                <clipPath id="jft-mag-plot-clip">
                  <rect
                    x={PLOT_LEFT}
                    y={phaseAndMagSvg.magTop}
                    width={PLOT_WIDTH}
                    height={phaseAndMagSvg.magBottom - phaseAndMagSvg.magTop}
                  />
                </clipPath>
              </defs>

              <rect
                x={PLOT_LEFT}
                y={phaseAndMagSvg.magTop}
                width={PLOT_WIDTH}
                height={phaseAndMagSvg.magBottom - phaseAndMagSvg.magTop}
                fill="#090e18"
                stroke="#182234"
                strokeWidth={1}
                rx={3}
              />

              {LOG_MINOR_FREQS.map((f) => {
                const x = freqToX(f);
                return (
                  <line
                    key={f}
                    x1={x}
                    y1={phaseAndMagSvg.magTop}
                    x2={x}
                    y2={phaseAndMagSvg.magBottom}
                    stroke="#111a29"
                    strokeWidth={0.8}
                  />
                );
              })}

              {LOG_MAJOR_TICKS.map((tk) => {
                const x = freqToX(tk.f);
                return (
                  <g key={tk.f}>
                    <line
                      x1={x}
                      y1={phaseAndMagSvg.magTop}
                      x2={x}
                      y2={phaseAndMagSvg.magBottom}
                      stroke="#182336"
                      strokeWidth={1}
                    />
                    <text x={x} y={203} fill="#7c8da6" fontSize={10} className="jft-mono" textAnchor="middle">
                      {tk.label}
                    </text>
                  </g>
                );
              })}

              {[18, 12, 6, 0, -6, -12, -18, -24].map((db) => {
                const y = phaseAndMagSvg.dbToY(db);
                const label = db > 0 ? `+${db}` : `${db}`;
                return (
                  <g key={db}>
                    <line
                      x1={PLOT_LEFT}
                      y1={y}
                      x2={PLOT_RIGHT}
                      y2={y}
                      stroke={db === 0 ? '#2b3c56' : '#151f30'}
                      strokeWidth={db === 0 ? 1.2 : 1}
                    />
                    <text x={PLOT_LEFT - 7} y={y + 3.5} fill="#7c8da6" fontSize={10} className="jft-mono" textAnchor="end">
                      {label}
                    </text>
                  </g>
                );
              })}

              {/* Sombreamento âmbar da Janela de Junção */}
              <rect
                x={phaseAndMagSvg.x1}
                y={phaseAndMagSvg.magTop}
                width={Math.max(2, phaseAndMagSvg.x2 - phaseAndMagSvg.x1)}
                height={phaseAndMagSvg.magBottom - phaseAndMagSvg.magTop}
                fill="#f59e0b"
                opacity={0.13}
              />

              <g clipPath="url(#jft-mag-plot-clip)">
                <path
                  d={phaseAndMagSvg.pathMagLow}
                  fill="none"
                  stroke="#22d3ee"
                  strokeWidth={1.65}
                  opacity={0.9}
                  strokeLinejoin="round"
                />
                <path
                  d={phaseAndMagSvg.pathMagHigh}
                  fill="none"
                  stroke="#a3e635"
                  strokeWidth={1.65}
                  opacity={0.9}
                  strokeLinejoin="round"
                />
                {eqOnMag && (
                  <path
                    d={phaseAndMagSvg.pathMagSum}
                    fill="none"
                    stroke="#38bdf8"
                    strokeWidth={5}
                    opacity={0.28}
                    strokeLinecap="round"
                    strokeLinejoin="round"
                  />
                )}
                <path
                  d={phaseAndMagSvg.pathMagSum}
                  fill="none"
                  stroke={eqOnMag ? '#f8fafc' : '#94a3b8'}
                  strokeWidth={2.3}
                  strokeLinecap="round"
                  strokeLinejoin="round"
                />
                <path
                  d={phaseAndMagSvg.pathTarget}
                  fill="none"
                  stroke="#f97316"
                  strokeWidth={1.6}
                  strokeDasharray="6 4"
                  opacity={0.95}
                />
              </g>

              <line
                x1={phaseAndMagSvg.xHover}
                y1={phaseAndMagSvg.magTop}
                x2={phaseAndMagSvg.xHover}
                y2={phaseAndMagSvg.magBottom}
                stroke="#64748b"
                strokeWidth={1}
                strokeDasharray="2 3"
                opacity={0.5}
              />

              {/* Alças verticais laranja com grip duplo || */}
              <g className="jft-handle-cursor">
                <line
                  x1={phaseAndMagSvg.x1}
                  y1={phaseAndMagSvg.magTop}
                  x2={phaseAndMagSvg.x1}
                  y2={phaseAndMagSvg.magBottom}
                  stroke="#f59e0b"
                  strokeWidth={1.8}
                />
                <rect
                  x={phaseAndMagSvg.x1 - 5.5}
                  y={92}
                  width={11}
                  height={24}
                  rx={3.5}
                  fill="#f59e0b"
                  stroke="#090e18"
                  strokeWidth={1.2}
                />
                <line x1={phaseAndMagSvg.x1 - 1.8} y1={98} x2={phaseAndMagSvg.x1 - 1.8} y2={110} stroke="#090e18" strokeWidth={1.2} />
                <line x1={phaseAndMagSvg.x1 + 1.8} y1={98} x2={phaseAndMagSvg.x1 + 1.8} y2={110} stroke="#090e18" strokeWidth={1.2} />
              </g>

              <g className="jft-handle-cursor">
                <line
                  x1={phaseAndMagSvg.x2}
                  y1={phaseAndMagSvg.magTop}
                  x2={phaseAndMagSvg.x2}
                  y2={phaseAndMagSvg.magBottom}
                  stroke="#f59e0b"
                  strokeWidth={1.8}
                />
                <rect
                  x={phaseAndMagSvg.x2 - 5.5}
                  y={92}
                  width={11}
                  height={24}
                  rx={3.5}
                  fill="#f59e0b"
                  stroke="#090e18"
                  strokeWidth={1.2}
                />
                <line x1={phaseAndMagSvg.x2 - 1.8} y1={98} x2={phaseAndMagSvg.x2 - 1.8} y2={110} stroke="#090e18" strokeWidth={1.2} />
                <line x1={phaseAndMagSvg.x2 + 1.8} y1={98} x2={phaseAndMagSvg.x2 + 1.8} y2={110} stroke="#090e18" strokeWidth={1.2} />
              </g>
            </svg>
          </div>
        </section>

        {/* ================================================================
            COLUNA DIREITA: DELAY -> PARÂMETROS -> MÉTRICAS -> AÇÕES
            ================================================================ */}
        <aside className="jft-col-right">
          {/* 1. CONTROLE DE ATRASO (DELAY) */}
          <div className="jft-panel jft-delay-card">
            <div className="jft-chart-head" style={{ marginBottom: 0 }}>
              <span className="jft-chart-title">CONTROLE DE ATRASO (DELAY)</span>
            </div>

            <div className="jft-delay-readout-box jft-mono">
              <div className="jft-delay-ms-big">{formatDelayMs(frontShiftTicks, grid)} ms</div>
              <div className="jft-delay-cm-sub">{formatDistanceCm(delayMs)}</div>
            </div>

            <div className="jft-slider-row jft-mono">
              <button
                type="button"
                className="jft-step-pill-btn"
                disabled={frontShiftTicks <= 0}
                onClick={() => stepDelayTicks(frontShiftTicks - 1)}
              >
                -{fmtPt(grid.delayStepMs, 2)} ms
              </button>

              <div className="jft-slider-track-wrap">
                <div className="jft-slider-ruler-bg">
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
                </div>
                <span className="jft-slider-subreadout">{formatDelayMs(frontShiftTicks, grid)} ms</span>
              </div>

              <button
                type="button"
                className="jft-step-pill-btn"
                disabled={frontShiftTicks >= ceiling}
                onClick={() => stepDelayTicks(frontShiftTicks + 1)}
              >
                +{fmtPt(grid.delayStepMs, 2)} ms
              </button>
            </div>

            {marks.length > 0 && (
              <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
                {marks.map((mark) => (
                  <button
                    key={`${mark.kind}-${mark.ticks}`}
                    type="button"
                    className="jft-step-pill-btn jft-mono"
                    onClick={() => stepDelayTicks(mark.ticks)}
                  >
                    {mark.label}: {formatDelayMs(mark.ticks, grid)} ms
                  </button>
                ))}
              </div>
            )}

            <button
              type="button"
              className={`jft-cycle-pill-btn jft-mono ${computed.isCycleSkip ? 'is-active' : ''}`}
              onClick={() => stepDelayTicks(ticksNearest(skipMarkerMs, grid))}
              title="Ponto de Salto de Ciclo (+1T): fase estacionária coincide, porém com 1 período de atraso"
            >
              <span>+1T ({fmtPt(skipMarkerMs, 2)} ms)</span>
              <span className="jft-cycle-tag">Salto de Ciclo</span>
            </button>

            <div className="jft-residual-line jft-mono">
              Atraso Residual: {residualMs >= 0 ? '+' : ''}
              {fmtPt(residualMs, 2)} ms · Distância Eq: {formatDistanceCm(delayMs)}
            </div>

            <div className="jft-delay-tools-row">
              <button type="button" className="jft-align-cursor-btn" onClick={runAutoAlignInWindow}>
                Alinhar no cursor ({fmtFreq(bandLowHz)}–{fmtFreq(bandHighHz)})
              </button>
              <input
                id="jft-delay-exact"
                type="text"
                inputMode="decimal"
                className="jft-exact-input jft-mono"
                value={delayText}
                onChange={(e) => commitDelayText(e.target.value)}
                aria-label="Valor exato de delay na grade em ms"
                aria-invalid={delayError !== null}
              />
            </div>

            {delayError && (
              <p style={{ margin: 0, fontSize: 11, color: '#fda4af' }} role="alert">
                {delayError}
              </p>
            )}

            {autoPhaseResults.length > 0 && (
              <div className="jft-autophase-box jft-mono" role="region" aria-label="Ranking Auto Phase">
                <div style={{ display: 'flex', justifyContent: 'space-between', color: '#7dd3fc', fontWeight: 600 }}>
                  <span>Auto Phase ({fmtFreq(bandLowHz)}–{fmtFreq(bandHighHz)})</span>
                  <span>Clique p/ aplicar</span>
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
                        <td>{fmtPt(cand.delayMs, 2)} ms</td>
                        <td>{cand.inverted ? '180°' : '0°'}</td>
                        <td style={{ color: cand.isCycleSkip ? '#fda4af' : '#6ee7b7' }}>
                          {cand.isCycleSkip ? '+1T' : 'OK'}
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
                  ? `Alinhado: ${formatDelayMs(alignment.ticks, grid)} ms (${formatDistanceCm(delayMsOf(alignment.ticks, grid))}).`
                  : alignment.reason ?? 'O alinhamento não pôde ser dialado.'}
              </p>
            )}
          </div>

          {/* 2. PARÂMETROS */}
          <div className="jft-panel jft-params-card">
            <div className="jft-chart-head" style={{ marginBottom: 0 }}>
              <span className="jft-chart-title">PARÂMETROS</span>
            </div>

            <div className="jft-param-row">
              <div>
                <div className="jft-param-label">POLARIDADE</div>
                <div className="jft-param-sub jft-mono">0° / 180°</div>
              </div>

              <div className="jft-pol-segmented jft-mono" role="group" aria-label="Polaridade 0 ou 180 graus">
                <button
                  type="button"
                  aria-pressed={!subInvert}
                  className={`jft-pol-seg-btn ${!subInvert ? 'is-active' : ''}`}
                  onClick={() => setSubInvert(false)}
                >
                  0°
                </button>
                <button
                  type="button"
                  aria-pressed={subInvert}
                  className={`jft-pol-seg-btn ${subInvert ? 'is-active' : ''}`}
                  onClick={() => setSubInvert(true)}
                >
                  180°
                </button>
                {/* Preserva o seletor de contrato Onda 3 (#finetune-polarity) para integração e testes */}
                <select
                  id="finetune-polarity"
                  className="jft-sr-only"
                  aria-label="Polaridade da via"
                  value={subInvert ? '180' : '0'}
                  onChange={(e) => setSubInvert(e.target.value === '180')}
                >
                  <option value="0">0° Normal</option>
                  <option value="180">180° Invertida</option>
                </select>
              </div>
            </div>

            <label className="jft-eq-check-row">
              <input
                type="checkbox"
                className="jft-eq-check-input"
                checked={eqOnMag}
                onChange={(e) => setEqOnMag(e.target.checked)}
              />
              <span className="jft-eq-check-box" aria-hidden="true">
                ✓
              </span>
              <div>
                <div className="jft-param-label" style={{ textTransform: 'none' }}>
                  EQ on MAG
                </div>
                <div className="jft-param-sub">Pré-visualizar Filtros</div>
              </div>
            </label>

            <div className="jft-gain-compact">
              <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: 4 }}>
                <label htmlFor="finetune-gain" className="jft-param-sub" style={{ color: '#cbd5e1', fontWeight: 600 }}>
                  Ganho Relativo (Só de Corte ≤ 0 dB)
                </label>
                <span className="jft-mono" style={{ fontSize: 11.5, fontWeight: 700, color: '#fbbf24' }}>
                  {fmtPt(subLevelDb, 1)} dB
                </span>
              </div>
              <input
                id="finetune-gain"
                type="range"
                className="jft-dsp-slider jft-gain-slider"
                min={grid.gainMinDb}
                max={Math.min(0, grid.gainMaxDb)}
                step={grid.gainStepDb}
                value={subLevelDb}
                onChange={(e) => {
                  setLevelEdited(true);
                  setSubLevelDb(Math.min(0, Number(e.target.value)));
                }}
                aria-label="Ganho relativo só de corte"
              />
            </div>

            {rotationOffered ? (
              <div className="jft-param-row">
                <label htmlFor="jft-rot" className="jft-param-sub" style={{ color: '#cbd5e1' }}>
                  Rotação de Fase (Verificada):
                </label>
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
              <div className="jft-rotation-pill">Rotação de Fase: Bloqueada (Não Verificada)</div>
            )}
          </div>

          {/* 3. MÉTRICAS DA JUNÇÃO [faixa] — 3 CARTÕES HORIZONTAIS EMPILHADOS */}
          <div className="jft-panel">
            <div className="jft-chart-head" style={{ marginBottom: 8 }}>
              <span className="jft-chart-title jft-mono">
                MÉTRICAS DA JUNÇÃO [{fmtFreq(bandLowHz)} – {fmtFreq(bandHighHz)}]
              </span>
            </div>

            <div className="jft-metrics-stack">
              <div className={`jft-metric-row-card ${okLargura ? '' : 'is-warn'}`}>
                <div>
                  <div className="jft-metric-name">Largura_30</div>
                  <div className="jft-metric-meta jft-mono">
                    Meta: &gt; 0,8 oct ·{' '}
                    <span className={okLargura ? 'jft-metric-ok' : 'jft-metric-warn'}>
                      {okLargura ? 'OK' : 'Atenção'}
                    </span>
                  </div>
                </div>
                <div className={`jft-metric-big-val jft-mono ${okLargura ? '' : 'is-warn'}`}>
                  {fmtPt(computed.larguraOct, 2)} oct
                </div>
              </div>

              <div className={`jft-metric-row-card ${okPerda ? '' : 'is-warn'}`}>
                <div>
                  <div className="jft-metric-name">Perda de Soma</div>
                  <div className="jft-metric-meta jft-mono">
                    Meta: &lt; 2,0 dB ·{' '}
                    <span className={okPerda ? 'jft-metric-ok' : 'jft-metric-warn'}>
                      {okPerda ? 'OK' : 'Atenção'}
                    </span>
                  </div>
                </div>
                <div className={`jft-metric-big-val jft-mono ${okPerda ? '' : 'is-warn'}`}>{lossDisplayText}</div>
              </div>

              <div className={`jft-metric-row-card ${okVale ? '' : 'is-fail'}`}>
                <div>
                  <div className="jft-metric-name">Vale</div>
                  <div className="jft-metric-meta jft-mono">
                    Meta: &gt; -3,5 dB ·{' '}
                    <span className={okVale ? 'jft-metric-ok' : 'jft-metric-fail'}>
                      {okVale ? 'OK' : 'Limite'}
                    </span>
                  </div>
                </div>
                <div className={`jft-metric-big-val jft-mono ${okVale ? '' : 'is-fail'}`}>
                  {fmtPt(computed.dipDb, 1)} dB
                </div>
              </div>

              <div className="jft-metrics-summary-strip jft-mono">
                Soma Acústica: {sumAcousticText} ({okPerda ? 'Coerente' : 'Parcial'}) · Salto de Ciclo:{' '}
                {computed.isCycleSkip ? `Detectado (${computed.cycles > 0 ? '+' : ''}${computed.cycles}T)` : 'Não Detectado'}
              </div>
            </div>
          </div>

          {/* 4. BLOCO DE AÇÕES DO RODAPÉ (Salvar variante / Aplicar no DSP / Descartar Ajuste) */}
          <div className="jft-actions-block">
            <button
              type="button"
              className="jft-btn-save-primary"
              onClick={saveVariant}
              disabled={baseConfigVersionId === null || channelIds === null || !baseReady}
              title="Grava a configuração atual como variante derivada da versão base"
            >
              Salvar variante {baseConfigVersionId ?? 'v1'}
            </button>

            <div className="jft-actions-secondary-row">
              <button type="button" className="jft-btn-apply-dsp" onClick={applyToDspOrSession}>
                Aplicar no DSP
              </button>
              <button type="button" className="jft-btn-discard" onClick={discardChanges}>
                Descartar Ajuste
              </button>
            </div>

            {appliedSessionMsg && (
              <p style={{ margin: 0, fontSize: 11, color: '#5eead4' }} role="status">
                {appliedSessionMsg}
              </p>
            )}
            {savedVariant && (
              <p style={{ margin: 0, fontSize: 11, color: '#6ee7b7' }} role="status">
                Variante “{savedVariant.name}” salva a partir de {savedVariant.baseConfigVersionId}.
              </p>
            )}
            {error && (
              <p style={{ margin: 0, fontSize: 11, color: '#fda4af' }} role="alert">
                {error}
              </p>
            )}
          </div>
        </aside>
      </div>
    </div>
  );
}
