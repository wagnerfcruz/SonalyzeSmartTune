#!/usr/bin/env python3
"""T29 — Python bench for the subwoofer junction candidates of T10.

Reads the dual-engine review contract (``PythonReviewInput``) as JSON on stdin and writes the bench's own reading of
the SAME candidates as JSON on stdout. The bench is an INDEPENDENT implementation of the junction method: it does not
import, call or shell out to the C# engine, and it does not read any file of this repository. It re-derives the
crossover biquads, the all-pass sections, the rotation law, the PEQ bands, the delay, the polarity and the gain from
the contract's own numbers, then reads the same metrics the C# engine reads (Largura_30, Perda_de_Soma, Vale,
Nulo_Robusto, the crossing column) and orders the candidates by the same published rule.

The formulas are the method's, restated from the design's table (see THIRD-PARTY-NOTICES.md, section 13): the RBJ
cookbook biquads, the Butterworth/Linkwitz-Riley/Bessel/Chebyshev prototypes, the ±30° phase window, the −3.5 dB dip
limit, the seven robust-null perturbations and the near-tie tolerances. Where a formula is shared with the C# engine,
the shared origin is stated in the notices; where the bench computes something the C# engine does not (its own
ordering of the same candidates), it is the bench's own criterion and the report says so.

Only the standard library is used: no numpy, no scipy, no third-party package. The bench must run on a machine where
the native C# flow already works, without installing anything.

Usage:
    python3 scripts/t29_python_review.py < contract.json > answer.json

Exit codes:
    0  the answer was written
    2  the contract could not be read (the reason is on stderr)
"""

from __future__ import annotations

import cmath
import functools
import json
import math
import sys

CONTRACT_VERSION = "1"

# The method's constants, restated from the design's table (JunctionConstants in the C# engine).
PHASE_WINDOW_DEG = 30.0
POINTS_PER_OCTAVE = 96.0
AVERAGE_OCTAVES = 1.0 / 6.0
NEAR_TIE_MARGIN_OCT = 0.02
NEAR_TIE_LOSS_DB = 0.1
DIP_LIMIT_DB = -3.5
SUM_LOSS_FLOOR_DB = -120.0
PHASE_FLOOR_DB = -40.0
NULL_BAND_FLOOR_DB = 20.0
LEAK_DB = -24.0
UPPER_LEAK_DB = -30.0
LEAK_ANCHOR_HZ = 65.0
LEAK_POINT_MULTIPLE = 100.0
LEAK_BAND_LOW_MULTIPLE = 125.0
LEAK_BAND_HIGH_MULTIPLE = 200.0

# The junction classes, restated from the design's table (JunctionClass in the C# engine).
JUNCTION_CLASSES = {
    "grave": {
        "crossing": (35.0, 200.0),
        "grid": (20.0, 630.0),
        "dip_band": (45.0, 110.0),
        "dip_fit_band": (100.0, 250.0),
        "power_sum": False,
        "reach_ms": 0.10,
    },
    "midbass-mid": {
        "crossing": (150.0, 800.0),
        "grid": (20.0, 1600.0),
        "dip_band": (180.0, 600.0),
        "dip_fit_band": (700.0, 1500.0),
        "power_sum": False,
        "reach_ms": 0.10,
    },
    "mid-tweeter": {
        "crossing": (1200.0, 7000.0),
        "grid": (400.0, 20000.0),
        "dip_band": (1600.0, 6300.0),
        "dip_fit_band": (700.0, 1500.0),
        "power_sum": True,
        "reach_ms": 0.02,
    },
}

# The seven perturbations the robust null is measured under (Req. 13.10): delay in seconds, gain in dB.
PERTURBATIONS = (
    (0.0, 0.0),
    (20e-6, 0.0),
    (-20e-6, 0.0),
    (0.0, 0.5),
    (0.0, -0.5),
    (15e-6, 0.35),
    (-15e-6, -0.35),
)

# The Bessel prototype normalized to -3 dB: (FSF, Q) pairs plus the odd real pole's FSF.
BESSEL_PROTOTYPE = {
    1: ((), 1.0),
    2: (((1.272020, 0.577350),), None),
    3: (((1.447617, 0.691047),), 1.322676),
    4: (((1.430172, 0.521935), (1.603358, 0.805538)), None),
    6: (((1.603919, 0.510318), (1.689168, 0.611195), (1.904708, 1.023314)), None),
    8: (((1.778466, 0.505991), (1.832093, 0.559609), (1.953196, 0.710852), (2.188726, 1.225669)), None),
}

NYQUIST_FRACTION = 0.499
MAX_CHEBYSHEV_RIPPLE_DB = 3.0


def clamp_below_nyquist(hz: float, rate: float) -> float:
    return min(hz, rate * NYQUIST_FRACTION)


def biquad_response(b0, b1, b2, a1, a2, hz: float, rate: float) -> complex:
    """H(z) = (b0 + b1 z^-1 + b2 z^-2) / (1 - a1 z^-1 - a2 z^-2), the miniDSP additive-feedback convention."""
    omega = 2.0 * math.pi * hz / rate
    z1 = cmath.exp(complex(0.0, -omega))
    z2 = z1 * z1
    numerator = b0 + b1 * z1 + b2 * z2
    denominator = 1.0 - a1 * z1 - a2 * z2
    return numerator / denominator


