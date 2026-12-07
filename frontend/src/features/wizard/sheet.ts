import type { DspSheetDto, DspSheetRowDto, Filter, SheetMetricDto } from '../../api/types';

/**
 * The Folha_STEG as the screen shows it (Req. 21.5). Everything here is pure: the sheet's rows become the lines the user
 * reads, with the delay in ms (two decimals) and in cm, the polarity as 0°/180°, the phase controls only when the
 * profile verified their laws, and the crossover and the gain. Formatting belongs to the presentation, so the numbers
 * arrive already rounded by the API and this module only lays them out in Brazilian Portuguese.
 */

/** One crossover as the sheet writes it: family, slope and frequency. */
export interface SheetCrossover {
  /** e.g. "Butterworth 24 dB/oct · 80 Hz"; null when the channel has none. */
  text: string | null;
  filter: Filter | null;
}

/** One phase control: the rotation or the all-pass, when the profile verified its law. */
export interface SheetPhase {
  /** e.g. "15°" or "All-pass 2ª ordem · 80 Hz · Q 0,707"; null when there is none. */
  text: string | null;
  verified: boolean;
}

/** One line of the sheet as the user reads it. */
export interface SheetLine {
  channelId: string;
  channelName: string;
  /** The delay in ms with two decimals and a decimal comma, e.g. "1,38". */
  delayMsText: string;
  /** The same delay in cm, e.g. "47,36". */
  delayCmText: string;
  /** 0 or 180. */
  polarityDegrees: number;
  /** "0°" or "180°". */
  polarityText: string;
  rotation: SheetPhase;
  allPass: SheetPhase;
  highPass: SheetCrossover;
  lowPass: SheetCrossover;
  /** The gain in dB with two decimals, e.g. "-1,50". */
  gainText: string;
}

/** One preset of the sheet (Req. 21.6): the driver's, or "Ambos" with what the driver loses. */
export interface SheetPreset {
  kind: 'Driver' | 'Both';
  /** The preset's title as the screen shows it. */
  title: string;
  lines: SheetLine[];
}

/** The driver's own loss under the "Ambos" preset at one junction (Req. 21.6). */
export interface DriverLossLine {
  junction: string;
  /** The margin the driver loses, in octaves, e.g. "0,05 oct". */
  marginLossText: string;
  /** The sum loss he gains, in dB, e.g. "0,30 dB". */
  sumLossText: string;
}

/** Brazilian decimal comma, the number of decimals asked for. */
export function ptNumber(value: number, decimals: number): string {
  const fixed = Number.isFinite(value) ? value : 0;
  // The API already formats; this is the same rule for the values the screen derives itself.
  return (Object.is(fixed, -0) ? 0 : fixed).toFixed(decimals).replace('.', ',');
}

/** A filter as the sheet writes it: family, slope and frequency. */
export function crossoverText(filter: Filter | null): string | null {
  if (!filter) return null;
  return `${filter.family} ${filter.slopeDbPerOctave} dB/oct · ${ptNumber(filter.frequencyHz, 0)} Hz`;
}

/** One sheet row as a line of the screen. */
export function toSheetLine(row: DspSheetRowDto): SheetLine {
  return {
    channelId: row.channelId,
    channelName: row.channelName,
    delayMsText: row.delayMsText || ptNumber(row.delayMs, 2),
    delayCmText: row.delayCmText || ptNumber(row.delayCm, 2),
    polarityDegrees: row.polarityDegrees,
    polarityText: `${row.polarityDegrees}°`,
    rotation: row.rotationDegrees === null
      ? { text: null, verified: false }
      : { text: `${ptNumber(row.rotationDegrees, 0)}°`, verified: true },
    allPass: row.allPass === null
      ? { text: null, verified: false }
      : {
          text: `All-pass ${row.allPass.order}ª ordem · ${ptNumber(row.allPass.frequencyHz, 0)} Hz · ` +
            `Q ${ptNumber(row.allPass.q, 3)}`,
          verified: true
        },
    highPass: { text: crossoverText(row.highPass), filter: row.highPass },
    lowPass: { text: crossoverText(row.lowPass), filter: row.lowPass },
    gainText: row.gainText || ptNumber(row.gainDb, 2)
  };
}

/** The sheet as one preset of the screen. */
export function toSheetPreset(sheet: DspSheetDto, kind: 'Driver' | 'Both'): SheetPreset {
  return {
    kind,
    title: kind === 'Driver' ? 'Preset 1 — Motorista' : 'Preset 2 — Ambos',
    lines: sheet.rows.map(toSheetLine)
  };
}

/** The driver's loss under "Ambos", from the solution's own loss entries. */
export function driverLossLines(
  loss: { junction: string; marginLossOct: number; sumLossDeltaDb: number }[] | null
): DriverLossLine[] {
  if (!loss) return [];
  return loss.map(entry => ({
    junction: entry.junction,
    marginLossText: `${ptNumber(entry.marginLossOct, 2)} oct`,
    sumLossText: `${ptNumber(entry.sumLossDeltaDb, 2)} dB`
  }));
}

/** The metrics that carry a reading, and the ones that say why they do not (Req. 21.10). */
export function sheetMetrics(sheet: DspSheetDto): { available: SheetMetricDto[]; unavailable: SheetMetricDto[] } {
  const available = sheet.context.metrics.filter(metric => metric.value !== null);
  const unavailable = sheet.context.metrics.filter(metric => metric.value === null);
  return { available, unavailable };
}

/** The metric with `key`, or null when the sheet carries none. */
export function metricOf(sheet: DspSheetDto, key: string): SheetMetricDto | null {
  return sheet.context.metrics.find(metric => metric.key === key) ?? null;
}

/** The suggestion for a file name: "folha-steg-motorista" or "folha-steg-ambos". */
export function sheetFileStem(kind: 'Driver' | 'Both'): string {
  return kind === 'Both' ? 'folha-steg-ambos' : 'folha-steg-motorista';
}

/** The media type of one of the export's files, by its extension (Req. 21.7). */
export function sheetFileMime(fileName: string): string {
  return fileName.toLowerCase().endsWith('.json') ? 'application/json' : 'text/csv';
}

/** Hands one of the export's files to the browser as a download. */
export function saveSheetFile(fileName: string, content: string): void {
  const url = URL.createObjectURL(new Blob([content], { type: sheetFileMime(fileName) }));
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName;
  anchor.click();
  URL.revokeObjectURL(url);
}