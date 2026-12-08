import fc from 'fast-check';
import { describe, expect, it } from 'vitest';

import {
  applyDelayToUnwrappedPhase,
  belowFloorSplit,
  impulseMarkers,
  splitByCoherence,
  wrapDegrees,
  wrapWithBreaks,
} from './transforms';
import type { CurvePoint } from './transforms';

/**
 * // Feature: car-audio-alignment-wizard, Property 11: Transformações de dados do frontend
 * **Validates: Requirements 6.7, 6.9, 6.11, 6.12, 6.13**
 *
 * Every transform preserves each input null and each input X, never invents a value, `wrapWithBreaks` never leaves a
 * drawn segment wider than 180°, `splitByCoherence` partitions on γ² = 0.5, and applying τ then −τ returns the phase.
 */

const RUNS = 200;

/** A curve on an ascending grid with roughly one null in six. */
const curveArb = (lo: number, hi: number): fc.Arbitrary<CurvePoint[]> =>
  fc
    .array(
      fc.tuple(
        fc.double({ min: lo, max: hi, noNaN: true, noDefaultInfinity: true }),
        fc.option(fc.double({ min: -900, max: 900, noNaN: true, noDefaultInfinity: true }), { nil: null }),
      ),
      { minLength: 2, maxLength: 60 },
    )
    .map((points) =>
      points
        .map(([x, y]): CurvePoint => [x, y])
        .sort((a, b) => a[0] - b[0])
        // Keep X strictly increasing so the chart's segments are well defined.
        .filter((point, index, all) => index === 0 || point[0] > all[index - 1][0]),
    )
    .filter((points) => points.length >= 2);

/** The X values of a curve, in order. */
const xs = (points: CurvePoint[]): number[] => points.map(([x]) => x);

/** The X values whose point is null, in order: comparable across series of different lengths. */
const nullXs = (points: CurvePoint[]): number[] =>
  points.reduce<number[]>((acc, [x, y]) => (y === null ? [...acc, x] : acc), []);

