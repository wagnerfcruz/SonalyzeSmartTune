import { useMemo } from 'react';

export interface SpectralQualityBarProps {
  /** Curve points `[freqHz, value | null]`; null or non-finite values mark rejected bands. */
  points?: readonly [number, number | null][];
  /** Optional explicit valid band override `[lowHz, highHz]`. */
  validRangeHz?: [number, number] | null;
  /** Active junction window `[lowHz, highHz]` highlighted on the bar. */
  junctionBandHz?: [number, number] | null;
  /** Logarithmic axis bounds; defaults to `[20, 20000]`. */
  xRangeHz?: [number, number];
}

interface QualitySegment {
  startPct: number;
  widthPct: number;
  valid: boolean;
}

function logPosPct(hz: number, minHz: number, maxHz: number): number {
  const clamped = Math.min(maxHz, Math.max(minHz, hz));
  const lo = Math.log10(minHz);
  const hi = Math.log10(maxHz);
  return ((Math.log10(clamped) - lo) / (hi - lo)) * 100;
}

export function formatHzLabel(hz: number): string {
  if (hz >= 1000) {
    const khz = hz / 1000;
    return `${khz.toFixed(khz >= 10 ? 1 : 2).replace(/\.?0+$/, '').replace('.', ',')} kHz`;
  }
  return `${Math.round(hz)} Hz`;
}

/**
 * Horizontal spectral-quality strip ("IR Filter") aligned to the logarithmic frequency axis (20 Hz – 20 kHz).
 * Green segments indicate reliable coherence/SNR; red/amber segments indicate rejected/null regions.
 */
export function SpectralQualityBar({
  points,
  validRangeHz,
  junctionBandHz,
  xRangeHz = [20, 20000]
}: SpectralQualityBarProps) {
  const [minHz, maxHz] = xRangeHz;

  const { segments, effectiveRange } = useMemo(() => {
    if (validRangeHz) {
      const [vLo, vHi] = validRangeHz;
      const pLo = logPosPct(vLo, minHz, maxHz);
      const pHi = logPosPct(vHi, minHz, maxHz);
      const segs: QualitySegment[] = [];
      if (pLo > 0.2) segs.push({ startPct: 0, widthPct: pLo, valid: false });
      segs.push({ startPct: pLo, widthPct: Math.max(0.5, pHi - pLo), valid: true });
      if (pHi < 99.8) segs.push({ startPct: pHi, widthPct: 100 - pHi, valid: false });
      return { segments: segs, effectiveRange: [vLo, vHi] as [number, number] };
    }

    if (!points || points.length === 0) {
      return {
        segments: [{ startPct: 0, widthPct: 100, valid: true }],
        effectiveRange: [minHz, maxHz] as [number, number]
      };
    }

    const sorted = [...points]
      .filter(([hz]) => hz >= minHz && hz <= maxHz)
      .sort((a, b) => a[0] - b[0]);

    if (sorted.length === 0) {
      return {
        segments: [{ startPct: 0, widthPct: 100, valid: false }],
        effectiveRange: null
      };
    }

    const segs: QualitySegment[] = [];
    let firstValid: number | null = null;
    let lastValid: number | null = null;
    let runValid = sorted[0][1] !== null && Number.isFinite(sorted[0][1]);
    let runStartPct = 0;

    for (let i = 0; i < sorted.length; i += 1) {
      const [hz, val] = sorted[i];
      const isValid = val !== null && Number.isFinite(val);
      if (isValid) {
        if (firstValid === null) firstValid = hz;
        lastValid = hz;
      }
      if (isValid !== runValid) {
        const boundaryPct = logPosPct(hz, minHz, maxHz);
        if (boundaryPct > runStartPct) {
          segs.push({ startPct: runStartPct, widthPct: boundaryPct - runStartPct, valid: runValid });
        }
        runValid = isValid;
        runStartPct = boundaryPct;
      }
    }

    if (100 > runStartPct) {
      segs.push({ startPct: runStartPct, widthPct: 100 - runStartPct, valid: runValid });
    }

    return {
      segments: segs,
      effectiveRange:
        firstValid !== null && lastValid !== null ? ([firstValid, lastValid] as [number, number]) : null
    };
  }, [points, validRangeHz, minHz, maxHz]);

  const bandStyle = useMemo(() => {
    if (!junctionBandHz) return null;
    const left = logPosPct(junctionBandHz[0], minHz, maxHz);
    const right = logPosPct(junctionBandHz[1], minHz, maxHz);
    return { left: `${left}%`, width: `${Math.max(1, right - left)}%` };
  }, [junctionBandHz, minHz, maxHz]);

  return (
    <div className="ir-filter-bar" role="region" aria-label="Qualidade espectral (IR Filter)">
      <div className="ir-filter-header">
        <span className="ir-filter-title">QUALIDADE ESPECTRAL (IR FILTER)</span>
        <span className="ir-filter-range">
          {effectiveRange
            ? `${formatHzLabel(effectiveRange[0])} ↔ ${formatHzLabel(effectiveRange[1])} (Faixa Útil Válida)`
            : 'Sem faixa válida'}
        </span>
      </div>
      <div className="ir-filter-track" aria-hidden="true">
        {segments.map((seg, idx) => (
          <div
            key={`${idx}-${seg.valid ? 'ok' : 'bad'}`}
            className={seg.valid ? 'ir-filter-seg-ok' : 'ir-filter-seg-bad'}
            style={{ left: `${seg.startPct}%`, width: `${seg.widthPct}%` }}
          />
        ))}
        {bandStyle && <div className="ir-filter-junction-window" style={bandStyle} />}
      </div>
      <div className="ir-filter-legend">
        <span className="ir-filter-legend-bad">Rejeitado / Ruído</span>
        <span className="ir-filter-legend-ok">Faixa Útil Válida</span>
      </div>
    </div>
  );
}
