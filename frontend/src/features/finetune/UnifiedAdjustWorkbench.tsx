import React, { useMemo, useRef, useState } from 'react';
import { parseRewTextExport, synthesizeCausalImpulseFromMagnitude, toRewMeasurementRecord } from '../../measurement/rewParser';
import './finetune.css';

const API_HOST = 'http://127.0.0.1:5050';
import type { SessionTargetCurve } from '../../measurement/targetCurves';
import { COLORS, type MeasurementRecord } from '../../measurement/types';
import { FineTuneArea } from './FineTuneArea';
import type { FineTuneContext } from './context';
import { buildAutoAlignRequest, clampDelay, DEFAULT_LIMITS, readAutoAlign, sideDeltaMs, type Corners } from './autoAlign';
import { useSetup } from '../tools/common';
import { buildHistoryJunctionScenarios, type JunctionScenarioDef } from './JunctionFineTune';

const SPEED_OF_SOUND_CM_PER_MS = 34.3;

function fmtPt(val: number, decimals = 2): string {
  return val.toFixed(decimals).replace('.', ',');
}

interface RackRow {
  id: number;
  name: string;
  roleLabel: string;
  color: string;
  rawFlightMs: number;
  dspDelayMs: number;
  isAnchor: boolean;
  bandHint: string;
  polarityLabel: string;
  gainDb: number;
}

const DEMO_RACK_ROWS: readonly RackRow[] = [
  {
    id: -1,
    name: 'Subwoofer (Porta-Malas)',
    roleLabel: 'Sub · Ref',
    color: '#22d3ee',
    rawFlightMs: 7.1,
    dspDelayMs: 0.0,
    isAnchor: true,
    bandHint: 'LPF 70 Hz LR24',
    polarityLabel: '0° (+)',
    gainDb: 0.0
  },
  {
    id: -2,
    name: 'Midbass F (Porta)',
    roleLabel: 'Midbass',
    color: '#4ade80',
    rawFlightMs: 4.62,
    dspDelayMs: 2.48,
    isAnchor: false,
    bandHint: '70 – 420 Hz LR24',
    polarityLabel: '0° (+)',
    gainDb: 0.0
  },
  {
    id: -3,
    name: 'Midrange (Coluna)',
    roleLabel: 'Midrange',
    color: '#fbbf24',
    rawFlightMs: 3.65,
    dspDelayMs: 3.45,
    isAnchor: false,
    bandHint: '420 – 2.500 Hz LR24',
    polarityLabel: '0° (+)',
    gainDb: -0.5
  },
  {
    id: -4,
    name: 'Tweeter (Coluna)',
    roleLabel: 'Tweeter',
    color: '#c084fc',
    rawFlightMs: 2.83,
    dspDelayMs: 4.27,
    isAnchor: false,
    bandHint: 'HPF 2.500 Hz LR24',
    polarityLabel: '0° (+)',
    gainDb: 0.0
  }
];

function decodeBase64Float32(b64: string): number[] {
  try {
    const binary = atob(b64);
    const bytes = new Uint8Array(binary.length);
    for (let i = 0; i < binary.length; i += 1) {
      bytes[i] = binary.charCodeAt(i);
    }
    const view = new DataView(bytes.buffer);
    // REW REST API sends big-endian IEEE 754 float32 arrays by default
    const count = Math.floor(bytes.byteLength / 4);
    const out: number[] = new Array(count);
    for (let i = 0; i < count; i += 1) {
      out[i] = view.getFloat32(i * 4, false);
    }
    return out;
  } catch {
    return [];
  }
}

function detectRoleBandHint(record: MeasurementRecord): { roleLabel: string; bandHint: string } {
  const n = record.name.toUpperCase();
  const r = (record.suggestedRole ?? '').toLowerCase();
  if (r.includes('sub') || n.includes('SUB')) {
    return { roleLabel: 'Subwoofer', bandHint: '20 – 75 Hz' };
  }
  if (r.includes('midbass') || n.includes('MBL') || n.includes('MBR') || n.includes('MB_')) {
    return { roleLabel: 'Midbass', bandHint: '65 – 450 Hz' };
  }
  if (r.includes('midrange') || n.includes('MRL') || n.includes('MRR') || n.includes('MID')) {
    return { roleLabel: 'Midrange', bandHint: '450 – 2.400 Hz' };
  }
  if (r.includes('tweeter') || n.includes('TWL') || n.includes('TWR') || n.includes('TW')) {
    return { roleLabel: 'Tweeter', bandHint: '2.400 Hz – 20 kHz' };
  }
  return { roleLabel: 'Via Medida', bandHint: '20 Hz – 20 kHz' };
}

