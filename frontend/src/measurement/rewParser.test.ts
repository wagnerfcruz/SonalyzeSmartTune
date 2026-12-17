import { createElement } from 'react';
import { act, create } from 'react-test-renderer';
import { describe, expect, it, vi, afterEach } from 'vitest';
import { FineTuneArea } from '../features/finetune/FineTuneArea';
import { parseRewTextExport, toRewMeasurementRecord } from './rewParser';

afterEach(() => vi.unstubAllGlobals());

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
    expect(record.impulse.length).toBe(2048);

    // Synthesized causal IR peaks right after the 4.6054 ms flight time (never a 1-sample stub)
    let peakTimeMs = 0;
    let peakAmp = 0;
    for (const [t, amp] of record.impulse) {
      if (amp !== null && Math.abs(amp) > peakAmp) {
        peakAmp = Math.abs(amp);
        peakTimeMs = t;
      }
    }
    expect(peakAmp).toBeGreaterThan(0);
    expect(peakTimeMs).toBeGreaterThanOrEqual(4.55);
    expect(peakTimeMs).toBeLessThanOrEqual(5.2);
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

  it('renders the full Fine-Tune cockpit immediately with REW session traces even without an active backend round', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => Response.error())
    );

    const subParsed = parseRewTextExport(
      [
        '* Note: ; DELAY 13.3801 ms (4.589 m) relative to Loopback',
        '* Freq(Hz) dBu(dBu) Phase(degrees)',
        '25.0\t-42.0\t120.0',
        '50.0\t-40.0\t40.0',
        '80.0\t-46.0\t-60.0',
        '160.0\t-62.0\t-150.0'
      ].join('\n'),
      'SUB_1 (sw).txt'
    );
    const mblParsed = parseRewTextExport(
      [
        '* Note: ; DELAY 4.6054 ms (1.580 m) relative to Loopback',
        '* Freq(Hz) dBu(dBu) Phase(degrees)',
        '50.0\t-54.0\t80.0',
        '80.0\t-45.0\t10.0',
        '250.0\t-41.0\t-45.0',
        '1000.0\t-42.0\t-120.0'
      ].join('\n'),
      'MBL_1 (sw).txt'
    );

    const history = [
      toRewMeasurementRecord(subParsed, 1, '#22d3ee'),
      toRewMeasurementRecord(mblParsed, 2, '#a3e635')
    ];

    let tree!: ReturnType<typeof create>;
    await act(async () => {
      tree = create(createElement(FineTuneArea, { context: null, history }));
      await new Promise((resolve) => setTimeout(resolve, 40));
    });

    const renderedText = JSON.stringify(tree.toJSON());
    expect(renderedText).toContain('IMPULSE RESPONSE');
    expect(renderedText).toContain('QUALIDADE ESPECTRAL (IR FILTER)');
    expect(renderedText).toContain('PHASE (deg)');
    expect(renderedText).toContain('MAGNITUDE (dB)');
    expect(renderedText).toContain('CONTROLE DE ATRASO (DELAY)');
    expect(renderedText).toContain('PARÂMETROS');
    expect(renderedText).toContain('MÉTRICAS DA JUNÇÃO');
    expect(renderedText).toContain('8,77');
    expect(renderedText).toContain('SUB_1 (sw) ↔ MBL_1 (sw)');
  });
});
