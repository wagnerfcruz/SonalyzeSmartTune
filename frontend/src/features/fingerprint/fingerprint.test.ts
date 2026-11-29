import { describe, expect, it } from 'vitest';

import {
  captureBadgeTone,
  formatFitError,
  isPlanComplete,
  missingSteps,
  stepBadgeTone
} from './types';
import type { FingerprintCapture, FingerprintPlan, FingerprintStep } from './types';

/**
 * The electrical-fingerprint panel's pure helpers (Req. 12.1, 12.6): which settings are still to measure, when the sheet
 * is complete, and how errors and statuses are shown. The panel renders from these, so the guarantees live here.
 */

const step = (id: string, kind: FingerprintStep['kind'] = 'Filter'): FingerprintStep => ({
  id,
  title: `Configuração ${id}`,
  kind,
  baselineId: 'e0',
  factKey: 'filterGrid',
  filter: kind === 'Filter' ? { family: 'LinkwitzRiley', slopeDbPerOctave: 24, frequencyHz: 1000 } : null,
  edge: kind === 'Filter' ? 'HighPass' : null,
  degrees: kind === 'Rotation' ? 180 : null,
  referenceHz: 1000
});

const plan: FingerprintPlan = {
  presetId: 'steg-ss-dsp12',
  wiring: 'Ligue a saída do DSP diretamente à entrada 1 da interface de áudio.',
  sweepLowHz: 20,
  sweepHighHz: 20000,
  steps: [step('e0', 'Bypass'), step('hp-lr24-1000'), step('rot-180-1000', 'Rotation')]
};

const capture = (stepId: string, overall: FingerprintCapture['quality']['overall'] = 'Passed'): FingerprintCapture => ({
  captureId: `cap-${stepId}`,
  stepId,
  sampleRateHz: 192000,
  peakDbfs: -12,
  quality: { overall, checks: [] }
});

describe('electrical fingerprint plan', () => {
  it('lists every setting without a capture yet, in plan order', () => {
    expect(missingSteps(plan, [])).toEqual(plan.steps);
    expect(missingSteps(plan, [capture('e0')]).map((entry) => entry.id)).toEqual(['hp-lr24-1000', 'rot-180-1000']);
  });

  it('is complete only when every setting was captured', () => {
    expect(isPlanComplete(plan, [capture('e0'), capture('hp-lr24-1000')])).toBe(false);
    expect(isPlanComplete(plan, plan.steps.map((entry) => capture(entry.id)))).toBe(true);
  });

  it('ignores a capture of a setting the sheet does not have', () => {
    const captures = plan.steps.map((entry) => capture(entry.id)).concat(capture('nao-existe'));
    expect(missingSteps(plan, captures)).toEqual([]);
    expect(isPlanComplete(plan, captures)).toBe(true);
  });
});

describe('electrical fingerprint presentation', () => {
  it('shows the error in Brazilian Portuguese with both RMS figures', () => {
    expect(
      formatFitError({ magnitudeRmsDb: 0.21, magnitudeMaxDb: 0.7, phaseRmsDeg: 1.44, phaseMaxDeg: 3.1 })
    ).toBe('0,21 dB RMS · 1,4° RMS');
  });

  it('marks the bypass as information and the other settings as plain until measured', () => {
    expect(stepBadgeTone('Bypass')).toBe('info');
    expect(stepBadgeTone('Filter')).toBe('neutral');
    expect(stepBadgeTone('Rotation')).toBe('neutral');
  });

  it('maps a capture verdict to its badge tone, with "not evaluated" neutral', () => {
    expect(captureBadgeTone('Passed')).toBe('ok');
    expect(captureBadgeTone('Warning')).toBe('warn');
    expect(captureBadgeTone('Failed')).toBe('fail');
    expect(captureBadgeTone('NotEvaluated')).toBe('neutral');
    expect(captureBadgeTone(undefined)).toBe('neutral');
  });
});
