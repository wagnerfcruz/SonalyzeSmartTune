import React, { useState, useEffect } from 'react';
import ReactECharts from 'echarts-for-react';
import type { MeasurementRecord } from '../App';

export interface VirtualChannelConfig {
  id: string;
  measurementId?: string;
  traceId: number;
  name: string;
  side: 'Left' | 'Right' | 'Mono';
  zone: 'Front' | 'Sub' | 'Center' | 'Rear';
  role: 'Subwoofer' | 'Midbass' | 'Midrange' | 'Tweeter' | 'Fullrange';
  pairKey: string;
  gainDb: number;
  delayMs: number;
  invertPolarity: boolean;
  highPassHz: number | null;
  highPassFamily: string;
  highPassSlopeDbOct: number;
  lowPassHz: number | null;
  lowPassFamily: string;
  lowPassSlopeDbOct: number;
  allPassEnabled: boolean;
  allPassOrder: number;
  allPassFrequencyHz: number;
  allPassQ: number;
  phaseRotationDegrees: number;
}

export function AutomatedAlignmentStudio({
  history,
  onApplyDelay,
  isWideMode = false,
  onToggleWideMode
}: {
  history: MeasurementRecord[];
  onApplyDelay: (traceId: number, delayMs: number) => void;
  simulations: Record<number, number>;
  isWideMode?: boolean;
  onToggleWideMode?: () => void;
}) {
  const [channels, setChannels] = useState<VirtualChannelConfig[]>([]);
  const [driverSide, setDriverSide] = useState<'LHD' | 'RHD'>('LHD');
  const [stereoSceneOffsetMs, setStereoSceneOffsetMs] = useState<number>(0.0);
  const [nearSideLevelCutDb, setNearSideLevelCutDb] = useState<number>(0.0);
  const [rearFillHaasDelayMs, setRearFillHaasDelayMs] = useState<number>(9.0);
  const [defaultFamily, setDefaultFamily] = useState<string>('LinkwitzRiley');
  const [defaultSlope, setDefaultSlope] = useState<number>(24);
  const [levelMatch, setLevelMatch] = useState<boolean>(false);
  const [processorSampleRate, setProcessorSampleRate] = useState<number>(96000);
  const [quantizeToDspClock, setQuantizeToDspClock] = useState<boolean>(false);
  const [phaseStepDegrees, setPhaseStepDegrees] = useState<number>(0);
  const [undoStack, setUndoStack] = useState<VirtualChannelConfig[][]>([]);
  const [showExportSheet, setShowExportSheet] = useState<boolean>(false);
  const [exportFormat, setExportFormat] = useState<'markdown' | 'csv' | 'json'>('markdown');
  const [copiedFeedback, setCopiedFeedback] = useState<boolean>(false);
  const [showCabinConfig, setShowCabinConfig] = useState<boolean>(true);
  const [studioLayoutMode, setStudioLayoutMode] = useState<'split' | 'rack' | 'diagnostics'>('split');

  const [isProcessing, setIsProcessing] = useState<boolean>(false);
  const [studioResult, setStudioResult] = useState<any>(null);
  const [activeChartTab, setActiveChartTab] = useState<'spl' | 'loss' | 'phase' | 'junctions' | 'log'>('spl');

  // Auto-populate Virtual DSP channels whenever history changes
  useEffect(() => {
    if (history.length === 0) {
      setChannels([]);
      return;
    }

    setChannels((prev) => {
      const existingByTrace = new Map(prev.map((c) => [c.traceId, c]));
      return history.map((h) => {
        const existing = existingByTrace.get(h.id);
        if (existing) {
          return { ...existing, name: h.name, measurementId: h.measurementId };
        }

        const role = inferRole(h.name, h.suggestedRole);
        const zone = inferZone(h.name, role, h.suggestedZone);
        const side = inferSide(h.name, zone, h.suggestedSide);
        const defaults = getDefaultCrossovers(role, zone);

        return {
          id: h.measurementId || String(h.id),
          measurementId: h.measurementId,
          traceId: h.id,
          name: h.name,
          side,
          zone,
          role,
          pairKey: `${zone}:${role.toLowerCase()}`,
          gainDb: 0,
          delayMs: 0,
          invertPolarity: false,
          highPassHz: defaults.hpf,
          highPassFamily: 'LinkwitzRiley',
          highPassSlopeDbOct: 24,
          lowPassHz: defaults.lpf,
          lowPassFamily: 'LinkwitzRiley',
          lowPassSlopeDbOct: 24,
          allPassEnabled: false,
          allPassOrder: 2,
          allPassFrequencyHz: defaults.hpf || defaults.lpf || 80,
          allPassQ: 0.707,
          phaseRotationDegrees: 0
        };
      });
    });
  }, [history]);

  const inferRole = (name: string, suggested?: string): VirtualChannelConfig['role'] => {
    if (suggested === 'Woofer') return 'Midbass';
    if (suggested === 'Subwoofer' || suggested === 'Midbass' || suggested === 'Midrange' || suggested === 'Tweeter' || suggested === 'Fullrange') {
      return suggested;
    }
    const lower = name.toLowerCase();
    if (lower.includes('sub')) return 'Subwoofer';
    if (lower.includes('tw')) return 'Tweeter';
    if (lower.includes('midrange') || lower.includes('médio') || lower.includes('medio')) return 'Midrange';
    if (lower.includes('midbass') || lower.includes('woofer') || lower.includes('porta')) return 'Midbass';
    return 'Fullrange';
  };

  const inferZone = (name: string, role: string, suggested?: string): VirtualChannelConfig['zone'] => {
    if (suggested === 'Front' || suggested === 'Sub' || suggested === 'Center' || suggested === 'Rear') {
      return suggested;
    }
    const lower = name.toLowerCase();
    if (role === 'Subwoofer' || lower.includes('sub')) return 'Sub';
    if (lower.includes('rear') || lower.includes('tras')) return 'Rear';
    if (lower.includes('center') || lower.includes('central')) return 'Center';
    return 'Front';
  };

  const inferSide = (name: string, zone: string, suggested?: string): VirtualChannelConfig['side'] => {
    if (suggested === 'L' || suggested === 'Left') return 'Left';
    if (suggested === 'R' || suggested === 'Right') return 'Right';
    if (suggested === 'Sub' || suggested === 'Center' || suggested === 'Mono') return 'Mono';
    if (zone === 'Sub' || zone === 'Center') return 'Mono';
    const lower = name.toLowerCase();
    if (lower.includes('right') || lower.includes('dir') || lower.endsWith(' r') || lower.includes('(r)') || lower.includes(' fr')) return 'Right';
    return 'Left';
  };

  const getDefaultCrossovers = (role: string, zone: string): { hpf: number | null; lpf: number | null } => {
    if (zone === 'Sub' || role === 'Subwoofer') return { hpf: 25, lpf: 80 };
    if (zone === 'Rear') return { hpf: 120, lpf: 4000 };
    if (zone === 'Center') return { hpf: 250, lpf: 12000 };
    if (role === 'Midbass') return { hpf: 80, lpf: 450 };
    if (role === 'Midrange') return { hpf: 450, lpf: 3800 };
    if (role === 'Tweeter') return { hpf: 3800, lpf: null };
    return { hpf: 80, lpf: null };
  };

  const buildPayload = (channelList = channels) => {
    return {
      channels: channelList.map((c) => {
        const trace = history.find((h) => h.id === c.traceId);
        return {
          id: c.id,
          measurementId: c.measurementId,
          name: c.name,
          side: c.side,
          zone: c.zone,
          role: c.role,
          pairKey: `${c.zone}:${c.role.toLowerCase()}`,
          gainDb: c.gainDb,
          delayMs: c.delayMs,
          invertPolarity: c.invertPolarity,
          highPassHz: c.highPassHz,
          highPassFamily: c.highPassFamily,
          highPassSlopeDbOct: c.highPassSlopeDbOct,
          lowPassHz: c.lowPassHz,
          lowPassFamily: c.lowPassFamily,
          lowPassSlopeDbOct: c.lowPassSlopeDbOct,
          allPassEnabled: c.allPassEnabled,
          allPassOrder: c.allPassOrder,
          allPassFrequencyHz: c.allPassFrequencyHz,
          allPassQ: c.allPassQ,
          phaseRotationDegrees: c.phaseRotationDegrees,
          sampleRate: trace?.sampleRate || 48000,
          processorSampleRate: processorSampleRate,
          impulse: c.measurementId ? [] : trace?.impulse || []
        };
      }),
      tuneBothSides: true,
      rightHandDrive: driverSide === 'RHD',
      sceneOffsetMs: stereoSceneOffsetMs,
      balanceGains: levelMatch,
      nearSideCutDb: nearSideLevelCutDb,
      rearFillOffsetMs: rearFillHaasDelayMs,
      maxDelayMs: 30,
      smoothingInverseOctaves: 6,
      processorSampleRate: processorSampleRate,
      quantizeToDspClock: quantizeToDspClock,
      phaseStepDegrees: phaseStepDegrees
    };
  };

  const pushUndoSnapshot = () => {
    setUndoStack((prev) => [...prev.slice(-9), channels.map((c) => ({ ...c }))]);
  };

  const handleUndo = async () => {
    if (undoStack.length === 0) return;
    const previous = undoStack[undoStack.length - 1];
    setUndoStack((prev) => prev.slice(0, -1));
    setChannels(previous);
    previous.forEach((ch) => onApplyDelay(ch.traceId, ch.delayMs || 0));
    await handleSimulateRack(previous);
  };

  const generateExportSheet = (format: 'markdown' | 'csv' | 'json'): string => {
    const isDemo = history.some((h) => h.isSyntheticDemo);
    const modeLabel = isDemo ? 'DEMONSTRAÇÃO SINTÉTICA (NÃO USAR EM CARRO REAL)' : 'MEDIÇÃO ACÚSTICA REAL';
    const rows = channels.map((ch, idx) => {
      const distCm = Number(((ch.delayMs / 1000.0) * 343.2 * 100.0).toFixed(2));
      const samples = Number(((ch.delayMs / 1000.0) * processorSampleRate).toFixed(1));
      const hpf = ch.highPassHz ? `${ch.highPassFamily} ${ch.highPassHz}Hz ${ch.highPassSlopeDbOct}dB/oct` : 'Off';
      const lpf = ch.lowPassHz ? `${ch.lowPassFamily} ${ch.lowPassHz}Hz ${ch.lowPassSlopeDbOct}dB/oct` : 'Off';
      const ap = ch.allPassEnabled ? `AP${ch.allPassOrder} @ ${ch.allPassFrequencyHz}Hz (Q=${ch.allPassQ})` : 'Off';
      return {
        channelIndex: idx + 1,
        name: ch.name,
        zone: ch.zone,
        side: ch.side,
        role: ch.role,
        delayMs: Number(ch.delayMs.toFixed(3)),
        distanceCm: distCm,
        samplesAtDspClock: samples,
        dspClockHz: processorSampleRate,
        polarity: ch.invertPolarity ? 'INVERTED (180°)' : 'NORMAL (0°)',
        gainDb: Number(ch.gainDb.toFixed(2)),
        highPass: hpf,
        lowPass: lpf,
        allPass: ap,
        phaseRotationDeg: ch.phaseRotationDegrees
      };
    });

    if (format === 'json') {
      return JSON.stringify(
        {
          exportedAt: new Date().toISOString(),
          sessionMode: modeLabel,
          driverSide,
          processorSampleRateHz: processorSampleRate,
          quantizedToSampleClock: quantizeToDspClock,
          phaseStepDegrees,
          averageSumLossAfterDb: studioResult?.averageSumLossAfterDb ?? null,
          channels: rows
        },
        null,
        2
      );
    }

    if (format === 'csv') {
      const header = 'Ch,Canal,Zona,Lado,Papel,Delay_ms,Distancia_cm,Samples_DSP,Clock_Hz,Polaridade,Ganho_dB,HPF,LPF,AllPass,PhaseRot_deg';
      const lines = rows.map(
        (r) =>
          `${r.channelIndex},"${r.name}",${r.zone},${r.side},${r.role},${r.delayMs},${r.distanceCm},${r.samplesAtDspClock},${r.dspClockHz},"${r.polarity}",${r.gainDb},"${r.highPass}","${r.lowPass}","${r.allPass}",${r.phaseRotationDeg}`
      );
      return [header, ...lines].join('\n');
    }

    const mdLines = [
      `# Folha de Ajuste para o DSP Físico — Resonalyze Car Audio Edition`,
      `- **Origem dos Dados:** ${modeLabel}`,
      `- **Clock do Processador DSP:** ${processorSampleRate / 1000} kHz (${quantizeToDspClock ? 'Quantizado por Sample' : 'Contínuo'})`,
      `- **Posição do Motorista:** ${driverSide} | **Offset de Palco:** ${stereoSceneOffsetMs} ms | **Haas Rear Fill:** ${rearFillHaasDelayMs} ms`,
      studioResult?.averageSumLossAfterDb !== undefined
        ? `- **Perda Média de Soma nas Junções:** ${studioResult.averageSumLossBeforeDb ?? 0} dB → **${studioResult.averageSumLossAfterDb ?? 0} dB**`
        : '',
      ``,
      `| # | Canal | Zona/Lado | HPF | LPF | Delay (ms) | Distância (cm) | Samples (@${processorSampleRate / 1000}k) | Polaridade | Ganho (dB) | All-Pass / Rot° |`,
      `|---|---|---|---|---|---:|---:|---:|---|---:|---|`,
      ...rows.map(
        (r) =>
          `| ${r.channelIndex} | **${r.name}** | ${r.zone}/${r.side} (${r.role}) | ${r.highPass} | ${r.lowPass} | **${r.delayMs.toFixed(2)} ms** | ${r.distanceCm.toFixed(1)} cm | ${r.samplesAtDspClock} smp | ${r.polarity} | ${r.gainDb.toFixed(1)} dB | ${r.allPass}${r.phaseRotationDeg > 0 ? ` / Rot ${r.phaseRotationDeg}°` : ''} |`
      )
    ];
    return mdLines.filter(Boolean).join('\n');
  };

  const applyBackendChannels = (data: any) => {
    setStudioResult(data);
    if (data?.channels && Array.isArray(data.channels)) {
      setChannels((prev) =>
        prev.map((ch) => {
          const updated = data.channels.find((u: any) => u.id === ch.id || u.name === ch.name);
          if (!updated) return ch;
          const nextDelay = updated.newDelayMs ?? updated.delayMs ?? ch.delayMs;
          const nextInvert = updated.newInvertPolarity ?? updated.invertPolarity ?? ch.invertPolarity;
          const nextGain = updated.newGainDb ?? updated.gainDb ?? ch.gainDb;
          onApplyDelay(ch.traceId, nextDelay || 0);
          return {
            ...ch,
            delayMs: nextDelay,
            invertPolarity: nextInvert,
            gainDb: nextGain
          };
        })
      );
    }
  };

  const handleAutoSetupCrossovers = async () => {
    if (channels.length === 0) return;
    pushUndoSnapshot();
    setIsProcessing(true);
    try {
      const payload = buildPayload();
      const res = await fetch('http://127.0.0.1:5050/api/VirtualDsp/auto-setup', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          channels: payload.channels,
          families: [defaultFamily],
          minCrossoverHz: 20,
          maxCrossoverHz: 20000,
          independentSlopes: true
        })
      });
      const data = await res.json();
      if (data.success && Array.isArray(data.proposals)) {
        const nextChannels = channels.map((ch) => {
          const prop = data.proposals.find((p: any) => p.id === ch.id || p.name === ch.name);
          if (!prop) return ch;
          return {
            ...ch,
            highPassHz: prop.highPassHz !== undefined ? prop.highPassHz : ch.highPassHz,
            highPassFamily: prop.highPassFamily || ch.highPassFamily,
            highPassSlopeDbOct: prop.highPassSlopeDbOct || ch.highPassSlopeDbOct,
            lowPassHz: prop.lowPassHz !== undefined ? prop.lowPassHz : ch.lowPassHz,
            lowPassFamily: prop.lowPassFamily || ch.lowPassFamily,
            lowPassSlopeDbOct: prop.lowPassSlopeDbOct || ch.lowPassSlopeDbOct,
            gainDb: prop.proposedGainDb ?? ch.gainDb,
            invertPolarity: prop.proposedInvertPolarity ?? ch.invertPolarity
          };
        });
        setChannels(nextChannels);
        await handleSimulateRack(nextChannels);
      } else {
        alert(data.summary || 'Erro no Auto-Setup de Crossovers.');
      }
    } catch (e) {
      console.error(e);
    } finally {
      setIsProcessing(false);
    }
  };

  const handleRunGlobalAutoAlign = async () => {
    if (channels.length === 0) return;
    pushUndoSnapshot();
    setIsProcessing(true);
    try {
      const res = await fetch('http://127.0.0.1:5050/api/VirtualDsp/auto-align', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(buildPayload())
      });
      const data = await res.json();
      if (data.success) {
        applyBackendChannels(data);
      } else {
        alert(data.message || 'Erro no Auto-Align Global.');
      }
    } catch (e) {
      console.error(e);
    } finally {
      setIsProcessing(false);
    }
  };

  const handleSimulateRack = async (customChannels?: VirtualChannelConfig[]) => {
    const list = customChannels || channels;
    if (list.length === 0) return;
    setIsProcessing(true);
    try {
      const res = await fetch('http://127.0.0.1:5050/api/VirtualDsp/simulate', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(buildPayload(list))
      });
      const data = await res.json();
      if (data.success) {
        setStudioResult(data);
      }
    } catch (e) {
      console.error(e);
    } finally {
      setIsProcessing(false);
    }
  };

  const handleTuneJunction = async (lowerId: string, upperId: string, crossoverHz: number) => {
    const payload = buildPayload();
    const lowerChannel = payload.channels.find((c: any) => c.id === lowerId);
    const upperChannel = payload.channels.find((c: any) => c.id === upperId);
    if (!lowerChannel || !upperChannel) return;

    setIsProcessing(true);
    try {
      const res = await fetch('http://127.0.0.1:5050/api/VirtualDsp/tune-junction', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          lowerChannel,
          upperChannel,
          families: ['LinkwitzRiley', 'Butterworth', 'Bessel'],
          minCrossoverHz: Math.max(30, crossoverHz * 0.5),
          maxCrossoverHz: Math.min(12000, crossoverHz * 2.0),
          independentSlopes: true,
          splitCorners: true
        })
      });
      const data = await res.json();
      if (data.success) {
        const nextChannels = channels.map((ch) => {
          if (ch.id === lowerId) {
            return {
              ...ch,
              lowPassHz: data.bestLowPassHz ?? ch.lowPassHz,
              lowPassFamily: data.bestLowPassFamily || ch.lowPassFamily,
              lowPassSlopeDbOct: data.bestLowPassSlope || ch.lowPassSlopeDbOct
            };
          }
          if (ch.id === upperId) {
            return {
              ...ch,
              highPassHz: data.bestHighPassHz ?? ch.highPassHz,
              highPassFamily: data.bestHighPassFamily || ch.highPassFamily,
              highPassSlopeDbOct: data.bestHighPassSlope || ch.highPassSlopeDbOct
            };
          }
          return ch;
        });
        setChannels(nextChannels);
        await handleSimulateRack(nextChannels);
      }
    } catch (e) {
      console.error(e);
    } finally {
      setIsProcessing(false);
    }
  };

  const updateChannel = (id: string, patch: Partial<VirtualChannelConfig>) => {
    setChannels((prev) =>
      prev.map((c) => {
        if (c.id !== id) return c;
        const updated = { ...c, ...patch };
        if (patch.delayMs !== undefined) {
          onApplyDelay(c.traceId, patch.delayMs);
        }
        return updated;
      })
    );
  };

  const getMainStudioChartOptions = () => {
    if (!studioResult) return {};

    if (activeChartTab === 'spl') {
      const series: any[] = [
        {
          name: 'Soma Total ANTES (0 ms)',
          type: 'line',
          showSymbol: false,
          data: studioResult.sumMagnitudeBefore || [],
          lineStyle: { width: 1.8, type: 'dashed', color: '#ff5252' }
        },
        {
          name: 'Soma Total DEPOIS (Alinhada)',
          type: 'line',
          showSymbol: false,
          data: studioResult.sumMagnitudeAfter || [],
          lineStyle: { width: 3, color: '#00e676' }
        },
        {
          name: 'Palco Esquerdo + Sub',
          type: 'line',
          showSymbol: false,
          data: studioResult.leftSumMagnitudeAfter || [],
          lineStyle: { width: 1.5, color: '#ff9800', opacity: 0.85 }
        },
        {
          name: 'Palco Direito + Sub',
          type: 'line',
          showSymbol: false,
          data: studioResult.rightSumMagnitudeAfter || [],
          lineStyle: { width: 1.5, color: '#29b6f6', opacity: 0.85 }
        }
      ];

      return {
        backgroundColor: '#141414',
        title: {
          text: 'Resposta Acústica Somada da Cabine (Antes vs Depois do Alinhamento)',
          left: 'center',
          top: 4,
          textStyle: { color: '#ddd', fontSize: 12 }
        },
        tooltip: { trigger: 'axis', axisPointer: { type: 'cross' } },
        legend: { bottom: 2, textStyle: { color: '#aaa', fontSize: 10 }, type: 'scroll' },
        grid: { left: 48, right: 18, top: 40, bottom: 42 },
        xAxis: {
          type: 'log',
          min: 20,
          max: 20000,
          name: 'Hz',
          axisLabel: { color: '#888', fontSize: 10 },
          splitLine: { lineStyle: { color: '#242424' } }
        },
        yAxis: {
          type: 'value',
          name: 'SPL (dB)',
          nameGap: 10,
          axisLabel: { color: '#888', fontSize: 10 },
          splitLine: { lineStyle: { color: '#242424' } }
        },
        dataZoom: [{ type: 'inside', xAxisIndex: 0 }],
        series
      };
    }

    if (activeChartTab === 'loss') {
      return {
        backgroundColor: '#141414',
        title: {
          text: 'Curva de Perda de Soma Coerente (SumLossCurve dB — 0 dB = Fase Perfeita)',
          left: 'center',
          top: 4,
          textStyle: { color: '#ddd', fontSize: 12 }
        },
        tooltip: { trigger: 'axis', axisPointer: { type: 'cross' } },
        legend: { bottom: 2, textStyle: { color: '#aaa', fontSize: 10 }, type: 'scroll' },
        grid: { left: 48, right: 18, top: 40, bottom: 42 },
        xAxis: {
          type: 'log',
          min: 20,
          max: 20000,
          axisLabel: { color: '#888', fontSize: 10 },
          splitLine: { lineStyle: { color: '#242424' } }
        },
        yAxis: {
          type: 'value',
          name: 'Perda (dB)',
          nameGap: 10,
          min: -18,
          max: 2,
          axisLabel: { color: '#888', fontSize: 10 },
          splitLine: { lineStyle: { color: '#242424' } }
        },
        series: [
          {
            name: 'Perda de Soma ANTES',
            type: 'line',
            showSymbol: false,
            data: studioResult.sumLossCurveBefore || [],
            lineStyle: { width: 1.8, type: 'dashed', color: '#ff5252' }
          },
          {
            name: 'Perda de Soma DEPOIS',
            type: 'line',
            showSymbol: false,
            data: studioResult.sumLossCurveAfter || [],
            lineStyle: { width: 2.5, color: '#00e676' },
            areaStyle: { color: 'rgba(0, 230, 118, 0.1)' }
          }
        ]
      };
    }

    // Phase tab
    const phaseSeries: any[] = [
      {
        name: 'Fase Soma Global ANTES',
        type: 'line',
        showSymbol: false,
        data: studioResult.sumPhaseBefore || [],
        lineStyle: { width: 1.5, type: 'dashed', color: '#ff5252' }
      },
      {
        name: 'Fase Soma Global DEPOIS',
        type: 'line',
        showSymbol: false,
        data: studioResult.sumPhaseAfter || [],
        lineStyle: { width: 2.5, color: '#00e676' }
      }
    ];

    (studioResult.channelCurvesAfter || []).slice(0, 6).forEach((ch: any, idx: number) => {
      const palette = ['#ff9800', '#29b6f6', '#ab47bc', '#ffee58', '#26a69a', '#ec407a'];
      phaseSeries.push({
        name: `Fase ${ch.name}`,
        type: 'line',
        showSymbol: false,
        data: ch.phase || [],
        lineStyle: { width: 1, color: palette[idx % palette.length], opacity: 0.7 }
      });
    });

    return {
      backgroundColor: '#141414',
      title: {
        text: 'Fase Acústica FDW das Vias Processadas & Soma Global (°)',
        left: 'center',
        top: 4,
        textStyle: { color: '#ddd', fontSize: 12 }
      },
      tooltip: { trigger: 'axis', axisPointer: { type: 'cross' } },
      legend: { bottom: 2, textStyle: { color: '#aaa', fontSize: 9 }, type: 'scroll' },
      grid: { left: 48, right: 18, top: 40, bottom: 46 },
      xAxis: {
        type: 'log',
        min: 20,
        max: 20000,
        axisLabel: { color: '#888', fontSize: 10 },
        splitLine: { lineStyle: { color: '#242424' } }
      },
      yAxis: {
        type: 'value',
        name: 'Graus (°)',
        nameGap: 10,
        min: -180,
        max: 180,
        axisLabel: { color: '#888', fontSize: 10 },
        splitLine: { lineStyle: { color: '#242424' } }
      },
      series: phaseSeries
    };
  };

  const getZoneAccentColor = (zone: VirtualChannelConfig['zone']) => {
    switch (zone) {
      case 'Sub':
        return '#ab47bc';
      case 'Front':
        return '#00bcd4';
      case 'Center':
        return '#ffb74d';
      case 'Rear':
        return '#78909c';
      default:
        return '#00bcd4';
    }
  };

  const sampleStepMm = ((1000 / processorSampleRate) * 343.2).toFixed(1);
  const shortFamily = defaultFamily === 'LinkwitzRiley' ? 'LR' : defaultFamily === 'Butterworth' ? 'BW' : 'Bessel';

  return (
    <div style={{ display: 'flex', flexDirection: 'column', height: '100%', padding: '8px 10px', overflowY: 'auto', gap: '8px' }}>
      {/* Section 1: Car Cabin Acoustic Geometry, Hardware DSP Clock & Primary Pipeline Bar */}
      <div className="winforms-container" style={{ padding: '8px 10px' }}>
        {/* Compact Single-Line Header with Live Summary Badges & Ergonomic Controls */}
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '6px', flexWrap: 'wrap' }}>
          <div style={{ display: 'flex', alignItems: 'center', gap: '6px', flexWrap: 'wrap' }}>
            <h3 style={{ margin: 0, fontSize: '12.5px', color: '#00bcd4', whiteSpace: 'nowrap' }}>
              🚗 Pipeline Automotivo (6 Fases)
            </h3>
            <span
              style={{
                fontSize: '10px',
                backgroundColor: 'rgba(0, 188, 212, 0.14)',
                border: '1px solid rgba(0, 188, 212, 0.35)',
                color: '#80deea',
                borderRadius: 3,
                padding: '1px 6px',
                fontFamily: 'monospace'
              }}
              title="Posição do motorista e offset interaural de palco"
            >
              {driverSide} {stereoSceneOffsetMs !== 0 ? `${stereoSceneOffsetMs > 0 ? '+' : ''}${stereoSceneOffsetMs}ms` : ''}
            </span>
            <span
              style={{
                fontSize: '10px',
                backgroundColor: 'rgba(139, 195, 74, 0.14)',
                border: '1px solid rgba(139, 195, 74, 0.35)',
                color: '#aed581',
                borderRadius: 3,
                padding: '1px 6px',
                fontFamily: 'monospace'
              }}
              title="Topologia e inclinação padrão de crossover"
            >
              {shortFamily} {defaultSlope}dB/oct
            </span>
            <span
              style={{
                fontSize: '10px',
                backgroundColor: 'rgba(0, 230, 118, 0.14)',
                border: '1px solid rgba(0, 230, 118, 0.35)',
                color: '#69f0ae',
                borderRadius: 3,
                padding: '1px 6px',
                fontFamily: 'monospace'
              }}
              title="Clock interno do processador DSP físico e resolução espacial por sample"
            >
              {processorSampleRate / 1000}kHz ({sampleStepMm}mm){quantizeToDspClock ? ' • Snap' : ''}
            </span>
            {levelMatch && (
              <span
                style={{
                  fontSize: '10px',
                  backgroundColor: 'rgba(255, 152, 0, 0.15)',
                  border: '1px solid rgba(255, 152, 0, 0.4)',
                  color: '#ffcc80',
                  borderRadius: 3,
                  padding: '1px 6px',
                  fontFamily: 'monospace'
                }}
              >
                Level Match 1/f
              </span>
            )}
          </div>

          <div style={{ display: 'flex', alignItems: 'center', gap: '5px' }}>
            <button
              onClick={() => setShowCabinConfig((v) => !v)}
              title="Recolher ou expandir os parâmetros geométricos da cabine e clock do DSP para ganhar mais espaço vertical na tabela e gráficos"
              style={{
                backgroundColor: showCabinConfig ? '#1e293b' : '#181818',
                color: showCabinConfig ? '#38bdf8' : '#bbb',
                border: showCabinConfig ? '1px solid #0284c7' : '1px solid #3a3a3a',
                borderRadius: 4,
                padding: '3px 8px',
                fontSize: '10.5px',
                fontWeight: 'bold',
                cursor: 'pointer'
              }}
            >
              ⚙️ Geometria & Clock {showCabinConfig ? '▴' : '▾'}
            </button>
            {onToggleWideMode && (
              <button
                onClick={onToggleWideMode}
                title={isWideMode ? 'Restaurar largura padrão do painel lateral (730px)' : 'Expandir largura do estúdio (890px) para visualização panorâmica do Rack DSP'}
                style={{
                  backgroundColor: isWideMode ? '#004d40' : '#1f1f1f',
                  color: isWideMode ? '#69f0ae' : '#ccc',
                  border: isWideMode ? '1px solid #00e676' : '1px solid #3a3a3a',
                  borderRadius: 4,
                  padding: '3px 8px',
                  fontSize: '10.5px',
                  fontWeight: 'bold',
                  cursor: 'pointer'
                }}
              >
                {isWideMode ? '⇒⇐ Largura Padrão' : '⇔ Expandir Painel'}
              </button>
            )}
          </div>
        </div>

        {/* Collapsible 4-Column × 2-Row Balanced Parameter Grid (Zero Truncation) */}
        {showCabinConfig && (
          <div
            style={{
              display: 'grid',
              gridTemplateColumns: 'repeat(4, minmax(0, 1fr))',
              gap: '6px 8px',
              alignItems: 'end',
              marginTop: '8px',
              paddingTop: '8px',
              borderTop: '1px solid #262626'
            }}
          >
            {/* Row 1: Cabin Acoustics */}
            <div>
              <label style={{ fontSize: '10px', color: '#aaa', display: 'block', marginBottom: '2px' }}>Posição do Motorista</label>
              <select
                className="dark-select"
                style={{ width: '100%', padding: '5px 6px', fontSize: '11px' }}
                value={driverSide}
                onChange={(e) => setDriverSide(e.target.value as 'LHD' | 'RHD')}
              >
                <option value="LHD">LHD (Esquerda - BR/EUA)</option>
                <option value="RHD">RHD (Direita - UK/JP)</option>
              </select>
            </div>
            <div>
              <label
                style={{ fontSize: '10px', color: '#aaa', display: 'block', marginBottom: '2px' }}
                title="Deixe em 0.00 ms! Este campo NÃO é o Subwoofer: é apenas um ajuste fino interaural L/R (-0.15 a +0.20 ms) caso queira deslocar o centro vocal levemente para a esquerda ou direita no painel."
              >
                Viés Centro L/R (ms)
              </label>
              <input
                type="number"
                step="0.05"
                className="dark-input"
                style={{ width: '100%', padding: '5px 6px', fontSize: '11px' }}
                value={stereoSceneOffsetMs}
                onChange={(e) => setStereoSceneOffsetMs(Number(e.target.value))}
              />
            </div>
            <div>
              <label
                style={{ fontSize: '10px', color: '#aaa', display: 'block', marginBottom: '2px' }}
                title="Atenuação no lado próximo ao motorista para compensar lei do inverso do quadrado"
              >
                Corte Lado Próximo (dB)
              </label>
              <input
                type="number"
                step="0.5"
                className="dark-input"
                style={{ width: '100%', padding: '5px 6px', fontSize: '11px' }}
                value={nearSideLevelCutDb}
                onChange={(e) => setNearSideLevelCutDb(Number(e.target.value))}
              />
            </div>
            <div>
              <label
                style={{ fontSize: '10px', color: '#aaa', display: 'block', marginBottom: '2px' }}
                title="Atraso adicional Precedence/Haas nos falantes traseiros para manter o palco colado no para-brisa"
              >
                Haas Rear Fill (ms)
              </label>
              <input
                type="number"
                step="1"
                className="dark-input"
                style={{ width: '100%', padding: '5px 6px', fontSize: '11px' }}
                value={rearFillHaasDelayMs}
                onChange={(e) => setRearFillHaasDelayMs(Number(e.target.value))}
              />
            </div>

            {/* Row 2: Filter Topology & Physical DSP Hardware Clock */}
            <div>
              <label style={{ fontSize: '10px', color: '#aaa', display: 'block', marginBottom: '2px' }}>Topologia & Slope Padrão</label>
              <div style={{ display: 'flex', gap: '4px' }}>
                <select
                  className="dark-select"
                  style={{ flex: 1, minWidth: 0, padding: '5px 4px', fontSize: '11px' }}
                  value={defaultFamily}
                  onChange={(e) => setDefaultFamily(e.target.value)}
                >
                  <option value="LinkwitzRiley">LR</option>
                  <option value="Butterworth">BW</option>
                  <option value="Bessel">Bessel</option>
                </select>
                <select
                  className="dark-select"
                  style={{ width: '68px', minWidth: '68px', padding: '5px 4px', fontSize: '11px' }}
                  value={defaultSlope}
                  onChange={(e) => setDefaultSlope(Number(e.target.value))}
                >
                  <option value={12}>12 dB</option>
                  <option value={18}>18 dB</option>
                  <option value={24}>24 dB</option>
                  <option value={36}>36 dB</option>
                  <option value={48}>48 dB</option>
                </select>
              </div>
            </div>
            <div>
              <label
                style={{ fontSize: '10px', color: '#00e676', display: 'block', marginBottom: '2px' }}
                title="Clock interno do seu processador DSP físico (modela o warping bilinear dos filtros IIR perto de Nyquist e o passo de sample do hardware)"
              >
                Clock do DSP ({sampleStepMm} mm/smp)
              </label>
              <select
                className="dark-select"
                style={{ width: '100%', padding: '5px 6px', fontSize: '11px' }}
                value={processorSampleRate}
                onChange={(e) => setProcessorSampleRate(Number(e.target.value))}
              >
                <option value={48000}>48 kHz (7.1 mm / smp)</option>
                <option value={96000}>96 kHz (3.6 mm / smp)</option>
                <option value={192000}>192 kHz (1.8 mm / smp)</option>
              </select>
            </div>
            <div>
              <label
                style={{ fontSize: '10px', color: '#80deea', display: 'block', marginBottom: '2px' }}
                title="Passo discreto de rotação de fase caso seu DSP possua ajuste de fase em graus (ex: 5.625° em Audiotec Fischer Helix/Match ou 6.0° em DSPs de passo fixo)"
              >
                Passo de Fase do DSP
              </label>
              <select
                className="dark-select"
                style={{ width: '100%', padding: '5px 6px', fontSize: '11px' }}
                value={phaseStepDegrees}
                onChange={(e) => setPhaseStepDegrees(Number(e.target.value))}
              >
                <option value={0}>Fase Contínua (0.1°)</option>
                <option value={5.625}>5.625° (Helix / Match)</option>
                <option value={6}>6.0° (DSP Passo Fixo)</option>
              </select>
            </div>
            <div>
              <label style={{ fontSize: '10px', color: '#aaa', display: 'block', marginBottom: '2px' }}>Quantização & Nível</label>
              <div
                style={{
                  display: 'flex',
                  alignItems: 'center',
                  justifyContent: 'space-between',
                  gap: '6px',
                  backgroundColor: '#121212',
                  border: '1px solid #333',
                  borderRadius: 4,
                  padding: '5px 7px',
                  height: '29px',
                  boxSizing: 'border-box'
                }}
              >
                <label
                  style={{ fontSize: '10px', color: '#ddd', display: 'flex', alignItems: 'center', gap: '3px', cursor: 'pointer', whiteSpace: 'nowrap' }}
                  title="Arredonda todos os atrasos para múltiplos inteiros de 1 sample do Clock DSP selecionado"
                >
                  <input type="checkbox" checked={quantizeToDspClock} onChange={(e) => setQuantizeToDspClock(e.target.checked)} />
                  Snap Sample
                </label>
                <label
                  style={{ fontSize: '10px', color: '#ffcc80', display: 'flex', alignItems: 'center', gap: '3px', cursor: 'pointer', whiteSpace: 'nowrap' }}
                  title="Equaliza automaticamente os ganhos das vias nas junções seguindo perfil energético 1/f"
                >
                  <input type="checkbox" checked={levelMatch} onChange={(e) => setLevelMatch(e.target.checked)} />
                  Level Match
                </label>
              </div>
            </div>
          </div>
        )}

        {/* Primary Workflow Action Bar (Always Accessible) */}
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1.38fr 0.92fr auto auto', gap: '6px', marginTop: '8px' }}>
          <button
            onClick={handleAutoSetupCrossovers}
            disabled={isProcessing || channels.length === 0}
            title="Passo 1: Analisa a largura de banda acústica útil e coerência γ² de cada alto-falante medido e propõe frequências de corte (HPF/LPF), topologia e ganho inicial seguros."
            style={{
              backgroundColor: '#37474f',
              color: '#fff',
              border: '1px solid #546e7a',
              borderRadius: 4,
              padding: '7px 6px',
              fontSize: '11px',
              fontWeight: 'bold',
              cursor: channels.length === 0 ? 'not-allowed' : 'pointer',
              whiteSpace: 'nowrap'
            }}
          >
            ⚡ 1. Auto-Crossovers
          </button>
          <button
            onClick={handleRunGlobalAutoAlign}
            disabled={isProcessing || channels.length === 0}
            title="Passo 2: Executa o pipeline completo de 6 fases do Resonalyze: 1) Bandeamento e chegada/crosstalk, 2) Soma complexa nas junções do lado de referência, 3) Simetria interaural L/R, 4) Alinhamento energético do Subwoofer, 5) Canal Central e Rear Fill Haas, 6) Pareamento de nível 1/f."
            style={{
              backgroundColor: '#007ACC',
              color: '#fff',
              border: '1px solid #29b6f6',
              borderRadius: 4,
              padding: '7px 8px',
              fontSize: '11.5px',
              fontWeight: 'bold',
              cursor: channels.length === 0 ? 'not-allowed' : 'pointer',
              boxShadow: '0 0 12px rgba(0, 122, 204, 0.4)',
              whiteSpace: 'nowrap'
            }}
          >
            {isProcessing ? '⏳ Otimizando (6 Fases)...' : '🎯 2. AUTO-ALINHAR (6 FASES)'}
          </button>
          <button
            onClick={() => handleSimulateRack()}
            disabled={isProcessing || channels.length === 0}
            title="Passo 3: Recalcula a soma acústica complexa (SPL Total, Soma L/R, Perda de Soma e Fase FDW) aplicando os valores atuais da tabela sem sobrescrever seus ajustes manuais."
            style={{
              backgroundColor: '#1b5e20',
              color: '#fff',
              border: '1px solid #4caf50',
              borderRadius: 4,
              padding: '7px 6px',
              fontSize: '11px',
              fontWeight: 'bold',
              cursor: channels.length === 0 ? 'not-allowed' : 'pointer',
              whiteSpace: 'nowrap'
            }}
          >
            🔊 3. Recalcular Soma
          </button>
          <button
            onClick={handleUndo}
            disabled={isProcessing || undoStack.length === 0}
            title="Desfaz a última alteração automática de crossovers ou alinhamento."
            style={{
              backgroundColor: undoStack.length > 0 ? '#424242' : '#222',
              color: undoStack.length > 0 ? '#fff' : '#666',
              border: '1px solid #555',
              borderRadius: 4,
              padding: '7px 8px',
              fontSize: '11px',
              fontWeight: 'bold',
              cursor: undoStack.length > 0 ? 'pointer' : 'not-allowed',
              whiteSpace: 'nowrap'
            }}
          >
            ↩ ({undoStack.length})
          </button>
          <button
            onClick={() => setShowExportSheet((v) => !v)}
            disabled={channels.length === 0}
            title="Gera a Folha de Ajuste completa (Delay em ms, cm, samples, Polaridade, Crossovers e Ganho) pronta para digitar no software do seu processador DSP físico."
            style={{
              backgroundColor: showExportSheet ? '#6a1b9a' : '#4a148c',
              color: '#fff',
              border: '1px solid #ab47bc',
              borderRadius: 4,
              padding: '7px 9px',
              fontSize: '11px',
              fontWeight: 'bold',
              cursor: channels.length === 0 ? 'not-allowed' : 'pointer',
              whiteSpace: 'nowrap'
            }}
          >
            📋 Exportar DSP
          </button>
        </div>

        {showExportSheet && (
          <div style={{ marginTop: '8px', padding: '8px 10px', backgroundColor: '#111', border: '1px solid #ab47bc', borderRadius: 4 }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '6px' }}>
              <strong style={{ fontSize: '11.5px', color: '#ce93d8' }}>
                📋 Folha de Ajuste para Processador DSP Físico ({processorSampleRate / 1000} kHz)
              </strong>
              <div style={{ display: 'flex', gap: '6px', alignItems: 'center' }}>
                {(['markdown', 'csv', 'json'] as const).map((fmt) => (
                  <button
                    key={fmt}
                    onClick={() => setExportFormat(fmt)}
                    style={{
                      backgroundColor: exportFormat === fmt ? '#7b1fa2' : '#222',
                      color: '#fff',
                      border: '1px solid #666',
                      borderRadius: 3,
                      padding: '2px 8px',
                      fontSize: '10px',
                      cursor: 'pointer',
                      textTransform: 'uppercase'
                    }}
                  >
                    {fmt}
                  </button>
                ))}
                <button
                  onClick={() => {
                    navigator.clipboard.writeText(generateExportSheet(exportFormat));
                    setCopiedFeedback(true);
                    setTimeout(() => setCopiedFeedback(false), 2000);
                  }}
                  style={{
                    backgroundColor: '#00838f',
                    color: '#fff',
                    border: '1px solid #00bcd4',
                    borderRadius: 3,
                    padding: '2px 10px',
                    fontSize: '10.5px',
                    fontWeight: 'bold',
                    cursor: 'pointer'
                  }}
                >
                  {copiedFeedback ? '✓ Copiado!' : 'Copiar Folha'}
                </button>
                <button
                  onClick={() => setShowExportSheet(false)}
                  style={{
                    backgroundColor: 'transparent',
                    color: '#aaa',
                    border: '1px solid #444',
                    borderRadius: 3,
                    padding: '2px 7px',
                    fontSize: '10px',
                    cursor: 'pointer'
                  }}
                >
                  ✕
                </button>
              </div>
            </div>
            {history.some((h) => h.isSyntheticDemo) && (
              <div
                style={{
                  marginBottom: '6px',
                  padding: '5px 8px',
                  backgroundColor: 'rgba(244, 67, 54, 0.16)',
                  border: '1px solid #f44336',
                  borderRadius: 3,
                  fontSize: '10.5px',
                  color: '#ffcdd2'
                }}
              >
                ⚠️ <strong>ATENÇÃO:</strong> Esta sessão contém dados do <strong>Modo Demonstração (Carro Virtual Sintético)</strong>. Nunca aplique estes números no DSP de um veículo real — meça primeiro os canais reais do seu carro com microfone e cabo Loopback!
              </div>
            )}
            <textarea
              readOnly
              value={generateExportSheet(exportFormat)}
              style={{
                width: '100%',
                height: '125px',
                backgroundColor: '#0a0a0a',
                color: '#e0e0e0',
                border: '1px solid #333',
                borderRadius: 3,
                fontFamily: 'monospace',
                fontSize: '10.5px',
                padding: '6px',
                resize: 'vertical',
                boxSizing: 'border-box'
              }}
            />
          </div>
        )}
      </div>

      {/* Workspace Layout Switcher Bar (Split vs Focus Rack vs Focus Diagnostics) */}
      <div
        style={{
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          backgroundColor: '#141414',
          border: '1px solid #2b2b2b',
          borderRadius: 4,
          padding: '4px 8px'
        }}
      >
        <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
          <strong style={{ fontSize: '11.5px', color: '#ff9800' }}>
            🎛️ Rack DSP ({channels.length} Vias)
          </strong>
          <span style={{ fontSize: '10px', color: '#888' }}>
            <span style={{ color: '#ab47bc' }}>● Sub</span>{' '}
            <span style={{ color: '#00bcd4' }}>● Front</span>{' '}
            <span style={{ color: '#ffb74d' }}>● Center</span>{' '}
            <span style={{ color: '#78909c' }}>● Rear</span>
          </span>
          {channels.length > 0 &&
            (channels.some((c) => c.highPassHz !== null || c.lowPassHz !== null) ? (
              <button
                onClick={() => {
                  pushUndoSnapshot();
                  setChannels((prev) => prev.map((c) => ({ ...c, highPassHz: null, lowPassHz: null })));
                }}
                title="Se você JÁ mediu os alto-falantes com Crossover e EQ ligados no seu DSP físico, clique aqui para zerar os filtros virtuais (HPF/LPF = Off) e evitar filtragem dupla!"
                style={{
                  backgroundColor: '#263238',
                  color: '#80deea',
                  border: '1px solid #00838f',
                  borderRadius: 3,
                  padding: '2px 6px',
                  fontSize: '9.5px',
                  fontWeight: 'bold',
                  cursor: 'pointer'
                }}
              >
                🧹 Já Cortado no DSP (HPF/LPF Off)
              </button>
            ) : (
              <button
                onClick={() => {
                  pushUndoSnapshot();
                  setChannels((prev) =>
                    prev.map((c) => {
                      const defaults = getDefaultCrossovers(c.role, c.zone);
                      return { ...c, highPassHz: defaults.hpf, lowPassHz: defaults.lpf };
                    })
                  );
                }}
                title="Clique para religar os cortes HPF/LPF padrão (incluindo proteção de Tweeter) no Rack Virtual."
                style={{
                  backgroundColor: 'rgba(0, 230, 118, 0.18)',
                  color: '#69f0ae',
                  border: '1px solid #00e676',
                  borderRadius: 3,
                  padding: '2px 6px',
                  fontSize: '9.5px',
                  fontWeight: 'bold',
                  cursor: 'pointer'
                }}
              >
                🛡️ Ligar Cortes Padrão (HPF/LPF On)
              </button>
            ))}
        </div>

        <div style={{ display: 'flex', alignItems: 'center', gap: '4px' }}>
          <span style={{ fontSize: '10px', color: '#888', marginRight: '2px' }}>Layout:</span>
          {[
            { id: 'split', label: '🔀 Dividido (Rack + Soma)' },
            { id: 'rack', label: '🎛️ Expandir Rack DSP' },
            { id: 'diagnostics', label: '📊 Expandir Diagnóstico' }
          ].map((mode) => (
            <button
              key={mode.id}
              onClick={() => setStudioLayoutMode(mode.id as any)}
              style={{
                backgroundColor: studioLayoutMode === mode.id ? '#006064' : '#1f1f1f',
                color: studioLayoutMode === mode.id ? '#fff' : '#aaa',
                border: studioLayoutMode === mode.id ? '1px solid #00bcd4' : '1px solid #333',
                borderRadius: 3,
                padding: '2px 7px',
                fontSize: '10px',
                fontWeight: studioLayoutMode === mode.id ? 'bold' : 'normal',
                cursor: 'pointer'
              }}
            >
              {mode.label}
            </button>
          ))}
        </div>
      </div>

      {/* Section 2: Multi-Channel Virtual DSP Rack Table (Zero Horizontal Clipping + Sticky Header) */}
      {studioLayoutMode !== 'diagnostics' && (
        <div
          className="winforms-container"
          style={{
            padding: '0',
            maxHeight: studioLayoutMode === 'rack' ? 'none' : showCabinConfig ? '245px' : '340px',
            flex: studioLayoutMode === 'rack' ? 1 : undefined,
            overflowY: 'auto',
            overflowX: 'hidden',
            border: '1px solid #2d2d2d'
          }}
        >
          <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '10.5px', tableLayout: 'fixed' }}>
            <thead style={{ position: 'sticky', top: 0, zIndex: 2, backgroundColor: '#121212', boxShadow: '0 1px 0 #333' }}>
              <tr style={{ color: '#999', textAlign: 'left' }}>
                <th style={{ padding: '5px 6px', width: '21%' }}>Canal</th>
                <th style={{ padding: '5px 4px', width: '25%' }}>Zona / Lado / Papel</th>
                <th style={{ padding: '5px 3px', width: '8.5%', textAlign: 'center' }}>HPF (Hz)</th>
                <th style={{ padding: '5px 3px', width: '8.5%', textAlign: 'center' }}>LPF (Hz)</th>
                <th style={{ padding: '5px 4px', width: '14%' }}>Delay (ms / cm)</th>
                <th style={{ padding: '5px 3px', width: '8.5%', textAlign: 'center' }}>Fase/Pol</th>
                <th style={{ padding: '5px 3px', width: '6.5%', textAlign: 'center' }}>Ganho</th>
                <th style={{ padding: '5px 4px', width: '8%', textAlign: 'center' }} title="Filtro All-Pass IIR de 2ª Ordem + Rotação de Fase (Graus)">
                  AP / Rot°
                </th>
              </tr>
            </thead>
            <tbody>
              {channels.length === 0 ? (
                <tr>
                  <td colSpan={8} style={{ padding: '18px', textAlign: 'center', color: '#777', fontSize: '11px' }}>
                    Nenhum canal carregado no Rack DSP. Meça os alto-falantes na barra esquerda ou carregue a Demonstração de 10 Canais.
                  </td>
                </tr>
              ) : (
                channels.map((ch) => {
                  const distCm = ((ch.delayMs / 1000.0) * 343.2 * 100.0).toFixed(1);
                  const accentColor = getZoneAccentColor(ch.zone);
                  return (
                    <tr key={ch.id} style={{ borderBottom: '1px solid #222', backgroundColor: '#181818' }}>
                      <td
                        style={{
                          padding: '4px 6px',
                          fontWeight: 'bold',
                          color: '#eee',
                          borderLeft: `3px solid ${accentColor}`,
                          overflow: 'hidden',
                          textOverflow: 'ellipsis',
                          whiteSpace: 'nowrap'
                        }}
                        title={`${ch.name} (${ch.zone} • ${ch.side} • ${ch.role})`}
                      >
                        {ch.name}
                      </td>
                      <td style={{ padding: '3px 4px' }}>
                        <div style={{ display: 'flex', gap: '2px', width: '100%' }}>
                          <select
                            className="dark-select"
                            style={{ fontSize: '10px', padding: '2px 2px', width: '34%', minWidth: 0 }}
                            value={ch.zone}
                            onChange={(e) => updateChannel(ch.id, { zone: e.target.value as any })}
                          >
                            <option value="Sub">Sub</option>
                            <option value="Front">Front</option>
                            <option value="Center">Center</option>
                            <option value="Rear">Rear</option>
                          </select>
                          <select
                            className="dark-select"
                            style={{ fontSize: '10px', padding: '2px 2px', width: '25%', minWidth: 0 }}
                            value={ch.side}
                            onChange={(e) => updateChannel(ch.id, { side: e.target.value as any })}
                          >
                            <option value="Left">L</option>
                            <option value="Right">R</option>
                            <option value="Mono">M</option>
                          </select>
                          <select
                            className="dark-select"
                            style={{ fontSize: '10px', padding: '2px 2px', width: '41%', minWidth: 0 }}
                            value={ch.role}
                            onChange={(e) => updateChannel(ch.id, { role: e.target.value as any })}
                          >
                            <option value="Subwoofer">Sub</option>
                            <option value="Midbass">Midbass</option>
                            <option value="Midrange">Midrange</option>
                            <option value="Tweeter">Tweeter</option>
                            <option value="Fullrange">Full</option>
                          </select>
                        </div>
                      </td>
                      <td style={{ padding: '3px 2px', textAlign: 'center' }}>
                        <input
                          type="number"
                          className="dark-input"
                          style={{ width: '100%', boxSizing: 'border-box', fontSize: '10px', padding: '2px 3px', textAlign: 'center' }}
                          placeholder="Off"
                          title={ch.highPassHz ? `HPF: ${ch.highPassFamily} ${ch.highPassHz} Hz (${ch.highPassSlopeDbOct} dB/oct)` : 'HPF Desativado'}
                          value={ch.highPassHz ?? ''}
                          onChange={(e) => updateChannel(ch.id, { highPassHz: e.target.value === '' ? null : Number(e.target.value) })}
                        />
                      </td>
                      <td style={{ padding: '3px 2px', textAlign: 'center' }}>
                        <input
                          type="number"
                          className="dark-input"
                          style={{ width: '100%', boxSizing: 'border-box', fontSize: '10px', padding: '2px 3px', textAlign: 'center' }}
                          placeholder="Off"
                          title={ch.lowPassHz ? `LPF: ${ch.lowPassFamily} ${ch.lowPassHz} Hz (${ch.lowPassSlopeDbOct} dB/oct)` : 'LPF Desativado'}
                          value={ch.lowPassHz ?? ''}
                          onChange={(e) => updateChannel(ch.id, { lowPassHz: e.target.value === '' ? null : Number(e.target.value) })}
                        />
                      </td>
                      <td style={{ padding: '3px 4px', fontFamily: 'monospace' }}>
                        <div style={{ display: 'flex', alignItems: 'center', gap: '3px' }}>
                          <input
                            type="number"
                            step="0.02"
                            className="dark-input"
                            style={{ width: '52px', minWidth: '46px', fontSize: '10.5px', padding: '2px 3px', color: '#00e676', fontWeight: 'bold' }}
                            value={ch.delayMs}
                            onChange={(e) => updateChannel(ch.id, { delayMs: Number(e.target.value) })}
                          />
                          <span style={{ fontSize: '9.5px', color: '#888', whiteSpace: 'nowrap' }}>{distCm}cm</span>
                        </div>
                      </td>
                      <td style={{ padding: '3px 2px', textAlign: 'center' }}>
                        <button
                          onClick={() => updateChannel(ch.id, { invertPolarity: !ch.invertPolarity })}
                          title={ch.invertPolarity ? 'Polaridade Invertida (180°) — clique para voltar a 0° Normal' : 'Polaridade Normal (0°) — clique para inverter 180°'}
                          style={{
                            width: '100%',
                            backgroundColor: ch.invertPolarity ? 'rgba(244,67,54,0.22)' : 'rgba(76,175,80,0.18)',
                            border: ch.invertPolarity ? '1px solid #f44336' : '1px solid #4caf50',
                            color: ch.invertPolarity ? '#ff5252' : '#69f0ae',
                            borderRadius: 3,
                            padding: '2px 3px',
                            fontSize: '9.5px',
                            fontWeight: 'bold',
                            cursor: 'pointer',
                            whiteSpace: 'nowrap'
                          }}
                        >
                          {ch.invertPolarity ? '180° INV' : '0° NORM'}
                        </button>
                      </td>
                      <td style={{ padding: '3px 2px', textAlign: 'center' }}>
                        <input
                          type="number"
                          step="0.5"
                          className="dark-input"
                          style={{ width: '100%', boxSizing: 'border-box', fontSize: '10px', padding: '2px 3px', textAlign: 'center' }}
                          title="Ganho da via em dB"
                          value={ch.gainDb}
                          onChange={(e) => updateChannel(ch.id, { gainDb: Number(e.target.value) })}
                        />
                      </td>
                      <td style={{ padding: '3px 3px', textAlign: 'center' }}>
                        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', gap: '2px' }}>
                          <input
                            type="checkbox"
                            checked={ch.allPassEnabled}
                            onChange={(e) => updateChannel(ch.id, { allPassEnabled: e.target.checked })}
                            title={`Ativar Filtro All-Pass IIR (${ch.allPassFrequencyHz} Hz, Q=${ch.allPassQ})`}
                            style={{ margin: 0 }}
                          />
                          <input
                            type="number"
                            min={0}
                            max={180}
                            step="15"
                            className="dark-input"
                            style={{ width: '36px', fontSize: '10px', padding: '2px 2px', textAlign: 'center' }}
                            value={ch.phaseRotationDegrees}
                            onChange={(e) => updateChannel(ch.id, { phaseRotationDegrees: Number(e.target.value) })}
                            title="Rotação contínua de fase via transformada de Hilbert (0-180°)"
                          />
                        </div>
                      </td>
                    </tr>
                  );
                })
              )}
            </tbody>
          </table>
        </div>
      )}

      {/* Section 3: Results Dashboard, Interactive Graphs & 6-Phases Console (Or Pipeline Readiness Guide) */}
      {studioLayoutMode !== 'rack' && (
        <>
          {studioResult ? (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '8px', flex: 1 }}>
              {/* Summary KPI Strip */}
              <div style={{ display: 'grid', gridTemplateColumns: 'repeat(4, 1fr)', gap: '6px' }}>
                <div style={{ backgroundColor: '#151515', border: '1px solid #2b2b2b', borderRadius: 4, padding: '6px 8px' }}>
                  <div style={{ fontSize: '9.5px', color: '#888' }}>Perda Média (Antes → Depois)</div>
                  <div style={{ fontSize: '12.5px', fontFamily: 'monospace', marginTop: '2px' }}>
                    <span style={{ color: '#ff5252' }}>{studioResult.averageSumLossBeforeDb ?? 0} dB</span>
                    {' → '}
                    <strong style={{ color: '#00e676' }}>{studioResult.averageSumLossAfterDb ?? 0} dB</strong>
                  </div>
                </div>
                <div style={{ backgroundColor: '#151515', border: '1px solid #2b2b2b', borderRadius: 4, padding: '6px 8px' }}>
                  <div style={{ fontSize: '9.5px', color: '#888' }}>Pior Dip / Cancelamento</div>
                  <div style={{ fontSize: '12.5px', fontFamily: 'monospace', marginTop: '2px' }}>
                    <span style={{ color: '#ff5252' }}>{studioResult.deepestDipBeforeDb ?? 0} dB</span>
                    {' → '}
                    <strong style={{ color: '#00e676' }}>{studioResult.deepestDipAfterDb ?? 0} dB</strong>
                  </div>
                </div>
                <div style={{ backgroundColor: '#151515', border: '1px solid #2b2b2b', borderRadius: 4, padding: '6px 8px' }}>
                  <div style={{ fontSize: '9.5px', color: '#888' }}>Junções Acústicas</div>
                  <div style={{ fontSize: '12.5px', fontFamily: 'monospace', color: '#00bcd4', marginTop: '2px' }}>
                    <strong>{(studioResult.junctionsAfter || []).length} Junções</strong>
                  </div>
                </div>
                <div style={{ backgroundColor: '#151515', border: '1px solid #2b2b2b', borderRadius: 4, padding: '6px 8px' }}>
                  <div style={{ fontSize: '9.5px', color: '#888' }}>Palco & Clock DSP</div>
                  <div style={{ fontSize: '11.5px', color: '#ffb74d', marginTop: '2px', whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>
                    <strong>{driverSide}</strong> • {processorSampleRate / 1000}kHz ({sampleStepMm}mm)
                  </div>
                </div>
              </div>

              {/* 5-Tab Unified Diagnostic Switcher (Eliminates Stacked Double Scrollbars) */}
              <div style={{ display: 'flex', gap: '4px' }}>
                {[
                  { id: 'spl', label: '📈 Soma SPL (Antes/Depois)' },
                  { id: 'loss', label: '🎯 Perda (SumLoss dB)' },
                  { id: 'phase', label: '〰 Fase Global (FDW °)' },
                  { id: 'junctions', label: `🔗 Junções (${(studioResult.junctionsAfter || []).length})` },
                  { id: 'log', label: '📜 Log 6 Fases' }
                ].map((t) => (
                  <button
                    key={t.id}
                    onClick={() => setActiveChartTab(t.id as any)}
                    style={{
                      flex: 1,
                      padding: '5px 4px',
                      fontSize: '10.5px',
                      fontWeight: 'bold',
                      cursor: 'pointer',
                      borderRadius: 4,
                      border: activeChartTab === t.id ? '1px solid #00bcd4' : '1px solid #333',
                      backgroundColor: activeChartTab === t.id ? '#006064' : '#181818',
                      color: '#fff',
                      whiteSpace: 'nowrap'
                    }}
                  >
                    {t.label}
                  </button>
                ))}
              </div>

              {/* Active Diagnostic Content Area */}
              {activeChartTab === 'spl' || activeChartTab === 'loss' || activeChartTab === 'phase' ? (
                <div
                  style={{
                    height: studioLayoutMode === 'diagnostics' ? '390px' : showCabinConfig ? '265px' : '320px',
                    backgroundColor: '#141414',
                    border: '1px solid #333',
                    borderRadius: 4
                  }}
                >
                  <ReactECharts option={getMainStudioChartOptions()} style={{ height: '100%', width: '100%' }} notMerge={true} />
                </div>
              ) : activeChartTab === 'junctions' ? (
                <div
                  style={{
                    display: 'flex',
                    flexDirection: 'column',
                    gap: '6px',
                    maxHeight: studioLayoutMode === 'diagnostics' ? '390px' : '275px',
                    overflowY: 'auto',
                    paddingRight: '2px'
                  }}
                >
                  {(studioResult.junctionsAfter || []).map((j: any, i: number) => (
                    <div
                      key={i}
                      style={{
                        backgroundColor: '#161616',
                        border: '1px solid #333',
                        borderRadius: 4,
                        padding: '7px 10px',
                        display: 'flex',
                        justifyContent: 'space-between',
                        alignItems: 'center',
                        fontSize: '11px'
                      }}
                    >
                      <div>
                        <div style={{ fontWeight: 'bold', color: '#fff' }}>
                          [{j.side}] {j.lowerChannelName} ↔ {j.upperChannelName} @ <span style={{ color: '#00bcd4' }}>{j.crossoverHz} Hz</span>
                        </div>
                        <div style={{ color: '#aaa', marginTop: '2px', fontFamily: 'monospace', fontSize: '10.5px' }}>
                          Coerência de Fase (Σw·cos Δφ):{' '}
                          <strong style={{ color: (j.phaseScore ?? 0) >= 0.85 ? '#00e676' : '#ffb74d' }}>
                            {((j.phaseScore ?? 0) * 100).toFixed(1)}%
                          </strong>
                          {' → '}Máx: <strong>{((j.bestScore ?? 0) * 100).toFixed(1)}%</strong> • Δφ em Fc: <strong>{j.phaseAtCrossoverDeg ?? 0}°</strong> • Perda:{' '}
                          <span style={{ color: '#29b6f6' }}>{j.lossDb ?? 0} dB</span>
                        </div>
                      </div>
                      <button
                        onClick={() => handleTuneJunction(j.lowerChannelId, j.upperChannelId, j.crossoverHz)}
                        disabled={isProcessing}
                        style={{
                          backgroundColor: '#00838f',
                          color: '#fff',
                          border: 'none',
                          borderRadius: 4,
                          padding: '5px 10px',
                          fontSize: '10px',
                          fontWeight: 'bold',
                          cursor: 'pointer',
                          whiteSpace: 'nowrap'
                        }}
                      >
                        Auto-Sintonizar Junção
                      </button>
                    </div>
                  ))}
                </div>
              ) : (
                <div
                  style={{
                    backgroundColor: '#0a0a0a',
                    border: '1px solid #2a2a2a',
                    borderRadius: 4,
                    padding: '8px 10px',
                    fontFamily: 'monospace',
                    fontSize: '10.5px',
                    color: '#8bc34a',
                    height: studioLayoutMode === 'diagnostics' ? '390px' : '270px',
                    overflowY: 'auto',
                    lineHeight: 1.48
                  }}
                >
                  <div style={{ color: '#00bcd4', fontWeight: 'bold', marginBottom: '6px' }}>
                    === RELATÓRIO DE ENGENHARIA (AutoAlignmentEngine • 6 Fases Resonalyze v0.8.8) ===
                  </div>
                  {(studioResult.engineLog || 'Execute "2. AUTO-ALINHAR (6 FASES)" para gerar o relatório detalhado de engenharia.')
                    .split('\n')
                    .map((line: string, idx: number) => (
                      <div
                        key={idx}
                        style={{
                          color: line.startsWith('===')
                            ? '#fff'
                            : line.includes('Stage') || line.includes('Fase')
                              ? '#29b6f6'
                              : line.includes('⚠')
                                ? '#ffb74d'
                                : '#9ccc65',
                          fontWeight: line.startsWith('===') || line.includes('Stage') || line.includes('Fase') ? 'bold' : 'normal'
                        }}
                      >
                        {line}
                      </div>
                    ))}
                </div>
              )}
            </div>
          ) : (
            /* Pipeline Readiness Overview Card (Shown before first simulation/alignment so bottom area is never dead space) */
            <div
              className="winforms-container"
              style={{
                padding: '10px 12px',
                backgroundColor: '#141414',
                border: '1px solid #2a2a2a',
                display: 'flex',
                flexDirection: 'column',
                gap: '8px'
              }}
            >
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <strong style={{ fontSize: '11.5px', color: '#00bcd4' }}>
                  🧭 Arquitetura do Pipeline Automotivo de 6 Fases (Pronto para Executar)
                </strong>
                {channels.length > 0 && (
                  <button
                    onClick={() => handleSimulateRack()}
                    disabled={isProcessing}
                    style={{
                      backgroundColor: '#1b5e20',
                      color: '#fff',
                      border: '1px solid #4caf50',
                      borderRadius: 4,
                      padding: '3px 9px',
                      fontSize: '10.5px',
                      fontWeight: 'bold',
                      cursor: 'pointer'
                    }}
                  >
                    ▶ Ver Soma Inicial (0 ms)
                  </button>
                )}
              </div>

              <div style={{ display: 'grid', gridTemplateColumns: 'repeat(3, 1fr)', gap: '6px', fontSize: '10.5px' }}>
                {[
                  {
                    step: 'Fase 1',
                    title: 'Bandeamento & Crosstalk',
                    desc: 'Detecta banda acústica útil, tempo de voo (ToF) por banda e reflexões precoces da cabine.'
                  },
                  {
                    step: 'Fase 2',
                    title: 'Soma Complexa nas Junções',
                    desc: 'Alinha Tweeter → Midrange → Midbass no lado de referência maximizando Σw(f)·cos(Δφ).'
                  },
                  {
                    step: 'Fase 3',
                    title: 'Simetria Interaural L/R',
                    desc: 'Sincroniza fase e chegada entre lado esquerdo e direito + aplica Offset de Palco.'
                  },
                  {
                    step: 'Fase 4',
                    title: 'Integração do Subwoofer',
                    desc: 'Âncora global (Delay 0 ms): calcula o atraso exato das vias frontais e polaridade 0°/180° na junção Sub↔Midbass.'
                  },
                  {
                    step: 'Fase 5',
                    title: 'Center & Rear Fill Haas',
                    desc: 'Alinha o Canal Central ao palco frontal e aplica atraso Precedence/Haas nos falantes traseiros.'
                  },
                  {
                    step: 'Fase 6',
                    title: 'Pareamento 1/f & Clock DSP',
                    desc: 'Equaliza ganhos nas junções (Level Match) e quantiza amostras para o Clock do seu DSP (48/96/192 kHz).'
                  }
                ].map((item) => (
                  <div
                    key={item.step}
                    style={{
                      backgroundColor: '#1a1a1a',
                      border: '1px solid #292929',
                      borderRadius: 4,
                      padding: '6px 8px'
                    }}
                  >
                    <div style={{ fontWeight: 'bold', color: '#80deea', marginBottom: '2px' }}>
                      {item.step}: <span style={{ color: '#eee' }}>{item.title}</span>
                    </div>
                    <div style={{ color: '#999', fontSize: '10px', lineHeight: 1.35 }}>{item.desc}</div>
                  </div>
                ))}
              </div>
            </div>
          )}
        </>
      )}
    </div>
  );
}
