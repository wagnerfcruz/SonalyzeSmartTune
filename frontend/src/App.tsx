import React, { useState } from 'react';
import ReactECharts from 'echarts-for-react';
import './App.css';

import { AudioSettings, type ActiveAudioSummary } from './components/AudioSettings';
import { TimeAlignmentPanel } from './components/TimeAlignmentPanel';
import { AutomatedAlignmentStudio } from './components/AutomatedAlignmentStudio';

const WORKSPACE_MODES = [
  'Estúdio Automotivo Multi-Vias & Virtual DSP (6 Fases)',
  'Alinhamento de Tempo & Fase (Pares / TimeAlignment)',
  'Análise Acústica & Medições (SPL / Fase FDW / GD / ETC)'
] as const;

const CHART_VIEWS = [
  { id: 'spl', label: '📊 SPL + Coerência (γ²)' },
  { id: 'phase', label: '〰 Fase Acústica (FDW / Min / Excess)' },
  { id: 'gd', label: '⏱ Group Delay (τg ms)' },
  { id: 'ir', label: '⚡ Impulso / ETC (dB) / Step' }
] as const;

export type MeasurementRecord = {
  id: number;
  measurementId?: string;
  name: string;
  impulse: number[][];
  magnitude: number[][];
  coherence?: number[][];
  phase: number[][];
  phaseWrapped?: number[][];
  minimumPhase?: number[][];
  excessPhase?: number[][];
  groupDelay?: number[][];
  minimumGroupDelay?: number[][];
  excessGroupDelay?: number[][];
  envelope?: number[][];
  step?: number[][];
  peakMs: number;
  acousticArrivalMs?: number;
  acousticDistanceMeters?: number;
  polarityEstimate?: string;
  dominantBandLowHz?: number;
  dominantBandHighHz?: number;
  dominantBandCenterHz?: number;
  hasCrosstalkArtifact?: boolean;
  suggestedRole?: string;
  suggestedSide?: string;
  suggestedZone?: string;
  isSyntheticDemo?: boolean;
  micPeakDbfs?: number;
  loopbackPeakDbfs?: number;
  clippingDetected?: boolean;
  qualityWarnings?: string[];
  sampleRate: number;
  color: string;
  visible: boolean;
};

const COLORS = [
  '#FF4081',
  '#00E5FF',
  '#FFD740',
  '#69F0AE',
  '#FF6E40',
  '#B388FF',
  '#40C4FF',
  '#EEFF41',
  '#FF8A80',
  '#64FFDA'
];

type SpeakerSequencePreset = {
  id: string;
  label: string;
  name: string;
  role: string;
  side: string;
  zone: string;
  hpfType: 'Off' | 'Butterworth' | 'LinkwitzRiley';
  hpfFreq: number;
  hpfSlope: string;
  tip: string;
};

const CAR_SPEAKER_SEQUENCE: SpeakerSequencePreset[] = [
  {
    id: 'sub',
    label: '1. Subwoofer (Porta-Malas)',
    name: 'Subwoofer (Porta-Malas)',
    role: 'Subwoofer',
    side: 'Sub',
    zone: 'Sub',
    hpfType: 'Off',
    hpfFreq: 80,
    hpfSlope: '24',
    tip: 'Deixe apenas o Subwoofer aberto no DSP (EQ OFF, Delay 0 ms).'
  },
  {
    id: 'wf_l',
    label: '2. Midbass FL (Porta Esq)',
    name: 'Midbass FL (Porta Esq)',
    role: 'Woofer',
    side: 'L',
    zone: 'Front',
    hpfType: 'Off',
    hpfFreq: 80,
    hpfSlope: '24',
    tip: 'Deixe apenas o Midbass da Porta Esquerda aberto no DSP.'
  },
  {
    id: 'wf_r',
    label: '3. Midbass FR (Porta Dir)',
    name: 'Midbass FR (Porta Dir)',
    role: 'Woofer',
    side: 'R',
    zone: 'Front',
    hpfType: 'Off',
    hpfFreq: 80,
    hpfSlope: '24',
    tip: 'Deixe apenas o Midbass da Porta Direita aberto no DSP.'
  },
  {
    id: 'mr_l',
    label: '4. Midrange FL (Coluna Esq)',
    name: 'Midrange FL (Coluna Esq)',
    role: 'Midrange',
    side: 'L',
    zone: 'Front',
    hpfType: 'Off',
    hpfFreq: 300,
    hpfSlope: '24',
    tip: 'Deixe apenas o Midrange Esquerdo aberto (em kit 2 vias, pule para o Passo 6).'
  },
  {
    id: 'mr_r',
    label: '5. Midrange FR (Coluna Dir)',
    name: 'Midrange FR (Coluna Dir)',
    role: 'Midrange',
    side: 'R',
    zone: 'Front',
    hpfType: 'Off',
    hpfFreq: 300,
    hpfSlope: '24',
    tip: 'Deixe apenas o Midrange Direito aberto.'
  },
  {
    id: 'tw_l',
    label: '6. Tweeter FL (Coluna Esq) 🛡️ HPF',
    name: 'Tweeter FL (Coluna Esq)',
    role: 'Tweeter',
    side: 'L',
    zone: 'Front',
    hpfType: 'Butterworth',
    hpfFreq: 1200,
    hpfSlope: '24',
    tip: '⚠️ Tweeter: mantenha um HPF de proteção no DSP (ex: 1200 Hz) — o software compensa a fase automaticamente!'
  },
  {
    id: 'tw_r',
    label: '7. Tweeter FR (Coluna Dir) 🛡️ HPF',
    name: 'Tweeter FR (Coluna Dir)',
    role: 'Tweeter',
    side: 'R',
    zone: 'Front',
    hpfType: 'Butterworth',
    hpfFreq: 1200,
    hpfSlope: '24',
    tip: '⚠️ Tweeter: mantenha um HPF de proteção no DSP (ex: 1200 Hz) — o software compensa a fase automaticamente!'
  },
  {
    id: 'center',
    label: '8. Center (Painel Central)',
    name: 'Center (Painel Central)',
    role: 'Center',
    side: 'Center',
    zone: 'Center',
    hpfType: 'Off',
    hpfFreq: 250,
    hpfSlope: '24',
    tip: 'Opcional: canal central do painel.'
  },
  {
    id: 'rear_l',
    label: '9. Rear Fill L (Traseiro Esq)',
    name: 'Rear Fill L (Porta Traseira)',
    role: 'Rear',
    side: 'L',
    zone: 'Rear',
    hpfType: 'Off',
    hpfFreq: 80,
    hpfSlope: '24',
    tip: 'Opcional: alto-falante traseiro esquerdo.'
  },
  {
    id: 'rear_r',
    label: '10. Rear Fill R (Traseiro Dir)',
    name: 'Rear Fill R (Porta Traseira)',
    role: 'Rear',
    side: 'R',
    zone: 'Rear',
    hpfType: 'Off',
    hpfFreq: 80,
    hpfSlope: '24',
    tip: 'Opcional: alto-falante traseiro direito.'
  },
  {
    id: 'custom',
    label: '✏️ Canal Personalizado (Nome Livre)',
    name: '',
    role: '',
    side: '',
    zone: '',
    hpfType: 'Off',
    hpfFreq: 80,
    hpfSlope: '24',
    tip: 'Digite abaixo o nome livre da medição.'
  }
];

