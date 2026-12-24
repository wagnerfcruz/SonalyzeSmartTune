import { expect, test } from 'vitest';
import { pulseVerdict } from './PolarityPulseTester';

const pulse = (snrDb: number, positivePeak: boolean) => ({ snrDb, positivePeak });

test('só há veredito com três pulsos fortes e concordantes', () => {
  expect(pulseVerdict([pulse(30, true), pulse(28, true), pulse(31, true)])).toBe(true);
  expect(pulseVerdict([pulse(30, false), pulse(28, false), pulse(31, false)])).toBe(false);
  expect(pulseVerdict([pulse(12, true), pulse(12, true), pulse(12, true)])).toBeNull();
  expect(pulseVerdict([pulse(30, true), pulse(30, false), pulse(30, true)])).toBeNull();
  expect(pulseVerdict([])).toBeNull();
});
