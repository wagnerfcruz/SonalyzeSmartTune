import { useEffect, useMemo, useState } from 'react';
import { AcousticChart } from './charts/AcousticChart';
import { Button } from './ui/Button';
import { Badge } from './ui/Badge';
import {
  buildDistortionChartSpec,
  DISTORTION_COLORS,
  HARMONIC_LABELS
} from '../charts/distortionSpec';
import type { DistortionCurveDto, DistortionDto, DistortionUnits } from '../charts/distortionSpec';
import type { CurvePoint } from '../charts/transforms';

function buildPreviewDistortion(baseMagnitude?: CurvePoint[]): DistortionDto {
  const freqs: number[] = [];
  for (let i = 0; i < 180; i += 1) {
    freqs.push(Number((20 * Math.pow(10000 / 20, i / 179)).toFixed(2)));
  }

  const interpBase = (f: number): number => {
    if (baseMagnitude && baseMagnitude.length > 2) {
      let best = baseMagnitude[0][1] ?? 75;
      let minD = Infinity;
      for (const [bf, bv] of baseMagnitude) {
        if (bv === null) continue;
        const d = Math.abs(Math.log(bf / f));
        if (d < minD) {
          minD = d;
          best = bv;
        }
      }
      // Shift dBu/dBFS up into realistic 55..85 dB SPL range if negative
      return best < 10 ? best + 115 : best;
    }
    const lowRoll = -18 * Math.exp(-f / 38);
    const ripple = 2.4 * Math.sin(Math.log2(f / 50) * 2.1);
    return 76 + lowRoll + ripple;
  };

  const fundamentalDb: CurvePoint[] = [];
  const floorDb: CurvePoint[] = [];
  const floorPct: CurvePoint[] = [];
  const harmonics: Record<string, DistortionCurveDto> = {};
  for (let k = 2; k <= 8; k += 1) {
    harmonics[String(k)] = { percent: [], db: [] };
  }
  const thdDb: CurvePoint[] = [];
  const thdPct: CurvePoint[] = [];

  for (const f of freqs) {
    const fund = interpBase(f);
    fundamentalDb.push([f, Number(fund.toFixed(2))]);

    // Stepped ambient noise floor in cabin (higher at low freq, ~22-35 dB SPL)
    const ambientSpl = 22 + 18 * Math.exp(-f / 75) + 1.2 * Math.cos(f * 0.03);
    const relFloorDb = Math.min(-18, ambientSpl - fund);
    const relFloorPct = 100 * Math.pow(10, relFloorDb / 20);
    floorDb.push([f, Number(relFloorDb.toFixed(2))]);
    floorPct.push([f, Number(relFloorPct.toFixed(4))]);

    let powerSum = 0;
    for (let k = 2; k <= 8; k += 1) {
      // Realistic speaker distortion profile: higher near Fs/cone breakup, decaying with harmonic order
      const conePeak = k <= 3 ? 8 * Math.exp(-Math.pow(Math.log2(f / (k === 2 ? 65 : 1400)), 2) / 0.9) : 0;
      const baseRelDb = -30 - (k - 2) * 5.8 + conePeak + 2.2 * Math.sin(Math.log2(f / 30) * (k + 0.7));
      const pct = 100 * Math.pow(10, baseRelDb / 20);
      harmonics[String(k)].db.push([f, Number(baseRelDb.toFixed(2))]);
      harmonics[String(k)].percent.push([f, Number(pct.toFixed(4))]);
      powerSum += Math.pow(pct / 100, 2);
    }

    const totalPct = Math.sqrt(powerSum) * 100;
    const totalRelDb = 20 * Math.log10(Math.max(1e-6, totalPct / 100));
    thdPct.push([f, Number(totalPct.toFixed(4))]);
    thdDb.push([f, Number(totalRelDb.toFixed(2))]);
  }

  return {
    measurementId: 'preview-rew-style',
    frequenciesHz: freqs,
    fundamentalDb,
    harmonics,
    thd: { percent: thdPct, db: thdDb },
    noiseFloor: { percent: floorPct, db: floorDb },
    unreliableOrders: [],
    warnings: []
  };
}

function nearestValueAt(curve: CurvePoint[] | undefined, targetHz: number): number | null {
  if (!curve || curve.length === 0) return null;
  let bestVal: number | null = null;
  let bestDist = Infinity;
  for (const [f, v] of curve) {
    if (f <= 0) continue;
    const d = Math.abs(Math.log(f / targetHz));
    if (d < bestDist) {
      bestDist = d;
      bestVal = v;
    }
  }
  return bestVal;
}

