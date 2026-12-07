import type { CurvePoint } from '../../charts/transforms';
import type { AcousticChartSpec, ChartSeries } from '../../charts/option';
import type { Filter, SolveDto } from '../../api/types';
import { seriesPalette } from '../../charts/option';
import { ptNumber } from './sheet';

/**
 * The results screen's pure view-models (Req. 21.1, 21.2, 21.4): the three best crossovers of each junction with their
 * predicted sum, the subwoofer's three candidates with their metrics and labels, and the proposed gains. They take the
 * wizard solution's own DTOs and never read the engine, so the screen is a function of the answer it was given.
 */

/** The subwoofer candidate as the screen shows it (Req. 21.2). */
export interface SubCandidateView {
  /** The 1-based rank, which is also the id the application route accepts. */
  rank: number;
  /** The front's delay, in ms, two decimals. */
  frontShiftText: string;
  /** The same delay in cm. */
  frontShiftCmText: string;
  /** "Normal" or "Invertido". */
  polarityText: string;
  /** The subwoofer's gain, in dB, two decimals. */
  subGainText: string;
  /** The margin of the Largura_30, in octaves. */
  marginText: string;
  /** The worst sum loss, in dB. */
  lossText: string;
  /** The acoustic crossing, in Hz, or "—". */
  crossingText: string;
  /** True when the candidate carries a Salto_de_Ciclo label and needs the user's confirmation (Req. 21.3). */
  requiresConfirmation: boolean;
  /** The skip's explanation in Portuguese, one line per label; empty when there is none. */
  skipMessages: string[];
  /** The number of cycles of the first label; 0 when there is none. */
  cycles: number;
  /** True when the first label says the sub is late. */
  subLate: boolean;
  /** The candidate's predicted summed response on the display grid. */
  predictedSum: CurvePoint[];
}

/** One crossover candidate of one junction as the screen shows it (Req. 21.1). */
export interface CrossoverView {
  rank: number;
  /** The lower way's low-pass, as the sheet writes it. */
  lowPassText: string;
  /** The upper way's high-pass. */
  highPassText: string;
  crossingText: string;
  marginText: string;
  lossText: string;
  predictedSum: CurvePoint[];
}

/** One junction's three best crossovers (Req. 21.1). */
export interface JunctionView {
  junction: string;
  name: string;
  candidates: CrossoverView[];
  /** The chart of the three predicted sums, or null when none has a curve. */
  chart: AcousticChartSpec | null;
}

/** One channel's proposed gain (Req. 21.4). */
export interface GainView {
  channelId: string;
  gainText: string;
  /** True when the gain is a cut, which is the only direction the planner takes. */
  isCut: boolean;
}

/** The whole results screen (Req. 21.1–21.4). */
export interface ResultsView {
  status: string;
  junctions: JunctionView[];
  subCandidates: SubCandidateView[];
  gains: GainView[];
  /** The decision log, in Portuguese, one line per decision. */
  logLines: string[];
  /** What the user should know, in Portuguese. */
  warnings: string[];
}

/** The shape this module reads; a subset of the solve DTO so a test builds one without the whole envelope. */
export interface ResultsInput {
  status: string;
  decisionLog: string;
  warnings: { message: string }[];
  presets: { sheet: { channelId: string; gainDb: number }[] }[];
  subCandidates: {
    frontShiftMs: number;
    frontShiftCm: number;
    subInvert: boolean;
    subGainDb: number;
    marginOct: number;
    worstLossDb: number;
    crossingHz: number | null;
    requiresConfirmation: boolean;
    cycleSkips: { isCycleSkip: boolean; cycles: number; subLate: boolean; message: string }[];
    predictedSum: CurvePoint[];
  }[];
  crossovers: {
    junction: string;
    name: string;
    top: {
      rank: number;
      lowerLowPass: Filter;
      upperHighPass: Filter;
      crossingHz: number;
      worstMarginOct: number;
      worstLossDb: number;
      predictedSum: CurvePoint[];
    }[];
  }[];
}

/** A filter as the results screen writes it. */
function filterText(filter: Filter): string {
  return `${filter.family} ${filter.slopeDbPerOctave} dB/oct · ${ptNumber(filter.frequencyHz, 0)} Hz`;
}