function MeasurementOptions({
  sweepLength,
  setSweepLength,
  sweepCount,
  setSweepCount,
  sweepLevelDbfs,
  setSweepLevelDbfs,
  lowFreq,
  setLowFreq,
  highFreq,
  setHighFreq,
  hpfType,
  setHpfType,
  hpfFreq,
  setHpfFreq,
  hpfSlope,
  setHpfSlope
}: any) {
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: '10px', fontSize: '12px' }}>
      <div style={{ display: 'grid', gridTemplateColumns: '1.2fr 1fr 1.1fr', gap: '8px' }}>
        <div style={{ display: 'flex', flexDirection: 'column', gap: '4px' }}>
          <label style={{ fontWeight: 'bold', color: '#ccc' }}>Comprimento do Sweep</label>
          <select className="dark-select" value={sweepLength} onChange={(e) => setSweepLength(e.target.value)}>
            <option value="131072">131k (2.7s @ 48kHz)</option>
            <option value="262144">256k (5.4s @ 48kHz)</option>
            <option value="524288">512k (10.9s @ 48kHz)</option>
            <option value="1048576">1M (21.8s @ 48kHz)</option>
          </select>
        </div>
        <div style={{ display: 'flex', flexDirection: 'column', gap: '4px' }}>
          <label style={{ fontWeight: 'bold', color: '#ccc' }} title="Volume digital (dBFS) enviado para a placa de som tanto no botão 'Testar Nível' quanto no 'MEDIR CANAL'. 0 dBFS = 100% da escala digital.">
            Volume Sweep (dBFS)
          </label>
          <select className="dark-select" value={sweepLevelDbfs} onChange={(e) => setSweepLevelDbfs(Number(e.target.value))}>
            <option value={0}>0 dBFS (Máximo / Full Scale)</option>
            <option value={-3}>-3 dBFS (Alto)</option>
            <option value={-6}>-6 dBFS (Médio-Alto)</option>
            <option value={-12}>-12 dBFS (Moderado)</option>
            <option value={-18}>-18 dBFS (Baixo)</option>
            <option value={-24}>-24 dBFS (Mínimo / Tweeter)</option>
          </select>
        </div>
        <div style={{ display: 'flex', flexDirection: 'column', gap: '4px' }}>
          <label style={{ fontWeight: 'bold', color: '#ccc' }} title="Com 2 ou 4 varreduras consecutivas, o sistema calcula a Coerência Magnitude-Quadrática (MSC γ²) real entre frames, além de aumentar a relação sinal-ruído.">
            Repetições (MSC γ²)
          </label>
          <select className="dark-select" value={sweepCount} onChange={(e) => setSweepCount(Number(e.target.value))}>
            <option value={1}>1x Sweep (Rápido)</option>
            <option value={2}>2x Sweeps (MSC γ² Real)</option>
            <option value={4}>4x Sweeps (Alta Precisão)</option>
          </select>
        </div>
      </div>

      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
        <div>
          <label style={{ fontWeight: 'bold', color: '#ccc', display: 'block', marginBottom: 3 }}>Freq Inicial (Hz)</label>
          <input type="number" className="dark-input" style={{ width: '100%' }} value={lowFreq} onChange={(e) => setLowFreq(Number(e.target.value))} />
        </div>
        <div>
          <label style={{ fontWeight: 'bold', color: '#ccc', display: 'block', marginBottom: 3 }}>Freq Final (Hz)</label>
          <input type="number" className="dark-input" style={{ width: '100%' }} value={highFreq} onChange={(e) => setHighFreq(Number(e.target.value))} />
        </div>
      </div>

      <div style={{ display: 'grid', gridTemplateColumns: '1.2fr 1fr 1fr', gap: '6px' }}>
        <div>
          <label style={{ fontSize: '11px', color: '#aaa', display: 'block' }}>HPF Protetor (Tweeter)</label>
          <select className="dark-select" style={{ width: '100%' }} value={hpfType} onChange={(e) => setHpfType(e.target.value)}>
            <option value="Off">Desligado</option>
            <option value="Butterworth">Butterworth</option>
            <option value="LinkwitzRiley">Linkwitz-Riley</option>
          </select>
        </div>
        <div>
          <label style={{ fontSize: '11px', color: '#aaa', display: 'block' }}>Corte (Hz)</label>
          <input type="number" className="dark-input" style={{ width: '100%' }} value={hpfFreq} onChange={(e) => setHpfFreq(Number(e.target.value))} />
        </div>
        <div>
          <label style={{ fontSize: '11px', color: '#aaa', display: 'block' }}>Slope</label>
          <select className="dark-select" style={{ width: '100%' }} value={hpfSlope} onChange={(e) => setHpfSlope(e.target.value)}>
            <option value="12">12 dB/oct</option>
            <option value="24">24 dB/oct</option>
            <option value="48">48 dB/oct</option>
          </select>
        </div>
      </div>
    </div>
  );
}