function fmtPt(val: number | null, decimals = 2, suffix = ''): string {
  if (val === null || !Number.isFinite(val)) return '—';
  return `${val.toFixed(decimals).replace('.', ',')}${suffix}`;
}

export function DistortionView({
  distortion,
  units,
  unavailableReason,
  isLoading,
  onUnitsChange,
  speakerName,
  fallbackMagnitude
}: {
  distortion: DistortionDto | null;
  units: DistortionUnits;
  unavailableReason: string | null;
  isLoading: boolean;
  onUnitsChange: (units: DistortionUnits) => void;
  /** Currently selected speaker name shown in toolbar/legend. */
  speakerName?: string;
  /** Optional active trace magnitude used if the user opens the interactive preview on a REW .txt trace. */
  fallbackMagnitude?: CurvePoint[];
}) {
  const [usePreview, setUsePreview] = useState(false);
  const [hiddenIds, setHiddenIds] = useState<Set<string>>(() => new Set(['hd4', 'hd5', 'hd6', 'hd7', 'hd8']));
  const [cursorHz, setCursorHz] = useState<number>(280);

  useEffect(() => {
    if (distortion !== null) {
      setUsePreview(false);
    }
  }, [distortion]);

  const activeData = useMemo(() => {
    if (distortion !== null) return distortion;
    if (usePreview) return buildPreviewDistortion(fallbackMagnitude);
    return null;
  }, [distortion, usePreview, fallbackMagnitude]);

  const toggleSeries = (id: string) => {
    setHiddenIds((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  };

  if (activeData === null) {
    return (
      <div className="chart-empty">
        <span className="chart-empty-icon">{unavailableReason ? '⚠' : '∿'}</span>
        <strong>
          {unavailableReason
            ? 'Distorção harmônica não incluída neste arquivo'
            : isLoading
              ? 'Lendo a distorção…'
              : 'Sem distorção nesta captura'}
        </strong>
        <span style={{ maxWidth: '56ch' }}>
          {unavailableReason ??
            (isLoading
              ? 'Consultando a análise gravada com a captura.'
              : 'Arquivos .txt de resposta em frequência do REW trazem apenas Magnitude e Fase. Para distorção real (HD2–HD8 e THD), selecione uma captura nativa de Sweep (ex.: Subwoofer ou Midbass da demo) ou abra a prévia abaixo.')}
        </span>
        {!isLoading && (
          <Button variant="primary" onClick={() => setUsePreview(true)}>
            Abrir prévia interativa de Distorção (estilo REW · HD2–HD8 + THD)
          </Button>
        )}
      </div>
    );
  }

  const spec = buildDistortionChartSpec({ distortion: activeData, units, hiddenIds });
  const availableOrders = [2, 3, 4, 5, 6, 7, 8].filter(
    (order) => activeData.harmonics[String(order)] !== undefined && !activeData.unreliableOrders.includes(order)
  );

  const fundAtCursor = nearestValueAt(activeData.fundamentalDb, cursorHz);
  const thdPctAtCursor = nearestValueAt(activeData.thd.percent, cursorHz);
  const thdDbAtCursor = nearestValueAt(activeData.thd.db, cursorHz);
  const floorDbAtCursor = nearestValueAt(activeData.noiseFloor.db, cursorHz);
  const floorSplAtCursor =
    fundAtCursor !== null && floorDbAtCursor !== null ? fundAtCursor + floorDbAtCursor : floorDbAtCursor;

  return (
    <div className="distortion-view">
      <div className="area-toolbar">
        <div className="segmented" role="group" aria-label="Escala de distorção">
          <Button
            variant={units === 'spl' ? 'primary' : 'ghost'}
            onClick={() => onUnitsChange('spl')}
            title="Mostra Fundamental, THD, Harmônicos e Piso de Ruído na mesma escala absoluta em dB (padrão REW)."
          >
            SPL (dB · REW)
          </Button>
          <Button
            variant={units === 'db' ? 'primary' : 'ghost'}
            onClick={() => onUnitsChange('db')}
            title="Mostra cada harmônico em dB relativos ao Fundamental (dBr)."
          >
            dBr (Relativo)
          </Button>
          <Button
            variant={units === 'percent' ? 'primary' : 'ghost'}
            onClick={() => onUnitsChange('percent')}
            title="Mostra THD e harmônicos em percentual (%), com Fundamental no eixo direito."
          >
            % (THD)
          </Button>
        </div>

        <label className="field-inline" style={{ marginLeft: 'auto' }} title="Frequência para leitura numérica no painel abaixo.">
          <span>Cursor de leitura:</span>
          <input
            type="range"
            min={Math.log10(20)}
            max={Math.log10(8000)}
            step={0.01}
            value={Math.log10(Math.max(20, Math.min(8000, cursorHz)))}
            onChange={(e) => setCursorHz(Math.round(Math.pow(10, Number(e.target.value))))}
            style={{ width: 130 }}
          />
          <strong style={{ minWidth: 68, fontVariantNumeric: 'tabular-nums' }}>
            {cursorHz >= 1000 ? `${(cursorHz / 1000).toFixed(2).replace('.', ',')} kHz` : `${cursorHz} Hz`}
          </strong>
        </label>

        <div className="inline-row">
          {speakerName && <Badge tone="neutral">{speakerName}</Badge>}
          {usePreview && <Badge tone="info">Prévia interativa</Badge>}
          {activeData.unreliableOrders.length > 0 && (
            <Badge tone="warn" title="Ordens que a análise não conseguiu isolar; elas não são desenhadas.">
              HD{activeData.unreliableOrders.join('/HD')} não isolada(s)
            </Badge>
          )}
        </div>
      </div>

      <div className="distortion-chart-pane">
        <AcousticChart spec={spec} height="285px" />
      </div>

      {/* Painel inferior estilo REW: 2 colunas com checkboxes, cor da série e leitura % / dB no cursor */}
      <div className="rew-distortion-legend" role="region" aria-label="Legenda e leituras de harmônicos no cursor">
        <label className="rew-dist-item">
          <input
            type="checkbox"
            checked={!hiddenIds.has('fundamental')}
            onChange={() => toggleSeries('fundamental')}
          />
          <span className="rew-dist-name" style={{ color: DISTORTION_COLORS.fundamental }}>
            Fundamental
          </span>
          <span className="rew-dist-swatch" style={{ backgroundColor: DISTORTION_COLORS.fundamental }} />
          <span className="rew-dist-val">{fmtPt(fundAtCursor, 1, ' dB')}</span>
        </label>

        <label className="rew-dist-item">
          <input type="checkbox" checked={!hiddenIds.has('thd')} onChange={() => toggleSeries('thd')} />
          <span className="rew-dist-name" style={{ color: DISTORTION_COLORS.thd }}>
            THD (Total)
          </span>
          <span className="rew-dist-swatch" style={{ backgroundColor: DISTORTION_COLORS.thd }} />
          <span className="rew-dist-val">
            {fmtPt(thdPctAtCursor, 2, ' %')}{' '}
            <small style={{ color: '#94a3b8' }}>({fmtPt(thdDbAtCursor, 1, ' dBr')})</small>
          </span>
        </label>

        {availableOrders.map((order) => {
          const id = `hd${order}`;
          const color = DISTORTION_COLORS.harmonics[order] ?? '#38bdf8';
          const pct = nearestValueAt(activeData.harmonics[String(order)]?.percent, cursorHz);
          return (
            <label key={id} className="rew-dist-item">
              <input type="checkbox" checked={!hiddenIds.has(id)} onChange={() => toggleSeries(id)} />
              <span className="rew-dist-name" style={{ color }}>
                {HARMONIC_LABELS[order] ?? `HD${order}`}
              </span>
              <span className="rew-dist-swatch" style={{ backgroundColor: color }} />
              <span className="rew-dist-val" style={{ color }}>
                {fmtPt(pct, pct !== null && pct < 1 ? 3 : 2, ' %')}
              </span>
            </label>
          );
        })}

        <label className="rew-dist-item">
          <input type="checkbox" checked={!hiddenIds.has('noise')} onChange={() => toggleSeries('noise')} />
          <span className="rew-dist-name" style={{ color: '#d97706' }}>
            Piso de Ruído
          </span>
          <span
            className="rew-dist-swatch"
            style={{ backgroundColor: 'transparent', borderTop: `2px dotted ${DISTORTION_COLORS.noise}` }}
          />
          <span className="rew-dist-val">{fmtPt(floorSplAtCursor, 1, ' dB')}</span>
        </label>
      </div>

      {activeData.warnings.length > 0 && (
        <ul className="trace-warnings">
          {activeData.warnings.map((warning, index) => (
            <li key={index}>⚠ {warning}</li>
          ))}
        </ul>
      )}
    </div>
  );
}
