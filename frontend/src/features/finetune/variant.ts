import type { ChannelConfig } from '../../api/types';
import { delayMsOf, maxDelayTicks } from './deviceGridInput';
import type { DelayGrid } from './deviceGridInput';

/**
 * The fine tune's own convention, in one place (Req. 22.1, 22.3, 22.7): `frontShiftTicks` is the ADDITIONAL delay on top
 * of the configuration under test, never the block's whole delay.
 *
 * Reading it as the whole delay is what made the tool disagree with the version it was editing: a base version with
 * 2,00 ms on the left midbass and 3,00 ms on the right evaluated its initial position at 0,00/0,00, and the variant it
 * saved carried those zeroes over the real delays — along with a front block rebuilt from the shift alone, which dropped
 * the crossover, the declared PEQ bank and the individual gains.
 */

/** The base channel of one role, or null when the base version does not have it. */
export function baseChannel(base: readonly ChannelConfig[] | null | undefined, channelId: string): ChannelConfig | null {
  return base?.find(channel => channel.channelId === channelId) ?? null;
}

/** True when the three channels the variant is recorded with are all in the base version. */
export function hasBaseChannels(
  base: readonly ChannelConfig[] | null | undefined,
  channelIds: { sub: string; left: string; right: string } | null
): boolean {
  return channelIds !== null &&
    baseChannel(base, channelIds.sub) !== null &&
    baseChannel(base, channelIds.left) !== null &&
    baseChannel(base, channelIds.right) !== null;
}

/** The largest delay the base version's front block already dials, in ticks: the budget the additional shift adds to. */
export function largestBaseTicks(
  base: readonly ChannelConfig[] | null | undefined,
  channelIds: { left: string; right: string } | null,
  grid: DelayGrid
): number {
  if (channelIds === null) return 0;
  const left = baseChannel(base, channelIds.left)?.delayMs ?? 0;
  const right = baseChannel(base, channelIds.right)?.delayMs ?? 0;
  return Math.max(Math.round(left / grid.delayStepMs), Math.round(right / grid.delayStepMs));
}

/**
 * The largest ADDITIONAL tick the device takes: the ceiling less the delay the front block already dials. A base at
 * 19,80 ms on one side leaves only 0,20 ms of additional shift, and a position above that would take the side past the
 * ceiling — which the engine refuses, so the control must not offer it.
 */
export function additionalCeilingTicks(
  base: readonly ChannelConfig[] | null | undefined,
  channelIds: { left: string; right: string } | null,
  grid: DelayGrid
): number {
  return Math.max(0, maxDelayTicks(grid) - largestBaseTicks(base, channelIds, grid));
}

/**
 * The total delay a side dials at an additional shift: the base's own delay plus the shift, on the device's grid. This
 * is what the variant records and what the engine is asked to score.
 */
export function totalDelayMs(baseMs: number, additionalTicks: number, grid: DelayGrid): number {
  const baseTicks = Math.round(baseMs / grid.delayStepMs);
  return delayMsOf(baseTicks + additionalTicks, grid);
}

/**
 * The ADDITIONAL ticks that reach a total delay the correlation read: the reading is the block's whole delay, so the
 * base's own delay is taken out once. A reading of 2,00 ms for a side that already dials 2,00 ms is zero additional
 * ticks, and the side keeps the delay it has.
 */
export function additionalTicksFromTotal(totalTicks: number, baseMs: number, grid: DelayGrid): number {
  return Math.round(totalTicks - Math.round(baseMs / grid.delayStepMs));
}

/**
 * The channels the variant is recorded with: the base version's own, with ONLY the controls the tool edits changed —
 * the subwoofer's polarity, rotation and level, and the front's additional shift added to each side's own delay.
 *
 * Everything the tool does not edit survives untouched: the crossovers, the declared PEQ bank, the all-pass, the
 * declared-filters flag, and the gain and polarity of each side. A null base is refused rather than replaced by an
 * empty configuration, because an empty configuration is a car with no crossover at all.
 */
