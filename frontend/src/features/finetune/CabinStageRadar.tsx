/**
 * Radar Visual da Cabine ("Ancoragem do Sub no Painel & Foco Central L/R")
 * e Mapa Wavelet / Crista Vertical de Tempo (20 Hz – 20 kHz × -5..30 ms).
 */

export interface CabinRadarMetrics {
  /** 0..100 overall score for anchoring bass on the front dashboard */
  anchorPct: number;
  /** Y position inside car SVG (36 = dashboard locked, 118 = trunk) */
  bassOrbY: number;
  /** X position inside car SVG (110 = driver seat focus, 130 = center console, shifted by L/R imbalance) */
  stageFocusX: number;
  statusLabel: string;
  detailLabel: string;
  isLockedFront: boolean;
}

export function computeCabinRadar(params: {
  phaseMatchPct: number;
  larguraOct: number;
  isCycleSkip: boolean;
  avgLossDb: number;
  isBassJunction: boolean;
  lrDeltaMs?: number;
}): CabinRadarMetrics {
  const { phaseMatchPct, larguraOct, isCycleSkip, avgLossDb, isBassJunction, lrDeltaMs = 0 } = params;

  const widthScore = Math.min(1, Math.max(0, larguraOct / 0.9));
  const matchScore = Math.min(1, Math.max(0, phaseMatchPct / 95));
  const lossScore = Math.min(1, Math.max(0, 1 - avgLossDb / 4.5));
  const cyclePenalty = isCycleSkip ? 0.48 : 0;

  const raw = Math.max(0, Math.min(1, matchScore * 0.45 + widthScore * 0.35 + lossScore * 0.2 - cyclePenalty));
  const anchorPct = Math.round(raw * 100);

  // Trunk is Y=118, Front Dashboard is Y=36
  const bassOrbY = Number((118 - raw * 82).toFixed(1));
  const clampedLrShift = Math.max(-24, Math.min(24, lrDeltaMs * 8));
  const stageFocusX = Number((118 + clampedLrShift).toFixed(1));
  const isLockedFront = anchorPct >= 78 && !isCycleSkip;

  let statusLabel: string;
  let detailLabel: string;
  if (isCycleSkip) {
    statusLabel = 'Grave puxando p/ trás (+1T Salto de Ciclo)';
    detailLabel = 'Fase estacionária coincide, mas o sub chega 1 período atrasado.';
  } else if (isLockedFront) {
    statusLabel = isBassJunction ? '✓ Sub Ancorado no Painel Dianteiro' : '✓ Palco Frontal Travado na Junção';
    detailLabel = `Acoplamento ${anchorPct}% · Frente e grave somando em fase no painel.`;
  } else if (anchorPct >= 52) {
    statusLabel = 'Transição Meio-Cabine (Ajuste Fino)';
    detailLabel = 'Aproxime a fase na janela para selar o ataque no painel.';
  } else {
    statusLabel = 'Cancelamento / Desalinhamento Acústico';
    detailLabel = 'Vias brigando na transição; verifique delay ou polaridade 180°.';
  }

  return { anchorPct, bassOrbY, stageFocusX, statusLabel, detailLabel, isLockedFront };
}

