import { describe, expect, it } from 'vitest';
import {
  BUILTIN_TARGET_PRESETS,
  evaluateTargetDb,
  parseRewTargetText,
  sampleTargetCurve,
  toWizardTarget
} from './targetCurves';

describe('targetCurves', () => {
  it('evaluates all 7 built-in presets to 0 dB at 1000 Hz', () => {
    expect(BUILTIN_TARGET_PRESETS).toHaveLength(7);
    for (const preset of BUILTIN_TARGET_PRESETS) {
      expect(Math.abs(evaluateTargetDb(preset, 1000)), preset.id).toBeLessThanOrEqual(0.05);
    }
  });

  it('preserves key bass/mid/treble values for RAW-Cat, ResoNix 2026, and Socket', () => {
    const rawCat = BUILTIN_TARGET_PRESETS.find((p) => p.id === 'raw-cat')!;
    expect(evaluateTargetDb(rawCat, 20)).toBeCloseTo(24.0, 1);
    expect(evaluateTargetDb(rawCat, 1000)).toBeCloseTo(0.0, 2);

    const resonix = BUILTIN_TARGET_PRESETS.find((p) => p.id === 'resonix-2026')!;
    expect(evaluateTargetDb(resonix, 20)).toBeCloseTo(13.6, 1);
    expect(evaluateTargetDb(resonix, 2500)).toBeCloseTo(-6.48, 1);
    expect(evaluateTargetDb(resonix, 20000)).toBeCloseTo(-3.0, 1);

    const socket = BUILTIN_TARGET_PRESETS.find((p) => p.id === 'socket')!;
    expect(evaluateTargetDb(socket, 20)).toBeCloseTo(21.91, 1);
    expect(evaluateTargetDb(socket, 2500)).toBeCloseTo(-2.56, 1);
  });

  it('parses 2-column (RAW-Cat style) and 3-column #-comment (ResoNix/Socket style) files and normalizes 1 kHz', () => {
    const rawCatText = ['20\t79', '100\t62', '1000\t55', '20000\t55'].join('\n');
    const parsedRawCat = parseRewTargetText(rawCatText, 'RAW-Cat_Overall_55db_REW.txt');
    expect(evaluateTargetDb(parsedRawCat, 20)).toBeCloseTo(24.0, 2);
    expect(evaluateTargetDb(parsedRawCat, 1000)).toBeCloseTo(0.0, 2);

    const resonixText = [
      '# Generated from Nono Tuning Tool',
      '# NTT: Name - ResoNix 2026',
      '20.000 13.400 -18.500',
      '1000.000 -0.200 -53.100',
      '20000.000 -3.200 -70.000'
    ].join('\n');
    const parsedResonix = parseRewTargetText(resonixText, 'ResoNix_2026_0db_REW.txt');
    expect(parsedResonix.name).toBe('ResoNix 2026');
    expect(evaluateTargetDb(parsedResonix, 20)).toBeCloseTo(13.6, 2);
    expect(evaluateTargetDb(parsedResonix, 1000)).toBeCloseTo(0.0, 2);
    expect(evaluateTargetDb(parsedResonix, 20000)).toBeCloseTo(-3.0, 2);
  });

  it('samples 120 points and converts presets to Wizard Target DTOs', () => {
    const emma = BUILTIN_TARGET_PRESETS.find((p) => p.id === 'emma-aya')!;
    const sampled = sampleTargetCurve(emma, 70);
    expect(sampled).toHaveLength(120);
    expect(sampled[0][0]).toBeCloseTo(20, 1);
    expect(sampled[sampled.length - 1][0]).toBeCloseTo(20000, 0);

    const dto = toWizardTarget(emma);
    expect(dto.kind).toBe('Parametric');

    const af = BUILTIN_TARGET_PRESETS.find((p) => p.id === 'audiofrog')!;
    expect(toWizardTarget(af).kind).toBe('Imported');
  });
});
