/**
 * The sweep settings the Medir area edits, and the request body they become.
 *
 * Kept as data rather than as component state so a test can assert on the body the backend receives without rendering.
 */

/** Everything the sweep request needs, in the units the fields show. */
export interface SweepSettings {
  /** Samples per sweep, as text because it comes from a `<select>` of fixed sizes. */
  sweepLength: string;
  /** Repetitions; 2 or more lets the backend compute a real γ² between frames. */
  sweepCount: number;
  /** Digital level of the sweep, in dBFS. */
  sweepLevelDbfs: number;
  lowFreq: number;
  highFreq: number;
  hpfType: string;
  hpfFreq: number;
  hpfSlope: string;
}

/** The starting values: a 256k sweep at full scale with no protection filter. */
export const DEFAULT_SWEEP_SETTINGS: SweepSettings = {
  sweepLength: '262144',
  sweepCount: 1,
  sweepLevelDbfs: 0,
  lowFreq: 20,
  highFreq: 20000,
  hpfType: 'Off',
  hpfFreq: 80,
  hpfSlope: '24'
};

/** The audio device selection, in one object. */
export interface AudioSelection {
  inDevice: number;
  outDevice: number;
  micChan: number;
  loopChan: number;
  outChan: number;
  sampleRate: number;
}

/**
 * The body of `POST /api/measure` and `POST /api/measure/check-level`. The channel's role, side and zone come from the
 * guided sequence, so the backend can name and place the capture without the user typing them.
 */
export function buildCaptureRequest(
  settings: SweepSettings,
  audio: AudioSelection,
  channel: { name: string; role: string; side: string; zone: string },
): Record<string, unknown> {
  return {
    Name: channel.name,
    SuggestedRole: channel.role || undefined,
    SuggestedSide: channel.side || undefined,
    SuggestedZone: channel.zone || undefined,
    SweepLength: Number(settings.sweepLength),
    SweepCount: settings.sweepCount,
    SweepLevelDbfs: settings.sweepLevelDbfs,
    LowFrequencyHz: settings.lowFreq,
    HighFrequencyHz: settings.highFreq,
    ProtectiveHpfKind: settings.hpfType,
    ProtectiveHpfFreqHz: settings.hpfFreq,
    ProtectiveHpfSlope: Number(settings.hpfSlope),
    InputDeviceId: audio.inDevice,
    OutputDeviceId: audio.outDevice,
    MicChannel: audio.micChan,
    // A channel of −1 is an explicit "no loopback", which the API reads as a null channel.
    LoopbackChannel: audio.loopChan === -1 ? null : audio.loopChan,
    OutputChannel: audio.outChan,
    SampleRate: audio.sampleRate
  };
}