def second_order_section(hz: float, q: float, high_pass: bool, rate: float):
    """RBJ LP/HP, a1/a2 negated for the additive-feedback convention."""
    w0 = 2.0 * math.pi * clamp_below_nyquist(hz, rate) / rate
    cos = math.cos(w0)
    alpha = math.sin(w0) / (2.0 * q)
    a0 = 1.0 + alpha
    if high_pass:
        b0 = (1.0 + cos) / 2.0 / a0
        b1 = -(1.0 + cos) / a0
    else:
        b0 = (1.0 - cos) / 2.0 / a0
        b1 = (1.0 - cos) / a0
    a1 = (-2.0 * cos) / a0
    a2 = (1.0 - alpha) / a0
    return (b0, b1, b0, -a1, -a2)


def first_order_section(hz: float, high_pass: bool, rate: float):
    k = math.tan(math.pi * clamp_below_nyquist(hz, rate) / rate)
    a0 = k + 1.0
    b0 = 1.0 / a0 if high_pass else k / a0
    b1 = -1.0 / a0 if high_pass else k / a0
    a1 = (k - 1.0) / a0
    return (b0, b1, 0.0, -a1, 0.0)


def scaled_section_hz(corner_hz: float, fsf: float, high_pass: bool, rate: float) -> float:
    """FSF applied in the prewarped domain: a direct digital multiply lands many dB off near the top of the band."""
    corner = clamp_below_nyquist(corner_hz, rate)
    warped_corner = math.tan(math.pi * corner / rate)
    warped_section = warped_corner / fsf if high_pass else warped_corner * fsf
    return rate / math.pi * math.atan(warped_section)


