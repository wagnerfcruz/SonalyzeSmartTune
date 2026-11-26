import { COLORS } from '../measurement/types';
import type { MeasurementRecord } from '../measurement/types';

/**
 * The shape `GET /api/measure/sessions` and `POST /api/measure` return. It is deliberately loose: the backend is the
 * source of truth for the curves, and this module's job is to carry them across unchanged, nulls included.
 */
export interface MeasurementDto {
  id?: string;
  name?: string;
  impulse?: unknown;
  magnitude?: unknown;
  coherence?: unknown;
  phase?: unknown;
  phaseWrapped?: unknown;
  minimumPhase?: unknown;
  excessPhase?: unknown;
  groupDelay?: unknown;
  minimumGroupDelay?: unknown;
  excessGroupDelay?: unknown;
  envelope?: unknown;
  step?: unknown;
  peakMs?: number;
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
  sampleRate?: number;
}

/**
 * A DTO into the interface's record. The curves are passed through as they arrived, so a `null` the backend sent stays a
 * `null` here — this function never filters, re-rounds or re-samples a curve.
 *
 * The trace `id` is derived from the measurement id when there is one, so re-measuring the same channel keeps its colour
 * and its simulated delay instead of stacking a duplicate; the capture time is the fallback.
 */
export function toMeasurementRecord(dto: MeasurementDto, index: number): MeasurementRecord {
  return {
    id: index,
    measurementId: dto.id,
    name: dto.name || `Medição ${index + 1}`,
    impulse: asCurve(dto.impulse),
    magnitude: asCurve(dto.magnitude),
    coherence: asCurve(dto.coherence),
    phase: asCurve(dto.phase),
    phaseWrapped: asCurve(dto.phaseWrapped),
    minimumPhase: asCurve(dto.minimumPhase),
    excessPhase: asCurve(dto.excessPhase),
    groupDelay: asCurve(dto.groupDelay),
    minimumGroupDelay: asCurve(dto.minimumGroupDelay),
    excessGroupDelay: asCurve(dto.excessGroupDelay),
    envelope: asCurve(dto.envelope),
    step: asCurve(dto.step),
    peakMs: dto.peakMs ?? 0,
    acousticArrivalMs: dto.acousticArrivalMs,
    acousticDistanceMeters: dto.acousticDistanceMeters,
    polarityEstimate: dto.polarityEstimate,
    dominantBandLowHz: dto.dominantBandLowHz,
    dominantBandHighHz: dto.dominantBandHighHz,
    dominantBandCenterHz: dto.dominantBandCenterHz,
    hasCrosstalkArtifact: dto.hasCrosstalkArtifact,
    suggestedRole: dto.suggestedRole,
    suggestedSide: dto.suggestedSide,
    suggestedZone: dto.suggestedZone,
    isSyntheticDemo: Boolean(dto.isSyntheticDemo),
    micPeakDbfs: dto.micPeakDbfs,
    loopbackPeakDbfs: dto.loopbackPeakDbfs,
    clippingDetected: dto.clippingDetected,
    qualityWarnings: dto.qualityWarnings || [],
    sampleRate: dto.sampleRate || 48000,
    color: COLORS[index % COLORS.length],
    visible: true
  };
}

// A curve as the backend sent it. Only a non-array (or a missing field) becomes empty; every point is kept.
function asCurve(value: unknown): [number, number | null][] {
  return Array.isArray(value) ? (value as [number, number | null][]) : [];
}
