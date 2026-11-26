import type { CurvePoint } from '../charts/transforms';

/**
 * One measured channel as the interface holds it: the curves the backend sent plus the display state of the trace.
 * `CurvePoint[]` is the backend's own shape — `[frequency or time, value | null]` — so a band nothing was measured in
 * stays a null point instead of disappearing.
 */
export type MeasurementRecord = {
  id: number;
  measurementId?: string;
  name: string;
  impulse: CurvePoint[];
  magnitude: CurvePoint[];
  coherence?: CurvePoint[];
  phase: CurvePoint[];
  phaseWrapped?: CurvePoint[];
  minimumPhase?: CurvePoint[];
  excessPhase?: CurvePoint[];
  groupDelay?: CurvePoint[];
  minimumGroupDelay?: CurvePoint[];
  excessGroupDelay?: CurvePoint[];
  envelope?: CurvePoint[];
  step?: CurvePoint[];
  peakMs: number;
  acousticArrivalMs?: number;
  acousticDistanceMeters?: number;
  polarityEstimate?: string;
  dominantBandLowHz?: number;
  dominantBandHighHz?: number;
  dominantBandCenterHz?: number;
  hasCrosstalkArtifact?: boolean;
  suggestedRole?: string;
  suggestedSide?: string;
  suggestedZone?: string;
  isSyntheticDemo?: boolean;
  micPeakDbfs?: number;
  loopbackPeakDbfs?: number;
  clippingDetected?: boolean;
  qualityWarnings?: string[];
  sampleRate: number;
  color: string;
  visible: boolean;
};

/** Trace colours, assigned in order so two traces of one session are never the same hue side by side. */
export const COLORS = [
  '#FF4081',
  '#00E5FF',
  '#FFD740',
  '#69F0AE',
  '#FF6E40',
  '#B388FF',
  '#40C4FF',
  '#EEFF41',
  '#FF8A80',
  '#64FFDA'
];
