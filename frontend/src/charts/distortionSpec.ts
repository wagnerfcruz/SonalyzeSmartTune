import type { AcousticChartSpec, ChartSeries } from './option';
import { seriesPalette } from './option';
import { belowFloorSplit } from './transforms';
import type { CurvePoint } from './transforms';

/**
 * The distortion view of the Analisar area (Req. 8.3): the fundamental, HD2, HD3, THD and the noise floor, with every
 * harmonic's stretch below the floor faded out.
 *
 * The fading is the point of the view: a harmonic that sits under the noise floor is not a measurement of the driver,
 * it is a measurement of the room, and the chart has to say so by drawing it dim rather than by dropping it. The
 * analysis itself already nulls the bands it cannot read, so a null here is "not measured", never "quiet".
 */

/** The units the view can show; percent is the default because that is how a distortion spec is written. */
export type DistortionUnits = 'percent' | 'db';

/** One curve of the distortion payload, in both units, on the analysis grid. */
export interface DistortionCurveDto {
  percent: CurvePoint[];
  db: CurvePoint[];
}

/** What `GET /api/analysis/distortion/{id}` returns. */
export interface DistortionDto {
  measurementId: string;
  frequenciesHz: number[];
  fundamentalDb: CurvePoint[];
  /** Keyed by harmonic order, 2 for HD2. */
  harmonics: Record<string, DistortionCurveDto>;
  thd: DistortionCurveDto;
  noiseFloor: DistortionCurveDto;
  unreliableOrders: number[];
  warnings: string[];
}

/** The curves the view draws, in drawing order. */
export interface DistortionSpecInputs {
  distortion: DistortionDto;
  units: DistortionUnits;
}

/** A curve of the payload in the chosen unit, from the DTO as received or from an already-normalized record. */
export function curveInUnits(curve: DistortionCurveDto, units: DistortionUnits): CurvePoint[] {
  return units === 'db' ? curve.db : curve.percent;
}

/**
 * The chart spec of the distortion view. Pure: the same payload and unit always produce the same spec, so the chart is
 * a function of state.
 */
export function buildDistortionChartSpec({ distortion, units }: DistortionSpecInputs): AcousticChartSpec {
  const series: ChartSeries[] = [];
  const floor = curveInUnits(distortion.noiseFloor, units);

  const add = (
    id: string,
    name: string,
    color: string,
    curve: CurvePoint[],
    dash?: ChartSeries['dash'],
    floorCurve: CurvePoint[] = floor
  ) => {
    const split = belowFloorSplit(curve, floorCurve);
    series.push({ id, name, color, data: split.bright, ...(dash !== undefined ? { dash } : {}) });
    if (split.dim.some(([, y]) => y !== null)) {
      series.push({
        id: `${id}-below`,
        name: `${name} (abaixo do piso)`,
        color,
        data: split.dim,
        opacity: 0.25,
        ...(dash !== undefined ? { dash } : {})
      });
    }
  };

  // The fundamental is the reference the ratios are taken against, so it is drawn first. It has no ratio and no floor to
  // sit under: it is a level in dB, never a percentage, so it is never split against the noise floor.
  add('fundamental', 'Fundamental', seriesPalette[0], distortion.fundamentalDb, undefined, []);

  const harmonicColors: Record<number, string> = { 2: seriesPalette[2], 3: seriesPalette[5], 4: seriesPalette[3], 5: seriesPalette[4] };
  for (const order of [2, 3, 4, 5]) {
    const curve = distortion.harmonics[String(order)];
    if (curve === undefined || distortion.unreliableOrders.includes(order)) {
      continue;
    }

    add(`hd${order}`, `HD${order}`, harmonicColors[order] ?? seriesPalette[6], curveInUnits(curve, units));
  }

  if (!distortion.unreliableOrders.includes(2) && !distortion.unreliableOrders.includes(3)) {
    add('thd', 'THD', seriesPalette[1], curveInUnits(distortion.thd, units), 'dashed');
  }

  add('noise', 'Piso de ruído', seriesPalette[7], floor, 'dotted');

  return {
    kind: 'distortion',
    series,
    yLabel: units === 'db' ? 'Distorção (dB re. fundamental)' : 'Distorção (%)'
  };
}

/**
 * The warning a REW capture shows when the distortion view is opened on it (Req. 8.4). Returns `null` for a capture
 * that carries its own analysis, so the view only shows the message when there is something to explain.
 */
export function distortionUnavailableReason(error: { code?: string } | null | undefined): string | null {
  if (error === null || error === undefined) {
    return null;
  }

  if (error.code === 'REW_NO_DISTORTION') {
    return 'A exportação de IR do REW não carrega distorção.';
  }

  return 'Esta captura não tem análise de distorção gravada; meça o canal de novo para obtê-la.';
}
