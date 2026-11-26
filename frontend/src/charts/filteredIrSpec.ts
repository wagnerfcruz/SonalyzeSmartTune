import type { AcousticChartSpec, ChartSeries } from './option';
import { seriesPalette } from './option';
import type { CurvePoint } from './transforms';

/**
 * The filtered IR view (Req. 8.5): the capture's impulse band-passed around a chosen frequency, on the loopback-
 * referenced time axis, so an arrival can be read by band instead of summed with everything else.
 */

/** The widths the backend accepts, in octaves; 1/3 is the default (Req. 8.5). */
export const FILTERED_IR_WIDTHS: ReadonlyArray<{ value: number; label: string }> = [
  { value: 1, label: '1/1 oitava' },
  { value: 0.5, label: '1/2 oitava' },
  { value: 1 / 3, label: '1/3 de oitava (padrão)' }
];

/** The band the view offers; outside it the capture measured nothing worth band-passing. */
export const FILTERED_IR_CENTER_RANGE: readonly [number, number] = [40, 16_000];

/** What `POST /api/analysis/filtered-ir` returns. */
export interface FilteredIrDto {
  measurementId: string;
  centerHz: number;
  widthOctaves: number;
  sampleRate: number;
  peakMs: number;
  impulse: CurvePoint[];
}

export interface FilteredIrSpecInputs {
  filtered: FilteredIrDto;
  /** A second capture to compare against, if the user chose one. */
  comparison?: { name: string; curve: CurvePoint[] } | null;
}

/**
 * The chart spec of the filtered IR view. Pure: the same payload always produces the same spec.
 *
 * The curve is the payload exactly as it arrived — no resampling, no smoothing — because a band-passed arrival is the
 * measurement, and a display step that moved it would defeat the point of the view.
 */
export function buildFilteredIrChartSpec({ filtered, comparison }: FilteredIrSpecInputs): AcousticChartSpec {
  const series: ChartSeries[] = [
    {
      id: 'filtered',
      name: `${formatFrequency(filtered.centerHz)} · ${formatWidth(filtered.widthOctaves)}`,
      color: seriesPalette[0],
      data: filtered.impulse
    }
  ];

  if (comparison !== undefined && comparison !== null && comparison.curve.length > 0) {
    series.push({
      id: 'filtered-comparison',
      name: comparison.name,
      color: seriesPalette[2],
      data: comparison.curve,
      dash: 'dashed',
      opacity: 0.8
    });
  }

  return {
    kind: 'filteredIr',
    series,
    refMs: filtered.peakMs,
    yLabel: 'Amplitude (%)',
    xRangeMs: [-20, 180]
  };
}

/** A frequency with the unit the user reads: "1 kHz" above 1 kHz, "300 Hz" below. */
export function formatFrequency(hz: number): string {
  if (!Number.isFinite(hz) || hz <= 0) {
    return '—';
  }
  return hz >= 1000 ? `${(hz / 1000).toFixed(hz >= 10_000 ? 1 : 2)} kHz` : `${Math.round(hz)} Hz`;
}

/** The width as the interface names it: "1/3 de oitava", "1/2 oitava", "1/1 oitava". */
export function formatWidth(widthOctaves: number): string {
  if (Math.abs(widthOctaves - 1) < 1e-6) {
    return '1/1 oitava';
  }
  if (Math.abs(widthOctaves - 0.5) < 1e-6) {
    return '1/2 oitava';
  }
  return '1/3 de oitava';
}

/** The body of `POST /api/analysis/filtered-ir`. */
export function buildFilteredIrRequest(measurementId: string, centerHz: number, widthOctaves: number) {
  return { measurementId, centerHz, widthOctaves };
}
