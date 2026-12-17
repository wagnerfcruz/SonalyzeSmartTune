/**
 * The single ECharts option builder of the acoustic chart (design A4, Req. 6.1–6.8).
 *
 * Every frequency and time chart of the app goes through `buildAcousticOption`, so the look and the reading aids (dark
 * ground, 1.75 px lines, straight segments, breaks at nulls, crosshair value boxes, selectable legend, zoom with
 * restore, coherence on the right axis, impulse markers) are defined once instead of drifting per component.
 */

import { impulseMarkers } from './transforms';
import type { CurvePoint } from './transforms';

/** Tokens shared with `src/styles/tokens.css`; kept here too so the option builder has no CSS dependency. */
export const chartTokens = {
  background: '#141414',
  surface: '#1e1e1e',
  gridMajor: '#2b2b2b',
  gridMinor: '#212121',
  text: '#cfcfcf',
  textDim: '#8a8a8a',
  accent: '#00bcd4',
  ok: '#00e676',
  warn: '#ffb74d',
  fail: '#ff5252',
  lineWidth: 2,
} as const;

/** Colours for series picked by index, so a chart of N curves never repeats a hue early. */
export const seriesPalette: readonly string[] = [
  '#00bcd4',
  '#00e676',
  '#ffb74d',
  '#ab47bc',
  '#29b6f6',
  '#ec407a',
  '#ffee58',
  '#26a69a',
  '#8bc34a',
  '#ff8a65',
];

/** What a chart is showing; decides the X axis and the Y label. */
export type AcousticChartKind =
  | 'magnitude'
  | 'phase'
  | 'groupDelay'
  | 'impulse'
  | 'distortion'
  | 'filteredIr'
  | 'sum';

/** One drawn curve. */
export interface ChartSeries {
  /** Stable id, used as the ECharts series id so a redraw keeps each series' visibility. */
  id: string;
  name: string;
  color: string;
  data: CurvePoint[];
  /** Right axis (coherence, 0–1); left when omitted. */
  yAxis?: 'left' | 'right';
  dash?: 'solid' | 'dashed' | 'dotted';
  /** 0–1; below 1 for the faded stretches. */
  opacity?: number;
  /** `line` draws straight segments with null breaks; `scatter` marks single arrivals. */
  type?: 'line' | 'scatter';
  /** Scatter symbol, e.g. `circle` or `triangle`. */
  symbol?: string;
  symbolSize?: number;
}

export interface AcousticChartSpec {
  kind: AcousticChartKind;
  series: ChartSeries[];
  /** Coherence of the measured curve, drawn on the right axis when present (Req. 6.7). */
  coherence?: CurvePoint[];
  /** Reference of the impulse view, in ms, for the "Ref" marker (Req. 6.8). */
  refMs?: number | null;
  yLabel: string;
  /** X range of the frequency axis; 20 Hz–20 kHz when omitted. */
  xRangeHz?: [number, number];
  /** X range of the time axis, in ms. */
  xRangeMs?: [number, number];
}

/** The subset of the ECharts option this module produces, typed loosely so the tests do not depend on ECharts' types. */
export interface AcousticOption {
  backgroundColor: string;
  animation: boolean;
  grid: Record<string, unknown>;
  tooltip: Record<string, unknown>;
  legend: Record<string, unknown>;
  toolbox: Record<string, unknown>;
  dataZoom: Record<string, unknown>[];
  xAxis: Record<string, unknown>;
  yAxis: Record<string, unknown>[];
  series: Record<string, unknown>[];
}

const LOG_AXIS_DEFAULTS = {
  type: 'log',
  logBase: 10,
  axisLine: { lineStyle: { color: chartTokens.textDim } },
  axisLabel: { color: chartTokens.textDim, formatter: '{value}' },
  minorTick: { show: true, splitNumber: 5 },
  minorSplitLine: { show: true, lineStyle: { color: chartTokens.gridMinor } },
} as const;

/**
 * Builds the option of one chart. The result is deterministic for a given spec, so tests can assert on it directly.
 */
