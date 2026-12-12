/**
 * The delay input of the fine-tune tool (Req. 22.1, Property 40).
 *
 * The device only takes delays on its own grid: on the STEG SS-DSP12, whole ticks of 0,01 ms from 0 to 20 ms. This
 * module is the one place that decides whether a typed value is one the device accepts, and what the control shows for
 * it — the backend's `DeviceGrid` and this module must agree, so the rule is stated once here in exact integer
 * arithmetic instead of being re-derived at every call site.
 */

/** The device's delay grid as the profile publishes it (`GET /api/profiles`, `Setup.profile.grid`). */
export interface DelayGrid {
  /** The step, in ms: 0,01 on the STEG SS-DSP12. */
  delayStepMs: number;
  /** The ceiling, in ms: 20 on the STEG SS-DSP12. */
  maxDelayMs: number;
}

/** What the input made of a typed value. */
export type DelayInput =
  | { accepted: true; ticks: number; valueMs: number; text: string }
  | { accepted: false; reason: string };

/** The number of decimal places the step writes exactly (0,01 → 2, 0,5 → 1, 1 → 0), or null for a step with no short
 * decimal form, such as a sample period. */
export function stepDecimals(stepMs: number): number | null {
  for (let places = 0; places <= 10; places += 1) {
    const rounded = Math.round(stepMs * 10 ** places) / 10 ** places;
    if (Math.abs(rounded - stepMs) <= stepMs * 1e-12) {
      return places;
    }
  }
  return null;
}

/** The largest tick the device takes: the last whole step at or below the ceiling. */
export function maxDelayTicks(grid: DelayGrid): number {
  return Math.floor(grid.maxDelayMs / grid.delayStepMs + 1e-9);
}

/** The delay of `ticks` steps, as the device shows it: exactly `ticks × step` in the step's own decimals. */
export function delayMsOf(ticks: number, grid: DelayGrid): number {
  const places = stepDecimals(grid.delayStepMs);
  const value = ticks * grid.delayStepMs;
  const rounded = places === null ? value : Number(value.toFixed(places));
  return rounded === 0 ? 0 : rounded;
}

/** Speed of sound in air at ~20 °C used for acoustic distance readouts (34,3 cm/ms). */
export const SPEED_OF_SOUND_CM_PER_MS = 34.3;

/** Acoustic distance equivalent of a delay in ms, rounded to 1 decimal place in cm. */
export function delayCmOfMs(ms: number): number {
  const cm = ms * SPEED_OF_SOUND_CM_PER_MS;
  return cm === 0 ? 0 : Number(cm.toFixed(1));
}

/** Formats an acoustic distance in Brazilian decimal style: "85,1 cm". */
export function formatDistanceCm(ms: number): string {
  return `${delayCmOfMs(ms).toFixed(1).replace('.', ',')} cm`;
}

/** The delay with the decimals the step shows: "1,38" for 138 ticks of 0,01 ms (Brazilian comma). */
export function formatDelayMs(ticks: number, grid: DelayGrid): string {
  const places = stepDecimals(grid.delayStepMs) ?? 3;
  return delayMsOf(ticks, grid).toFixed(places).replace('.', ',');
}

/** The tick nearest `ms`, ties away from zero — the backend's own rounding, restated. */
export function ticksNearest(ms: number, grid: DelayGrid): number {
  const quotient = ms / grid.delayStepMs;
  const floor = Math.floor(quotient);
  if (Math.abs(quotient - floor - 0.5) <= 1e-9) {
    return quotient > 0 ? floor + 1 : floor;
  }
  return Math.round(quotient) + 0;
}

/**
 * Parses a typed delay: a number or a text with a comma or a dot as the decimal separator. The value is ACCEPTED if and
 * only if it is exactly `k × step` for an integer k in [0, the ceiling] — a value between two steps is refused, never
 * silently snapped, because the tool's whole promise is that what the user sees is what the DSP dials (Req. 22.1).
 */
export function parseDelayInput(input: string | number, grid: DelayGrid): DelayInput {
  const text = typeof input === 'number' ? String(input) : input.trim();
  if (text === '') {
    return { accepted: false, reason: 'Digite um delay em ms.' };
  }

  // Only a plain decimal is a delay: no exponent, no unit, no grouping, and a comma or a dot but not both.
  if (!/^[+-]?(?:\d+(?:[.,]\d*)?|[.,]\d+)$/.test(text)) {
    return { accepted: false, reason: `'${text}' não é um número de milissegundos.` };
  }

  const normalized = text.replace(',', '.');
  const value = Number(normalized);
  if (!Number.isFinite(value)) {
    return { accepted: false, reason: `'${text}' não é um número finito de milissegundos.` };
  }
  if (value < 0) {
    return { accepted: false, reason: 'O delay não pode ser negativo.' };
  }

  const ceiling = delayMsOf(maxDelayTicks(grid), grid);
  if (value > ceiling + 1e-9) {
    return { accepted: false, reason: `O delay passa do teto de ${formatDelayMs(maxDelayTicks(grid), grid)} ms.` };
  }

  // On the grid: the quotient must be a whole number. The tolerance is far below one step, so a value a hair off due to
  // binary representation (1,38 typed as a double) is still the step it was typed as.
  const quotient = value / grid.delayStepMs;
  const ticks = Math.round(quotient);
  if (Math.abs(quotient - ticks) > 1e-6) {
    const places = stepDecimals(grid.delayStepMs) ?? 3;
    return {
      accepted: false,
      reason: `O delay precisa ser um passo de ${grid.delayStepMs.toFixed(places).replace('.', ',')} ms.`
    };
  }

  if (ticks < 0 || ticks > maxDelayTicks(grid)) {
    return { accepted: false, reason: 'O delay precisa ficar entre 0 e o teto do aparelho.' };
  }

  return { accepted: true, ticks, valueMs: delayMsOf(ticks, grid), text: formatDelayMs(ticks, grid) };
}

/** Clamps a tick to what the device takes, for the control's own stepping. */
export function clampTicks(ticks: number, grid: DelayGrid): number {
  const ceiling = maxDelayTicks(grid);
  return Math.min(ceiling, Math.max(0, Math.round(ticks)));
}

/** One mark drawn on the delay control: the candidates of the engine and the positions a Salto_de_Ciclo lands on. */
export interface DelayMark {
  ticks: number;
  /** `candidate` is one of the engine's candidates, `cycle` a whole-cycle position (Req. 22.2). */
  kind: 'candidate' | 'cycle';
  /** The mark's own label, in Portuguese. */
  label: string;
}

/**
 * The marks of the control, in tick order: the engine's candidates first at a given tick, so a position that is both a
 * candidate and a cycle skip is read as the candidate it is.
 */
export function delayMarks(
  candidates: readonly { ticks: number; label: string }[],
  cycles: readonly number[]
): DelayMark[] {
  const byTicks = new Map<number, DelayMark>();
  for (const cycle of cycles) {
    byTicks.set(cycle, { ticks: cycle, kind: 'cycle', label: 'Salto de ciclo' });
  }
  for (const candidate of candidates) {
    byTicks.set(candidate.ticks, { ticks: candidate.ticks, kind: 'candidate', label: candidate.label });
  }
  return [...byTicks.values()].sort((left, right) => left.ticks - right.ticks);
}