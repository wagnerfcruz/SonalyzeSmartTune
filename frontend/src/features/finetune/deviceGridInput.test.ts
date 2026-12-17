import { expect, it } from 'vitest';
import fc from 'fast-check';
import {
  clampTicks, delayCmOfMs, delayMarks, delayMsOf, formatDelayMs, formatDistanceCm, maxDelayTicks, parseDelayInput,
  stepDecimals, ticksNearest
} from './deviceGridInput';
import type { DelayGrid } from './deviceGridInput';

// The STEG SS-DSP12's grid as the profile publishes it (Req. 1.1, 22.1): 0,01 ms from 0 to 20 ms.
const steg: DelayGrid = { delayStepMs: 0.01, maxDelayMs: 20 };

it('Property 40 — a entrada de delay só aceita k × 0,01 ms com k inteiro em [0, 2000]', () => {
  fc.assert(fc.property(
    fc.oneof(
      fc.integer({ min: 0, max: 2000 }),
      fc.integer({ min: -50, max: 2100 }),
      fc.double({ min: -5, max: 25, noNaN: true, noDefaultInfinity: true }),
      fc.string()
    ),
    (input) => {
      const result = parseDelayInput(input, steg);

      // The oracle: whether the input represents k × 0,01 ms for an integer k in [0, 2000], read from the text alone.
      const expected = expectedTicks(input);
      expect(result.accepted).toBe(expected !== null);

      if (expected !== null && result.accepted) {
        expect(result.ticks).toBe(expected);
        // The accepted value is shown with two decimals and is EXACTLY k × 0,01 (Req. 22.1, Property 40).
        expect(result.text).toBe((expected / 100).toFixed(2).replace('.', ','));
        expect(result.valueMs).toBe(Number((expected / 100).toFixed(2)));
        expect(result.valueMs).toBe(Number((expected * 0.01).toFixed(2)));
      }
    }
  ), { numRuns: 300 });
});

it('Property 40 — todo tick da grade ida e volta pela entrada e pelo texto', () => {
  fc.assert(fc.property(fc.integer({ min: 0, max: 2000 }), (ticks) => {
    const text = formatDelayMs(ticks, steg);
    const parsed = parseDelayInput(text, steg);
    expect(parsed.accepted).toBe(true);
    if (parsed.accepted) {
      expect(parsed.ticks).toBe(ticks);
      expect(parsed.valueMs).toBe(delayMsOf(ticks, steg));
      // The comma form and the dot form of the same number are the same value.
      const withDot = parseDelayInput(text.replace(',', '.'), steg);
      expect(withDot.accepted).toBe(true);
      if (withDot.accepted) expect(withDot.ticks).toBe(ticks);
    }
  }), { numRuns: 300 });
});

it('Property 40 — um valor entre passos é recusado, nunca encaixado em silêncio', () => {
  fc.assert(fc.property(fc.integer({ min: 0, max: 1999 }), fc.integer({ min: 1, max: 9 }), (ticks, part) => {
    // k + part/1000 ms is between two steps of 0,01 ms: refused, with a reason. (A tenth of a step would still land on
    // a step of the grid, which is why the betweenness is built in thousandths.)
    const between = `${ticks},${part}${part}5`;
    const result = parseDelayInput(between, steg);
    expect(result.accepted).toBe(false);
    if ('reason' in result) expect(result.reason.length).toBeGreaterThan(0);
  }), { numRuns: 200 });
});

it('aceita a vírgula e o ponto, os extremos da grade e recusa o que passa do teto', () => {
  expect(parseDelayInput('0', steg)).toEqual({ accepted: true, ticks: 0, valueMs: 0, text: '0,00' });
  expect(parseDelayInput('0,00', steg)).toMatchObject({ accepted: true, ticks: 0 });
  expect(parseDelayInput('20', steg)).toMatchObject({ accepted: true, ticks: 2000 });
  expect(parseDelayInput('20,00', steg)).toMatchObject({ accepted: true, ticks: 2000 });
  expect(parseDelayInput('1,38', steg)).toMatchObject({ accepted: true, ticks: 138, valueMs: 1.38 });
  expect(parseDelayInput('1.38', steg)).toMatchObject({ accepted: true, ticks: 138, valueMs: 1.38 });
  expect(parseDelayInput(14.29, steg)).toMatchObject({ accepted: true, ticks: 1429, valueMs: 14.29 });

  expect(parseDelayInput('20,01', steg).accepted).toBe(false);
  expect(parseDelayInput('-0,01', steg).accepted).toBe(false);
  expect(parseDelayInput('', steg).accepted).toBe(false);
  expect(parseDelayInput('1 ms', steg).accepted).toBe(false);
  expect(parseDelayInput('1e-2', steg).accepted).toBe(false);
  expect(parseDelayInput('1,3.8', steg).accepted).toBe(false);
  expect(parseDelayInput('abc', steg).accepted).toBe(false);
});

it('a grade de um passo sem forma decimal curta continua exata', () => {
  // A 48 kHz device steps by the sample period; the module keeps working without inventing decimals.
  const samplePeriod: DelayGrid = { delayStepMs: 1000 / 48000, maxDelayMs: 20 };
  expect(stepDecimals(samplePeriod.delayStepMs)).toBeNull();
  expect(maxDelayTicks(samplePeriod)).toBe(960);
  const parsed = parseDelayInput(10 * samplePeriod.delayStepMs, samplePeriod);
  expect(parsed.accepted).toBe(true);
  if (parsed.accepted) expect(parsed.ticks).toBe(10);
});

it('as marcas juntam candidatos e saltos de ciclo, ordenadas, sem repetir posição', () => {
  const marks = delayMarks(
    [{ ticks: 300, label: 'Candidato 1' }, { ticks: 120, label: 'Candidato 2' }],
    [1429, 300]
  );

  expect(marks.map((mark) => mark.ticks)).toEqual([120, 300, 1429]);
  expect(marks[1]).toEqual({ ticks: 300, kind: 'candidate', label: 'Candidato 1' });
  expect(marks[2].kind).toBe('cycle');
});

it('clampTicks e ticksNearest seguem a grade do aparelho', () => {
  expect(clampTicks(-5, steg)).toBe(0);
  expect(clampTicks(9999, steg)).toBe(2000);
  expect(clampTicks(137.6, steg)).toBe(138);
  expect(ticksNearest(1.375, steg)).toBe(138);
  expect(ticksNearest(1.384, steg)).toBe(138);
  expect(ticksNearest(-1.375, steg)).toBe(-138);
});

it('converte e formata distância acústica em cm (34,3 cm/ms)', () => {
  expect(delayCmOfMs(0)).toBe(0);
  expect(delayCmOfMs(2.48)).toBe(85.1);
  expect(formatDistanceCm(0)).toBe('0,0 cm');
  expect(formatDistanceCm(2.48)).toBe('85,1 cm');
});

/** The oracle of Property 40: the tick the input represents, or null when it represents none. Read from the text and
 * the integer arithmetic alone — never from the module under test. */
function expectedTicks(input: string | number): number | null {
  const text = typeof input === 'number' ? String(input) : input.trim();
  if (!/^[+-]?(?:\d+(?:[.,]\d*)?|[.,]\d+)$/.test(text)) return null;
  const value = Number(text.replace(',', '.'));
  if (!Number.isFinite(value) || value < 0 || value > 20) return null;
  // On the 0,01 ms grid: hundredths of a millisecond, whole.
  const hundredths = value * 100;
  const rounded = Math.round(hundredths);
  return Math.abs(hundredths - rounded) <= 1e-6 && rounded >= 0 && rounded <= 2000 ? rounded : null;
}