export interface UnifiedAdjustWorkbenchProps {
  history: MeasurementRecord[];
  simulations: Record<number, number>;
  targetCurve?: SessionTargetCurve;
  fineTuneContext?: FineTuneContext | null;
  onApplyDelay: (traceId: number, delayMs: number) => void;
  onImportRewFiles?: (files: FileList | File[]) => Promise<void> | void;
  onImportRecords?: (records: MeasurementRecord[]) => void;
}

/**
 * Inovação #7 — Bancada Única Unificada na área Ajustar:
 * - Ponte direta com REW Live REST API (127.0.0.1:4735) + importação rápida .txt REW
 * - Toggle `Já Cortado no DSP` (T23 — evita aplicar 2x LR24 em carros medidos com preset ativo)
 * - Rack Multicanal Completo com Subwoofer travado em 0,00 ms DSP + Auto-Alinhar Sistema (Motor C#)
 * - Chips clicáveis para todas as junções (Sub ↔ Midbass, Midbass ↔ Midrange, Midrange ↔ Tweeter)
 * - Cockpit Visual de Ajuste Fino sincronizado logo abaixo
 */
export function UnifiedAdjustWorkbench({
  history,
  simulations,
  targetCurve,
  fineTuneContext = null,
  onApplyDelay,
  onImportRewFiles,
  onImportRecords
}: UnifiedAdjustWorkbenchProps) {
  const [rewApiUrl, setRewApiUrl] = useState('http://127.0.0.1:4735');
  const [rewApiBusy, setRewApiBusy] = useState(false);
  const [rewApiStatus, setRewApiStatus] = useState<{ ok: boolean; text: string } | null>(null);
  const [preCrossedOver, setPreCrossedOver] = useState(true);
  const [selectedScenarioId, setSelectedScenarioId] = useState<string | undefined>(undefined);
  const [channelOverrides, setChannelOverrides] = useState<Record<number, { invert?: boolean; gainDb?: number }>>({});
  const [autoAlignBusy, setAutoAlignBusy] = useState(false);
  const [alignStatus, setAlignStatus] = useState<{ ok: boolean; text: string } | null>(null);
  const { setup } = useSetup();
  const limits = useMemo(
    () => (setup ? { maxDelayMs: setup.profile.grid.maxDelayMs, delayStepMs: setup.profile.grid.delayStepMs ?? 0 } : DEFAULT_LIMITS),
    [setup]
  );
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  const visibleHistory = useMemo(() => history.filter((h) => h.visible), [history]);
  const historyScenarios = useMemo(() => buildHistoryJunctionScenarios(history), [history]);

  // Identify the acoustic anchor (Subwoofer if present, otherwise furthest measured driver)
  const anchorRecord = useMemo(() => {
    if (visibleHistory.length === 0) return null;
    const sub = visibleHistory.find(
      (h) => (h.suggestedRole ?? '').toLowerCase().includes('sub') || h.name.toUpperCase().includes('SUB')
    );
    if (sub && sub.peakMs > 0) return sub;
    return [...visibleHistory].sort((a, b) => (b.peakMs || 0) - (a.peakMs || 0))[0];
  }, [visibleHistory]);

  const rackRows = useMemo<readonly RackRow[]>(() => {
    if (visibleHistory.length === 0) return DEMO_RACK_ROWS;
    const anchorMs = anchorRecord?.peakMs ?? Math.max(...visibleHistory.map((h) => h.peakMs || 0));
    return visibleHistory.map((rec) => {
      const isAnchor = anchorRecord ? rec.id === anchorRecord.id : rec.peakMs === anchorMs;
      const rawMs = Number((rec.peakMs || 0).toFixed(2));
      const defaultDspDelay = isAnchor ? 0 : clampDelay(anchorMs - rawMs, limits);
      const simulated = simulations[rec.id];
      const dspDelayMs = isAnchor ? 0 : simulated !== undefined ? Number(simulated.toFixed(2)) : defaultDspDelay;
      const ov = channelOverrides[rec.id];
      const { roleLabel, bandHint } = detectRoleBandHint(rec);
      return {
        id: rec.id,
        name: rec.name,
        roleLabel,
        color: rec.color,
        rawFlightMs: rawMs,
        dspDelayMs,
        isAnchor,
        bandHint,
        polarityLabel: ov?.invert ? '180° (-)' : '0° (+)',
        gainDb: ov?.gainDb ?? 0
      };
    });
  }, [visibleHistory, anchorRecord, simulations, channelOverrides, limits]);

  const activeScenarioId = useMemo(() => {
    if (selectedScenarioId) return selectedScenarioId;
    if (historyScenarios.length > 0) return historyScenarios[0].id;
    return 'sub';
  }, [selectedScenarioId, historyScenarios]);

  const lrDeltaMs = useMemo(() => {
    const upper = historyScenarios.find((s) => s.id === activeScenarioId)?.highTrace;
    return upper ? sideDeltaMs(upper, visibleHistory, (id) => rackRows.find((row) => row.id === id)?.dspDelayMs ?? 0) : null;
  }, [historyScenarios, activeScenarioId, visibleHistory, rackRows]);

  // Connect live to REW REST API (Preferences -> API -> Start Server on port 4735)
  async function connectRewLiveApi() {
    const base = rewApiUrl.trim().replace(/\/+$/, '');
    setRewApiBusy(true);
    setRewApiStatus(null);
    try {
      const listResp = await fetch(`${base}/measurements`, { method: 'GET' });
      if (!listResp.ok) {
        throw new Error(`HTTP ${listResp.status}`);
      }
      const rawList = (await listResp.json()) as Record<string, { title?: string; name?: string; type?: string }> | Array<{ id?: string | number; title?: string; name?: string }>;
      const entries: Array<{ id: string; title: string }> = Array.isArray(rawList)
        ? rawList.map((item, idx) => ({
            id: String(item.id ?? idx + 1),
            title: String(item.title ?? item.name ?? `REW_${idx + 1}`)
          }))
        : Object.entries(rawList).map(([k, v]) => ({
            id: k,
            title: String(v?.title ?? v?.name ?? `REW_${k}`)
          }));

      if (entries.length === 0) {
        setRewApiStatus({ ok: false, text: 'REW conectado, mas não há medições abertas na janela do REW.' });
        return;
      }

      const imported: MeasurementRecord[] = [];
      const baseId = Date.now();

      for (let i = 0; i < entries.length; i += 1) {
        const entry = entries[i];
        const frResp = await fetch(`${base}/measurements/${encodeURIComponent(entry.id)}/frequency-response`);
        if (!frResp.ok) continue;
        const frJson = (await frResp.json()) as {
          startFreq?: number;
          ppo?: number;
          freqStep?: number;
          magnitudes?: string | number[];
          phases?: string | number[];
        };

        const mags =
          typeof frJson.magnitudes === 'string'
            ? decodeBase64Float32(frJson.magnitudes)
            : Array.isArray(frJson.magnitudes)
              ? frJson.magnitudes
              : [];
        const phases =
          typeof frJson.phases === 'string'
            ? decodeBase64Float32(frJson.phases)
            : Array.isArray(frJson.phases)
              ? frJson.phases
              : [];

        if (mags.length < 16) continue;
        const startFreq = frJson.startFreq ?? 20;
        const freqs: number[] = mags.map((_, idx) =>
          frJson.ppo
            ? startFreq * Math.pow(2, idx / frJson.ppo)
            : startFreq + idx * (frJson.freqStep ?? 1)
        );

        // Try reading REW's impulse timing offset (`startTime` or peak) when exposed
        let peakMs = 0;
        try {
          const irResp = await fetch(`${base}/measurements/${encodeURIComponent(entry.id)}/impulse-response`);
          if (irResp.ok) {
            const irJson = (await irResp.json()) as { startTime?: number; sampleInterval?: number; data?: string | number[] };
            const irSamples =
              typeof irJson.data === 'string'
                ? decodeBase64Float32(irJson.data)
                : Array.isArray(irJson.data)
                  ? irJson.data
                  : [];
            if (irSamples.length > 0 && irJson.sampleInterval) {
              let bestIdx = 0;
              let bestAbs = 0;
              for (let s = 0; s < irSamples.length; s += 1) {
                const a = Math.abs(irSamples[s]);
                if (a > bestAbs) {
                  bestAbs = a;
                  bestIdx = s;
                }
              }
              const tSec = (irJson.startTime ?? 0) + bestIdx * irJson.sampleInterval;
              peakMs = Math.max(0, Number((tSec * 1000).toFixed(3)));
            }
          }
        } catch {
          // Optional endpoint; fallback to causal minimum-phase synthesis below
        }

        // Convert via REW text parser format or synthesize causal IR directly
        const pseudoLines = [
          `* Measurement: ${entry.title}`,
          `* Peak value: 0 dBFS @ ${peakMs.toFixed(3)} ms`,
          '* Freq(Hz) SPL(dB) Phase(degrees)',
          ...freqs.map((f, idx) => `${f.toFixed(3)} ${mags[idx].toFixed(3)} ${(phases[idx] ?? 0).toFixed(3)}`)
        ].join('\n');

        const parsed = parseRewTextExport(pseudoLines, `${entry.title}.txt`);
        if (parsed.impulse.length < 64) {
          parsed.impulse = synthesizeCausalImpulseFromMagnitude(freqs, mags, peakMs, 48000);
        }
        const color = COLORS[(history.length + imported.length) % COLORS.length];
        imported.push(toRewMeasurementRecord(parsed, baseId + i, color));
      }

      if (imported.length > 0 && onImportRecords) {
        onImportRecords(imported);
        setRewApiStatus({
          ok: true,
          text: `Conectado ao REW Live: ${imported.length} via(s) sincronizada(s) direto via API.`
        });
      } else {
        setRewApiStatus({
          ok: false,
          text: 'REW respondeu, mas nenhuma curva de resposta em frequência válida pôde ser lida.'
        });
      }
    } catch {
      setRewApiStatus({
        ok: false,
        text: `REW API indisponível em ${base} — no REW ative Preferences → API → Start, ou use "+ Importar .txt REW".`
      });
    } finally {
      setRewApiBusy(false);
    }
  }

  // Run system-wide time alignment across all channels anchored on Subwoofer = 0.00 ms
  async function autoAlignAllChannels() {
    if (visibleHistory.length < 2) return;
    setAutoAlignBusy(true);
    setAlignStatus(null);
    try {
      // The upper way of a junction gets its high-pass and the lower one its low-pass, unless the car already had them on.
      const corners: Corners = {};
      if (!preCrossedOver) {
        for (const sc of historyScenarios) {
          if (sc.highTrace) corners[sc.highTrace.id] = { ...corners[sc.highTrace.id], highPassHz: sc.fc };
          if (sc.lowTrace) corners[sc.lowTrace.id] = { ...corners[sc.lowTrace.id], lowPassHz: sc.fc };
        }
      }
      let answer: ReturnType<typeof readAutoAlign> = null;
      try {
        const resp = await fetch(`${API_HOST}/api/VirtualDsp/auto-align`, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(buildAutoAlignRequest(visibleHistory, limits, corners))
        });
        if (resp.ok) answer = readAutoAlign(await resp.json(), visibleHistory, anchorRecord?.id ?? null, limits);
      } catch {
        // The engine is out of reach: the arrival difference below stands in, and the message says so.
      }

      if (answer) {
        answer.channels.forEach((channel) => onApplyDelay(channel.id, channel.delayMs));
        setChannelOverrides(Object.fromEntries(answer.channels.map(({ id, invert, gainDb }) => [id, { invert, gainDb }])));
        setAlignStatus(
          answer.clipped.length > 0
            ? { ok: false, text: `Alinhado pelo motor, mas o delay não coube no DSP em: ${answer.clipped.join(', ')}. Confira essas vias antes de usar.` }
            : { ok: true, text: 'Alinhado pelo motor: delay e polaridade de todas as vias. Confirme com uma nova medição.' }
        );
        return;
      }
      const anchorMs = anchorRecord?.peakMs ?? Math.max(...visibleHistory.map((h) => h.peakMs || 0));
      for (const rec of visibleHistory) {
        onApplyDelay(rec.id, rec.id === anchorRecord?.id ? 0 : clampDelay(anchorMs - (rec.peakMs || 0), limits));
      }
      setAlignStatus({
        ok: false,
        text: 'O motor não respondeu. Usei só a diferença de chegada; a fase nas junções não foi conferida.'
      });
    } finally {
      setAutoAlignBusy(false);
    }
  }

  function handleSessionDelayFromCockpit(
    traceId: number,
    junctionRelativeDelayMs: number,
    extra?: { invert?: boolean; gainDb?: number; crossoverHz?: number }
  ) {
    // Find which scenario applied this so upper ways (Midrange, Tweeter) accumulate on top of their lower reference way!
    const sc: JunctionScenarioDef | undefined = historyScenarios.find((s) => s.highTrace?.id === traceId);
    let cumulativeDelayMs = junctionRelativeDelayMs;
    if (sc?.lowTrace && anchorRecord && sc.lowTrace.id !== anchorRecord.id) {
      const lowRow = rackRows.find((r) => r.id === sc.lowTrace!.id);
      const lowDspDelay = lowRow ? lowRow.dspDelayMs : Math.max(0, (anchorRecord.peakMs || 0) - (sc.lowTrace.peakMs || 0));
      cumulativeDelayMs = clampDelay(lowDspDelay + junctionRelativeDelayMs, limits);
    }
    onApplyDelay(traceId, cumulativeDelayMs);
    if (extra) {
      setChannelOverrides((prev) => ({
        ...prev,
        [traceId]: {
          invert: extra.invert ?? prev[traceId]?.invert,
          gainDb: extra.gainDb ?? prev[traceId]?.gainDb
        }
      }));
    }
  }

  function handleFileChange(e: React.ChangeEvent<HTMLInputElement>) {
    if (e.target.files && e.target.files.length > 0 && onImportRewFiles) {
      void onImportRewFiles(e.target.files);
      e.target.value = '';
    }
  }

  return (
    <div className="uwb-shell">
      {/* 1. BARRA SUPERIOR: PONTE LIVE REW API + IMPORTAÇÃO .TXT + MODO JÁ CORTADO NO DSP */}
      <div className="uwb-bridge-bar">
        <div className="uwb-bridge-left">
          <span className="uwb-bridge-badge">
            <span className="uwb-bridge-dot" />
            Ponte REW Live API
          </span>
          <input
            type="text"
            value={rewApiUrl}
            onChange={(e) => setRewApiUrl(e.target.value)}
            aria-label="URL da API do REW"
            className="uwb-api-input"
          />
          <button
            type="button"
            disabled={rewApiBusy}
            onClick={() => void connectRewLiveApi()}
            className="uwb-btn uwb-btn--primary"
          >
            {rewApiBusy ? 'Sincronizando REW…' : '🔌 Conectar REW Live'}
          </button>

          {onImportRewFiles && (
            <>
              <input
                ref={fileInputRef}
                type="file"
                multiple
                accept=".txt,.frd,.csv"
                onChange={handleFileChange}
                style={{ display: 'none' }}
              />
              <button
                type="button"
                onClick={() => fileInputRef.current?.click()}
                className="uwb-btn"
                title="Importar múltiplos arquivos .txt de sweep exportados do REW de uma só vez"
              >
                + Importar .txt REW
              </button>
            </>
          )}
        </div>

        <div className="uwb-bridge-right">
          <label
            className="uwb-prexover-toggle"
            title="Ative quando os sweeps foram medidos com os crossovers já ligados no DSP do carro (evita aplicar um 2º filtro LR24 em cima e distorcer a fase/grupo em +3 ms)"
          >
            <input
              type="checkbox"
              checked={preCrossedOver}
              onChange={(e) => setPreCrossedOver(e.target.checked)}
            />
            <span>Medição já cortada no DSP (Preset Ativo)</span>
          </label>

          {visibleHistory.length >= 2 && (
            <button
              type="button"
              disabled={autoAlignBusy}
              onClick={() => void autoAlignAllChannels()}
              className="uwb-btn uwb-btn--accent"
              title="Alinha todas as vias do carro tomando o Subwoofer em 0,00 ms como âncora física"
            >
              {autoAlignBusy ? 'Alinhando…' : '⚡ Auto-Alinhar Todas as Vias'}
            </button>
          )}
        </div>
      </div>

      {rewApiStatus && (
        <div className={`uwb-api-feedback ${rewApiStatus.ok ? 'uwb-api-feedback--ok' : 'uwb-api-feedback--warn'}`}>
          {rewApiStatus.text}
        </div>
      )}

      {alignStatus && (
        <div role="status" className={`uwb-api-feedback ${alignStatus.ok ? 'uwb-api-feedback--ok' : 'uwb-api-feedback--warn'}`}>
          {alignStatus.text}
        </div>
      )}

      {/* 2. RACK MULTICANAL DO SISTEMA (TODAS AS VIAS + ÂNCORA SUB 0,00 ms + SELETOR DE JUNÇÕES) */}
      <section className="uwb-rack-card" aria-label="Rack Multicanal do DSP">
        <div className="uwb-rack-header">
          <div>
            <span className="uwb-rack-title">
              RACK MULTICANAL DSP · {visibleHistory.length > 0 ? `${visibleHistory.length} VIAS MEDIDAS` : 'EXEMPLO ILUSTRATIVO, NÃO É O SEU CARRO'}
            </span>
            <span className="uwb-rack-sub">
              Subwoofer travado em <strong>0,00 ms</strong> no DSP · Todas as vias frontais atrasadas para baterem juntas no painel
            </span>
          </div>
          {anchorRecord && (
            <span className="uwb-anchor-summary">
              🔒 Âncora Física: {anchorRecord.name} · Voo inicial {fmtPt(anchorRecord.peakMs, 2)} ms ({fmtPt(anchorRecord.peakMs * SPEED_OF_SOUND_CM_PER_MS, 1)} cm) → 0,00 ms DSP
            </span>
          )}
        </div>

        <div className="uwb-rack-grid">
          {rackRows.map((row) => (
            <div
              key={row.id}
              className={`uwb-channel-strip ${row.isAnchor ? 'uwb-channel-strip--anchor' : ''}`}
            >
              <div className="uwb-ch-top">
                <span className="uwb-ch-dot" style={{ background: row.color }} />
                <strong className="uwb-ch-name">{row.name}</strong>
                <span className="uwb-ch-role">{row.roleLabel}</span>
              </div>
              <div className="uwb-ch-delay-row">
                <div>
                  <div className="uwb-ch-lbl">Delay no DSP</div>
                  <div className="uwb-ch-val">
                    {row.isAnchor ? '🔒 0,00 ms' : `+${fmtPt(row.dspDelayMs, 2)} ms`}
                  </div>
                  <div className="uwb-ch-cm">
                    {fmtPt(row.dspDelayMs * SPEED_OF_SOUND_CM_PER_MS, 1)} cm
                  </div>
                </div>
                <div className="uwb-ch-meta">
                  <div>Voo REW: <span>{fmtPt(row.rawFlightMs, 2)} ms</span> ({fmtPt(row.rawFlightMs * SPEED_OF_SOUND_CM_PER_MS, 0)} cm)</div>
                  <div>Banda: <span>{row.bandHint}</span></div>
                  <div>Pol / Ganho: <span>{row.polarityLabel} · {fmtPt(row.gainDb, 1)} dB</span></div>
                </div>
              </div>
            </div>
          ))}
        </div>

        {/* Chips de seleção rápida de junção sincronizados com o Cockpit abaixo */}
        <div className="uwb-junction-bar">
          <span className="uwb-junction-bar-label">Inspecionar Junção no Cockpit:</span>
          <div className="uwb-junction-chips">
            {(historyScenarios.length > 0
              ? historyScenarios.map((sc) => ({
                  id: sc.id,
                  label: sc.label,
                  fcLabel: sc.fcLabel,
                  deltaMs: sc.leaderDelayMs
                }))
              : [
                  { id: 'sub', label: 'Subwoofer ↔ Midbass F', fcLabel: '(70 Hz LR24)', deltaMs: 2.48 },
                  { id: 'mid', label: 'Midbass ↔ Midrange', fcLabel: '(420 Hz LR24)', deltaMs: 0.96 },
                  { id: 'tw', label: 'Midrange ↔ Tweeter', fcLabel: '(2.500 Hz LR24)', deltaMs: 0.82 }
                ]
            ).map((chip) => (
              <button
                key={chip.id}
                type="button"
                onClick={() => setSelectedScenarioId(chip.id)}
                className={`uwb-jchip ${activeScenarioId === chip.id ? 'uwb-jchip--active' : ''}`}
              >
                <span>{chip.label}</span>
                <span className="uwb-jchip-meta">{chip.fcLabel} · Δ {fmtPt(chip.deltaMs, 2)} ms</span>
              </button>
            ))}
          </div>
        </div>
      </section>

      {/* 3. COCKPIT VISUAL DE AJUSTE FINO DE JUNÇÃO SINCRONIZADO */}
      <FineTuneArea
        context={fineTuneContext}
        history={history}
        targetCurve={targetCurve}
        onApplySessionDelay={handleSessionDelayFromCockpit}
        selectedScenarioId={activeScenarioId}
        onScenarioChange={setSelectedScenarioId}
        preCrossedOver={preCrossedOver}
        lrDeltaMs={lrDeltaMs}
      />
    </div>
  );
}
