import { describe, expect, it } from 'vitest';
import { readFileSync, readdirSync, statSync } from 'node:fs';
import { join } from 'node:path';

import { buildAcousticOption, chartTokens } from './option';
import type { AcousticChartSpec } from './option';
import { impulseMarkers, wrapWithBreaks } from './transforms';
import type { CurvePoint } from './transforms';

/**
 * Example tests of `buildAcousticOption` (Req. 6.1–6.6, 6.8, 6.10). The properties of the transforms are in
 * `transforms.test.ts`.
 */
describe('buildAcousticOption', () => {
  const curve: CurvePoint[] = [
    [20, 60],
    [100, 70],
    [1000, 80],
    [10000, 75],
  ];

  function magnitudeSpec(overrides: Partial<AcousticChartSpec> = {}): AcousticChartSpec {
    return {
      kind: 'magnitude',
      series: [{ id: 'a', name: 'Canal A', color: '#00bcd4', data: curve }],
      yLabel: 'SPL (dB)',
      ...overrides,
    };
  }

  it('draws straight segments with a real break at every null (Req. 6.2, 6.3)', () => {
    const option = buildAcousticOption(magnitudeSpec());
    const series = option.series[0] as Record<string, unknown>;

    expect(series.smooth).toBe(false);
    expect(series.connectNulls).toBe(false);
    expect(series.showSymbol).toBe(false);
    expect(series.data).toEqual([
      [20, 60],
      [100, 70],
      [1000, 80],
      [10000, 75],
    ]);
  });

  it('keeps a null in the series data instead of dropping the point', () => {
    const withNull: CurvePoint[] = [
      [20, 60],
      [100, null],
      [1000, 80],
    ];
    const option = buildAcousticOption(
      magnitudeSpec({ series: [{ id: 'a', name: 'A', color: '#00bcd4', data: withNull }] }),
    );

    expect((option.series[0] as Record<string, unknown>).data).toEqual([
      [20, 60],
      [100, null],
      [1000, 80],
    ]);
  });

  it('uses 1.5 to 2 px lines on a dark ground with major and minor grids (Req. 6.1)', () => {
    const option = buildAcousticOption(magnitudeSpec());
    const lineStyle = (option.series[0] as Record<string, unknown>).lineStyle as Record<string, unknown>;

    expect(chartTokens.lineWidth).toBeGreaterThanOrEqual(1.5);
    expect(chartTokens.lineWidth).toBeLessThanOrEqual(2);
    expect(lineStyle.width).toBe(chartTokens.lineWidth);

    expect(option.backgroundColor).toBe(chartTokens.background);
    // The background is dark: every channel is low.
    expect(luminance(option.backgroundColor)).toBeLessThan(0.2);

    const xAxis = option.xAxis as Record<string, unknown>;
    expect((xAxis.splitLine as Record<string, unknown>).show).toBe(true);
    expect((xAxis.minorSplitLine as Record<string, unknown>).show).toBe(true);
    expect((xAxis.minorTick as Record<string, unknown>).show).toBe(true);
  });

  it('shows crosshair value boxes on both axes (Req. 6.4)', () => {
    const option = buildAcousticOption(magnitudeSpec());
    const pointer = option.tooltip.axisPointer as Record<string, unknown>;

    expect(option.tooltip.trigger).toBe('axis');
    expect(pointer.type).toBe('cross');
    expect((pointer.label as Record<string, unknown>).show).toBe(true);

    expect((option.xAxis as Record<string, unknown>).axisPointer).toBeDefined();
    for (const axis of option.yAxis) {
      expect((axis as Record<string, unknown>).axisPointer).toBeDefined();
    }
  });

  it('lets the legend hide and show each series (Req. 6.5)', () => {
    const option = buildAcousticOption(
      magnitudeSpec({
        series: [
          { id: 'a', name: 'Canal A', color: '#00bcd4', data: curve },
          { id: 'b', name: 'Canal B', color: '#00e676', data: curve },
        ],
      }),
    );

    expect(option.legend.selectedMode).toBe(true);
    expect(option.legend.type).toBe('scroll');
    expect(option.legend.data).toEqual(['Canal A', 'Canal B']);
  });

  it('offers zoom and a restore command (Req. 6.6)', () => {
    const option = buildAcousticOption(magnitudeSpec());
    const feature = option.toolbox.feature as Record<string, unknown>;

    expect(option.dataZoom.length).toBeGreaterThan(0);
    expect(feature.restore).toBeDefined();
    expect(feature.dataZoom).toBeDefined();
  });

  it('puts the coherence on a 0–1 right axis (Req. 6.7)', () => {
    const coherence: CurvePoint[] = [
      [20, 0.9],
      [100, 0.4],
      [1000, 0.95],
    ];
    const option = buildAcousticOption(magnitudeSpec({ coherence }));

    expect(option.yAxis).toHaveLength(2);
    const right = option.yAxis[1] as Record<string, unknown>;
    expect(right.min).toBe(0);
    expect(right.max).toBe(1);

    const coherenceSeries = option.series.find((s) => (s as Record<string, unknown>).id === 'coherence');
    expect(coherenceSeries).toBeDefined();
    expect((coherenceSeries as Record<string, unknown>).yAxisIndex).toBe(1);
  });

  it('marks "T" at 0 ms and "Ref" at the reference on the impulse view (Req. 6.8)', () => {
    const spec: AcousticChartSpec = {
      kind: 'impulse',
      series: [{ id: 'ir', name: 'Impulso', color: '#00bcd4', data: [[-20, 0], [0, 100], [20, 5]] }],
      refMs: 1.38,
      yLabel: 'Amplitude (%)',
    };
    const option = buildAcousticOption(spec);
    const markLine = (option.series[0] as Record<string, unknown>).markLine as Record<string, unknown>;
    const data = markLine.data as Array<Record<string, unknown>>;

    expect(data).toHaveLength(2);
    expect(data[0].name).toBe('T');
    expect(data[0].xAxis).toBe(0);
    expect(data[1].name).toBe('Ref');
    expect(data[1].xAxis).toBe(1.38);

    // The X axis of the impulse view is a value axis in ms.
    const xAxis = option.xAxis as Record<string, unknown>;
    expect(xAxis.type).toBe('value');
    expect(xAxis.name).toBe('ms');
  });

  it('omits "Ref" when it coincides with T', () => {
    expect(impulseMarkers(null)).toHaveLength(1);
    expect(impulseMarkers(0)).toHaveLength(1);
    expect(impulseMarkers(0.5)).toHaveLength(2);
  });

  it('uses a log frequency axis from 20 Hz to 20 kHz by default', () => {
    const xAxis = buildAcousticOption(magnitudeSpec()).xAxis as Record<string, unknown>;
    expect(xAxis.type).toBe('log');
    expect(xAxis.min).toBe(20);
    expect(xAxis.max).toBe(20000);
  });

  it('wraps the phase series it is handed before drawing it', () => {
    // 170° then 190° wraps to −170°: a 340° jump, so a break point is inserted between them.
    const unwrapped: CurvePoint[] = [
      [20, -400],
      [40, -350],
      [80, 170],
      [160, 190],
    ];
    const wrapped = wrapWithBreaks(unwrapped);
    const option = buildAcousticOption(
      magnitudeSpec({
        kind: 'phase',
        series: [{ id: 'p', name: 'Fase', color: '#00bcd4', data: wrapped }],
        yLabel: 'Fase (°)',
      }),
    );

    const drawn = (option.series[0] as Record<string, unknown>).data as Array<[number, number | null]>;
    for (const [, y] of drawn) {
      if (y !== null) {
        expect(y).toBeGreaterThan(-180);
        expect(y).toBeLessThanOrEqual(180);
      }
    }
    // A wrap inserts a null between its two neighbours.
    expect(drawn.some(([, y]) => y === null)).toBe(true);
  });

  it('draws scatter series with their symbol for arrivals', () => {
    const option = buildAcousticOption({
      kind: 'filteredIr',
      series: [
        { id: 'e', name: 'Envelope', color: '#ff9800', data: [[0, -10]] },
        {
          id: 'arrival',
          name: 'Chegada',
          color: '#ff5252',
          data: [[1.2, 0]],
          type: 'scatter',
          symbol: 'triangle',
          symbolSize: 10,
        },
      ],
      yLabel: 'dB',
    });

    const scatter = option.series[1] as Record<string, unknown>;
    expect(scatter.type).toBe('scatter');
    expect(scatter.symbol).toBe('triangle');
    expect(scatter.symbolSize).toBe(10);
    expect(scatter.showSymbol).toBe(true);
  });
});

