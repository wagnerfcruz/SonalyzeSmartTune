/**
 * Wavelet / Mapa Tempo × Frequência ("Crista de Chegada Temporal" — Inovação #5, ref. RiTA 3).
 * Alinhado exatamente ao mesmo eixo logarítmico 20 Hz – 20 kHz (PLOT_LEFT=48 .. PLOT_RIGHT=882)
 * dos gráficos de Fase, Magnitude e Qualidade Espectral.
 */

export interface WaveletBinSample {
  f: number;
  lowMagLin: number;
  highMagLin: number;
  /** Relative arrival error of low way vs aligned front reference (ms) */
  lowArrivalRelMs: number;
  /** Relative arrival error of high way vs aligned front reference (ms) */
  highArrivalRelMs: number;
  inPhaseFactor: number;
}

const PLOT_LEFT = 48;
const PLOT_RIGHT = 882;
const PLOT_WIDTH = PLOT_RIGHT - PLOT_LEFT;
const F_MIN = 20;
const F_MAX = 20000;

const LOG_TICKS = [
  { f: 20, label: '20' },
  { f: 31.5, label: '31.5' },
  { f: 63, label: '63' },
  { f: 125, label: '125' },
  { f: 250, label: '250' },
  { f: 500, label: '500' },
  { f: 1000, label: '1k' },
  { f: 2000, label: '2k' },
  { f: 4000, label: '4k' },
  { f: 8000, label: '8k' },
  { f: 16000, label: '16k' },
  { f: 20000, label: '20k' }
] as const;

function freqToX(f: number): number {
  const t = Math.log(f / F_MIN) / Math.log(F_MAX / F_MIN);
  return PLOT_LEFT + Math.max(0, Math.min(1, t)) * PLOT_WIDTH;
}

function heatColor(normEnergy: number, coherent: boolean): string {
  if (normEnergy < 0.08) return 'transparent';
  if (normEnergy > 0.78) return coherent ? '#34d399' : '#f97316';
  if (normEnergy > 0.48) return coherent ? '#22d3ee' : '#eab308';
  if (normEnergy > 0.24) return '#0284c7';
  return '#1e3a8a';
}

export function WaveletRidgeChart({
  samples,
  bandLowHz,
  bandHighHz,
  isCycleSkip
}: {
  samples: readonly WaveletBinSample[];
  bandLowHz: number;
  bandHighHz: number;
  isCycleSkip: boolean;
}) {
  const top = 10;
  const bottom = 132;
  const height = bottom - top;
  const tMin = -6;
  const tMax = 22;
  const rows = 22;
  const cols = 68;

  const tToY = (ms: number) => top + ((ms - tMin) / (tMax - tMin)) * height;
  const yZero = tToY(0);

  // Downsample frequency bins into 68 clean log columns × 22 time rows
  const cells: Array<{ x: number; y: number; w: number; h: number; fill: string; opacity: number }> = [];
  let maxE = 1e-6;
  const grid: Array<{ e: number; coh: boolean }> = new Array(cols * rows);

  for (let c = 0; c < cols; c += 1) {
    const idx = Math.min(samples.length - 1, Math.floor((c / cols) * samples.length));
    const s = samples[idx];
    // Natural acoustic wavelet time spread: wider at low frequencies, tighter at high frequencies
    const sigmaLow = Math.max(1.3, Math.min(4.2, 160 / Math.max(25, s.f)));
    const sigmaHigh = Math.max(0.85, Math.min(2.6, 120 / Math.max(40, s.f)));

    for (let r = 0; r < rows; r += 1) {
      const tCenter = tMin + ((r + 0.5) / rows) * (tMax - tMin);
      const gLow = s.lowMagLin * Math.exp(-0.5 * Math.pow((tCenter - s.lowArrivalRelMs) / sigmaLow, 2));
      const gHigh = s.highMagLin * Math.exp(-0.5 * Math.pow((tCenter - s.highArrivalRelMs) / sigmaHigh, 2));
      const interference = 0.65 + 0.35 * s.inPhaseFactor;
      const e = (gLow + gHigh) * interference;
      if (e > maxE) maxE = e;
      grid[c * rows + r] = {
        e,
        coh: Math.abs(s.lowArrivalRelMs - s.highArrivalRelMs) <= 2.2 && s.inPhaseFactor >= 0.7
      };
    }
  }

  const cellW = PLOT_WIDTH / cols + 0.6;
  const cellH = height / rows + 0.5;
  for (let c = 0; c < cols; c += 1) {
    const x = PLOT_LEFT + (c / cols) * PLOT_WIDTH;
    for (let r = 0; r < rows; r += 1) {
      const cell = grid[c * rows + r];
      const norm = cell.e / maxE;
      if (norm < 0.08) continue;
      const y = top + (r / rows) * height;
      cells.push({
        x,
        y,
        w: cellW,
        h: cellH,
        fill: heatColor(norm, cell.coh),
        opacity: Math.min(0.92, 0.2 + norm * 0.78)
      });
    }
  }

  const x1 = freqToX(bandLowHz);
  const x2 = freqToX(bandHighHz);

  return (
    <svg viewBox="0 0 900 150" className="jft-svg-block" style={{ height: 150 }}>
      <rect x={PLOT_LEFT} y={top} width={PLOT_WIDTH} height={height} fill="#070c15" stroke="#182234" strokeWidth={1} rx={3} />

      {cells.map((cell, idx) => (
        <rect
          key={idx}
          x={cell.x.toFixed(1)}
          y={cell.y.toFixed(1)}
          width={cell.w.toFixed(1)}
          height={cell.h.toFixed(1)}
          fill={cell.fill}
          opacity={cell.opacity.toFixed(2)}
        />
      ))}

      {LOG_TICKS.map((tk) => {
        const x = freqToX(tk.f);
        return (
          <g key={tk.f}>
            <line x1={x} y1={top} x2={x} y2={bottom} stroke="#182336" strokeWidth={0.8} opacity={0.65} />
            <text x={x} y={145} fill="#7c8da6" fontSize={10} className="jft-mono" textAnchor="middle">
              {tk.label}
            </text>
          </g>
        );
      })}

      {[-5, 0, 5, 10, 15, 20].map((ms) => {
        const y = tToY(ms);
        return (
          <g key={ms}>
            <line
              x1={PLOT_LEFT}
              y1={y}
              x2={PLOT_RIGHT}
              y2={y}
              stroke={ms === 0 ? '#34d399' : '#182336'}
              strokeWidth={ms === 0 ? 1.4 : 0.8}
              strokeDasharray={ms === 0 ? '5 3' : undefined}
              opacity={ms === 0 ? 0.9 : 0.65}
            />
            <text x={PLOT_LEFT - 6} y={y + 3.5} fill={ms === 0 ? '#6ee7b7' : '#7c8da6'} fontSize={9.5} className="jft-mono" textAnchor="end">
              {ms > 0 ? `+${ms}` : ms}ms
            </text>
          </g>
        );
      })}

      {/* Janela de junção destacada */}
      <line x1={x1} y1={top} x2={x1} y2={bottom} stroke="#f59e0b" strokeWidth={1.6} />
      <line x1={x2} y1={top} x2={x2} y2={bottom} stroke="#f59e0b" strokeWidth={1.6} />

      <text x={PLOT_RIGHT - 8} y={yZero - 5} fill="#6ee7b7" fontSize={9.5} fontWeight={700} className="jft-mono" textAnchor="end">
        {isCycleSkip ? '⚠ Degrau +1T visível no grave' : '✓ Alvo: Crista contínua em 0 ms'}
      </text>
    </svg>
  );
}