describe('Property 11: frontend data transforms', () => {
  it('applying τ then −τ returns the unwrapped phase (Req. 6.9, 6.11)', () => {
    fc.assert(
      fc.property(
        curveArb(20, 20000),
        fc.double({ min: -30, max: 30, noNaN: true, noDefaultInfinity: true }),
        (curve, delayMs) => {
          const there = applyDelayToUnwrappedPhase(curve, delayMs);
          const back = applyDelayToUnwrappedPhase(there, -delayMs);

          expect(xs(back)).toEqual(xs(curve));
          expect(nullXs(back)).toEqual(nullXs(curve));

          for (let i = 0; i < curve.length; i++) {
            const original = curve[i][1];
            const returned = back[i][1];
            if (original === null) {
              expect(returned).toBeNull();
            } else {
              // 1e-9 relative to the value's own scale, as the requirement states.
              const scale = Math.max(1, Math.abs(original));
              expect(Math.abs((returned as number) - original)).toBeLessThanOrEqual(1e-9 * scale);
            }
          }
        },
      ),
      { numRuns: RUNS },
    );
  });

  it('applyDelayToUnwrappedPhase subtracts 360·f·τ and keeps every null', () => {
    const curve: CurvePoint[] = [
      [100, 0],
      [1000, null],
      [2000, 90],
    ];
    const shifted = applyDelayToUnwrappedPhase(curve, 1);

    expect(shifted[0][1]).toBeCloseTo(-36, 9);
    expect(shifted[1][1]).toBeNull();
    expect(shifted[2][1]).toBeCloseTo(90 - 720, 9);
    expect(xs(shifted)).toEqual(xs(curve));
  });

  it('wrapWithBreaks keeps values in (−180, 180], congruent mod 360, and never spans a wrap (Req. 6.3, 6.13)', () => {
    fc.assert(
      fc.property(curveArb(20, 20000), (curve) => {
        const wrapped = wrapWithBreaks(curve);

        // Every value in range and congruent to its input.
        for (const [, y] of wrapped) {
          if (y === null) {
            continue;
          }
          expect(y).toBeGreaterThan(-180);
          expect(y).toBeLessThanOrEqual(180);
        }

        // No drawn segment spans more than 180°.
        let previous: number | null = null;
        for (const [, y] of wrapped) {
          if (y === null) {
            previous = null;
            continue;
          }
          if (previous !== null) {
            expect(Math.abs(y - previous)).toBeLessThanOrEqual(180);
          }
          previous = y;
        }

        // Every original X survives, and each non-null value stays congruent modulo 360. The walk is positional, never a
// lookup by X: `wrapWithBreaks` inserts its break at the midpoint of two neighbouring X values, and that midpoint can
// round ONTO an existing X (`(a + b) / 2 === a` for adjacent doubles). A map keyed by X would then read the inserted
// null as if it were the original point's value and report a bogus 360° gap — Property 11's actual flake.
        let index = 0;
        for (const [x, y] of wrapped) {
          if (index < curve.length && curve[index][0] === x) {
            const original = curve[index][1];
            index++;
            if (original === null) {
              expect(y).toBeNull();
              continue;
            }
            const remainder = ((original - (y as number)) % 360 + 360) % 360;
            const distance = Math.min(remainder, 360 - remainder);
            expect(distance).toBeLessThanOrEqual(1e-9 * Math.max(1, Math.abs(original)));
            continue;
          }

          // An inserted break point: null, never a value.
          expect(y).toBeNull();
        }

        // Every original point was consumed, so no X was dropped or reordered.
        expect(index).toBe(curve.length);

        // Inserted points are only ever nulls; the count grows by the wraps only.
        const inserted = wrapped.length - curve.length;
        expect(inserted).toBeGreaterThanOrEqual(0);
        expect(wrapped.filter(([, y]) => y === null).length).toBeGreaterThanOrEqual(
          curve.filter(([, y]) => y === null).length,
        );
      }),
      { numRuns: RUNS },
    );
  });

  it('wrapWithBreaks returns an empty curve unchanged and handles the ±180 boundary', () => {
    expect(wrapWithBreaks([])).toEqual([]);
    expect(wrapDegrees(180)).toBe(180);
    expect(wrapDegrees(-180)).toBe(180);
    expect(wrapDegrees(181)).toBe(-179);
    expect(wrapDegrees(-181)).toBe(179);
    expect(wrapDegrees(540)).toBe(180);
  });

  it('splitByCoherence partitions at γ² = 0.5 without inventing values (Req. 6.7, 6.12)', () => {
    fc.assert(
      fc.property(curveArb(20, 20000), curveArb(20, 20000), (curve, coherenceCurve) => {
        const coherence: CurvePoint[] = coherenceCurve.map(([x, y]) => [x, y === null ? null : clamp01(y)]);
        const { bright, dim } = splitByCoherence(curve, coherence);

        // Every non-null input point lands in exactly one of the two series, with its own value.
        const placed = new Map<number, number>();
        for (const [x, y] of [...bright, ...dim]) {
          if (y === null) {
            continue;
          }
          placed.set(x, (placed.get(x) ?? 0) + 1);
        }

        for (const [x, y] of curve) {
          if (y === null) {
            continue;
          }
          expect(placed.get(x)).toBe(1);
          const inBright = bright.find(([bx]) => bx === x)?.[1];
          const inDim = dim.find(([dx]) => dx === x)?.[1];
          expect(inBright ?? inDim).toBe(y);
        }

        // The partition follows the threshold where the coherence is known.
        const gammaByX = new Map(coherence.map(([x, y]) => [x, y]));
        for (const [x, y] of curve) {
          if (y === null) {
            continue;
          }
          const gamma = gammaByX.get(x);
          if (gamma === undefined || gamma === null) {
            continue;
          }
          const inDim = dim.some(([dx, dy]) => dx === x && dy !== null);
          expect(inDim).toBe(gamma < 0.5);
        }

        // Nulls are preserved in both series.
        expect(nullXs(bright)).toEqual(nullXs(curve));
        expect(nullXs(dim)).toEqual(nullXs(curve));
      }),
      { numRuns: RUNS },
    );
  });

  it('belowFloorSplit puts each point on the side of its floor (Req. 6.12)', () => {
    fc.assert(
      fc.property(curveArb(20, 20000), curveArb(20, 20000), (curve, floorCurve) => {
        const floor: CurvePoint[] = floorCurve.map(([x, y]) => [x, y]);
        const { bright, dim } = belowFloorSplit(curve, floor);
        const floorByX = new Map(floor.map(([x, y]) => [x, y]));

        for (const [x, y] of curve) {
          if (y === null) {
            continue;
          }
          const limit = floorByX.get(x);
          const inDim = dim.some(([dx, dy]) => dx === x && dy === y);
          const inBright = bright.some(([bx, by]) => bx === x && by === y);
          expect(inDim !== inBright).toBe(true);
          if (limit !== undefined && limit !== null) {
            expect(inDim).toBe(y < limit);
          }
        }

        expect(nullXs(bright)).toEqual(nullXs(curve));
        expect(nullXs(dim)).toEqual(nullXs(curve));
      }),
      { numRuns: RUNS },
    );
  });

  it('impulseMarkers always places T at 0 and Ref only when it differs', () => {
    fc.assert(
      fc.property(fc.option(fc.double({ min: -50, max: 250, noNaN: true, noDefaultInfinity: true }), { nil: null }), (refMs) => {
        const markers = impulseMarkers(refMs);
        expect(markers[0]).toEqual({ name: 'T', xMs: 0, kind: 'accent' });

        if (refMs === null || Math.abs(refMs) <= 1e-9) {
          expect(markers).toHaveLength(1);
        } else {
          expect(markers).toHaveLength(2);
          expect(markers[1].name).toBe('Ref');
          expect(markers[1].xMs).toBe(refMs);
        }
      }),
      { numRuns: RUNS },
    );
  });
});

function clamp01(value: number): number {
  return Math.min(1, Math.max(0, value));
}
