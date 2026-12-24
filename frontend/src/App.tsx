import { ApiError, problem } from './api/client';
import { useEffect, useState } from 'react';
import './App.css';
import './styles/tokens.css';
import './areas/areas.css';

import { AudioStatusBar } from './components/AudioStatusBar';
import type { LevelMeterState } from './components/AudioStatusBar';
import type { ActiveAudioSummary } from './components/AudioSettings';
import { Stepper } from './components/ui/Stepper';
import { Badge } from './components/ui/Badge';
import { AREAS } from './areas/registry';
import type { AreaId } from './areas/registry';
import { MeasureArea } from './areas/MeasureArea';
import { AdjustArea, type AdjustTool } from './areas/AdjustArea';
import { AnalyzeArea } from './areas/AnalyzeArea';
import type { ChartView, IrSubView } from './charts/analysisSpec';
import { COLORS } from './measurement/types';
import type { MeasurementRecord } from './measurement/types';
import { CAR_SPEAKER_SEQUENCE } from './measurement/speakerSequence';
import { buildCaptureRequest, DEFAULT_SWEEP_SETTINGS } from './measurement/sweepSettings';
import type { SweepSettings } from './measurement/sweepSettings';
import { toMeasurementRecord } from './measurement/mapping';
import {
  parseRewTextExport,
  synthesizeCausalImpulseFromMagnitude,
  toRewMeasurementRecord
} from './measurement/rewParser';
import { DEFAULT_SESSION_TARGET } from './measurement/targetCurves';
import type { SessionTargetCurve } from './measurement/targetCurves';
import type { FingerprintCapture, FingerprintFitResult, FingerprintPlan } from './features/fingerprint/types';
import type { MeasurementDto } from './measurement/mapping';

const API_BASE = 'http://127.0.0.1:5050';

const IDLE_LEVEL: LevelMeterState = {
  micPeakDbfs: null,
  loopbackPeakDbfs: null,
  clippingDetected: false,
  status: 'idle',
  message: 'Clique em "Testar nível" antes do sweep para validar o ganho sem clipar.',
  isChecking: false
};

/**
 * The shell of the three areas (Req. 7.1). It owns the session state — the captures, the audio selection, the sweep
 * settings and the chart toggles — and hands each area only what that area needs.
 *
 * Keeping the state here rather than in the areas is what lets a user measure in one area and see the curves in another
 * without the state being re-created on every tab switch.
 */
const SESSION_STORAGE_KEY = 'sonalyze.session.history.v1';
const TARGET_STORAGE_KEY = 'sonalyze.session.targetCurve.v1';

function loadSavedHistory(): MeasurementRecord[] {
  try {
    const raw = window.localStorage.getItem(SESSION_STORAGE_KEY);
    if (!raw) return [];
    const parsed = JSON.parse(raw);
    if (!Array.isArray(parsed)) return [];
    return (parsed as MeasurementRecord[]).map((rec) => {
      // Auto-upgrade legacy 1-sample REW .txt imports cached in localStorage to full 2,048-sample causal IRs
      if (
        !rec.measurementId &&
        Array.isArray(rec.impulse) &&
        rec.impulse.length <= 2 &&
        Array.isArray(rec.magnitude) &&
        rec.magnitude.length > 2 &&
        Array.isArray(rec.phase) &&
        rec.phase.some(([, p]) => p !== null)
      ) {
        const freqs: number[] = [];
        const mags: number[] = [];
        for (const [f, m] of rec.magnitude) {
          if (typeof f === 'number' && typeof m === 'number' && Number.isFinite(f) && Number.isFinite(m)) {
            freqs.push(f);
            mags.push(m);
          }
        }
        if (freqs.length > 2) {
          return {
            ...rec,
            impulse: synthesizeCausalImpulseFromMagnitude(freqs, mags, rec.peakMs || 0, rec.sampleRate || 48000)
          };
        }
      }
      return rec;
    });
  } catch {
    return [];
  }
}

