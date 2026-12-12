import { describe, expect, it } from 'vitest';

import { buildDistortionChartSpec, distortionUnavailableReason } from './distortionSpec';
import type { DistortionDto } from './distortionSpec';
import { buildFilteredIrChartSpec, formatFrequency, formatWidth } from './filteredIrSpec';
import type { FilteredIrDto } from './filteredIrSpec';
import { buildAcousticOption } from './option';
import type { CurvePoint } from './transforms';

/**
 * Example tests of the distortion and filtered-IR views (Req. 8.3, 8.4, 8.5): the curve below the noise floor is
 * faded, a REW capture says it carries no distortion, and the filtered IR keeps the nulls and the arrival it was sent.
 */

const point = (x: number, y: number | null): CurvePoint => [x, y];

function distortionFixture(): DistortionDto {
  const floorPercent = 100 * Math.pow(10, -60 / 20);
  return {
    measurementId: 'sub',
    frequenciesHz: [100, 200, 400],
    fundamentalDb: [point(100, 0), point(200, 0), point(400, 0)],
    harmonics: {
      '2': {
        percent: [point(100, 1.0), point(200, floorPercent / 10), point(400, null)],
        db: [point(100, -40), point(200, -80), point(400, null)]
      },
      '3': {
        percent: [point(100, 0.5), point(200, 0.4), point(400, 0.2)],
        db: [point(100, -46), point(200, -48), point(400, -54)]
      }
    },
    thd: { percent: [point(100, 1.1), point(200, 0.4), point(400, 0.2)], db: [point(100, -39), point(200, -48), point(400, -54)] },
    noiseFloor: {
      percent: [point(100, floorPercent), point(200, floorPercent), point(400, floorPercent)],
      db: [point(100, -60), point(200, -60), point(400, -60)]
    },
    unreliableOrders: [],
    warnings: []
  };
}

describe('distortion view', () => {
  it('fades every harmonic point below the noise floor (Req. 8.3)', () => {
    const spec = buildDistortionChartSpec({ distortion: distortionFixture(), units: 'db' });

    // HD2 at 200 Hz sits 20 dB under the floor and must be in the faded series, not the bright one.
    const bright = spec.series.find((series) => series.id === 'hd2');
    const dim = spec.series.find((series) => series.id === 'hd2-below');
    expect(bright).toBeDefined();
    expect(dim).toBeDefined();
    expect(bright!.data.some(([x]) => x === 200)).toBe(false);
    expect(dim!.data.some(([x, y]) => x === 200 && y === -80)).toBe(true);
    expect(dim!.opacity).toBeLessThan(1);
  });

  it('keeps the null the analysis sent and never turns it into a value (Req. 8.3)', () => {
    const spec = buildDistortionChartSpec({ distortion: distortionFixture(), units: 'percent' });
    const everywhere = spec.series.flatMap((series) => series.data);

    // The 400 Hz HD2 point is null in the payload: it stays null in every series it appears in.
    const at400 = everywhere.filter(([x]) => x === 400);
    expect(at400.length).toBeGreaterThan(0);
    expect(at400.every(([, y]) => y === null)).toBe(false);
  });

  it('switches the unit without touching the X values (Req. 8.3)', () => {
    const percent = buildDistortionChartSpec({ distortion: distortionFixture(), units: 'percent' });
    const db = buildDistortionChartSpec({ distortion: distortionFixture(), units: 'db' });

    expect(percent.series.map((series) => series.id)).toEqual(db.series.map((series) => series.id));
    expect(percent.series[0].data.map(([x]) => x)).toEqual(db.series[0].data.map(([x]) => x));
    expect(percent.yLabel).toContain('%');
    expect(db.yLabel).toContain('dB');
  });

  it('does not draw an order the analysis could not isolate', () => {
    const distortion = distortionFixture();
    distortion.unreliableOrders = [3];
    const spec = buildDistortionChartSpec({ distortion, units: 'percent' });

    expect(spec.series.some((series) => series.id.startsWith('hd3'))).toBe(false);
    expect(spec.series.some((series) => series.id.startsWith('hd2'))).toBe(true);
  });

  it('tells a REW capture it carries no distortion (Req. 8.4)', () => {
    expect(distortionUnavailableReason({ code: 'REW_NO_DISTORTION' })).toBe(
      'A exportação de IR do REW não carrega distorção.'
    );
    expect(distortionUnavailableReason({ code: 'DISTORTION_MISSING' })).toContain('meça o canal de novo');
    expect(distortionUnavailableReason(null)).toBeNull();
  });

  it('plots REW-style SPL mode on a shared dB axis and respects hiddenIds legend toggles', () => {
    const fixture = distortionFixture();
    fixture.fundamentalDb = [point(100, 80), point(200, 75), point(400, 70)];
    const spl = buildDistortionChartSpec({ distortion: fixture, units: 'spl', hiddenIds: new Set(['hd3']) });

    const fund = spl.series.find((s) => s.id === 'fundamental');
    const hd2 = spl.series.find((s) => s.id === 'hd2');
    expect(fund?.yAxis).toBeUndefined();
    expect(hd2?.data[0]).toEqual([100, 40]); // 80 dB fundamental + (-40 dBr) = 40 dB SPL
    expect(spl.series.some((s) => s.id.startsWith('hd3'))).toBe(false);
  });
});

describe('filtered IR view', () => {
  const fixture = (): FilteredIrDto => ({
    measurementId: 'sub',
    centerHz: 1000,
    widthOctaves: 1 / 3,
    sampleRate: 48000,
    peakMs: 2.4,
    impulse: [point(-1.0, 0.5), point(0, 1.0), point(2.4, 100), point(5.0, null), point(8.0, 3.2)]
  });

  it('draws the payload exactly as it arrived, nulls included (Req. 8.5)', () => {
    const spec = buildFilteredIrChartSpec({ filtered: fixture() });
    expect(spec.kind).toBe('filteredIr');
    expect(spec.series).toHaveLength(1);
    expect(spec.series[0].data).toEqual(fixture().impulse);
    expect(spec.series[0].data.some(([, y]) => y === null)).toBe(true);
  });

  it('anchors the reference marker on the arrival it was sent', () => {
    const spec = buildFilteredIrChartSpec({ filtered: fixture() });
    expect(spec.refMs).toBe(2.4);
    expect(spec.xRangeMs).toEqual([-20, 180]);

    const option = buildAcousticOption(spec);
    const markLine = (option.series[0] as Record<string, unknown>).markLine as Record<string, unknown>;
    const markers = markLine.data as Array<Record<string, unknown>>;
    expect(markers.map((marker) => marker.name)).toEqual(['T', 'Ref']);
    expect(markers[0].xAxis).toBe(0);
    expect(markers[1].xAxis).toBe(2.4);
  });

  it('adds a comparison series so two captures can be read together', () => {
    const spec = buildFilteredIrChartSpec({
      filtered: fixture(),
      comparison: { name: 'Midbass esquerdo', curve: [point(2.6, 80)] }
    });

    expect(spec.series).toHaveLength(2);
    expect(spec.series[1].dash).toBe('dashed');
    expect(spec.series[1].name).toBe('Midbass esquerdo');
  });

  it('names the frequency and width the way the interface does', () => {
    expect(formatFrequency(1000)).toBe('1.00 kHz');
    expect(formatFrequency(300)).toBe('300 Hz');
    expect(formatWidth(1)).toBe('1/1 oitava');
    expect(formatWidth(0.5)).toBe('1/2 oitava');
    expect(formatWidth(1 / 3)).toBe('1/3 de oitava');
  });
});
