/**
 * Pure data transforms of the acoustic chart (Req. 6.3, 6.7, 6.8, 6.9, 6.11–6.13).
 *
 * Every function here takes and returns `CurvePoint[] = [x, y | null]`, the shape the backend already sends: one point
 * per frequency with `null` where nothing was measured. A `null` is a data point, never a hole to be filled — each
 * transform keeps the same X values in the same order and never invents a value (Req. 6.12).
 */

/** `[x, y]` with `null` for a band without data. X is the frequency in Hz or the time in ms. */
export type CurvePoint = [number, number | null];

/** A vertical marker: the "T" of the loopback at 0 ms and the "Ref" of the chosen reference. */
export interface MarkLineSpec {
  /** Label drawn at the top of the line. */
  name: string;
  /** Position on the time axis, in ms. */
  xMs: number;
  /** Line colour token; `warn` for "Ref", `accent` for "T". */
  kind: 'accent' | 'warn';
}

/** A curve split in two series: the part above the threshold and the part below it. */
export interface CurveSplit {
  bright: CurvePoint[];
  dim: CurvePoint[];
}

/** A phase value below this many degrees from ±180° is treated as already wrapped. */
const WRAP_LIMIT_DEG = 180;

/**
 * Adds a simulated delay to an unwrapped phase: `y − 360·f·τ`, with `f` in Hz and `τ` in ms (Req. 6.9).
 *
 * Applying `+τ` and then `−τ` returns the input unchanged (Req. 6.11) — the operation is exact in floating point for any
 * finite τ because both scale the same product. Null points pass through untouched.
 */
export function applyDelayToUnwrappedPhase(points: CurvePoint[], delayMs: number): CurvePoint[] {
  if (!Number.isFinite(delayMs) || delayMs === 0) {
    return points.map(([x, y]): CurvePoint => [x, y]);
  }
  return points.map(([x, y]): CurvePoint => [x, y === null ? null : y - 360 * x * (delayMs / 1000)]);
}

/**
 * Wraps a phase into (−180°, 180°] and inserts a `null` between any two neighbours whose wrapped values differ by more
 * than 180° (Req. 6.3, 6.13). The inserted point sits at the midpoint of the two frequencies, so every original X is
 * still present and no drawn segment spans a wrap.
 */
export function wrapWithBreaks(points: CurvePoint[]): CurvePoint[] {
  const out: CurvePoint[] = [];
  let previous: CurvePoint | null = null;

  for (const point of points) {
    const [x, y] = point;
    if (y === null) {
      out.push([x, null]);
      previous = null;
      continue;
    }

    const wrapped = wrapDegrees(y);
    if (previous !== null && previous[1] !== null && Math.abs(wrapped - previous[1]) > WRAP_LIMIT_DEG) {
      out.push([(previous[0] + x) / 2, null]);
    }
    out.push([x, wrapped]);
    previous = out[out.length - 1];
  }

  return out;
}

/** One angle into (−180°, 180°]. Non-finite input becomes `null`. */
export function wrapDegrees(degrees: number): number | null {
  if (!Number.isFinite(degrees)) {
    return null;
  }
  let wrapped = degrees % 360;
  if (wrapped <= -180) {
    wrapped += 360;
  } else if (wrapped > 180) {
    wrapped -= 360;
  }
  return wrapped;
}

/**
 * Splits a curve into the part where the coherence is at or above `threshold` (bright) and the part below it (dim), so
 * the chart can fade the unreliable stretches (Req. 6.7).
 *
 * The coherence is read at each point's own X. A point whose coherence is missing has no evidence of being unreliable,
 * so it goes to the bright series. `dim` holds the same points as `bright` at the boundary, which lets the two
 * series be drawn one over the other without a visible gap.
 */
export function splitByCoherence(
  curve: CurvePoint[],
  coherence: CurvePoint[],
  threshold = 0.5,
): CurveSplit {
  const lookup = new Map<number, number | null>();
  for (const [x, y] of coherence) {
    lookup.set(x, y);
  }

  const bright: CurvePoint[] = [];
  const dim: CurvePoint[] = [];
  for (const point of curve) {
    const [x, y] = point;
    if (y === null) {
      bright.push([x, null]);
      dim.push([x, null]);
      continue;
    }

    const gamma = lookup.get(x);
    if (gamma === undefined || gamma === null || gamma >= threshold) {
      bright.push([x, y]);
    } else {
      dim.push([x, y]);
    }
  }

  return { bright, dim };
}

/**
 * Splits a curve into the part at or above the floor curve and the part below it, so everything under the noise floor
 * is faded (used by the distortion view and the filtered IR).
 *
 * The floor is read at each point's own X; a point with no floor gets the bright series.
 */
export function belowFloorSplit(curve: CurvePoint[], floor: CurvePoint[]): CurveSplit {
  const lookup = new Map<number, number | null>();
  for (const [x, y] of floor) {
    lookup.set(x, y);
  }

  const bright: CurvePoint[] = [];
  const dim: CurvePoint[] = [];
  for (const point of curve) {
    const [x, y] = point;
    if (y === null) {
      bright.push([x, null]);
      dim.push([x, null]);
      continue;
    }

    const limit = lookup.get(x);
    if (limit === undefined || limit === null || y >= limit) {
      bright.push([x, y]);
    } else {
      dim.push([x, y]);
    }
  }

  return { bright, dim };
}

/**
 * The two vertical markers of an impulse view: "T" at the loopback reference, 0 ms, and "Ref" at the chosen reference
 * (Req. 6.8). "Ref" is omitted when the reference is unknown or coincides with T.
 */
export function impulseMarkers(refMs: number | null): MarkLineSpec[] {
  const markers: MarkLineSpec[] = [{ name: 'T', xMs: 0, kind: 'accent' }];
  if (refMs !== null && Number.isFinite(refMs) && Math.abs(refMs) > 1e-9) {
    markers.push({ name: 'Ref', xMs: refMs, kind: 'warn' });
  }
  return markers;
}

/** The largest difference between two neighbours that are both non-null; `0` for fewer than two points. */
export function largestStep(points: CurvePoint[]): number {
  let largest = 0;
  let previous: number | null = null;
  for (const [, y] of points) {
    if (y === null) {
      previous = null;
      continue;
    }
    if (previous !== null) {
      largest = Math.max(largest, Math.abs(y - previous));
    }
    previous = y;
  }
  return largest;
}
