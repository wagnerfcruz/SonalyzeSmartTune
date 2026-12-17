import type { AcousticChartSpec, ChartSeries } from '../charts/option';
import { applyDelayToUnwrappedPhase, splitByCoherence, wrapWithBreaks } from '../charts/transforms';
import type { CurvePoint } from '../charts/transforms';
import { sampleTargetCurve } from '../measurement/targetCurves';
import type { SessionTargetCurve } from '../measurement/targetCurves';
import type { MeasurementRecord } from '../measurement/types';

/** Which family of curves the analysis chart shows. */
export type ChartView = 'spl' | 'phase' | 'gd' | 'ir';

/** Sub-view of the impulse chart. */
export type IrSubView = 'impulse' | 'etc' | 'step';

/** What the analysis chart is asked to draw. */
export interface ChartSpecInputs {
  history: MeasurementRecord[];
  chartView: ChartView;
  irSubView: IrSubView;
  simulations: Record<number, number>;
  wrapPhase: boolean;
  showMinPhase: boolean;
  showExcessPhase: boolean;
  showCoherence: boolean;
  targetCurve?: SessionTargetCurve | null;
  showTargetCurve?: boolean;
}

function medianReferenceAnchorDb(traces: readonly MeasurementRecord[]): number {
  const samples: number[] = [];
  for (const t of traces) {
    for (const [f, y] of t.magnitude) {
      if (f >= 450 && f <= 1200 && y !== null && Number.isFinite(y)) {
        samples.push(y);
      }
    }
  }
  if (samples.length === 0) return 0;
  samples.sort((a, b) => a - b);
  return samples[Math.floor(samples.length / 2)];
}

/**
 * The spec of the analysis chart. Pure: given the same traces and toggles it produces the same spec, so the chart is a
 * function of state and nothing else.
 *
 * The simulated delay is applied to the unwrapped phase and only then wrapped, so a wrapped view never carries a segment
 * across a wrap (Req. 6.9). With the coherence on, the stretches below γ² = 0.5 are drawn faded (Req. 6.7).
 */
export function buildAnalysisChartSpec(inputs: ChartSpecInputs): AcousticChartSpec {
  const {
    history,
    chartView,
    irSubView,
    simulations,
    wrapPhase,
    showMinPhase,
    showExcessPhase,
    showCoherence,
    targetCurve,
    showTargetCurve
  } = inputs;

  const visibleTraces = history.filter((h) => h.visible);
  const series: ChartSeries[] = [];

  if (chartView === 'spl') {
    visibleTraces.forEach((h) => {
      const split =
        showCoherence && h.coherence && h.coherence.length > 0
          ? splitByCoherence(h.magnitude, h.coherence)
          : null;

      if (split === null) {
        series.push({ id: `${h.id}-mag`, name: h.name, color: h.color, data: h.magnitude });
      } else {
        series.push({
          id: `${h.id}-mag`,
          name: h.name,
          color: h.color,
          data: split.bright
        });
        if (split.dim.some(([, y]) => y !== null)) {
          series.push({
            id: `${h.id}-mag-dim`,
            name: `${h.name} (γ² < 0,5)`,
            color: h.color,
            data: split.dim,
            opacity: 0.3
          });
        }
      }

      if (showCoherence && h.coherence && h.coherence.length > 0) {
        series.push({
          id: `${h.id}-coh`,
          name: `γ² ${h.name}`,
          color: h.color,
          data: h.coherence,
          yAxis: 'right',
          opacity: 0.55
        });
      }
    });

    if (showTargetCurve && targetCurve && visibleTraces.length > 0) {
      const anchorDb = medianReferenceAnchorDb(visibleTraces);
      series.push({
        id: 'target-curve',
        name: `Alvo: ${targetCurve.name}`,
        color: '#e879f9',
        dash: 'dashed',
        data: sampleTargetCurve(targetCurve, anchorDb)
      });
    }

    return { kind: 'magnitude', series, yLabel: 'SPL (dB)' };
  }

  if (chartView === 'phase') {
    visibleTraces.forEach((h) => {
      const delayMs = simulations[h.id] || 0;
      const delayed = applyDelayToUnwrappedPhase(h.phase, delayMs);
      const shape = (points: CurvePoint[]) => (wrapPhase ? wrapWithBreaks(points) : points);

      series.push({
        id: `${h.id}-phase`,
        name: `${h.name}${delayMs !== 0 ? ` (${delayMs > 0 ? '+' : ''}${delayMs.toFixed(2)}ms)` : ''}`,
        color: h.color,
        data: shape(delayed)
      });

      if (showMinPhase && h.minimumPhase && h.minimumPhase.length > 0) {
        series.push({
          id: `${h.id}-min`,
          name: `MinPhase ${h.name}`,
          color: h.color,
          data: h.minimumPhase,
          dash: 'dashed',
          opacity: 0.7
        });
      }

      if (showExcessPhase && h.excessPhase && h.excessPhase.length > 0) {
        series.push({
          id: `${h.id}-excess`,
          name: `ExcessPhase ${h.name}`,
          color: h.color,
          data: h.excessPhase,
          dash: 'dotted',
          opacity: 0.8
        });
      }
    });

    return {
      kind: 'phase',
      series,
      yLabel: wrapPhase ? 'Fase embrulhada (°)' : 'Fase FDW (°)'
    };
  }

  if (chartView === 'gd') {
    visibleTraces.forEach((h) => {
      if (h.groupDelay && h.groupDelay.length > 0) {
        series.push({ id: `${h.id}-gd`, name: `GD ${h.name}`, color: h.color, data: h.groupDelay });
      }
      if (showMinPhase && h.minimumGroupDelay && h.minimumGroupDelay.length > 0) {
        series.push({
          id: `${h.id}-mingd`,
          name: `Min GD ${h.name}`,
          color: h.color,
          data: h.minimumGroupDelay,
          dash: 'dashed'
        });
      }
      if (showExcessPhase && h.excessGroupDelay && h.excessGroupDelay.length > 0) {
        series.push({
          id: `${h.id}-excessgd`,
          name: `Excess GD ${h.name}`,
          color: h.color,
          data: h.excessGroupDelay,
          dash: 'dotted'
        });
      }
    });

    return { kind: 'groupDelay', series, yLabel: 'Group Delay (ms)' };
  }

  // Impulse / ETC / Step Response
  visibleTraces.forEach((h) => {
    const delayMs = simulations[h.id] || 0;
    const rawCurve =
      irSubView === 'etc' && h.envelope && h.envelope.length > 0
        ? h.envelope
        : irSubView === 'step' && h.step && h.step.length > 0
          ? h.step
          : h.impulse;

    // A simulated delay moves the impulse on the time axis; the values themselves are untouched.
    const shifted: CurvePoint[] =
      delayMs === 0 ? rawCurve : rawCurve.map(([t, y]): CurvePoint => [t + delayMs, y]);

    series.push({
      id: `${h.id}-ir`,
      name: `${h.name}${delayMs !== 0 ? ` (+${delayMs.toFixed(2)}ms)` : ''}`,
      color: h.color,
      data: shifted
    });
  });

  return {
    kind: 'impulse',
    series,
    refMs: visibleTraces[0]?.peakMs ?? null,
    yLabel:
      irSubView === 'etc' ? 'ETC Envelope (dB)' : irSubView === 'step' ? 'Step Response' : 'Amplitude (%)',
    xRangeMs: irSubView === 'etc' || irSubView === 'step' ? [-25, 180] : [-5, 35]
  };
}