/** "—" for a reading the engine could not make, never a made-up zero. */
function orDash(value: number | null | undefined, decimals: number): string {
  return value === null || value === undefined || !Number.isFinite(value) ? '—' : ptNumber(value, decimals);
}

/** The three best crossovers of one junction, with the chart of their predicted sums. */
export function junctionView(input: ResultsInput['crossovers'][number]): JunctionView {
  const candidates: CrossoverView[] = input.top.map(candidate => ({
    rank: candidate.rank,
    lowPassText: filterText(candidate.lowerLowPass),
    highPassText: filterText(candidate.upperHighPass),
    crossingText: orDash(candidate.crossingHz, 0),
    marginText: `${orDash(candidate.worstMarginOct, 2)} oct`,
    lossText: `${orDash(candidate.worstLossDb, 2)} dB`,
    predictedSum: candidate.predictedSum
  }));
  const series: ChartSeries[] = candidates
    .filter(candidate => candidate.predictedSum.length > 0)
    .map((candidate, index) => ({
      id: `${input.junction}-${candidate.rank}`,
      name: `${index + 1}º · ${candidate.lowPassText} / ${candidate.highPassText}`,
      color: seriesPalette[index % seriesPalette.length],
      data: candidate.predictedSum
    }));
  return {
    junction: input.junction,
    name: input.name,
    candidates,
    chart: series.length === 0 ? null : { kind: 'sum', series, yLabel: 'Soma prevista (dB)' }
  };
}

/** The subwoofer's candidates, best first, with their metrics and labels. */
export function subCandidateViews(input: ResultsInput): SubCandidateView[] {
  return input.subCandidates.map((candidate, index) => {
    const skips = candidate.cycleSkips.filter(skip => skip.isCycleSkip);
    return {
      rank: index + 1,
      frontShiftText: ptNumber(candidate.frontShiftMs, 2),
      frontShiftCmText: ptNumber(candidate.frontShiftCm, 2),
      polarityText: candidate.subInvert ? 'Invertido' : 'Normal',
      subGainText: ptNumber(candidate.subGainDb, 2),
      marginText: `${orDash(candidate.marginOct, 2)} oct`,
      lossText: `${orDash(candidate.worstLossDb, 2)} dB`,
      crossingText: orDash(candidate.crossingHz, 0),
      requiresConfirmation: candidate.requiresConfirmation,
      skipMessages: skips.map(skip => skip.message),
      cycles: skips[0]?.cycles ?? 0,
      subLate: skips[0]?.subLate ?? false,
      predictedSum: candidate.predictedSum
    };
  });
}

/** The proposed gains of the driver's preset (Req. 21.4). */
export function gainViews(input: ResultsInput): GainView[] {
  const sheet = input.presets[0]?.sheet ?? [];
  return sheet.map(row => ({
    channelId: row.channelId,
    gainText: ptNumber(row.gainDb, 2),
    isCut: row.gainDb <= 0
  }));
}

/** The whole results screen. */
export function resultsView(input: ResultsInput): ResultsView {
  return {
    status: input.status,
    junctions: input.crossovers.map(junctionView),
    subCandidates: subCandidateViews(input),
    gains: gainViews(input),
    logLines: input.decisionLog.split('\n').filter(line => line.trim().length > 0),
    warnings: input.warnings.map(warning => warning.message)
  };
}

/** The confirmation the "Salto de Ciclo" dialog asks for (Req. 21.3): its title and the sentence that explains the
 * skip, naming the count and the direction. */
export function cycleSkipExplanation(candidate: SubCandidateView): string {
  if (!candidate.requiresConfirmation) {
    return '';
  }
  const direction = candidate.subLate ? 'atrasa o sub' : 'adianta o sub';
  const cycles = candidate.cycles === 1 ? '1 ciclo' : `${candidate.cycles} ciclos`;
  return `Este candidato ${direction} em ${cycles} em relação ao melhor classificado. Aplicar mesmo assim?`;
}
/** The solve answer narrowed to what the results and sheet screens read. */
export function toResultsInput(dto: SolveDto): ResultsInput {
  return {
    status: dto.status,
    decisionLog: dto.decisionLog,
    warnings: dto.warnings,
    presets: dto.presets,
    subCandidates: dto.subCandidates,
    crossovers: dto.crossovers
  };
}