export function variantChannels(input: {
  base: readonly ChannelConfig[] | null | undefined;
  channelIds: { sub: string; left: string; right: string } | null;
  grid: DelayGrid & GainGrid;
  additionalTicks: number;
  subInvert: boolean;
  rotationDegrees: number | null;
  /** The gains the engine realized for the dialled level; null keeps each channel's own gain. */
  subGainDb?: number | null;
  frontGainDb?: number | null;
  /** True once the user moved the level control: only then may the tool overwrite a channel's gain. */
  levelEdited: boolean;
}): ChannelConfig[] | null {
  const { base, channelIds, grid, additionalTicks, subInvert, rotationDegrees } = input;
  if (channelIds === null || !hasBaseChannels(base, channelIds)) {
    return null;
  }

  const sub = baseChannel(base, channelIds.sub)!;
  const left = baseChannel(base, channelIds.left)!;
  const right = baseChannel(base, channelIds.right)!;

  // The level is the subwoofer's RELATIVE level. The gains the engine realized are applied only when the user moved that
  // control: before that the base's own gains are what the version dials, and rewriting them would change a setting
  // nobody touched.
  //
  // The engine's `frontGainDb` is the front's gain in ITS model, where both sides start at 0 dB — so it is a DELTA, not a
  // value. Writing it over both channels made the two midbasses dial the same gain, and a base balanced at −2,5 dB on the
  // left and −4,0 dB on the right came out as −3,0/−3,0. The delta is applied to each side's own gain instead, so the
  // difference the user balanced survives the level change.
  const frontDeltaDb = input.levelEdited ? input.frontGainDb ?? 0 : null;

  return [
    { ...sub, gainDb: input.levelEdited ? input.subGainDb ?? sub.gainDb : sub.gainDb, invert: subInvert, rotationDegrees },
    {
      ...left,
      delayMs: totalDelayMs(left.delayMs, additionalTicks, grid),
      gainDb: frontDeltaDb === null ? left.gainDb : shiftedGainDb(left.gainDb, frontDeltaDb, grid)
    },
    {
      ...right,
      delayMs: totalDelayMs(right.delayMs, additionalTicks, grid),
      gainDb: frontDeltaDb === null ? right.gainDb : shiftedGainDb(right.gainDb, frontDeltaDb, grid)
    }
  ];
}

/** True when the dialled level is one the profile's gain grid offers; used to keep the control honest. */
export function levelIsOnGrid(levelDb: number, grid: { gainStepDb: number }): boolean {
  return Number.isFinite(levelDb) && Math.abs(levelDb - Math.round(levelDb / grid.gainStepDb) * grid.gainStepDb) <= 1e-9;
}

/** The gain grid the profile declares, as the level control and the variant's own gains read it. */
export interface GainGrid {
  gainMinDb: number;
  gainMaxDb: number;
  gainStepDb: number;
}

/**
 * A channel's gain after the level control moved: its OWN gain shifted by the front's delta, quantized to the profile's
 * step and kept inside its range.
 *
 * The engine's `frontGainDb` is the front's gain in ITS model, where both sides start at 0 dB. Writing it over both
 * channels made the two midbasses dial the same gain — a base with −2,5 dB on the left and −4,0 dB on the right came out
 * as −3,0/−3,0 — which is a car whose sides nobody balanced. The delta is what the level control actually asks for, so it
 * is applied to each side's own gain and the difference between them survives.
 */
export function shiftedGainDb(baseGainDb: number, frontGainDb: number, grid: GainGrid): number {
  const shifted = baseGainDb + frontGainDb;
  const steps = Math.round(shifted / grid.gainStepDb);
  const quantized = Math.min(grid.gainMaxDb, Math.max(grid.gainMinDb, steps * grid.gainStepDb));
  const rounded = Number(quantized.toFixed(6));
  return rounded === 0 ? 0 : rounded;
}
