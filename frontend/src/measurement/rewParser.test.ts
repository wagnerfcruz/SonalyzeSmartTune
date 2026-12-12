import { describe, expect, it } from 'vitest';
import { parseRewTextExport, toRewMeasurementRecord } from './rewParser';

describe('parseRewTextExport', () => {
  it('parses REW sweep export including DELAY ms/m header and channel role hints', () => {
    const sample = [
      '* Measurement data measured by REW V5.40 beta 132',
      '* Format: 256k Log Swept Sine, 2 sweeps at 0.0 dBFS using a loopback as a timing reference',
      '* Note: ; DELAY 4.6054 ms (1.580 m, 5 ft 2.2 in) relative to Loopback',
      '* Freq(Hz) dBu(dBu) Phase(degrees)',
      '20.000\t-77.2\t-153.9',
      '63.000\t-61.3\t12.0',
      '1000.0\t-59.8\t-170.5'
    ].join('\n');

    const parsed = parseRewTextExport(sample, 'MBL_1 (sw).txt');
    expect(parsed.name).toBe('MBL_1 (sw)');
    expect(parsed.isRta).toBe(false);
    expect(parsed.peakMs).toBeCloseTo(4.6054, 4);
    expect(parsed.acousticDistanceMeters).toBeCloseTo(1.58, 3);
    expect(parsed.suggestedRole).toBe('Midbass');
    expect(parsed.suggestedSide).toBe('Left');
    expect(parsed.suggestedZone).toBe('Front');

    const record = toRewMeasurementRecord(parsed, 1, '#00E5FF');
    expect(record.visible).toBe(true);
    expect(record.peakMs).toBeCloseTo(4.6054, 4);
    expect(record.acousticDistanceMeters).toBeCloseTo(1.58, 3);
  });

  it('detects RTA-only exports and adds a warning', () => {
    const sample = [
      '* Format: 131072-point 1/48 octave RTA',
      '* Freq(Hz) dBu(dBu)',
      '20.000\t-89.2',
      '63.000\t-75.0'
    ].join('\n');

    const parsed = parseRewTextExport(sample, 'MBL_1 (rta).txt');
    expect(parsed.isRta).toBe(true);
    expect(parsed.qualityWarnings[0]).toMatch(/RTA/i);
  });

  it('throws a clear Portuguese error when no valid points exist', () => {
    expect(() => parseRewTextExport('* empty file\n', 'vazio.txt')).toThrow(/não contém pontos válidos/i);
  });
});