def append_butterworth(sections, order: int, hz: float, high_pass: bool, rate: float) -> None:
    for k in range(1, order // 2 + 1):
        q = 1.0 / (2.0 * math.sin((2 * k - 1) * math.pi / (2.0 * order)))
        sections.append(second_order_section(hz, q, high_pass, rate))
    if order % 2 == 1:
        sections.append(first_order_section(hz, high_pass, rate))


def append_bessel(sections, order: int, hz: float, high_pass: bool, rate: float) -> None:
    pairs, real_fsf = BESSEL_PROTOTYPE[order]
    for fsf, q in pairs:
        sections.append(second_order_section(scaled_section_hz(hz, fsf, high_pass, rate), q, high_pass, rate))
    if real_fsf is not None:
        sections.append(first_order_section(scaled_section_hz(hz, real_fsf, high_pass, rate), high_pass, rate))


def append_chebyshev(sections, order: int, hz: float, ripple_db: float, high_pass: bool, rate: float) -> None:
    epsilon = math.sqrt(10.0 ** (ripple_db / 10.0) - 1.0)
    a = math.asinh(1.0 / epsilon) / order
    sinh_a = math.sinh(a)
    cosh_a = math.cosh(a)
    omega3 = math.cosh(math.acosh(1.0 / epsilon) / order)
    first_index = len(sections)
    for k in range(1, order // 2 + 1):
        theta = (2 * k - 1) * math.pi / (2.0 * order)
        sigma = -sinh_a * math.sin(theta)
        omega = cosh_a * math.cos(theta)
        radius = math.sqrt(sigma * sigma + omega * omega)
        q = radius / (-2.0 * sigma)
        sections.append(second_order_section(
            scaled_section_hz(hz, radius / omega3, high_pass, rate), q, high_pass, rate))
    if order % 2 == 1:
        sections.append(first_order_section(scaled_section_hz(hz, sinh_a / omega3, high_pass, rate), high_pass, rate))
    else:
        gain = 10.0 ** (-ripple_db / 20.0)
        b0, b1, b2, a1, a2 = sections[first_index]
        sections[first_index] = (b0 * gain, b1 * gain, b2 * gain, a1, a2)


def crossover_sections(family: str, slope: int, hz: float, high_pass: bool, rate: float):
    order = slope // 6
    sections = []
    if family == "LinkwitzRiley":
        append_butterworth(sections, order // 2, hz, high_pass, rate)
        append_butterworth(sections, order // 2, hz, high_pass, rate)
    elif family == "Bessel":
        append_bessel(sections, order, hz, high_pass, rate)
    elif family == "Chebyshev":
        append_chebyshev(sections, order, hz, 1.0, high_pass, rate)
    else:
        append_butterworth(sections, order, hz, high_pass, rate)
    return sections


def all_pass_sections(order: int, hz: float, q: float, rate: float):
    """RBJ all-pass, a1/a2 negated for the additive convention; numerator = reversed denominator gives |H| = 1."""
    if order == 1:
        k = math.tan(math.pi * clamp_below_nyquist(hz, rate) / rate)
        a = (k - 1.0) / (k + 1.0)
        return [(a, 1.0, 0.0, -a, 0.0)]
    w0 = 2.0 * math.pi * clamp_below_nyquist(hz, rate) / rate
    cos = math.cos(w0)
    alpha = math.sin(w0) / (2.0 * q)
    a0 = 1.0 + alpha
    b0 = (1.0 - alpha) / a0
    b1 = (-2.0 * cos) / a0
    b2 = 1.0
    a1 = (-2.0 * cos) / a0
    a2 = (1.0 - alpha) / a0
    return [(b0, b1, b2, -a1, -a2)]


def peaking_section(hz: float, q: float, gain_db: float, rate: float):
    a = 10.0 ** (gain_db / 40.0)
    w0 = 2.0 * math.pi * clamp_below_nyquist(hz, rate) / rate
    cos = math.cos(w0)
    alpha = math.sin(w0) / (2.0 * q)
    a0 = 1.0 + alpha / a
    b0 = (1.0 + alpha * a) / a0
    b1 = (-2.0 * cos) / a0
    b2 = (1.0 - alpha * a) / a0
    a1 = (-2.0 * cos) / a0
    a2 = (1.0 - alpha / a) / a0
    return (b0, b1, b2, -a1, -a2)


def shelving_section(hz: float, q: float, gain_db: float, low: bool, rate: float):
    a = 10.0 ** (gain_db / 40.0)
    w0 = 2.0 * math.pi * clamp_below_nyquist(hz, rate) / rate
    cos = math.cos(w0)
    alpha = math.sin(w0) / (2.0 * q)
    a_plus = a + 1.0
    a_minus = a - 1.0
    knee = 2.0 * math.sqrt(a) * alpha
    if low:
        b0 = a * (a_plus - a_minus * cos + knee)
        b1 = 2.0 * a * (a_minus - a_plus * cos)
        b2 = a * (a_plus - a_minus * cos - knee)
        a0 = a_plus + a_minus * cos + knee
        a1 = -2.0 * (a_minus + a_plus * cos)
        a2 = a_plus + a_minus * cos - knee
    else:
        b0 = a * (a_plus + a_minus * cos + knee)
        b1 = -2.0 * a * (a_minus + a_plus * cos)
        b2 = a * (a_plus + a_minus * cos - knee)
        a0 = a_plus - a_minus * cos + knee
        a1 = 2.0 * (a_minus - a_plus * cos)
        a2 = a_plus - a_minus * cos - knee
    return (b0 / a0, b1 / a0, b2 / a0, -(a1 / a0), -(a2 / a0))


def peq_section(band: dict, rate: float):
    kind = band["type"]
    hz = band["frequencyHz"]
    q = band["q"]
    gain = band["gainDb"]
    if kind == "AllPassFirstOrder":
        return all_pass_sections(1, hz, q, rate)[0]
    if kind == "AllPassSecondOrder":
        return all_pass_sections(2, hz, q, rate)[0]
    if kind == "LowShelf":
        return shelving_section(hz, q, gain, True, rate)
    if kind == "HighShelf":
        return shelving_section(hz, q, gain, False, rate)
    return peaking_section(hz, q, gain, rate)


def lag_degrees(order: int, q: float, corner_hz: float, reference_hz: float, rate: float) -> float:
    """Lag of an all-pass at the reference, unfolded into [0°, 180°] for the first order and [0°, 360°] for the second."""
    response = complex(1.0, 0.0)
    for section in all_pass_sections(order, corner_hz, q, rate):
        response *= biquad_response(*section, reference_hz, rate)
    lag = -cmath.phase(response) * 180.0 / math.pi
    span = 180.0 if order == 1 else 360.0
    while lag < 0.0:
        lag += 360.0
    return min(lag, span)


def solve_corner_hz(order: int, q: float, degrees: float, reference_hz: float, rate: float) -> float:
    """The corner that delivers `degrees` of lag at the reference; NaN when the order cannot reach that angle."""
    maximum = 180.0 if order == 1 else 360.0
    if not (degrees > 0.0) or degrees >= maximum:
        return math.nan
    ceiling = min(reference_hz * 64.0, rate * 0.45)
    low = max(reference_hz / 4096.0, 1e-3)
    if lag_degrees(order, q, low, reference_hz, rate) < degrees:
        return math.nan
    for _ in range(200):
        if lag_degrees(order, q, ceiling, reference_hz, rate) <= degrees:
            break
        ceiling *= 2.0
        if ceiling > rate * 0.45:
            return math.nan
    high = ceiling
    for _ in range(80):
        middle = math.sqrt(low * high)
        if lag_degrees(order, q, middle, reference_hz, rate) >= degrees:
            low = middle
        else:
            high = middle
    return math.sqrt(low * high)


def rotation_factor(chain: dict, hz: float, rate: float) -> complex:
    """The factor the chain's rotation applies at `hz`, by the law the contract names."""
    degrees = chain.get("rotationDegrees")
    reference = chain.get("rotationReferenceHz") or 0.0
    law = chain.get("rotationLaw")
    if degrees is None or not (degrees > 0.0) or not (reference > 0.0) or law is None:
        return complex(1.0, 0.0)
    if law == "constant":
        return cmath.exp(complex(0.0, -degrees * math.pi / 180.0))
    order = int(chain.get("rotationLawOrder") or 2)
    q = float(chain.get("rotationLawQ") or 1.0)
    if law == "fixedReference":
        reference = float(chain.get("rotationLawFixedHz") or reference)
    corner = solve_corner_hz(order, q, degrees, reference, rate)
    if not math.isfinite(corner) or corner <= 0.0:
        return complex(1.0, 0.0)
    response = complex(1.0, 0.0)
    for section in all_pass_sections(order, corner, q, rate):
        response *= biquad_response(*section, hz, rate)
    return response


def chain_response(chain: dict, hz: float, rate: float) -> complex:
    """The product a candidate's chain multiplies each bin by, in the order the C# simulator applies it."""
    value = complex(10.0 ** (chain["gainDb"] / 20.0) * (-1.0 if chain["invert"] else 1.0), 0.0)
    high_pass = chain.get("highPass")
    low_pass = chain.get("lowPass")
    if high_pass is not None:
        for section in crossover_sections(high_pass["family"], high_pass["slopeDbPerOctave"],
                                          high_pass["frequencyHz"], True, rate):
            value *= biquad_response(*section, hz, rate)
    if low_pass is not None:
        for section in crossover_sections(low_pass["family"], low_pass["slopeDbPerOctave"],
                                          low_pass["frequencyHz"], False, rate):
            value *= biquad_response(*section, hz, rate)
    value *= rotation_factor(chain, hz, rate)
    all_pass = chain.get("allPass")
    if all_pass is not None:
        order = int(all_pass["order"])
        q = 1.0 if order == 1 else float(all_pass["q"])
        for section in all_pass_sections(order, all_pass["frequencyHz"], q, rate):
            value *= biquad_response(*section, hz, rate)
    for band in chain.get("peq") or ():
        value *= biquad_response(*peq_section(band, rate), hz, rate)
    delay_ms = chain.get("delayMs") or 0.0
    if delay_ms != 0.0:
        value *= cmath.exp(complex(0.0, -2.0 * math.pi * hz * delay_ms / 1000.0))
    return value


def simulate(plant: dict, chain: dict, rate: float):
    """The plant multiplied by the chain, bin by bin; None where the plant carries nothing."""
    frequencies = plant["frequenciesHz"]
    re = plant["re"]
    im = plant["im"]
    out = []
    for i, hz in enumerate(frequencies):
        if not (math.isfinite(re[i]) and math.isfinite(im[i])):
            out.append(None)
            continue
        out.append(complex(re[i], im[i]) * chain_response(chain, hz, rate))
    return out


def magnitude_db(value) -> float:
    if value is None:
        return math.nan
    magnitude = abs(value)
    return 20.0 * math.log10(magnitude) if magnitude > 0.0 else math.nan


def level_db(value) -> float:
    """A bin's level in dB; an exact cancellation reads the floor, never NaN."""
    if value is None:
        return math.nan
    magnitude = abs(value)
    if not math.isfinite(magnitude):
        return math.nan
    return 20.0 * math.log10(magnitude) if magnitude > 0.0 else SUM_LOSS_FLOOR_DB


def relative_phase(a: complex, b: complex) -> float:
    ratio = b * a.conjugate()
    if not (abs(ratio) > 0.0):
        return 0.0
    return math.atan2(ratio.imag, ratio.real)


def wrap_to_pi(radians: float) -> float:
    while radians > math.pi:
        radians -= 2.0 * math.pi
    while radians <= -math.pi:
        radians += 2.0 * math.pi
    return radians


def in_phase(a, b, limit: float) -> bool:
    if a is None or b is None:
        return False
    if not (abs(a) > 0.0) or not (abs(b) > 0.0):
        return False
    return abs(relative_phase(a, b)) <= limit


def crossing_index(lower_db, upper_db, first: int, last: int):
    """The first place (lower − upper) DESCENDS through zero inside [first, last]."""
    count = min(len(lower_db), len(upper_db))
    start = max(0, first)
    end = min(count - 1, last)
    seen_non_negative = False
    for i in range(start, end + 1):
        lower = lower_db[i]
        upper = upper_db[i]
        if not (math.isfinite(lower) and math.isfinite(upper)):
            continue
        difference = lower - upper
        if difference >= 0.0:
            seen_non_negative = True
            continue
        if seen_non_negative:
            return i
    return None


def width_30_oct(a, b, crossing: int) -> float:
    count = min(len(a), len(b))
    if crossing < 0 or crossing >= count:
        return 0.0
    limit = PHASE_WINDOW_DEG * math.pi / 180.0
    if not in_phase(a[crossing], b[crossing], limit):
        return 0.0
    left = crossing
    while left > 0 and in_phase(a[left - 1], b[left - 1], limit):
        left -= 1
    right = crossing
    while right < count - 1 and in_phase(a[right + 1], b[right + 1], limit):
        right += 1
    return (right - left) / POINTS_PER_OCTAVE


def try_pair(lower, upper):
    if lower is None or upper is None:
        return None
    magnitude_a = abs(lower)
    magnitude_b = abs(upper)
    if not (magnitude_a > 0.0) or not (magnitude_b > 0.0):
        return None
    if not (math.isfinite(magnitude_a) and math.isfinite(magnitude_b)):
        return None
    return (lower, upper)


def sum_loss_db(a, b, frequencies, fx: float) -> float:
    if not (fx > 0.0):
        return math.nan
    low = fx / math.sqrt(2.0)
    high = fx * math.sqrt(2.0)
    total = 0.0
    count = 0
    length = min(len(a), len(b), len(frequencies))
    for i in range(length):
        hz = frequencies[i]
        if hz < low or hz > high:
            continue
        pair = try_pair(a[i], b[i])
        if pair is None:
            continue
        lower, upper = pair
        denominator = abs(lower) + abs(upper)
        numerator = abs(lower + upper)
        value = 20.0 * math.log10(numerator / denominator) if numerator > 0.0 else SUM_LOSS_FLOOR_DB
        total += max(SUM_LOSS_FLOOR_DB, value)
        count += 1
    return total / count if count > 0 else math.nan


def dip_db(summed, frequencies, target, junction: dict) -> float:
    length = min(len(summed), len(frequencies), len(target))
    fit_low, fit_high = junction["dip_fit_band"]
    dip_low, dip_high = junction["dip_band"]
    fit_sum = 0.0
    fit_count = 0
    fit_readings = 0
    for i in range(length):
        hz = frequencies[i]
        if hz < fit_low or hz > fit_high:
            continue
        value = summed[i]
        t = target[i]
        if value is not None and t is not None and math.isfinite(t):
            fit_readings += 1
            magnitude = abs(value)
            if magnitude > 0.0:
                fit_sum += 20.0 * math.log10(magnitude) - t
                fit_count += 1
    if fit_readings == 0:
        return math.nan
    offset = fit_sum / fit_count if fit_count > 0 else 0.0
    worst = math.inf
    any_reading = False
    for i in range(length):
        hz = frequencies[i]
        if hz < dip_low or hz > dip_high:
            continue
        value = summed[i]
        t = target[i]
        if value is not None and t is not None and math.isfinite(t):
            any_reading = True
            worst = min(worst, level_db(value) - offset - t)
    return worst if any_reading else math.nan


def robust_worst_null_db(a, b, frequencies, band) -> float:
    length = min(len(a), len(b), len(frequencies))
    bins = []
    maximum = -math.inf
    for i in range(length):
        hz = frequencies[i]
        if hz < band[0] or hz > band[1]:
            continue
        pair = try_pair(a[i], b[i])
        if pair is None:
            continue
        bins.append(i)
        level = abs(pair[0]) + abs(pair[1])
        if level > maximum:
            maximum = level
    if not bins or not math.isfinite(maximum) or not (maximum > 0.0):
        return math.nan
    floor = maximum * 10.0 ** (-NULL_BAND_FLOOR_DB / 20.0)
    worst = 0.0
    for delay_seconds, gain_db in PERTURBATIONS:
        gain = 10.0 ** (gain_db / 20.0)
        for i in bins:
            lower, upper = try_pair(a[i], b[i])
            level = abs(lower) + abs(upper)
            if not (level >= floor):
                continue
            shifted = upper * gain * cmath.exp(complex(0.0, -2.0 * math.pi * frequencies[i] * delay_seconds))
            numerator = abs(lower + shifted)
            denominator = abs(lower) + gain * abs(upper)
            if not (denominator > 0.0):
                continue
            value = 20.0 * math.log10(numerator / denominator) if numerator > 0.0 else SUM_LOSS_FLOOR_DB
            worst = min(worst, max(SUM_LOSS_FLOOR_DB, value))
    return worst


def residual_group_delay_ms(pairs, frequencies, band) -> float:
    """The median of the local slope readings of arg(a/b) over the useful overlap, in ms; NaN when unsupported."""
    samples = []
    for lower, upper in pairs:
        length = min(len(lower), len(upper), len(frequencies))
        peak_lower = 0.0
        peak_upper = 0.0
        for i in range(length):
            if frequencies[i] < band[0] or frequencies[i] > band[1]:
                continue
            if lower[i] is not None:
                peak_lower = max(peak_lower, abs(lower[i]))
            if upper[i] is not None:
                peak_upper = max(peak_upper, abs(upper[i]))
        if not (peak_lower > 0.0) or not (peak_upper > 0.0):
            continue
        floor_lower = peak_lower * 10.0 ** (PHASE_FLOOR_DB / 20.0)
        floor_upper = peak_upper * 10.0 ** (PHASE_FLOOR_DB / 20.0)
        segment_hz = []
        segment_phase = []
        for i in range(length + 1):
            usable = (
                i < length
                and band[0] <= frequencies[i] <= band[1]
                and lower[i] is not None
                and upper[i] is not None
                and abs(lower[i]) >= floor_lower
                and abs(upper[i]) >= floor_upper
                and abs(lower[i]) > 0.0
                and abs(upper[i]) > 0.0
            )
            if usable:
                phase = relative_phase(upper[i], lower[i])
                unwrapped = phase if not segment_phase else segment_phase[-1] + wrap_to_pi(phase - wrap_to_pi(segment_phase[-1]))
                segment_hz.append(frequencies[i])
                segment_phase.append(unwrapped)
                continue
            for j in range(1, len(segment_hz)):
                delta_f = segment_hz[j] - segment_hz[j - 1]
                if not (delta_f > 0.0):
                    continue
                samples.append(-1000.0 / (2.0 * math.pi) * (segment_phase[j] - segment_phase[j - 1]) / delta_f)
            segment_hz = []
            segment_phase = []
    if len(samples) < 4:
        return math.nan
    samples.sort()
    middle = len(samples) // 2
    return samples[middle] if len(samples) % 2 == 1 else 0.5 * (samples[middle - 1] + samples[middle])


def median(values) -> float:
    finite = sorted(v for v in values if math.isfinite(v))
    if not finite:
        return math.nan
    middle = len(finite) // 2
    return finite[middle] if len(finite) % 2 == 1 else 0.5 * (finite[middle - 1] + finite[middle])


def minimum_or_zero(values) -> float:
    finite = [v for v in values if math.isfinite(v)]
    return min(finite) if finite else 0.0


def minimum_or_floor(values) -> float:
    finite = [v for v in values if not math.isnan(v)]
    if not finite:
        return math.nan
    return min(SUM_LOSS_FLOOR_DB if not math.isfinite(v) else v for v in finite)


def minimum_finite_or_nan(values) -> float:
    finite = [v for v in values if math.isfinite(v)]
    return min(finite) if finite else math.nan


def realizable_gains(relative_db: float, sub_ceiling_db: float, gain_max_db: float, gain_step_db: float):
    """The relative level the search dials and the gains the device physically takes."""
    ceiling = min(sub_ceiling_db, gain_max_db)
    if relative_db <= ceiling:
        return (quantize_gain(relative_db, gain_step_db), 0.0)
    excess = relative_db - ceiling
    return (quantize_gain(ceiling, gain_step_db), quantize_gain(-excess, gain_step_db))


def quantize_gain(db: float, step: float) -> float:
    return round(db / step) * step


def common_crossing_column(sides, junction: dict):
    """The ONE crossing column every point of both sides reads: the difference of the RMS magnitudes across the points."""
    template = None
    for side in sides:
        if side:
            template = side[0]["frequencies"]
            break
    if template is None or not template:
        return -1
    count = len(template)
    lower_power = [0.0] * count
    upper_power = [0.0] * count
    pair_counts = [0] * count
    for side in sides:
        for point in side:
            sub = point["sub"]
            mid = point["mid"]
            for i in range(min(count, len(sub), len(mid))):
                if sub[i] is None or mid[i] is None:
                    continue
                sub_power = abs(sub[i]) ** 2
                mid_power = abs(mid[i]) ** 2
                if math.isfinite(sub_power) and math.isfinite(mid_power):
                    lower_power[i] += sub_power
                    upper_power[i] += mid_power
                    pair_counts[i] += 1
    lower = []
    upper = []
    for i in range(count):
        lower.append(10.0 * math.log10(lower_power[i] / pair_counts[i])
                     if pair_counts[i] > 0 and lower_power[i] > 0.0 else math.nan)
        upper.append(10.0 * math.log10(upper_power[i] / pair_counts[i])
                     if pair_counts[i] > 0 and upper_power[i] > 0.0 else math.nan)
    first = -1
    last = -1
    for i in range(count):
        hz = template[i]
        if hz < junction["crossing"][0] or hz > junction["crossing"][1]:
            continue
        if first < 0:
            first = i
        last = i
    if first < 0:
        return -1
    index = crossing_index(lower, upper, first, last)
    return -1 if index is None else index


def evaluate_candidate(candidate: dict, contract: dict, junction: dict):
    """One candidate's reading at every point of both sides, and the aggregate the ranking reads."""
    rate = contract["processorSampleRateHz"]
    sides = []
    for side_name, side in (("esquerdo", contract["left"]), ("direito", contract["right"])):
        chain = candidate["leftChain"] if side_name == "esquerdo" else candidate["rightChain"]
        points = []
        for sub_plant, mid_plant in zip(side["sub"], side["midbass"]):
            points.append({
                "side": side_name,
                "pointId": sub_plant["pointId"],
                "position": sub_plant.get("position", "fora"),
                "frequencies": sub_plant["frequenciesHz"],
                "sub": simulate(sub_plant, candidate["subChain"], rate),
                "mid": simulate(mid_plant, chain, rate),
            })
        sides.append(points)

    column = common_crossing_column(sides, junction)
    frequencies = sides[0][0]["frequencies"] if sides and sides[0] else []
    target = contract.get("targetDb")
    if target is None:
        target = [0.0] * len(frequencies)

    readings = []
    widths = []
    losses = []
    dips = []
    nulls = []
    crossings = []
    for side in sides:
        for point in side:
            sub = point["sub"]
            mid = point["mid"]
            summed = [a + b if a is not None and b is not None else None for a, b in zip(sub, mid)]
            sum_db = [level_db(v) if v is not None else None for v in summed]
            sum_phase = [cmath.phase(v) * 180.0 / math.pi if v is not None else None for v in summed]
            if column < 0:
                readings.append({
                    "side": point["side"], "pointId": point["pointId"], "position": point["position"],
                    "crossingHz": None,
                    "widthOct": 0.0, "lossDb": SUM_LOSS_FLOOR_DB, "dipDb": SUM_LOSS_FLOOR_DB,
                    "robustNullDb": None, "residualGroupDelayMs": None,
                    "sumDb": sum_db, "sumPhaseDeg": sum_phase,
                })
                widths.append(0.0)
                losses.append(SUM_LOSS_FLOOR_DB)
                dips.append(SUM_LOSS_FLOOR_DB)
                nulls.append(math.nan)
                crossings.append(math.nan)
                continue
            fx = frequencies[column]
            width = width_30_oct(sub, mid, column)
            loss = sum_loss_db(sub, mid, frequencies, fx)
            dip = dip_db(summed, frequencies, target, junction)
            robust = robust_worst_null_db(sub, mid, frequencies, junction["crossing"])
            group_delay = residual_group_delay_ms([(sub, mid)], frequencies, junction["crossing"])
            readings.append({
                "side": point["side"], "pointId": point["pointId"], "position": point["position"],
                "crossingHz": fx,
                "widthOct": width, "lossDb": loss, "dipDb": dip, "robustNullDb": robust,
                "residualGroupDelayMs": group_delay,
                "sumDb": sum_db, "sumPhaseDeg": sum_phase,
            })
            widths.append(width)
            losses.append(loss)
            dips.append(dip)
            nulls.append(robust)
            crossings.append(fx)

    # The worst side's residual group delay: the median of each side's per-point readings, then the largest magnitude.
    side_medians = []
    for side in sides:
        values = [reading["residualGroupDelayMs"] for reading in readings
                  if reading["side"] == side[0]["side"] if reading["residualGroupDelayMs"] is not None]
        if values:
            side_medians.append(median(values))
    group_delay = max(side_medians) if side_medians else math.nan

    median_dip = median(dips)
    return {
        "key": candidate["key"],
        "frontShiftTicks": candidate["frontShiftTicks"],
        "subInvert": candidate["subInvert"],
        "subLevelDb": candidate["subLevelDb"],
        # The subwoofer's chain is kept on the evaluated candidate: the Margin's frontier reads its rotation and its
        # all-pass, so two candidates that differ only there never share a neighbourhood.
        "subChain": candidate["subChain"],
        "worstWidthOct": minimum_or_zero(widths),
        "medianWidthOct": median(widths),
        "worstLossDb": minimum_or_floor(losses),
        "medianLossDb": median(losses),
        "medianDipDb": median_dip,
        "meetsDipLimit": math.isfinite(median_dip) and median_dip >= DIP_LIMIT_DB,
        "robustNullDb": minimum_finite_or_nan(nulls),
        "crossingHz": median(crossings),
        "residualGroupDelayMs": group_delay,
        "points": readings,
    }


def dip_distance(median_dip_db: float) -> float:
    return abs(median_dip_db - DIP_LIMIT_DB) if math.isfinite(median_dip_db) else math.inf


def compare_base(left: dict, right: dict, any_passes: bool) -> int:
    """The bench's own ordering rule, restated from the design: dip passers first, then Margin, worst width, median width."""
    if left["meetsDipLimit"] != right["meetsDipLimit"] and any_passes:
        return -1 if left["meetsDipLimit"] else 1
    if not any_passes:
        by_distance = dip_distance(left["medianDipDb"]) - dip_distance(right["medianDipDb"])
        if by_distance != 0.0:
            return -1 if by_distance < 0.0 else 1
    by_margin = right["marginOct"] - left["marginOct"]
    if by_margin != 0.0:
        return -1 if by_margin < 0.0 else 1
    by_worst = right["worstWidthOct"] - left["worstWidthOct"]
    if by_worst != 0.0:
        return -1 if by_worst < 0.0 else 1
    by_median = right["medianWidthOct"] - left["medianWidthOct"]
    if by_median != 0.0:
        return -1 if by_median < 0.0 else 1
    return 0


def near_tie(candidate: dict, leader: dict, any_passes: bool) -> bool:
    return (
        (any_passes or dip_distance(candidate["medianDipDb"]) == dip_distance(leader["medianDipDb"]))
        and candidate["meetsDipLimit"] == leader["meetsDipLimit"]
        and abs(candidate["marginOct"] - leader["marginOct"]) < NEAR_TIE_MARGIN_OCT
        and abs(candidate["medianLossDb"] - leader["medianLossDb"]) < NEAR_TIE_LOSS_DB
    )


def by_tie_break(left: dict, right: dict) -> int:
    by_delay = abs(left["frontShiftTicks"]) - abs(right["frontShiftTicks"])
    if by_delay != 0:
        return -1 if by_delay < 0 else 1
    if left["subInvert"] != right["subInvert"]:
        return 1 if left["subInvert"] else -1
    return -1 if left["key"] < right["key"] else (1 if left["key"] > right["key"] else 0)


def rank(candidates):
    """The bench's ordering of the same candidates: the leader by the exact rule, the near-tie group around it, then the rest."""
    if not candidates:
        return []
    any_passes = any(c["meetsDipLimit"] for c in candidates)
    leader = candidates[0]
    for candidate in candidates[1:]:
        if compare_base(candidate, leader, any_passes) < 0:
            leader = candidate
    near_ties = []
    others = []
    for candidate in candidates:
        if candidate is leader or near_tie(candidate, leader, any_passes):
            near_ties.append(candidate)
        else:
            others.append(candidate)
    near_ties.sort(key=lambda c: (abs(c["frontShiftTicks"]), 1 if c["subInvert"] else 0, c["key"]))
    others.sort(key=functools.cmp_to_key(lambda a, b: compare_base(a, b, any_passes)))
    return [c["key"] for c in near_ties] + [c["key"] for c in others]


def same_all_pass(left: dict, right: dict) -> bool:
    """Two chains dial the same all-pass: both none, or the same order, corner and Q."""
    a = left.get("allPass")
    b = right.get("allPass")
    if a is None or b is None:
        return a is None and b is None
    return (
        int(a.get("order", 0)) == int(b.get("order", 0))
        and abs(float(a.get("frequencyHz", 0.0)) - float(b.get("frequencyHz", 0.0))) <= 1e-9
        and abs(float(a.get("q", 0.0)) - float(b.get("q", 0.0))) <= 1e-9
    )


def same_frontier(candidate: dict, other: dict, reach: int) -> bool:
    """Two candidates share the Margin's frontier only when they dial the SAME polarity, level, rotation and all-pass
    and their delays are within the reach — the neighbourhood the C# engine reads the Margin over."""
    if other is candidate:
        return True
    if other["subInvert"] != candidate["subInvert"]:
        return False
    if abs(other["subLevelDb"] - candidate["subLevelDb"]) > 1e-9:
        return False
    if abs(other["frontShiftTicks"] - candidate["frontShiftTicks"]) > reach:
        return False
    left_chain = candidate["subChain"]
    right_chain = other["subChain"]
    if abs(float(left_chain.get("rotationDegrees") or 0.0) - float(right_chain.get("rotationDegrees") or 0.0)) > 1e-9:
        return False
    return same_all_pass(left_chain, right_chain)


def margin_of(candidate: dict, reach_ticks: int, all_candidates) -> float:
    """The Margin: the smallest worst width within the reach, over the candidates of the SAME frontier (polarity, level,
    rotation and all-pass), which is the neighbourhood the C# engine reads it over."""
    margin = candidate["worstWidthOct"]
    for other in all_candidates:
        if other is candidate:
            continue
        if not same_frontier(candidate, other, reach_ticks):
            continue
        margin = min(margin, other["worstWidthOct"])
    return margin


def reach_ticks(reach_ms: float, step_ms: float) -> int:
    if reach_ms <= 0.0:
        return 0
    return 1 if step_ms > reach_ms else int(math.floor((reach_ms + 1e-9) / step_ms))


def review(contract: dict) -> dict:
    junction = JUNCTION_CLASSES.get(contract["junctionClassName"])
    if junction is None:
        raise ValueError(f"unknown junction class: {contract['junctionClassName']}")
    if contract.get("contractVersion") != CONTRACT_VERSION:
        raise ValueError(f"unsupported contract version: {contract.get('contractVersion')}")

    evaluated = [evaluate_candidate(candidate, contract, junction) for candidate in contract["candidates"]]
    reach = reach_ticks(junction["reach_ms"], contract["delayStepMs"])
    for candidate in evaluated:
        candidate["marginOct"] = margin_of(candidate, reach, evaluated)

    order = rank(evaluated)
    by_key = {candidate["key"]: candidate for candidate in evaluated}
    return {
        "contractVersion": CONTRACT_VERSION,
        "engine": "python-bench",
        "junctionClassName": contract["junctionClassName"],
        "candidates": [
            {
                "key": candidate["key"],
                "frontShiftTicks": candidate["frontShiftTicks"],
                "subInvert": candidate["subInvert"],
                "subLevelDb": candidate["subLevelDb"],
                "marginOct": candidate["marginOct"],
                "worstWidthOct": candidate["worstWidthOct"],
                "medianWidthOct": candidate["medianWidthOct"],
                "worstLossDb": candidate["worstLossDb"],
                "medianLossDb": candidate["medianLossDb"],
                "medianDipDb": candidate["medianDipDb"],
                "meetsDipLimit": candidate["meetsDipLimit"],
                "robustNullDb": candidate["robustNullDb"],
                "crossingHz": candidate["crossingHz"],
                "residualGroupDelayMs": candidate["residualGroupDelayMs"],
                "points": candidate["points"],
            }
            for candidate in evaluated
        ],
        "order": order,
        "chosen": order[0] if order else None,
        "criteria": {
            "dipLimitDb": DIP_LIMIT_DB,
            "nearTieMarginOct": NEAR_TIE_MARGIN_OCT,
            "nearTieLossDb": NEAR_TIE_LOSS_DB,
            "reachTicks": reach,
            "order": "dip passers first; then Margin, worst width and median width descending; "
                     "the near-tie group around the leader by smaller |tau|, then normal polarity, then the key",
        },
    }


def sanitize(value):
    """Every non-finite float becomes None, so the answer is always valid JSON with no NaN or infinity in it."""
    if isinstance(value, float):
        return value if math.isfinite(value) else None
    if isinstance(value, dict):
        return {key: sanitize(item) for key, item in value.items()}
    if isinstance(value, (list, tuple)):
        return [sanitize(item) for item in value]
    return value


def main() -> int:
    try:
        contract = json.load(sys.stdin)
    except (json.JSONDecodeError, UnicodeDecodeError) as error:
        print(f"t29_python_review: could not read the contract: {error}", file=sys.stderr)
        return 2
    try:
        answer = review(contract)
    except (KeyError, TypeError, ValueError, ZeroDivisionError) as error:
        print(f"t29_python_review: could not review the contract: {error}", file=sys.stderr)
        return 2
    json.dump(sanitize(answer), sys.stdout, allow_nan=False)
    sys.stdout.write("\n")
    return 0


if __name__ == "__main__":
    sys.exit(main())