function App() {
  const [currentMode, setCurrentMode] = useState<string>(WORKSPACE_MODES[0]);
  const [chartView, setChartView] = useState<'spl' | 'phase' | 'gd' | 'ir'>('spl');
  const [irSubView, setIrSubView] = useState<'impulse' | 'etc' | 'step'>('impulse');
  const [wrapPhase, setWrapPhase] = useState<boolean>(true);
  const [showMinPhase, setShowMinPhase] = useState<boolean>(false);
  const [showExcessPhase, setShowExcessPhase] = useState<boolean>(false);
  const [showCoherence, setShowCoherence] = useState<boolean>(true);
  const [simRhd, setSimRhd] = useState<boolean>(false);
  const [captureSampleRate, setCaptureSampleRate] = useState<number>(48000);

  const [isMeasuring, setIsMeasuring] = useState(false);
  const [measureStatus, setMeasureStatus] = useState('Pronto • Motor Acústico Resonalyze v0.8.8');
  const [history, setHistory] = useState<MeasurementRecord[]>([]);

  // Audio Settings State
  const [inDevice, setInDevice] = useState(-1);
  const [outDevice, setOutDevice] = useState(-1);
  const [micChan, setMicChan] = useState(0);
  const [loopChan, setLoopChan] = useState(1);
  const [outChan, setOutChan] = useState(-1);
  const [showAudioPopover, setShowAudioPopover] = useState(false);
  const [audioSummary, setAudioSummary] = useState<ActiveAudioSummary>({
    inName: 'CoreAudio',
    outName: 'CoreAudio',
    maxInChannels: 2,
    maxOutChannels: 2
  });

  const [sweepLength, setSweepLength] = useState('262144');
  const [sweepCount, setSweepCount] = useState<number>(1);
  const [sweepLevelDbfs, setSweepLevelDbfs] = useState<number>(0);
  const [lowFreq, setLowFreq] = useState(20);
  const [highFreq, setHighFreq] = useState(20000);
  const [hpfType, setHpfType] = useState('Off');
  const [hpfFreq, setHpfFreq] = useState(80);
  const [hpfSlope, setHpfSlope] = useState('24');

  // Guided Measurement Sequence & Pre-Sweep Anti-Clipping Level Meter State
  const [sequenceStepIdx, setSequenceStepIdx] = useState<number>(0);
  const [customChannelName, setCustomChannelName] = useState<string>('Subwoofer (Porta-Malas)');
  const [autoAdvanceSequence, setAutoAdvanceSequence] = useState<boolean>(true);
  const [levelMeter, setLevelMeter] = useState<{
    micPeakDbfs: number | null;
    loopbackPeakDbfs: number | null;
    clippingDetected: boolean;
    status: 'idle' | 'ok' | 'hot' | 'clip' | 'low';
    message: string;
    isChecking: boolean;
  }>({
    micPeakDbfs: null,
    loopbackPeakDbfs: null,
    clippingDetected: false,
    status: 'idle',
    message: 'Clique em "Testar Nível" antes do Sweep para validar o ganho sem clipar.',
    isChecking: false
  });

  const selectSequenceStep = (idx: number) => {
    const safeIdx = Math.max(0, Math.min(CAR_SPEAKER_SEQUENCE.length - 1, idx));
    const preset = CAR_SPEAKER_SEQUENCE[safeIdx];
    setSequenceStepIdx(safeIdx);
    if (preset.id !== 'custom') {
      setCustomChannelName(preset.name);
      setHpfType(preset.hpfType);
      setHpfFreq(preset.hpfFreq);
      setHpfSlope(preset.hpfSlope);
    }
  };

  const checkAudioLevel = async () => {
    const activePreset = CAR_SPEAKER_SEQUENCE[sequenceStepIdx] || CAR_SPEAKER_SEQUENCE[0];
    setLevelMeter((prev) => ({
      ...prev,
      isChecking: true,
      message: `Emitindo pulso de teste (${sweepLevelDbfs} dBFS) e lendo picos Mic/Loopback...`
    }));
    try {
      const response = await fetch('http://127.0.0.1:5050/api/measure/check-level', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          SuggestedRole: activePreset.role || undefined,
          SweepLevelDbfs: sweepLevelDbfs,
          LowFrequencyHz: lowFreq,
          HighFrequencyHz: highFreq,
          ProtectiveHpfKind: hpfType,
          ProtectiveHpfFreqHz: hpfFreq,
          ProtectiveHpfSlope: Number(hpfSlope),
          InputDeviceId: inDevice,
          OutputDeviceId: outDevice,
          MicChannel: micChan,
          LoopbackChannel: loopChan === -1 ? null : loopChan,
          OutputChannel: outChan,
          SampleRate: captureSampleRate
        })
      });
      if (!response.ok) throw new Error(`HTTP ${response.status}`);
      const data = await response.json();
      setLevelMeter({
        micPeakDbfs: typeof data.micPeakDbfs === 'number' ? data.micPeakDbfs : null,
        loopbackPeakDbfs: typeof data.loopbackPeakDbfs === 'number' ? data.loopbackPeakDbfs : null,
        clippingDetected: Boolean(data.clippingDetected),
        status: data.status || 'ok',
        message: data.message || 'Leitura concluída.',
        isChecking: false
      });
    } catch (err) {
      console.error(err);
      setLevelMeter((prev) => ({
        ...prev,
        isChecking: false,
        status: 'low',
        message: 'Não foi possível medir o nível da interface. Verifique a seleção de placa CoreAudio.'
      }));
    }
  };

  // Simulated delay in ms per trace ID
  const [simulations, setSimulations] = useState<Record<number, number>>({});
  const [isStudioWide, setIsStudioWide] = useState<boolean>(false);

  const mapDtoToRecord = (data: any, indexOffset: number): MeasurementRecord => {
    return {
      id: Date.now() + indexOffset,
      measurementId: data.id,
      name: data.name || `Medição ${history.length + indexOffset + 1}`,
      impulse: data.impulse || [],
      magnitude: data.magnitude || [],
      coherence: data.coherence || [],
      phase: data.phase || [],
      phaseWrapped: data.phaseWrapped || [],
      minimumPhase: data.minimumPhase || [],
      excessPhase: data.excessPhase || [],
      groupDelay: data.groupDelay || [],
      minimumGroupDelay: data.minimumGroupDelay || [],
      excessGroupDelay: data.excessGroupDelay || [],
      envelope: data.envelope || [],
      step: data.step || [],
      peakMs: data.peakMs ?? 0,
      acousticArrivalMs: data.acousticArrivalMs,
      acousticDistanceMeters: data.acousticDistanceMeters,
      polarityEstimate: data.polarityEstimate,
      dominantBandLowHz: data.dominantBandLowHz,
      dominantBandHighHz: data.dominantBandHighHz,
      dominantBandCenterHz: data.dominantBandCenterHz,
      hasCrosstalkArtifact: data.hasCrosstalkArtifact,
      suggestedRole: data.suggestedRole,
      suggestedSide: data.suggestedSide,
      suggestedZone: data.suggestedZone,
      isSyntheticDemo: Boolean(data.isSyntheticDemo),
      micPeakDbfs: data.micPeakDbfs,
      loopbackPeakDbfs: data.loopbackPeakDbfs,
      clippingDetected: data.clippingDetected,
      qualityWarnings: data.qualityWarnings || [],
      sampleRate: data.sampleRate || 48000,
      color: COLORS[(history.length + indexOffset) % COLORS.length],
      visible: true
    };
  };

  const startMeasure = async () => {
    const activePreset = CAR_SPEAKER_SEQUENCE[sequenceStepIdx] || CAR_SPEAKER_SEQUENCE[0];
    const targetName = (customChannelName || activePreset.name || `Medição ${history.length + 1}`).trim();
    setIsMeasuring(true);
    setMeasureStatus(`Medindo "${targetName}": Reproduzindo Log Sweep & Deconvoluindo com Referência Loopback...`);
    try {
      const response = await fetch('http://127.0.0.1:5050/api/measure', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          Name: targetName,
          SuggestedRole: activePreset.role || undefined,
          SuggestedSide: activePreset.side || undefined,
          SuggestedZone: activePreset.zone || undefined,
          SweepLength: Number(sweepLength),
          SweepCount: sweepCount,
          SweepLevelDbfs: sweepLevelDbfs,
          LowFrequencyHz: lowFreq,
          HighFrequencyHz: highFreq,
          ProtectiveHpfKind: hpfType,
          ProtectiveHpfFreqHz: hpfFreq,
          ProtectiveHpfSlope: Number(hpfSlope),
          InputDeviceId: inDevice,
          OutputDeviceId: outDevice,
          MicChannel: micChan,
          LoopbackChannel: loopChan === -1 ? null : loopChan,
          OutputChannel: outChan,
          SampleRate: captureSampleRate
        })
      });
      if (!response.ok) throw new Error(`HTTP error! status: ${response.status}`);
      const data = await response.json();

      if (data && data.impulse && data.magnitude && data.phase) {
        const newRecord = mapDtoToRecord(data, 0);
        setHistory((prev) => [...prev, newRecord]);
        if (typeof data.micPeakDbfs === 'number') {
          const clip = Boolean(data.clippingDetected);
          const hot = data.micPeakDbfs >= -3.0 || (typeof data.loopbackPeakDbfs === 'number' && data.loopbackPeakDbfs >= -3.0);
          setLevelMeter({
            micPeakDbfs: data.micPeakDbfs,
            loopbackPeakDbfs: typeof data.loopbackPeakDbfs === 'number' ? data.loopbackPeakDbfs : null,
            clippingDetected: clip,
            status: clip ? 'clip' : hot ? 'hot' : data.micPeakDbfs < -50 ? 'low' : 'ok',
            message: clip
              ? '⚠️ CLIPPING DETECTADO na última varredura! Reduza o ganho e meça novamente.'
              : `Último Sweep OK (Mic: ${data.micPeakDbfs.toFixed(1)} dBFS${typeof data.loopbackPeakDbfs === 'number' ? ` | Loop: ${data.loopbackPeakDbfs.toFixed(1)} dBFS` : ''})`,
            isChecking: false
          });
        }
        if (autoAdvanceSequence && sequenceStepIdx < CAR_SPEAKER_SEQUENCE.length - 2) {
          selectSequenceStep(sequenceStepIdx + 1);
        }
        setMeasureStatus(`Medição concluída: ${newRecord.name} (${newRecord.peakMs} ms / ${((newRecord.acousticDistanceMeters || 0) * 100).toFixed(1)} cm)`);
      } else {
        throw new Error('Formato inválido retornado pela API.');
      }
    } catch (err) {
      console.error(err);
      setMeasureStatus('Falha na medição de áudio. Verifique permissões do CoreAudio ou use o Simulador Automotivo.');
    }
    setIsMeasuring(false);
  };

  const simulateCarCabin = async () => {
    setIsMeasuring(true);
    setMeasureStatus(`Gerando suíte de demonstração sintética de 10 canais (@ ${captureSampleRate / 1000} kHz)...`);
    try {
      const res = await fetch('http://127.0.0.1:5050/api/measure/simulate-car', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          sampleRate: captureSampleRate,
          rightHandDrive: simRhd
        })
      });
      if (!res.ok) throw new Error(`HTTP ${res.status}`);
      const data = await res.json();
      if (data && Array.isArray(data.measurements)) {
        const mapped = data.measurements.map((m: any, idx: number) => ({
          ...mapDtoToRecord({ ...m, isSyntheticDemo: true }, idx),
          color: COLORS[idx % COLORS.length]
        }));
        setHistory(mapped);
        setSimulations({});
        setMeasureStatus(`Modo Demonstração (Dados Sintéticos): ${mapped.length} vias carregadas com reflexões de cabine, coerência γ² e fase FDW.`);
      }
    } catch (e) {
      console.error(e);
      setMeasureStatus('Erro ao conectar em http://127.0.0.1:5050/api/measure/simulate-car');
    } finally {
      setIsMeasuring(false);
    }
  };

  const toggleVisibility = (id: number) => {
    setHistory((prev) => prev.map((h) => (h.id === id ? { ...h, visible: !h.visible } : h)));
  };

  const handleSimulateDelay = (traceId: number, delayMs: number) => {
    setSimulations((prev) => ({ ...prev, [traceId]: delayMs }));
  };

  const getChartOptions = () => {
    const visibleTraces = history.filter((h) => h.visible);
    const seriesList: any[] = [];

    if (chartView === 'spl') {
      visibleTraces.forEach((h) => {
        seriesList.push({
          name: h.name,
          type: 'line',
          yAxisIndex: 0,
          showSymbol: false,
          data: h.magnitude,
          itemStyle: { color: h.color },
          lineStyle: { width: 2 }
        });

        if (showCoherence && h.coherence && h.coherence.length > 0) {
          seriesList.push({
            name: `γ² ${h.name}`,
            type: 'line',
            yAxisIndex: 1,
            showSymbol: false,
            data: h.coherence,
            itemStyle: { color: h.color },
            lineStyle: { width: 1, type: 'dotted', opacity: 0.55 }
          });
        }
      });

      return {
        backgroundColor: '#161616',
        tooltip: { trigger: 'axis', axisPointer: { type: 'cross' } },
        legend: { textStyle: { color: '#ccc', fontSize: 10 }, top: 6, left: 68, right: 68, type: 'scroll', pageIconColor: '#00bcd4', pageTextStyle: { color: '#aaa' } },
        grid: { left: 56, right: 56, bottom: 38, top: 52 },
        xAxis: {
          type: 'log',
          name: 'Frequência (Hz)',
          nameLocation: 'middle',
          nameGap: 24,
          min: 20,
          max: 20000,
          axisLine: { lineStyle: { color: '#666' } },
          splitLine: { show: true, lineStyle: { color: '#282828' } },
          axisLabel: { color: '#aaa' }
        },
        yAxis: [
          {
            type: 'value',
            name: 'SPL (dB)',
            nameGap: 10,
            axisLine: { lineStyle: { color: '#888' } },
            splitLine: { show: true, lineStyle: { color: '#282828' } },
            axisLabel: { color: '#aaa' }
          },
          {
            type: 'value',
            name: 'Coerência γ²',
            nameGap: 10,
            min: 0,
            max: 1,
            axisLine: { lineStyle: { color: '#00bcd4' } },
            splitLine: { show: false },
            axisLabel: { color: '#00bcd4', formatter: '{value}' }
          }
        ],
        dataZoom: [{ type: 'inside', xAxisIndex: 0 }, { type: 'inside', yAxisIndex: 0 }],
        series: seriesList
      };
    }

    if (chartView === 'phase') {
      visibleTraces.forEach((h) => {
        const delayMs = simulations[h.id] || 0;
        const basePhase = wrapPhase && h.phaseWrapped && h.phaseWrapped.length > 0 ? h.phaseWrapped : h.phase;

        const phaseData = basePhase.map((p) => {
          const freq = p[0];
          const oldPhase = p[1];
          const phaseShift = -360 * freq * (delayMs / 1000.0);
          let newPhase = oldPhase + phaseShift;
          if (wrapPhase) {
            newPhase = ((((newPhase + 180) % 360) + 360) % 360) - 180;
          }
          return [freq, Math.round(newPhase * 100) / 100];
        });

        seriesList.push({
          name: `${h.name}${delayMs !== 0 ? ` (${delayMs > 0 ? '+' : ''}${delayMs.toFixed(2)}ms)` : ''}`,
          type: 'line',
          showSymbol: false,
          data: phaseData,
          itemStyle: { color: h.color },
          lineStyle: { width: 2 }
        });

        if (showMinPhase && h.minimumPhase && h.minimumPhase.length > 0) {
          seriesList.push({
            name: `MinPhase ${h.name}`,
            type: 'line',
            showSymbol: false,
            data: h.minimumPhase,
            itemStyle: { color: h.color },
            lineStyle: { width: 1.2, type: 'dashed', opacity: 0.7 }
          });
        }

        if (showExcessPhase && h.excessPhase && h.excessPhase.length > 0) {
          seriesList.push({
            name: `ExcessPhase ${h.name}`,
            type: 'line',
            showSymbol: false,
            data: h.excessPhase,
            itemStyle: { color: h.color },
            lineStyle: { width: 1.2, type: 'dotted', opacity: 0.8 }
          });
        }
      });

      return {
        backgroundColor: '#161616',
        tooltip: { trigger: 'axis', axisPointer: { type: 'cross' } },
        legend: { textStyle: { color: '#ccc', fontSize: 10 }, top: 6, left: 68, right: 48, type: 'scroll', pageIconColor: '#00bcd4', pageTextStyle: { color: '#aaa' } },
        grid: { left: 56, right: 28, bottom: 38, top: 52 },
        xAxis: {
          type: 'log',
          name: 'Frequência (Hz)',
          nameLocation: 'middle',
          nameGap: 24,
          min: 20,
          max: 20000,
          axisLine: { lineStyle: { color: '#666' } },
          splitLine: { show: true, lineStyle: { color: '#282828' } },
          axisLabel: { color: '#aaa' }
        },
        yAxis: {
          type: 'value',
          name: 'Fase FDW (°)',
          nameGap: 10,
          min: wrapPhase ? -180 : undefined,
          max: wrapPhase ? 180 : undefined,
          axisLine: { lineStyle: { color: '#888' } },
          splitLine: { show: true, lineStyle: { color: '#282828' } },
          axisLabel: { color: '#aaa', formatter: '{value}°' }
        },
        dataZoom: [{ type: 'inside', xAxisIndex: 0 }, { type: 'inside', yAxisIndex: 0 }],
        series: seriesList
      };
    }

    if (chartView === 'gd') {
      visibleTraces.forEach((h) => {
        if (h.groupDelay && h.groupDelay.length > 0) {
          seriesList.push({
            name: `GD ${h.name}`,
            type: 'line',
            showSymbol: false,
            data: h.groupDelay,
            itemStyle: { color: h.color },
            lineStyle: { width: 2 }
          });
        }
        if (showMinPhase && h.minimumGroupDelay && h.minimumGroupDelay.length > 0) {
          seriesList.push({
            name: `Min GD ${h.name}`,
            type: 'line',
            showSymbol: false,
            data: h.minimumGroupDelay,
            itemStyle: { color: h.color },
            lineStyle: { width: 1.2, type: 'dashed' }
          });
        }
        if (showExcessPhase && h.excessGroupDelay && h.excessGroupDelay.length > 0) {
          seriesList.push({
            name: `Excess GD ${h.name}`,
            type: 'line',
            showSymbol: false,
            data: h.excessGroupDelay,
            itemStyle: { color: h.color },
            lineStyle: { width: 1.2, type: 'dotted' }
          });
        }
      });

      return {
        backgroundColor: '#161616',
        tooltip: { trigger: 'axis', axisPointer: { type: 'cross' } },
        legend: { textStyle: { color: '#ccc', fontSize: 10 }, top: 6, left: 68, right: 48, type: 'scroll', pageIconColor: '#00bcd4', pageTextStyle: { color: '#aaa' } },
        grid: { left: 56, right: 28, bottom: 38, top: 52 },
        xAxis: {
          type: 'log',
          name: 'Frequência (Hz)',
          nameLocation: 'middle',
          nameGap: 24,
          min: 20,
          max: 20000,
          axisLine: { lineStyle: { color: '#666' } },
          splitLine: { show: true, lineStyle: { color: '#282828' } },
          axisLabel: { color: '#aaa' }
        },
        yAxis: {
          type: 'value',
          name: 'Group Delay (ms)',
          nameGap: 10,
          axisLine: { lineStyle: { color: '#888' } },
          splitLine: { show: true, lineStyle: { color: '#282828' } },
          axisLabel: { color: '#aaa', formatter: '{value} ms' }
        },
        dataZoom: [{ type: 'inside', xAxisIndex: 0 }, { type: 'inside', yAxisIndex: 0 }],
        series: seriesList
      };
    }

    // Impulse / ETC / Step Response
    const markLine = {
      symbol: 'none',
      lineStyle: { type: 'solid', color: '#00e676', width: 1.5, opacity: 0.6 },
      data: [{ xAxis: 0, label: { formatter: 't=0 (Loopback Ref)', position: 'insideStartTop', color: '#00e676' } }]
    };

    visibleTraces.forEach((h) => {
      const delayMs = simulations[h.id] || 0;
      const rawCurve =
        irSubView === 'etc' && h.envelope && h.envelope.length > 0
          ? h.envelope
          : irSubView === 'step' && h.step && h.step.length > 0
          ? h.step
          : h.impulse;

      const shifted =
        delayMs === 0 ? rawCurve : rawCurve.map((p) => [Number((p[0] + delayMs).toFixed(4)), p[1]]);

      seriesList.push({
        name: `${h.name}${delayMs !== 0 ? ` (+${delayMs.toFixed(2)}ms)` : ''}`,
        type: 'line',
        showSymbol: false,
        data: shifted,
        sampling: 'lttb',
        itemStyle: { color: h.color },
        lineStyle: { width: 1.5 },
        markLine: seriesList.length === 0 ? markLine : undefined
      });
    });

    return {
      backgroundColor: '#161616',
      tooltip: { trigger: 'axis', axisPointer: { type: 'cross' } },
      legend: { textStyle: { color: '#ccc', fontSize: 10 }, top: 6, left: 68, right: 48, type: 'scroll', pageIconColor: '#00bcd4', pageTextStyle: { color: '#aaa' } },
      grid: { left: 56, right: 28, bottom: 38, top: 52 },
      xAxis: {
        type: 'value',
        name: 'Tempo Absoluto t (ms)',
        nameLocation: 'middle',
        nameGap: 24,
        axisLine: { lineStyle: { color: '#666' } },
        splitLine: { show: true, lineStyle: { color: '#282828' } },
        axisLabel: { color: '#aaa' }
      },
      yAxis: {
        type: 'value',
        name: irSubView === 'etc' ? 'ETC Envelope (dB)' : irSubView === 'step' ? 'Step Response' : 'Amplitude (%)',
        nameGap: 10,
        axisLine: { lineStyle: { color: '#888' } },
        splitLine: { show: true, lineStyle: { color: '#282828' } },
        axisLabel: { color: '#aaa' }
      },
      dataZoom: [{ type: 'inside', xAxisIndex: 0 }, { type: 'inside', yAxisIndex: 0 }],
      series: seriesList
    };
  };

  return (
    <div className="app-container">
      {/* Top Toolbar */}
      <div className="toolbar" style={{ position: 'relative', display: 'flex', justifyContent: 'space-between', alignItems: 'center', padding: '6px 12px', gap: '10px', flexWrap: 'wrap' }}>
        <div className="toolbar-group" style={{ display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
          <div style={{ display: 'flex', alignItems: 'center', gap: '7px', marginRight: '4px', paddingRight: '10px', borderRight: '1px solid #30363d' }}>
            <img
              src="/sonalyze-app-icon.png"
              alt="Sonalyze SmartTune"
              style={{ width: '24px', height: '24px', borderRadius: '6px', boxShadow: '0 0 10px rgba(0, 229, 255, 0.35)' }}
            />
            <span style={{ fontWeight: 800, fontSize: '13.5px', color: '#f8fafc', letterSpacing: '-0.2px' }}>
              Sonalyze{' '}
              <span
                style={{
                  background: 'linear-gradient(90deg, #00e5ff, #00e676)',
                  WebkitBackgroundClip: 'text',
                  WebkitTextFillColor: 'transparent',
                  fontWeight: 800
                }}
              >
                SmartTune
              </span>
            </span>
          </div>
          <button
            className="btn-primary"
            onClick={startMeasure}
            disabled={isMeasuring}
            title="Dispara o sweep exponencial na saída selecionada e mede a resposta ao impulso com referência Loopback."
          >
            {isMeasuring ? '⏳ PROCESSANDO...' : '▶ MEDIR CANAL (SWEEP + LOOPBACK)'}
          </button>

          <button
            className="btn-secondary"
            style={{
              backgroundColor: '#00838f',
              color: '#fff',
              border: '1px solid #00bcd4',
              fontWeight: 'bold',
              padding: '6px 10px',
              cursor: 'pointer'
            }}
            onClick={simulateCarCabin}
            disabled={isMeasuring}
            title="Carrega dados sintéticos determinísticos (10 vias com reflexões de painel/para-brisa e modos de cabine) para estudo e demonstração sem precisar ligar microfone no carro."
          >
            🧪 Demo 10 Canais ({captureSampleRate / 1000}kHz)
          </button>

          <select
            className="dark-select"
            style={{ width: '84px', fontSize: '11px' }}
            value={captureSampleRate}
            onChange={(e) => setCaptureSampleRate(Number(e.target.value))}
            title="Taxa de Amostragem da Captura / Simulação (48 kHz, 96 kHz ou 192 kHz)"
          >
            <option value={48000}>48 kHz</option>
            <option value={96000}>96 kHz</option>
            <option value={192000}>192 kHz</option>
          </select>

          <label
            style={{ fontSize: '11px', color: '#aaa', display: 'flex', alignItems: 'center', gap: '4px', cursor: 'pointer' }}
            title="Inverte a geometria do motorista para carros com volante na direita (Mão Inglesa / RHD)."
          >
            <input type="checkbox" checked={simRhd} onChange={(e) => setSimRhd(e.target.checked)} />
            RHD
          </label>

          {history.length > 0 && history.some((h) => h.isSyntheticDemo) && (
            <span
              style={{
                backgroundColor: 'rgba(179, 136, 255, 0.16)',
                border: '1px solid #b388ff',
                color: '#d1c4e9',
                fontSize: '10px',
                fontWeight: 'bold',
                padding: '2px 7px',
                borderRadius: '4px'
              }}
              title="Estes canais são simulações matemáticas determinísticas de uma cabine de 10 vias — use apenas para aprendizado/teste, nunca copie estes números para um carro real sem medir seu próprio veículo."
            >
              🧪 MODO DEMONSTRAÇÃO
            </span>
          )}
          {history.length > 0 && history.every((h) => !h.isSyntheticDemo) && (
            <span
              style={{
                backgroundColor: 'rgba(0, 230, 118, 0.14)',
                border: '1px solid #00e676',
                color: '#69f0ae',
                fontSize: '10px',
                fontWeight: 'bold',
                padding: '2px 7px',
                borderRadius: '4px'
              }}
            >
              🎙️ MEDIÇÃO REAL ({history.length} Vias)
            </span>
          )}
        </div>

        {/* Right Header HUD: Anti-Clipping Level Meter + Audio Device & Sweep Settings Dropdown */}
        <div className="toolbar-group" style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
          {/* Medidor de Nível & Anti-Clipping (Top-Right Compact HUD) */}
          {(() => {
            const toPct = (db: number | null) => {
              if (db === null || db <= -60) return 3;
              return Math.max(3, Math.min(100, ((db + 60) / 60) * 100));
            };
            const barColor = (db: number | null) => {
              if (db === null) return '#475569';
              if (db >= -0.5) return '#f44336';
              if (db >= -4.0) return '#ffb300';
              if (db < -48.0) return '#38bdf8';
              return '#00e676';
            };
            return (
              <div
                style={{
                  display: 'flex',
                  alignItems: 'center',
                  gap: '10px',
                  padding: '4px 10px',
                  backgroundColor: '#12161f',
                  borderRadius: '5px',
                  border: levelMeter.clippingDetected
                    ? '1px solid #f44336'
                    : levelMeter.status === 'ok'
                    ? '1px solid rgba(0, 230, 118, 0.45)'
                    : '1px solid #2d3748'
                }}
                title={levelMeter.message}
              >
                <span style={{ fontSize: '10.5px', fontWeight: 'bold', color: '#cbd5e1', whiteSpace: 'nowrap' }}>
                  🎚️ Nível / Anti-Clip
                </span>

                {/* Mic Meter */}
                <div style={{ width: '112px', fontFamily: 'monospace', fontSize: '9.5px' }}>
                  <div style={{ display: 'flex', justifyContent: 'space-between', color: '#94a3b8' }}>
                    <span>Mic (In {micChan + 1})</span>
                    <strong style={{ color: barColor(levelMeter.micPeakDbfs) }}>
                      {levelMeter.micPeakDbfs !== null ? `${levelMeter.micPeakDbfs.toFixed(1)}dB` : '— dBFS'}
                    </strong>
                  </div>
                  <div style={{ width: '100%', height: '4px', backgroundColor: '#1e293b', borderRadius: '2px', overflow: 'hidden', marginTop: '2px' }}>
                    <div style={{ width: `${toPct(levelMeter.micPeakDbfs)}%`, height: '100%', backgroundColor: barColor(levelMeter.micPeakDbfs), transition: 'width 0.2s' }} />
                  </div>
                </div>

                {/* Loopback Meter */}
                <div style={{ width: '116px', fontFamily: 'monospace', fontSize: '9.5px' }}>
                  <div style={{ display: 'flex', justifyContent: 'space-between', color: '#94a3b8' }}>
                    <span>Loop ({loopChan >= 0 ? `In ${loopChan + 1}` : 'Off'})</span>
                    <strong style={{ color: barColor(levelMeter.loopbackPeakDbfs) }}>
                      {levelMeter.loopbackPeakDbfs !== null ? `${levelMeter.loopbackPeakDbfs.toFixed(1)}dB` : '— dBFS'}
                    </strong>
                  </div>
                  <div style={{ width: '100%', height: '4px', backgroundColor: '#1e293b', borderRadius: '2px', overflow: 'hidden', marginTop: '2px' }}>
                    <div style={{ width: `${toPct(levelMeter.loopbackPeakDbfs)}%`, height: '100%', backgroundColor: barColor(levelMeter.loopbackPeakDbfs), transition: 'width 0.2s' }} />
                  </div>
                </div>

                <select
                  className="dark-select"
                  style={{ width: '96px', fontSize: '10.5px', padding: '3px 5px', fontWeight: 'bold', color: '#38bdf8' }}
                  value={sweepLevelDbfs}
                  onChange={(e) => setSweepLevelDbfs(Number(e.target.value))}
                  disabled={isMeasuring || levelMeter.isChecking}
                  title="Nível digital (dBFS) do Sweep e do Teste de Nível. 0 dBFS = volume máximo da placa (100% Full Scale)."
                >
                  <option value={0}>0 dBFS (Máx)</option>
                  <option value={-3}>-3 dBFS</option>
                  <option value={-6}>-6 dBFS</option>
                  <option value={-12}>-12 dBFS</option>
                  <option value={-18}>-18 dBFS</option>
                  <option value={-24}>-24 dBFS</option>
                </select>

                <button
                  onClick={checkAudioLevel}
                  disabled={isMeasuring || levelMeter.isChecking}
                  style={{
                    backgroundColor: '#0f172a',
                    color: '#38bdf8',
                    border: '1px solid #0284c7',
                    borderRadius: '4px',
                    padding: '4px 8px',
                    fontSize: '10.5px',
                    fontWeight: 'bold',
                    cursor: 'pointer',
                    whiteSpace: 'nowrap'
                  }}
                  title={`Toca um pulso curto (${sweepLevelDbfs} dBFS, mesmo volume do Sweep) para validar o ganho sem clipar.\nStatus: ${levelMeter.message}`}
                >
                  {levelMeter.isChecking ? '⏳ Lendo...' : 'Testar Nível'}
                </button>
              </div>
            );
          })()}

          {/* Audio Device & Sweep Settings Dropdown Trigger Button */}
          <button
            onClick={() => setShowAudioPopover((prev) => !prev)}
            style={{
              display: 'flex',
              alignItems: 'center',
              gap: '6px',
              backgroundColor: showAudioPopover ? '#0284c7' : '#1e293b',
              color: '#f8fafc',
              border: loopChan === -1 ? '1px solid #f59e0b' : '1px solid #38bdf8',
              borderRadius: '5px',
              padding: '6px 10px',
              fontSize: '11px',
              fontWeight: 'bold',
              cursor: 'pointer',
              whiteSpace: 'nowrap'
            }}
            title="Abrir configurações da placa de som CoreAudio (Playback, Recording, Mic, Loopback) e opções do Log Sine Sweep."
          >
            <span>🎛️ Áudio I/O: {audioSummary.inName}</span>
            <span
              style={{
                fontSize: '10px',
                padding: '1px 5px',
                borderRadius: '3px',
                backgroundColor: loopChan >= 0 ? 'rgba(74, 222, 128, 0.2)' : 'rgba(245, 158, 11, 0.25)',
                color: loopChan >= 0 ? '#4ade80' : '#fbbf24'
              }}
            >
              {loopChan >= 0 ? `In ${micChan + 1} + Loop In ${loopChan + 1}` : `In ${micChan + 1} (Sem Loopback)`}
            </span>
            <span>{showAudioPopover ? '▴' : '▾'}</span>
          </button>
        </div>

        {/* Floating Dropdown / Popover for Audio Device Settings & Sweep Options */}
        <div
          style={{
            display: showAudioPopover ? 'block' : 'none',
            position: 'absolute',
            top: 'calc(100% + 4px)',
            right: '12px',
            width: '560px',
            maxWidth: '94vw',
            backgroundColor: '#161b22',
            border: '1px solid #38bdf8',
            borderRadius: '8px',
            boxShadow: '0 16px 42px rgba(0, 0, 0, 0.78)',
            padding: '12px 14px',
            zIndex: 2000
          }}
        >
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px' }}>
            <strong style={{ fontSize: '13px', color: '#f8fafc' }}>
              ⚙️ Configuração da Interface de Áudio & Parâmetros do Sweep
            </strong>
            <button
              onClick={() => setShowAudioPopover(false)}
              style={{
                backgroundColor: '#334155',
                color: '#fff',
                border: 'none',
                borderRadius: '4px',
                padding: '3px 8px',
                fontSize: '11px',
                fontWeight: 'bold',
                cursor: 'pointer'
              }}
            >
              Fechar ✕
            </button>
          </div>

          <AudioSettings
            inDevice={inDevice}
            setInDevice={setInDevice}
            outDevice={outDevice}
            setOutDevice={setOutDevice}
            micChan={micChan}
            setMicChan={setMicChan}
            loopChan={loopChan}
            setLoopChan={setLoopChan}
            outChan={outChan}
            setOutChan={setOutChan}
            onSummaryChange={setAudioSummary}
          />

          <div style={{ marginTop: '10px', paddingTop: '10px', borderTop: '1px solid #2d3748' }}>
            <div style={{ fontSize: '12px', fontWeight: 'bold', color: '#38bdf8', marginBottom: '8px' }}>
              📡 Parâmetros da Varredura (Log Sine Sweep & HPF Protetor)
            </div>
            <MeasurementOptions
              sweepLength={sweepLength}
              setSweepLength={setSweepLength}
              sweepCount={sweepCount}
              setSweepCount={setSweepCount}
              sweepLevelDbfs={sweepLevelDbfs}
              setSweepLevelDbfs={setSweepLevelDbfs}
              lowFreq={lowFreq}
              setLowFreq={setLowFreq}
              highFreq={highFreq}
              setHighFreq={setHighFreq}
              hpfType={hpfType}
              setHpfType={setHpfType}
              hpfFreq={hpfFreq}
              setHpfFreq={setHpfFreq}
              hpfSlope={hpfSlope}
              setHpfSlope={setHpfSlope}
            />
          </div>
        </div>
      </div>

      {/* Top Mode Tabs */}
      <div className="mode-tabs" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap' }}>
        <div style={{ display: 'flex' }}>
          {WORKSPACE_MODES.map((mode) => (
            <button
              key={mode}
              className={`tab ${currentMode === mode ? 'active' : ''}`}
              onClick={() => setCurrentMode(mode)}
            >
              {mode}
            </button>
          ))}
        </div>
        <div style={{ fontSize: '10.5px', color: '#999', padding: '0 12px', display: 'flex', gap: '8px', alignItems: 'center' }}>
          <strong style={{ color: '#00bcd4' }}>Fluxo Guiado:</strong>
          <span>① Placa + Cabo Loopback</span>
          <span>→</span>
          <span>② Medir Vias (1 por vez)</span>
          <span>→</span>
          <span>③ Auditar Coerência γ² & Chegada</span>
          <span>→</span>
          <span>④ Auto-Crossovers & Auto-Alinhar</span>
          <span>→</span>
          <span>⑤ Exportar Folha p/ DSP</span>
        </div>
      </div>

      <div className="main-content">
        {/* Left Sidebar: Measurement List & Audio I/O */}
        <div className="panel-left" style={{ width: '295px', minWidth: '295px', display: 'flex', flexDirection: 'column' }}>
          {/* Assistente de Sequência Automática de Medição & Anti-Clipping Meter */}
          <div className="panel-section" style={{ paddingBottom: '8px', borderBottom: '1px solid #262626' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '6px' }}>
              <h3 style={{ margin: 0, fontSize: '12.5px', color: '#00e676' }}>🎯 Sequência Guiada de Medição</h3>
              <label style={{ fontSize: '10px', color: '#aaa', display: 'flex', alignItems: 'center', gap: '3px', cursor: 'pointer' }} title="Avança automaticamente para o próximo alto-falante da lista após cada medição concluída.">
                <input type="checkbox" checked={autoAdvanceSequence} onChange={(e) => setAutoAdvanceSequence(e.target.checked)} />
                Auto-avançar
              </label>
            </div>

            <div style={{ display: 'flex', flexDirection: 'column', gap: '5px', fontSize: '11px' }}>
              <select
                className="dark-select"
                style={{ width: '100%', fontSize: '11.5px', fontWeight: 'bold', color: '#fff', borderColor: '#00838f' }}
                value={sequenceStepIdx}
                onChange={(e) => selectSequenceStep(Number(e.target.value))}
              >
                {CAR_SPEAKER_SEQUENCE.map((step, idx) => (
                  <option key={step.id} value={idx}>
                    {step.label}
                  </option>
                ))}
              </select>

              <div style={{ display: 'flex', gap: '4px', alignItems: 'center' }}>
                <span style={{ fontSize: '10px', color: '#999', whiteSpace: 'nowrap' }}>Nome:</span>
                <input
                  type="text"
                  className="dark-input"
                  style={{ flex: 1, fontSize: '11px', padding: '3px 6px' }}
                  value={customChannelName}
                  placeholder="Nome do canal a medir..."
                  onChange={(e) => setCustomChannelName(e.target.value)}
                />
              </div>

              <div style={{ fontSize: '10px', color: hpfType !== 'Off' ? '#ffd54f' : '#94a3b8', backgroundColor: '#141920', padding: '5px 6px', borderRadius: '4px', border: hpfType !== 'Off' ? '1px solid rgba(255, 213, 79, 0.35)' : '1px solid #222', lineHeight: 1.35 }}>
                <div>{CAR_SPEAKER_SEQUENCE[sequenceStepIdx]?.tip}</div>

                {/* Controle Direto Liga/Desliga da Proteção HPF do Tweeter */}
                <div
                  style={{
                    marginTop: '5px',
                    paddingTop: '5px',
                    borderTop: '1px solid #263238',
                    display: 'flex',
                    flexDirection: 'column',
                    gap: '4px'
                  }}
                >
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '4px' }}>
                    <span style={{ fontWeight: 'bold', color: hpfType !== 'Off' ? '#00e676' : '#94a3b8' }}>
                      🛡️ Proteção Tweeter (HPF): {hpfType !== 'Off' ? 'LIGADA' : 'DESLIGADA'}
                    </span>
                    <button
                      type="button"
                      onClick={() => {
                        if (hpfType === 'Off') {
                          setHpfType('Butterworth');
                          if (hpfFreq < 500) setHpfFreq(1200);
                        } else {
                          setHpfType('Off');
                        }
                      }}
                      style={{
                        backgroundColor: hpfType !== 'Off' ? 'rgba(244, 67, 54, 0.2)' : 'rgba(0, 230, 118, 0.2)',
                        color: hpfType !== 'Off' ? '#ff8a80' : '#69f0ae',
                        border: hpfType !== 'Off' ? '1px solid #f44336' : '1px solid #00e676',
                        borderRadius: '3px',
                        padding: '2px 7px',
                        fontSize: '9.5px',
                        fontWeight: 'bold',
                        cursor: 'pointer',
                        whiteSpace: 'nowrap'
                      }}
                      title={
                        hpfType !== 'Off'
                          ? 'Clique para desligar a proteção HPF no Sweep'
                          : 'Clique para ligar a proteção HPF (1200 Hz) para não queimar o Tweeter durante o Sweep'
                      }
                    >
                      {hpfType !== 'Off' ? 'Desligar HPF' : '🛡️ Ligar HPF'}
                    </button>
                  </div>

                  {hpfType !== 'Off' && (
                    <div style={{ display: 'grid', gridTemplateColumns: '1.15fr 0.9fr 0.95fr', gap: '4px', alignItems: 'center' }}>
                      <select
                        className="dark-select"
                        style={{ fontSize: '9.5px', padding: '2px 3px', width: '100%' }}
                        value={hpfType}
                        onChange={(e) => setHpfType(e.target.value)}
                        title="Topologia do filtro protetor HPF"
                      >
                        <option value="Butterworth">Butterworth</option>
                        <option value="LinkwitzRiley">Linkwitz-Riley</option>
                      </select>
                      <div style={{ display: 'flex', alignItems: 'center', gap: '2px' }}>
                        <input
                          type="number"
                          className="dark-input"
                          style={{ width: '100%', fontSize: '9.5px', padding: '2px 3px', textAlign: 'center' }}
                          value={hpfFreq}
                          onChange={(e) => setHpfFreq(Number(e.target.value))}
                          title="Frequência de corte (Hz) do HPF protetor"
                        />
                        <span style={{ fontSize: '9px', color: '#888' }}>Hz</span>
                      </div>
                      <select
                        className="dark-select"
                        style={{ fontSize: '9.5px', padding: '2px 3px', width: '100%' }}
                        value={hpfSlope}
                        onChange={(e) => setHpfSlope(e.target.value)}
                        title="Inclinação (Slope) do HPF protetor"
                      >
                        <option value="12">12 dB/oct</option>
                        <option value="24">24 dB/oct</option>
                        <option value="48">48 dB/oct</option>
                      </select>
                    </div>
                  )}
                </div>
              </div>
            </div>
          </div>

          <div className="panel-section history-panel" style={{ flex: 1, overflowY: 'auto' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px' }}>
              <h3 style={{ margin: 0, fontSize: '13px', color: '#00bcd4' }}>Canais Medidos ({history.length})</h3>
              {history.length > 0 && (
                <button
                  onClick={() => {
                    const allVisible = history.every((h) => h.visible);
                    setHistory(history.map((h) => ({ ...h, visible: !allVisible })));
                  }}
                  style={{ background: 'none', border: '1px solid #444', color: '#aaa', fontSize: '10px', padding: '2px 6px', borderRadius: 3, cursor: 'pointer' }}
                >
                  Mostrar/Ocultar Todos
                </button>
              )}
            </div>

            {history.length === 0 ? (
              <div style={{ color: '#777', fontSize: '11.5px', lineHeight: 1.5, padding: '8px 0' }}>
                Nenhuma medição carregada.<br />
                Conecte a interface com Loopback e clique em <strong>"▶ MEDIR CANAL"</strong> ou clique em <strong>"🧪 Abrir Demonstração — Carro Virtual de 10 Canais"</strong> para testar com dados sintéticos.
              </div>
            ) : (
              history.map((h) => {
                const simDelay = simulations[h.id] || 0;
                const distCm = ((h.acousticDistanceMeters || (h.peakMs * 0.3432)) * 100).toFixed(0);
                return (
                  <div
                    key={h.id}
                    style={{
                      display: 'flex',
                      flexDirection: 'column',
                      marginBottom: '6px',
                      padding: '5px 6px',
                      backgroundColor: '#161616',
                      border: h.clippingDetected ? '1px solid #f44336' : '1px solid #2a2a2a',
                      borderRadius: '4px'
                    }}
                  >
                    <div style={{ display: 'flex', alignItems: 'center' }}>
                      <input type="checkbox" checked={h.visible} onChange={() => toggleVisibility(h.id)} />
                      <div style={{ width: '10px', height: '10px', backgroundColor: h.color, margin: '0 6px', borderRadius: '50%', flexShrink: 0 }} />
                      <input
                        type="text"
                        className="dark-input"
                        style={{ flex: 1, backgroundColor: 'transparent', border: 'none', color: '#fff', fontSize: '12px', fontWeight: 'bold', padding: 0 }}
                        value={h.name}
                        onChange={(e) => setHistory(history.map((item) => (item.id === h.id ? { ...item, name: e.target.value } : item)))}
                      />
                      {h.isSyntheticDemo && (
                        <span
                          style={{
                            fontSize: '9px',
                            backgroundColor: 'rgba(179, 136, 255, 0.2)',
                            color: '#d1c4e9',
                            padding: '1px 4px',
                            borderRadius: '3px',
                            marginRight: '4px'
                          }}
                          title="Canal de demonstração sintética"
                        >
                          DEMO
                        </span>
                      )}
                      <button
                        onClick={() => setHistory(history.filter((item) => item.id !== h.id))}
                        style={{ backgroundColor: 'transparent', border: 'none', color: '#f44336', cursor: 'pointer', padding: '0 4px', fontSize: '12px' }}
                        title="Remover canal"
                      >
                        ✕
                      </button>
                    </div>
                    <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '10px', color: '#999', marginTop: '3px', paddingLeft: '20px', fontFamily: 'monospace' }}>
                      <span>
                        Voo: <strong style={{ color: '#ddd' }}>{h.peakMs?.toFixed(2)}ms</strong> ({distCm}cm)
                      </span>
                      {h.dominantBandLowHz && h.dominantBandHighHz && (
                        <span>
                          {Math.round(h.dominantBandLowHz)}–{Math.round(h.dominantBandHighHz)}Hz
                        </span>
                      )}
                      {simDelay !== 0 && (
                        <span style={{ color: '#00e676', fontWeight: 'bold' }}>
                          DSP: {simDelay > 0 ? '+' : ''}{simDelay.toFixed(2)}ms
                        </span>
                      )}
                    </div>
                    {h.qualityWarnings && h.qualityWarnings.length > 0 && (
                      <div style={{ fontSize: '9.5px', color: '#f59e0b', marginTop: '3px', paddingLeft: '20px', lineHeight: 1.3 }}>
                        {h.qualityWarnings.map((w, wi) => (
                          <div key={wi}>⚠️ {w}</div>
                        ))}
                      </div>
                    )}
                  </div>
                );
              })
            )}
          </div>
        </div>

        {/* Center Panel: Primary Acoustic Chart with View Switcher */}
        <div className="panel-center" style={{ display: 'flex', flexDirection: 'column', flex: 1, minWidth: '340px' }}>
          {/* Chart View Sub-Toolbar */}
          <div
            style={{
              display: 'flex',
              justifyContent: 'space-between',
              alignItems: 'center',
              backgroundColor: '#181818',
              borderBottom: '1px solid #2e2e2e',
              padding: '6px 10px',
              gap: '8px',
              flexWrap: 'wrap'
            }}
          >
            <div style={{ display: 'flex', gap: '4px' }}>
              {CHART_VIEWS.map((v) => (
                <button
                  key={v.id}
                  onClick={() => setChartView(v.id)}
                  style={{
                    padding: '5px 10px',
                    fontSize: '11px',
                    fontWeight: 'bold',
                    cursor: 'pointer',
                    borderRadius: '4px',
                    border: chartView === v.id ? '1px solid #00bcd4' : '1px solid #333',
                    backgroundColor: chartView === v.id ? '#006064' : '#222',
                    color: '#fff'
                  }}
                >
                  {v.label}
                </button>
              ))}
            </div>

            {/* Contextual Chart Controls */}
            <div style={{ display: 'flex', alignItems: 'center', gap: '10px', fontSize: '11px', color: '#ccc' }}>
              {chartView === 'spl' && (
                <label style={{ display: 'flex', alignItems: 'center', gap: '4px', cursor: 'pointer' }}>
                  <input type="checkbox" checked={showCoherence} onChange={(e) => setShowCoherence(e.target.checked)} />
                  Exibir Coerência γ²(f)
                </label>
              )}

              {chartView === 'phase' && (
                <>
                  <label style={{ display: 'flex', alignItems: 'center', gap: '4px', cursor: 'pointer' }}>
                    <input type="checkbox" checked={wrapPhase} onChange={(e) => setWrapPhase(e.target.checked)} />
                    Wrapped (-180°..+180°)
                  </label>
                  <label style={{ display: 'flex', alignItems: 'center', gap: '4px', cursor: 'pointer' }}>
                    <input type="checkbox" checked={showMinPhase} onChange={(e) => setShowMinPhase(e.target.checked)} />
                    Fase Mínima (Hilbert)
                  </label>
                  <label style={{ display: 'flex', alignItems: 'center', gap: '4px', cursor: 'pointer' }}>
                    <input type="checkbox" checked={showExcessPhase} onChange={(e) => setShowExcessPhase(e.target.checked)} />
                    Excesso de Fase
                  </label>
                </>
              )}

              {chartView === 'gd' && (
                <>
                  <label style={{ display: 'flex', alignItems: 'center', gap: '4px', cursor: 'pointer' }}>
                    <input type="checkbox" checked={showMinPhase} onChange={(e) => setShowMinPhase(e.target.checked)} />
                    Minimum GD
                  </label>
                  <label style={{ display: 'flex', alignItems: 'center', gap: '4px', cursor: 'pointer' }}>
                    <input type="checkbox" checked={showExcessPhase} onChange={(e) => setShowExcessPhase(e.target.checked)} />
                    Excess GD
                  </label>
                </>
              )}

              {chartView === 'ir' && (
                <div style={{ display: 'flex', gap: '4px' }}>
                  {[
                    { id: 'impulse', label: 'Impulso (%)' },
                    { id: 'etc', label: 'Envelope ETC (dB)' },
                    { id: 'step', label: 'Step Response' }
                  ].map((s) => (
                    <button
                      key={s.id}
                      onClick={() => setIrSubView(s.id as any)}
                      style={{
                        padding: '3px 8px',
                        fontSize: '10px',
                        borderRadius: 3,
                        border: irSubView === s.id ? '1px solid #ff9800' : '1px solid #333',
                        backgroundColor: irSubView === s.id ? '#e65100' : '#222',
                        color: '#fff',
                        cursor: 'pointer'
                      }}
                    >
                      {s.label}
                    </button>
                  ))}
                </div>
              )}
            </div>
          </div>

          <div style={{ flex: 1, position: 'relative' }}>
            {history.length > 0 ? (
              <ReactECharts
                option={getChartOptions()}
                style={{ height: '100%', width: '100%' }}
                opts={{ renderer: 'canvas' }}
                notMerge={true}
              />
            ) : (
              <div
                style={{
                  color: '#888',
                  display: 'flex',
                  height: '100%',
                  flexDirection: 'column',
                  justifyContent: 'center',
                  alignItems: 'center',
                  gap: '12px',
                  padding: '20px',
                  textAlign: 'center'
                }}
              >
                <div style={{ fontSize: '42px', color: '#00bcd4' }}>🚗 ∿</div>
                <div style={{ fontSize: '15px', color: '#eee', fontWeight: 'bold' }}>
                  Estúdio de Alinhamento de Tempo e Fase Automotivo (Resonalyze v0.8.8)
                </div>
                <div style={{ fontSize: '12px', maxWidth: '500px', lineHeight: 1.5 }}>
                  Conecte seu microfone e cabo Loopback para <strong>medir cada via do seu carro</strong>, ou clique abaixo para explorar o estúdio com uma <strong>demonstração sintética de 10 canais</strong> (Subwoofer + Kit 3 Vias Frontal L/R + Central + Rear Fill L/R).
                </div>
                <button
                  onClick={simulateCarCabin}
                  style={{
                    backgroundColor: '#00838f',
                    color: '#fff',
                    border: '1px solid #00bcd4',
                    borderRadius: 6,
                    padding: '10px 18px',
                    fontSize: '13px',
                    fontWeight: 'bold',
                    cursor: 'pointer'
                  }}
                >
                  🧪 Abrir Demonstração — Carro Virtual de 10 Canais (Dados Sintéticos)
                </button>
              </div>
            )}
          </div>
        </div>

        {/* Right Panel: Multi-Way Automotive Studio or Pair TimeAlignment */}
        {currentMode === WORKSPACE_MODES[0] && (
          <div
            className="panel-right"
            style={{
              width: isStudioWide ? '890px' : '730px',
              minWidth: isStudioWide ? '890px' : '730px',
              flexShrink: 0,
              backgroundColor: '#1a1a1a',
              overflowY: 'auto',
              borderLeft: '1px solid #333',
              transition: 'width 0.18s ease, min-width 0.18s ease'
            }}
          >
            <AutomatedAlignmentStudio
              history={history}
              onApplyDelay={handleSimulateDelay}
              simulations={simulations}
              isWideMode={isStudioWide}
              onToggleWideMode={() => setIsStudioWide((v) => !v)}
            />
          </div>
        )}

        {currentMode === WORKSPACE_MODES[1] && (
          <div
            className="panel-right"
            style={{
              width: '560px',
              minWidth: '560px',
              flexShrink: 0,
              backgroundColor: '#1a1a1a',
              overflowY: 'auto',
              borderLeft: '1px solid #333'
            }}
          >
            <TimeAlignmentPanel history={history} onApplyDelay={handleSimulateDelay} simulations={simulations} />
          </div>
        )}
      </div>

      <div className="status-bar">
        <span>Resonalyze Car Audio Edition (100% Core DSP v0.8.8)</span>
        <span>{measureStatus}</span>
        <span>48000 / 96000 Hz • 64-bit Double Complex FFT</span>
      </div>
    </div>
  );
}

export default App;