function loadSavedTarget(): SessionTargetCurve {
  try {
    const raw = window.localStorage.getItem(TARGET_STORAGE_KEY);
    if (!raw) return DEFAULT_SESSION_TARGET;
    const parsed = JSON.parse(raw) as SessionTargetCurve;
    return parsed && typeof parsed.name === 'string' ? parsed : DEFAULT_SESSION_TARGET;
  } catch {
    return DEFAULT_SESSION_TARGET;
  }
}

function App() {
  const [area, setArea] = useState<AreaId>('measure');
  // The tool another area asked Ajustar to open, e.g. the declaration the REW import needs before it can receive an IR.
  const [adjustTool, setAdjustTool] = useState<AdjustTool | null>(null);
  const [history, setHistory] = useState<MeasurementRecord[]>(loadSavedHistory);
  const [targetCurve, setTargetCurve] = useState<SessionTargetCurve>(loadSavedTarget);
  const [showTargetCurve, setShowTargetCurve] = useState<boolean>(true);
  const [isMeasuring, setIsMeasuring] = useState(false);
  const [measureStatus, setMeasureStatus] = useState('Pronto • Sonalyze SmartTune');

  // Audio selection.
  const [inDevice, setInDevice] = useState(-1);
  const [outDevice, setOutDevice] = useState(-1);
  const [micChan, setMicChan] = useState(0);
  const [loopChan, setLoopChan] = useState(1);
  const [outChan, setOutChan] = useState(-1);
  const [captureSampleRate, setCaptureSampleRate] = useState<number>(48000);
  const [audioSummary, setAudioSummary] = useState<ActiveAudioSummary>({
    inName: 'CoreAudio',
    outName: 'CoreAudio',
    maxInChannels: 2,
    maxOutChannels: 2
  });

  // Sweep settings and the guided sequence.
  const [settings, setSettings] = useState<SweepSettings>(DEFAULT_SWEEP_SETTINGS);
  const [sequenceStepIdx, setSequenceStepIdx] = useState<number>(0);
  const [customChannelName, setCustomChannelName] = useState<string>('Subwoofer (Porta-Malas)');
  const [autoAdvanceSequence, setAutoAdvanceSequence] = useState<boolean>(true);
  const [simRhd, setSimRhd] = useState<boolean>(false);
  const [level, setLevel] = useState<LevelMeterState>(IDLE_LEVEL);

  // Trace and chart state.
  const [simulations, setSimulations] = useState<Record<number, number>>({});
  const [chartView, setChartView] = useState<ChartView>('spl');
  const [irSubView, setIrSubView] = useState<IrSubView>('impulse');
  const [wrapPhase, setWrapPhase] = useState<boolean>(true);
  const [showMinPhase, setShowMinPhase] = useState<boolean>(false);
  const [showExcessPhase, setShowExcessPhase] = useState<boolean>(false);
  const [showCoherence, setShowCoherence] = useState<boolean>(true);
  const [smoothingCode, setSmoothingCode] = useState<number>(6);

  // The electrical-fingerprint captures of this session, by sheet entry (Req. 12.1).
  const [fingerprintCaptures, setFingerprintCaptures] = useState<FingerprintCapture[]>([]);
  const [fingerprintPlan, setFingerprintPlan] = useState<FingerprintPlan | null>(null);

  useEffect(() => {
    try {
      window.localStorage.setItem(SESSION_STORAGE_KEY, JSON.stringify(history));
    } catch {
      // Ignore quota errors on very large sessions.
    }
  }, [history]);

  useEffect(() => {
    try {
      window.localStorage.setItem(TARGET_STORAGE_KEY, JSON.stringify(targetCurve));
    } catch {
      // Ignore storage errors.
    }
  }, [targetCurve]);

  // The sheet the panel lists; read once when the app opens, from the open project's profile (Req. 12.1).
  useEffect(() => {
    const controller = new AbortController();
    fetch(`${API_BASE}/api/fingerprint/plan`, { method: 'POST', signal: controller.signal })
      .then((response) => (response.ok ? (response.json() as Promise<FingerprintPlan>) : Promise.reject(response)))
      .then((loaded) => setFingerprintPlan(loaded))
      .catch(() => {
        // The panel says it could not load the sheet; the rest of the Medir area is unaffected.
      });
    return () => controller.abort();
  }, []);

  /** Captures one configuration of the electrical-fingerprint sheet. */
  const fingerprintMeasure = async (stepId: string) => {
    const response = await fetch(`${API_BASE}/api/fingerprint/measure`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        stepId,
        inputDeviceId: inDevice,
        outputDeviceId: outDevice,
        outputChannel: outChan,
        micChan,
        loopbackChannel: loopChan
      })
    });
    if (!response.ok) {
      const problem = (await response.json().catch(() => null)) as { mensagem?: string; detail?: string } | null;
      throw new Error(problem?.mensagem ?? problem?.detail ?? `A API respondeu com HTTP ${response.status}.`);
    }
    const capture = (await response.json()) as FingerprintCapture;
    setFingerprintCaptures((prev) => [...prev.filter((entry) => entry.stepId !== capture.stepId), capture]);
  };

  /** Fits the electrical captures and verifies the profile's facts within the limits (Req. 12.2, 12.6). */
  const fingerprintFit = async (): Promise<FingerprintFitResult> => {
    const response = await fetch(`${API_BASE}/api/fingerprint/fit`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        captures: fingerprintCaptures.map((capture) => ({ stepId: capture.stepId, captureId: capture.captureId }))
      })
    });
    if (!response.ok) {
      const problem = (await response.json().catch(() => null)) as { mensagem?: string; detail?: string } | null;
      throw new Error(problem?.mensagem ?? problem?.detail ?? `A API respondeu com HTTP ${response.status}.`);
    }
    const result = (await response.json()) as FingerprintFitResult;
    setMeasureStatus(
      result.fits.some((fit) => fit.verified)
        ? `Impressão elétrica: ${result.fits.filter((fit) => fit.verified).length} fato(s) verificado(s).`
        : 'Impressão elétrica ajustada; nenhum fato ficou dentro do limite.'
    );
    return result;
  };

  const changeSettings = (patch: Partial<SweepSettings>) =>
    setSettings((prev) => ({ ...prev, ...patch }));

  const selectSequenceStep = (index: number) => {
    const safeIndex = Math.max(0, Math.min(CAR_SPEAKER_SEQUENCE.length - 1, index));
    const preset = CAR_SPEAKER_SEQUENCE[safeIndex];
    setSequenceStepIdx(safeIndex);
    if (preset.id !== 'custom') {
      setCustomChannelName(preset.name);
      changeSettings({ hpfType: preset.hpfType, hpfFreq: preset.hpfFreq, hpfSlope: preset.hpfSlope });
    }
  };

  // Replaces a trace when the same measurement comes back, so re-measuring a channel keeps its colour and its delay.
  const upsertTrace = (record: MeasurementRecord) =>
    setHistory((prev) => {
      const existing = prev.findIndex((h) => h.measurementId === record.measurementId && record.measurementId);
      if (existing < 0) {
        return [...prev, record];
      }
      const next = [...prev];
      next[existing] = { ...record, id: prev[existing].id, color: prev[existing].color };
      return next;
    });

  const checkAudioLevel = async () => {
    const preset = CAR_SPEAKER_SEQUENCE[sequenceStepIdx] ?? CAR_SPEAKER_SEQUENCE[0];
    setLevel((prev) => ({
      ...prev,
      isChecking: true,
      message: `Emitindo pulso de teste (${settings.sweepLevelDbfs} dBFS) e lendo picos de microfone e loopback…`
    }));
    try {
      const body = buildCaptureRequest(settings, audioSelection, {
        name: customChannelName,
        role: preset.role,
        side: preset.side,
        zone: preset.zone
      });
      const response = await fetch(`${API_BASE}/api/measure/check-level`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(body)
      });
      if (!response.ok) throw problem(response.status, await response.json().catch(() => null));
      const data = await response.json();
      setLevel({
        micPeakDbfs: typeof data.micPeakDbfs === 'number' ? data.micPeakDbfs : null,
        loopbackPeakDbfs: typeof data.loopbackPeakDbfs === 'number' ? data.loopbackPeakDbfs : null,
        clippingDetected: Boolean(data.clippingDetected),
        status: data.status || 'ok',
        message: data.message || 'Leitura concluída.',
        isChecking: false
      });
    } catch (error) {
      console.error(error);
      setLevel((prev) => ({
        ...prev,
        micPeakDbfs: null,
        loopbackPeakDbfs: null,
        isChecking: false,
        status: 'low',
        message: error instanceof ApiError
          ? error.message
          : 'Não foi possível medir o nível da interface. Verifique a seleção da placa CoreAudio.'
      }));
    }
  };

  const startMeasure = async () => {
    const preset = CAR_SPEAKER_SEQUENCE[sequenceStepIdx] ?? CAR_SPEAKER_SEQUENCE[0];
    const targetName = (customChannelName || preset.name || `Medição ${history.length + 1}`).trim();
    setIsMeasuring(true);
    setMeasureStatus(`Medindo "${targetName}": reproduzindo log sweep e deconvoluindo com referência de loopback…`);
    try {
      const body = buildCaptureRequest(settings, audioSelection, {
        name: targetName,
        role: preset.role,
        side: preset.side,
        zone: preset.zone
      });
      const response = await fetch(`${API_BASE}/api/measure`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(body)
      });
      if (!response.ok) throw problem(response.status, await response.json().catch(() => null));
      const data = (await response.json()) as MeasurementDto;

      if (!data || !data.impulse || !data.magnitude || !data.phase) {
        throw new Error('Formato inválido retornado pela API.');
      }

      const record = toMeasurementRecord(data, history.length);
      upsertTrace(record);

      if (typeof data.micPeakDbfs === 'number') {
        const clipped = Boolean(data.clippingDetected);
        const hot =
          data.micPeakDbfs >= -3 ||
          (typeof data.loopbackPeakDbfs === 'number' && data.loopbackPeakDbfs >= -3);
        setLevel({
          micPeakDbfs: data.micPeakDbfs,
          loopbackPeakDbfs: typeof data.loopbackPeakDbfs === 'number' ? data.loopbackPeakDbfs : null,
          clippingDetected: clipped,
          status: clipped ? 'clip' : hot ? 'hot' : data.micPeakDbfs < -50 ? 'low' : 'ok',
          message: clipped
            ? '⚠️ Clipping detectado na última varredura. Reduza o ganho e meça de novo.'
            : `Último sweep OK (Mic ${data.micPeakDbfs.toFixed(1)} dBFS${
                typeof data.loopbackPeakDbfs === 'number'
                  ? ` · Loop ${data.loopbackPeakDbfs.toFixed(1)} dBFS`
                  : ''
              })`,
          isChecking: false
        });
      }

      if (autoAdvanceSequence && sequenceStepIdx < CAR_SPEAKER_SEQUENCE.length - 2) {
        selectSequenceStep(sequenceStepIdx + 1);
      }
      setMeasureStatus(
        `Medição concluída: ${record.name} (${record.peakMs.toFixed(2)} ms · ${(
          (record.acousticDistanceMeters || 0) * 100
        ).toFixed(1)} cm)`
      );
    } catch (error) {
      console.error(error);
      const message = error instanceof ApiError
        ? error.message
        : 'Falha na medição de áudio. Verifique as permissões do CoreAudio ou use a demonstração sintética.';
      setMeasureStatus(message);
      setLevel((prev) => ({ ...prev, micPeakDbfs: null, loopbackPeakDbfs: null, status: 'low', message }));
    }
    setIsMeasuring(false);
  };

  const simulateCarCabin = async () => {
    setIsMeasuring(true);
    setMeasureStatus(`Gerando a suíte sintética de 10 canais a ${captureSampleRate / 1000} kHz…`);
    try {
      const response = await fetch(`${API_BASE}/api/measure/simulate-car`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ sampleRate: captureSampleRate, rightHandDrive: simRhd })
      });
      if (!response.ok) throw new Error(`HTTP ${response.status}`);
      const data = await response.json();
      if (data && Array.isArray(data.measurements)) {
        const mapped = data.measurements.map((dto: MeasurementDto, index: number) => ({
          ...toMeasurementRecord({ ...dto, isSyntheticDemo: true }, index),
          color: COLORS[index % COLORS.length]
        }));
        setHistory(mapped);
        setSimulations({});
        setMeasureStatus(
          `Demonstração sintética: ${mapped.length} vias com reflexões de cabine, coerência γ² e fase FDW.`
        );
      }
    } catch (error) {
      console.error(error);
      setMeasureStatus(`Erro ao conectar em ${API_BASE}/api/measure/simulate-car`);
    } finally {
      setIsMeasuring(false);
    }
  };

  /** Re-reads the session from the backend with the display smoothing the Analisar area chose. */
  const reloadCurves = async (code: number) => {
    setSmoothingCode(code);
    try {
      const response = await fetch(`${API_BASE}/api/measure/sessions?smoothing=${code}`);
      if (!response.ok) throw new Error(`HTTP ${response.status}`);
      const data = (await response.json()) as MeasurementDto[];
      if (Array.isArray(data)) {
        setHistory((prev) =>
          data.map((dto, index) => {
            const record = toMeasurementRecord(dto, index);
            const existing = prev.find((trace) => trace.measurementId === dto.id);
            return existing
              ? { ...record, id: existing.id, color: existing.color, visible: existing.visible }
              : record;
          })
        );
      }
    } catch (error) {
      // The curves on screen stay as they were: a failed refresh never empties the session.
      console.error(error);
      setMeasureStatus('Não foi possível recarregar as curvas com a suavização escolhida.');
    }
  };

  const audioSelection = {
    inDevice,
    outDevice,
    micChan,
    loopChan,
    outChan,
    sampleRate: captureSampleRate
  };

  const steps = AREAS.map((entry) => ({ id: entry.id, label: entry.label }));

  const handleImportRewFiles = async (fileList: FileList | File[]) => {
    const files = Array.from(fileList);
    const imported: MeasurementRecord[] = [];
    const baseId = Date.now();
    for (let i = 0; i < files.length; i += 1) {
      const file = files[i];
      const text = await file.text();
      const parsed = parseRewTextExport(text, file.name);
      const color = COLORS[(history.length + i) % COLORS.length];
      imported.push(toRewMeasurementRecord(parsed, baseId + i, color));
    }
    if (imported.length > 0) {
      setHistory((prev) => [...prev, ...imported]);
      setMeasureStatus(`${imported.length} medição(ões) do REW importada(s) para a sessão.`);
    }
  };

  return (
    <div className="app-container">
      <header className="app-header">
        <div className="app-brand">
          <img src="/sonalyze-app-icon.png" alt="Sonalyze SmartTune" />
          <div>
            <strong>Sonalyze SmartTune</strong>
            <span className="app-brand-sub">Alinhamento e integração do som automotivo</span>
          </div>
        </div>

        <Stepper steps={steps} currentId={area} onSelect={(id) => setArea(id as AreaId)} />

        <div className="app-header-status">
          <Badge tone={history.length > 0 ? 'ok' : 'neutral'}>{history.length} canais</Badge>
          <span className="app-status-text" title={measureStatus}>
            {measureStatus}
          </span>
        </div>
      </header>

      <AudioStatusBar
        summary={audioSummary}
        sampleRate={captureSampleRate}
        loopbackChannel={loopChan}
        micChannel={micChan}
        level={level}
      />

      <main className="app-main">
        {area === 'measure' && (
          <MeasureArea
            history={history}
            sequenceStepIdx={sequenceStepIdx}
            customChannelName={customChannelName}
            autoAdvanceSequence={autoAdvanceSequence}
            level={level}
            isMeasuring={isMeasuring}
            settings={settings}
            captureSampleRate={captureSampleRate}
            onCaptureSampleRateChange={setCaptureSampleRate}
            simRhd={simRhd}
            onSimRhdChange={setSimRhd}
            audio={{
              inDevice,
              setInDevice,
              outDevice,
              setOutDevice,
              micChan,
              setMicChan,
              loopChan,
              setLoopChan,
              outChan,
              setOutChan,
              onSummaryChange: setAudioSummary
            }}
            fingerprintApiBase={API_BASE}
            onSelectStep={selectSequenceStep}
            onCustomNameChange={setCustomChannelName}
            onAutoAdvanceChange={setAutoAdvanceSequence}
            onChangeSettings={changeSettings}
            onMeasure={startMeasure}
            onCheckLevel={checkAudioLevel}
            onSimulateCar={simulateCarCabin}
            onImportRewFiles={handleImportRewFiles}
            onToggleVisibility={(id) =>
              setHistory((prev) => prev.map((h) => (h.id === id ? { ...h, visible: !h.visible } : h)))
            }
            onRename={(id, name) => setHistory((prev) => prev.map((h) => (h.id === id ? { ...h, name } : h)))}
            onRemove={(id) => setHistory((prev) => prev.filter((h) => h.id !== id))}
            fingerprintPlan={fingerprintPlan}
            fingerprintCaptures={fingerprintCaptures}
            onFingerprintMeasure={fingerprintMeasure}
            onFingerprintFit={fingerprintFit}
            onRewImported={() => void reloadCurves(smoothingCode)}
            onDeclareBaseline={() => {
              // The import needs a round, and a round comes from the declaration: the user is taken to the step instead of
              // being told to go there. The import card reads the project again when they come back, so the upload
              // resumes already identified by the channel and point the protocol points at.
              setAdjustTool('wizard');
              setArea('adjust');
            }}
          />
        )}

        <div style={{ display: area === 'adjust' ? 'flex' : 'none', flex: 1, minHeight: 0, width: '100%' }}>
          <AdjustArea
            onMeasured={dto => upsertTrace(toMeasurementRecord(dto, history.length))}
            audio={audioSelection}
            settings={settings}
            history={history}
            simulations={simulations}
            targetCurve={targetCurve}
            onTargetCurveChange={setTargetCurve}
            onApplyDelay={(traceId, delayMs) =>
              setSimulations((prev) => ({ ...prev, [traceId]: delayMs }))
            }
            onImportRewFiles={handleImportRewFiles}
            onImportRecords={(records) => {
              setHistory((prev) => [...prev, ...records]);
              setMeasureStatus(`${records.length} via(s) sincronizada(s) direto do REW Live API.`);
            }}
            openTool={adjustTool}
          />
        </div>

        {area === 'analyze' && (
          <AnalyzeArea
            history={history}
            chartView={chartView}
            irSubView={irSubView}
            wrapPhase={wrapPhase}
            showMinPhase={showMinPhase}
            showExcessPhase={showExcessPhase}
            showCoherence={showCoherence}
            smoothingCode={smoothingCode}
            targetCurve={targetCurve}
            onTargetCurveChange={setTargetCurve}
            showTargetCurve={showTargetCurve}
            onToggleTargetCurve={setShowTargetCurve}
            apiBase={API_BASE}
            onChartViewChange={setChartView}
            onIrSubViewChange={setIrSubView}
            onToggleWrapPhase={setWrapPhase}
            onToggleMinPhase={setShowMinPhase}
            onToggleExcessPhase={setShowExcessPhase}
            onToggleCoherence={setShowCoherence}
            onSmoothingChange={reloadCurves}
            audio={audioSelection}
            settings={settings}
          />
        )}
      </main>

      <footer className="status-bar">
        <span>Sonalyze SmartTune · Motor Acústico DSP</span>
        <span>{measureStatus}</span>
        <span>{captureSampleRate} Hz · FFT complexa em ponto duplo</span>
      </footer>
    </div>
  );
}

export default App;