export function buildAcousticOption(spec: AcousticChartSpec): AcousticOption {
  const isTimeAxis = spec.kind === 'impulse' || spec.kind === 'filteredIr';
  const hasRightAxis = spec.series.some((s) => s.yAxis === 'right') || (spec.coherence?.length ?? 0) > 0;

  const series: Record<string, unknown>[] = spec.series.map((s) => {
    const isScatter = s.type === 'scatter';
    return {
      id: s.id,
      name: s.name,
      type: isScatter ? 'scatter' : 'line',
      yAxisIndex: s.yAxis === 'right' ? 1 : 0,
      data: toPairs(s.data),
      showSymbol: isScatter,
      symbol: s.symbol ?? (isScatter ? 'circle' : 'none'),
      symbolSize: s.symbolSize ?? 8,
      // Straight segments between received points, and a real break at every null (Req. 6.2, 6.3).
      smooth: false,
      connectNulls: false,
      step: false,
      sampling: false,
      clip: true,
      lineStyle: {
        width: chartTokens.lineWidth,
        color: s.color,
        type: s.dash ?? 'solid',
        opacity: s.opacity ?? 1,
        cap: 'round',
        join: 'round',
      },
      itemStyle: { color: s.color, opacity: s.opacity ?? 1 },
      emphasis: { focus: 'series' },
    };
  });

  if ((spec.coherence?.length ?? 0) > 0) {
    series.push({
      id: 'coherence',
      name: 'Coerência γ²',
      type: 'line',
      yAxisIndex: hasRightAxis ? 1 : 0,
      data: toPairs(spec.coherence!),
      showSymbol: false,
      symbol: 'none',
      smooth: false,
      connectNulls: false,
      lineStyle: {
        width: 1,
        color: chartTokens.textDim,
        type: 'dotted',
      },
      itemStyle: { color: chartTokens.textDim },
    });
  }

  if (spec.kind === 'impulse' || spec.refMs !== undefined) {
    const markers = impulseMarkers(spec.refMs ?? null);
    const first = series[0];
    if (first) {
      first.markLine = {
        silent: true,
        symbol: 'none',
        data: markers.map((m) => ({
          name: m.name,
          xAxis: m.xMs,
          lineStyle: { color: m.kind === 'warn' ? chartTokens.warn : chartTokens.accent, width: 1, type: 'dashed' },
          label: {
            formatter: m.name,
            position: 'insideEndTop',
            rotate: 0,
            distance: [6, 6],
            color: chartTokens.text,
            backgroundColor: chartTokens.background,
            padding: [2, 4]
          },
        })),
      };
    }
  }

  return {
    backgroundColor: chartTokens.background,
    // Animated redraws make a live readout hard to follow; the chart is static per measurement.
    animation: false,
    grid: { left: 56, right: hasRightAxis ? 56 : 18, top: 38, bottom: 58, containLabel: false },
    tooltip: {
      trigger: 'axis',
      axisPointer: {
        type: 'cross',
        label: { show: true, backgroundColor: chartTokens.accent, color: '#101010' },
        crossStyle: { color: chartTokens.textDim },
      },
      backgroundColor: chartTokens.surface,
      borderColor: chartTokens.gridMajor,
      textStyle: { color: chartTokens.text, fontSize: 11 },
      valueFormatter: (value: unknown) => (value === null || value === undefined ? '—' : String(value)),
    },
    legend: {
      bottom: 4,
      type: 'scroll',
      textStyle: { color: chartTokens.textDim, fontSize: 10 },
      // Clicking a legend entry hides and shows that series (Req. 6.5).
      selectedMode: true,
      data: series
        .filter((s) => !String(s.id ?? '').endsWith('-below'))
        .map((s) => s.name as string),
    },
    toolbox: {
      right: hasRightAxis ? 58 : 12,
      top: 2,
      iconStyle: { borderColor: chartTokens.textDim },
      feature: {
        dataZoom: { yAxisIndex: 'none', title: { zoom: 'Zoom', back: 'Voltar' } },
        restore: { title: 'Restaurar' },
      },
    },
    dataZoom: [
      { type: 'inside', xAxisIndex: 0, filterMode: 'none' },
      { type: 'inside', yAxisIndex: 0, filterMode: 'none' },
    ],
    xAxis: isTimeAxis ? timeAxis(spec) : frequencyAxis(spec),
    yAxis: hasRightAxis
      ? [leftAxis(spec), spec.kind === 'distortion' ? distortionRightAxis() : coherenceAxis()]
      : [leftAxis(spec)],
    series,
  };
}

function frequencyAxis(spec: AcousticChartSpec): Record<string, unknown> {
  const [min, max] = spec.xRangeHz ?? [20, 20000];
  return {
    ...LOG_AXIS_DEFAULTS,
    min,
    max,
    name: 'Hz',
    nameTextStyle: { color: chartTokens.textDim },
    axisPointer: { label: { show: true } },
    splitLine: { show: true, lineStyle: { color: chartTokens.gridMajor } },
  };
}

function timeAxis(spec: AcousticChartSpec): Record<string, unknown> {
  const [min, max] = spec.xRangeMs ?? [-20, 180];
  return {
    type: 'value',
    min,
    max,
    name: 'ms',
    nameTextStyle: { color: chartTokens.textDim },
    axisLine: { lineStyle: { color: chartTokens.textDim } },
    axisLabel: { color: chartTokens.textDim },
    minorTick: { show: true, splitNumber: 5 },
    minorSplitLine: { show: true, lineStyle: { color: chartTokens.gridMinor } },
    axisPointer: { label: { show: true } },
    splitLine: { show: true, lineStyle: { color: chartTokens.gridMajor } },
  };
}

function leftAxis(spec: AcousticChartSpec): Record<string, unknown> {
  return {
    type: 'value',
    name: spec.yLabel,
    nameGap: 24,
    nameTextStyle: { color: chartTokens.textDim, align: 'left', padding: [0, 0, 0, -42] },
    axisLine: { lineStyle: { color: chartTokens.textDim } },
    axisLabel: { color: chartTokens.textDim },
    minorTick: { show: true, splitNumber: 5 },
    minorSplitLine: { show: true, lineStyle: { color: chartTokens.gridMinor } },
    axisPointer: { label: { show: true } },
    splitLine: { show: true, lineStyle: { color: chartTokens.gridMajor } },
  };
}

function coherenceAxis(): Record<string, unknown> {
  return {
    type: 'value',
    name: 'γ²',
    nameTextStyle: { color: chartTokens.accent },
    min: 0,
    max: 1,
    axisLine: { lineStyle: { color: chartTokens.accent } },
    axisLabel: { color: chartTokens.accent },
    splitLine: { show: false },
    axisPointer: { label: { show: true } },
  };
}

function distortionRightAxis(): Record<string, unknown> {
  return {
    type: 'value',
    name: 'Fundamental (dB)',
    nameGap: 18,
    nameTextStyle: { color: '#d97706' },
    axisLine: { lineStyle: { color: '#d97706' } },
    axisLabel: { color: '#d97706' },
    splitLine: { show: false },
    axisPointer: { label: { show: true } },
  };
}

// ECharts reads `[x, null]` as "no data here" and breaks the line, which is exactly the null contract (Req. 6.3).
function toPairs(points: CurvePoint[]): Array<[number, number | null]> {
  return points.map(([x, y]) => [x, y] as [number, number | null]);
}
