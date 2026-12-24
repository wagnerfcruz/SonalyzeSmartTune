import type { MeasurementRecord } from '../../measurement/types';

const DEFAULT_MAX_DELAY_MS = 20;

/** What the device accepts as an output delay; the wide default stands only while no profile was read. */
export interface DelayLimits { maxDelayMs: number; delayStepMs: number }
export const DEFAULT_LIMITS: DelayLimits = { maxDelayMs: DEFAULT_MAX_DELAY_MS, delayStepMs: 0 };

export function clampDelay(delayMs: number, limits: DelayLimits): number {
  const stepped = limits.delayStepMs > 0 ? Math.round(delayMs / limits.delayStepMs) * limits.delayStepMs : delayMs;
  return Math.max(0, Math.min(limits.maxDelayMs, Number(stepped.toFixed(2))));
}

export function channelIdentity(record: MeasurementRecord): { role: string; side: 'Left' | 'Right' | 'Mono'; zone: string } {
  const name = record.name.toUpperCase();
  const suggested = (record.suggestedRole ?? '').toLowerCase();
  const is = (word: string, code: RegExp) => suggested ? suggested.includes(word) : code.test(name);
  const role = is('sub', /SUB/) ? 'Subwoofer' : is('midbass', /MB|MIDBASS/) ? 'Midbass'
    : is('tweeter', /TW/) ? 'Tweeter' : is('midrange', /MR|MID/) ? 'Midrange' : record.suggestedRole ?? 'Fullrange';
  const hint = record.suggestedSide ?? '';
  const side = role === 'Subwoofer' || /^(Mono|Center|Sub)$/i.test(hint) ? 'Mono'
    : /^(R|Right)$/i.test(hint) || (!hint && /(MB|MR|TW)R|RIGHT|DIREIT|\(R\)| R$/.test(name)) ? 'Right' : 'Left';
  const zone = role === 'Subwoofer' ? 'Sub' : /REAR|TRAS/.test(name) ? 'Rear' : 'Front';
  return { role, side, zone };
}

/** The crossovers to simulate per record id: none when the capture was already taken with the DSP filters on. */
export type Corners = Record<number, { highPassHz?: number; lowPassHz?: number }>;

export function buildAutoAlignRequest(history: readonly MeasurementRecord[], limits: DelayLimits, corners: Corners) {
  return {
    channels: history.map(record => {
      const { role, side, zone } = channelIdentity(record);
      return {
        id: String(record.id), name: record.name, measurementId: record.measurementId ?? null,
        role, side, zone, pairKey: `${zone}:${role.toLowerCase()}`, sampleRate: record.sampleRate || 48000,
        highPassHz: corners[record.id]?.highPassHz ?? null, lowPassHz: corners[record.id]?.lowPassHz ?? null,
        impulse: record.measurementId ? [] : record.impulse.filter((point): point is [number, number] => point[1] !== null)
      };
    }),
    tuneBothSides: true,
    // The impulse kept for display is normalized to its own peak: only a stored capture can say how loud a way is.
    balanceGains: history.every(record => Boolean(record.measurementId)),
    maxDelayMs: limits.maxDelayMs
  };
}

export interface AlignedChannel { id: number; delayMs: number; invert: boolean; gainDb: number }

/**
 * The engine's answer with the anchor moved to zero. Null when it was refused or left out a channel, so the caller never
 * applies half an alignment. `clipped` lists the ways that would need less delay than the device can give.
 */
export function readAutoAlign(
  data: unknown, history: readonly MeasurementRecord[], anchorId: number | null, limits: DelayLimits
): { channels: AlignedChannel[]; clipped: string[] } | null {
  const answer = data as { success?: boolean; channels?: { id: string; newDelayMs: number; newInvertPolarity: boolean; newGainDb: number }[] } | null;
  if (!answer?.success || !Array.isArray(answer.channels)) return null;
  const byId = new Map(answer.channels.map(channel => [channel.id, channel]));
  const offset = anchorId === null ? 0 : byId.get(String(anchorId))?.newDelayMs ?? NaN;
  const channels: AlignedChannel[] = [];
  const clipped: string[] = [];
  for (const record of history) {
    const channel = byId.get(String(record.id));
    if (!channel || !Number.isFinite(channel.newDelayMs - offset)) return null;
    const wanted = channel.newDelayMs - offset;
    if (wanted < -0.02 || wanted > limits.maxDelayMs + 0.02) clipped.push(record.name);
    channels.push({ id: record.id, delayMs: clampDelay(wanted, limits), invert: channel.newInvertPolarity, gainDb: channel.newGainDb });
  }
  return { channels, clipped };
}

/** Left minus right arrival of a pair of the same way, delays included; null when the other side was not measured. */
export function sideDeltaMs(
  record: MeasurementRecord, history: readonly MeasurementRecord[], delayOf: (id: number) => number
): number | null {
  const own = channelIdentity(record);
  if (own.side === 'Mono') return null;
  const other = history.find(item => {
    const identity = channelIdentity(item);
    return item.id !== record.id && identity.role === own.role && identity.zone === own.zone && identity.side !== own.side && identity.side !== 'Mono';
  });
  if (!other || !(record.peakMs > 0) || !(other.peakMs > 0)) return null;
  const delta = record.peakMs + delayOf(record.id) - other.peakMs - delayOf(other.id);
  return own.side === 'Left' ? delta : -delta;
}