export function CabinStageRadar({ metrics }: { metrics: CabinRadarMetrics }) {
  const orbColor = metrics.isLockedFront ? '#22c55e' : metrics.anchorPct >= 52 ? '#f59e0b' : '#ef4444';

  return (
    <div className="jft-panel jft-radar-card" role="region" aria-label="Radar Acústico da Cabine">
      <div className="jft-chart-head" style={{ marginBottom: 6 }}>
        <span className="jft-chart-title">RADAR DE PALCO &amp; SUB NO PAINEL</span>
        <span
          className="jft-mono"
          style={{
            fontSize: 11,
            fontWeight: 700,
            color: orbColor,
            padding: '1px 7px',
            borderRadius: 4,
            background: 'rgba(15, 23, 42, 0.9)',
            border: `1px solid ${orbColor}55`
          }}
        >
          {metrics.anchorPct}% Frontal
        </span>
      </div>

      <div className="jft-radar-layout">
        <svg viewBox="0 0 236 146" className="jft-radar-svg" aria-hidden="true">
          <defs>
            <radialGradient id="jft-orb-glow" cx="50%" cy="50%" r="50%">
              <stop offset="0%" stopColor={orbColor} stopOpacity="0.95" />
              <stop offset="45%" stopColor={orbColor} stopOpacity="0.38" />
              <stop offset="100%" stopColor={orbColor} stopOpacity="0" />
            </radialGradient>
          </defs>

          {/* Silhueta superior da cabine automotiva */}
          <rect x="48" y="10" width="140" height="126" rx="28" fill="#090f1a" stroke="#24344d" strokeWidth="1.6" />
          {/* Para-brisa e Painel Dianteiro */}
          <path d="M 60 36 Q 118 22 176 36 L 170 46 Q 118 36 66 46 Z" fill="#132238" stroke="#38bdf8" strokeWidth="1" opacity="0.8" />
          <text x="118" y="21" fill="#7dd3fc" fontSize="8.5" fontWeight="700" textAnchor="middle" className="jft-mono">
            PAINEL DIANTEIRO (ALVO 0 ms)
          </text>

          {/* Bancos dianteiros (Motorista L / Passageiro R) */}
          <rect x="66" y="64" width="40" height="30" rx="7" fill="#111a2b" stroke="#293a54" strokeWidth="1" />
          <rect x="130" y="64" width="40" height="30" rx="7" fill="#111a2b" stroke="#293a54" strokeWidth="1" />
          <circle cx="86" cy="78" r="5" fill="#1e293b" stroke="#64748b" strokeWidth="1" />
          <text x="86" y="103" fill="#64748b" fontSize="7.5" textAnchor="middle" className="jft-mono">
            ouvinte
          </text>

          {/* Porta-malas / Caixa do Subwoofer */}
          <rect x="74" y="112" width="88" height="18" rx="4" fill="#131c2e" stroke="#334155" strokeWidth="1" />
          <text x="118" y="124" fill="#64748b" fontSize="7.5" textAnchor="middle" className="jft-mono">
            PORTA-MALAS (SUB)
          </text>

          {/* Falantes das portas/colunas */}
          <circle cx="52" cy="48" r="3.2" fill="#a3e635" />
          <circle cx="184" cy="48" r="3.2" fill="#a3e635" />
          <circle cx="50" cy="74" r="3.2" fill="#22d3ee" />
          <circle cx="186" cy="74" r="3.2" fill="#22d3ee" />

          {/* Vetor de migração acústica Porta-malas -> Painel */}
          <line
            x1="118"
            y1="114"
            x2={metrics.stageFocusX}
            y2={metrics.bassOrbY}
            stroke={orbColor}
            strokeWidth="1.4"
            strokeDasharray="3 3"
            opacity="0.7"
          />

          {/* Orbe luminosa da imagem percebida do grave/palco */}
          <circle cx={metrics.stageFocusX} cy={metrics.bassOrbY} r="18" fill="url(#jft-orb-glow)" />
          <circle cx={metrics.stageFocusX} cy={metrics.bassOrbY} r="5.5" fill={orbColor} stroke="#08101c" strokeWidth="1.4" />
        </svg>

        <div className="jft-radar-info">
          <div style={{ fontSize: 12, fontWeight: 700, color: orbColor, lineHeight: 1.3 }}>{metrics.statusLabel}</div>
          <p style={{ margin: '4px 0 0', fontSize: 10.5, color: '#94a3b8', lineHeight: 1.38 }}>{metrics.detailLabel}</p>
          <p style={{ margin: '4px 0 0', fontSize: 10.5, color: '#94a3b8' }}>Estimativa calculada pela fase, não é medição do palco.</p>
        </div>
      </div>
    </div>
  );
}
