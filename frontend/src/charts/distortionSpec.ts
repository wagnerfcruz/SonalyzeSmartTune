import type { AcousticChartSpec, ChartSeries } from './option';
import { belowFloorSplit } from './transforms';
import type { CurvePoint } from './transforms';

/**
 * The distortion view of the Analisar area (Req. 8.3): fundamental, THD, HD2..HD8 and the noise floor,
 * with every harmonic's stretch below the floor faded out, and REW-compatible SPL (dB), dBr and % modes.
 */

export type DistortionUnits = 'spl' | 'percent' | 'db';

export interface DistortionCurveDto {
  percent: CurvePoint[];
  db: CurvePoint[];
}

export interface DistortionDto {
  measurementId: string;
  frequenciesHz: number[];
  fundamentalDb: CurvePoint[];
  /** Keyed by harmonic order, 2 for HD2 .. 8 for HD8. */
  harmonics: Record<string, DistortionCurveDto>;
  thd: DistortionCurveDto;
  noiseFloor: DistortionCurveDto;
  unreliableOrders: number[];
  warnings: string[];
}

export interface DistortionSpecInputs {
  distortion: DistortionDto;
  units: DistortionUnits;
  /** Optional set of series ids hidden by the interactive REW-style legend checkboxes. */
  hiddenIds?: ReadonlySet<string>;
}

/** REW-inspired harmonic color palette (matches REW Distortion screen). */
export const DISTORTION_COLORS = {
  fundamental: '#d97706',
  thd: '#f8fafc',
  noise: '#92400e',
  harmonics: {
    2: '#ef4444', // 2nd Harmonic (Red)
    3: '#f97316', // 3rd Harmonic (Orange)
    4: '#eab308', // 4th Harmonic (Yellow)
    5: '#22c55e', // 5th Harmonic (Green)
    6: '#38bdf8', // 6th Harmonic (Sky)
    7: '#c084fc', // 7th Harmonic (Purple)
    8: '#94a3b8'  // 8th Harmonic (Slate)
  } as Record<number, string>
} as const;

export const HARMONIC_LABELS: Record<number, string> = {
  2: '2º Harmônico (HD2)',
  3: '3º Harmônico (HD3)',
  4: '4º Harmônico (HD4)',
  5: '5º Harmônico (HD5)',
  6: '6º Harmônico (HD6)',
  7: '7º Harmônico (HD7)',
  8: '8º Harmônico (HD8)'
};

/** Converts a relative dB curve (`dBr`) into absolute level (`FundamentalDb + dBr`) for REW-style SPL plotting. */
function toAbsoluteSplCurve(fundamentalDb: CurvePoint[], relativeDb: CurvePoint[]): CurvePoint[] {
  const fundByFreq = new Map<number, number | null>();
  for (const [f, val] of fundamentalDb) {
    fundByFreq.set(f, val);
  }
  return relativeDb.map(([f, rel], idx) => {
    const fund = fundByFreq.has(f) ? fundByFreq.get(f)! : (fundamentalDb[idx]?.[1] ?? null);
    if (rel === null || fund === null || !Number.isFinite(rel) || !Number.isFinite(fund)) {
      return [f, null];
    }
    return [f, Number((fund + rel).toFixed(3))];
  });
}

/** A curve of the payload in the chosen unit (`spl`, `db`, or `percent`). */
export function curveInUnits(
  curve: DistortionCurveDto,
  units: DistortionUnits,
  fundamentalDb: CurvePoint[] = []
): CurvePoint[] {
  if (units === 'spl') {
    return toAbsoluteSplCurve(fundamentalDb, curve.db);
  }
  return units === 'db' ? curve.db : curve.percent;
}

export function buildDistortionChartSpec({
  distortion,
  units,
  hiddenIds
}: DistortionSpecInputs): AcousticChartSpec {
  const series: ChartSeries[] = [];
  const floor = curveInUnits(distortion.noiseFloor, units, distortion.fundamentalDb);
  const isHidden = (id: string) => hiddenIds?.has(id) ?? false;

  const add = (
    id: string,
    name: string,
    color: string,
    curve: CurvePoint[],
    dash?: ChartSeries['dash'],
    floorCurve: CurvePoint[] = floor,
    yAxis?: ChartSeries['yAxis']
  ) => {
    if (isHidden(id)) return;
    const split = belowFloorSplit(curve, floorCurve);
    series.push({
      id,
      name,
      color,
      data: split.bright,
      ...(dash !== undefined ? { dash } : {}),
      ...(yAxis !== undefined ? { yAxis } : {})
    });
    if (split.dim.some(([, y]) => y !== null)) {
      series.push({
        id: `${id}-below`,
        name: `${name} (abaixo do piso)`,
        color,
        data: split.dim,
        opacity: 0.22,
        ...(dash !== undefined ? { dash } : {}),
        ...(yAxis !== undefined ? { yAxis } : {})
      });
    }
  };

  // In 'spl' mode, Fundamental and harmonics share the exact same dB axis (like REW).
  // In 'percent' or 'db' (dBr), Fundamental uses the right dB axis so it never crushes the % / dBr scale.
  add(
    'fundamental',
    'Fundamental',
    DISTORTION_COLORS.fundamental,
    distortion.fundamentalDb,
    undefined,
    [],
    units === 'spl' ? undefined : 'right'
  );

  for (const order of [2, 3, 4, 5, 6, 7, 8]) {
    const curve = distortion.harmonics[String(order)];
    if (curve === undefined || distortion.unreliableOrders.includes(order)) {
      continue;
    }
    add(
      `hd${order}`,
      `HD${order}`,
      DISTORTION_COLORS.harmonics[order] ?? '#38bdf8',
      curveInUnits(curve, units, distortion.fundamentalDb)
    );
  }

  if (!distortion.unreliableOrders.includes(2) && !distortion.unreliableOrders.includes(3)) {
    add(
      'thd',
      'THD',
      DISTORTION_COLORS.thd,
      curveInUnits(distortion.thd, units, distortion.fundamentalDb),
      units === 'spl' ? 'solid' : 'dashed'
    );
  }

  add('noise', 'Piso de ruído', DISTORTION_COLORS.noise, floor, 'dotted');

  const yLabel =
    units === 'spl'
      ? 'Nível / SPL (dB)'
      : units === 'db'
        ? 'Distorção (dB re. fundamental)'
        : 'Distorção (%)';

  return {
    kind: 'distortion',
    series,
    yLabel
  };
}

export function distortionUnavailableReason(error: { code?: string } | null | undefined): string | null {
  if (error === null || error === undefined) {
    return null;
  }
  if (error.code === 'REW_NO_DISTORTION') {
    return 'A exportação de IR do REW não carrega distorção.';
  }
  return 'Esta captura não tem análise de distorção gravada; meça o canal de novo para obtê-la.';
}