describe('single chart component', () => {
  it('imports echarts-for-react only inside AcousticChart.tsx (Req. 6.10)', () => {
    const root = join(process.cwd(), 'src');
    const offenders: string[] = [];

    const walk = (dir: string) => {
      for (const entry of readdirSync(dir)) {
        const path = join(dir, entry);
        if (statSync(path).isDirectory()) {
          walk(path);
          continue;
        }
        // The chart component itself and the task-5.4 removal target are the only allowed places.
        if (!/\.(ts|tsx)$/.test(entry) || entry.endsWith('.backup')) {
          continue;
        }
        if (path.endsWith(join('components', 'charts', 'AcousticChart.tsx'))) {
          continue;
        }
        const source = readFileSync(path, 'utf8');
        if (/from\s+['"]echarts-for-react['"]/.test(source)) {
          offenders.push(path.slice(root.length + 1));
        }
      }
    };

    walk(root);
    expect(offenders).toEqual([]);
  });

  it('is imported by every area that draws a chart', () => {
    const root = join(process.cwd(), 'src');
    // After the three-area reorganization the charts live in the areas and the two panels they host, not in the shell.
    const users = [
      join('areas', 'AnalyzeArea.tsx'),
      join('components', 'AutomatedAlignmentStudio.tsx'),
      join('components', 'TimeAlignmentPanel.tsx'),
    ];

    for (const user of users) {
      const source = readFileSync(join(root, user), 'utf8');
      expect(source, user).toContain('AcousticChart');
      expect(source, user).not.toContain('<ReactECharts');
    }
  });
});

function luminance(hex: string): number {
  const value = hex.replace('#', '');
  const r = parseInt(value.slice(0, 2), 16) / 255;
  const g = parseInt(value.slice(2, 4), 16) / 255;
  const b = parseInt(value.slice(4, 6), 16) / 255;
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}
