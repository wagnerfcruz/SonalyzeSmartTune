import React, { useState, useEffect } from 'react';
import ReactECharts from 'echarts-for-react';
import type { MeasurementRecord } from '../App';

export function TimeAlignmentPanel({
  history,
  onApplyDelay,
  simulations
}: {
  history: MeasurementRecord[];
  onApplyDelay: (traceId: number, delayMs: number) => void;
  simulations: Record<number, number>;
}) {
  const [subTab, setSubTab] = useState<'arrival' | 'junction'>('arrival');
  const [mainTraceId, setMainTraceId] = useState<string>('');
  const [compareTraceId, setCompareTraceId] = useState<string>('');
  const [bandMode, setBandMode] = useState<'Auto' | 'Full' | 'Manual'>('Auto');
  const [centerHz, setCenterHz] = useState(1000);
  const [passOctaves, setPassOctaves] = useState(1.0);
  const [fadeOctaves, setFadeOctaves] = useState(0.5);
  const [result, setResult] = useState<any>(null);
  const [isLoading, setIsLoading] = useState(false);

  // Pair Virtual Crossover / Junction Phase Alignment state
  const [filterType, setFilterType] = useState('Linkwitz-Riley 24dB/oct');
  const [crossoverHz, setCrossoverHz] = useState(80);
  const [fixedRole, setFixedRole] = useState('Subwoofer');
  const [variableRole, setVariableRole] = useState('Midbass');
  const [minDelayMs, setMinDelayMs] = useState(-20);
  const [maxDelayMs, setMaxDelayMs] = useState(20);
  const [allPassEnabled, setAllPassEnabled] = useState(false);
  const [allPassOrder, setAllPassOrder] = useState(2);
  const [allPassFreqHz, setAllPassFreqHz] = useState(80);
  const [allPassQ, setAllPassQ] = useState(0.707);
  const [phaseRotationDeg, setPhaseRotationDeg] = useState(0);
  const [junctionResult, setJunctionResult] = useState<any>(null);

  useEffect(() => {
    if (history.length > 0 && !mainTraceId) {
      setMainTraceId(String(history[0].id));
    }
    if (history.length > 1 && !compareTraceId) {
      setCompareTraceId(String(history[1].id));
    }
  }, [history]);

  const selectedMainTrace = history.find((h) => h.id === Number(mainTraceId));
  const selectedCompareTrace = history.find((h) => h.id === Number(compareTraceId));

  // Determina de forma intuitiva qual dos dois canais (Main ou Compare) deve ser invertido no DSP quando há oposição de 180°
  const getPolarityInversionTarget = () => {
    const mainIsSub =
      selectedMainTrace?.suggestedRole === 'Subwoofer' ||
      fixedRole === 'Subwoofer' ||
      /sub/i.test(selectedMainTrace?.name || '');
    const mainPulseInverted =
      selectedMainTrace?.polarityEstimate === 'Negative' &&
      selectedCompareTrace?.polarityEstimate !== 'Negative';

    if (mainIsSub || mainPulseInverted) {
      return {
        targetLabel: 'MAIN',
        targetName: selectedMainTrace?.name || 'Main',
        keepName: selectedCompareTrace?.name || 'Compare',
        reason: mainIsSub
          ? 'Como o Main é o Subwoofer (via única na base do sistema), inverta APENAS o Subwoofer (180°) no DSP e mantenha os Midbasses/Frente em 0° Normal — assim você não precisa inverter todos os outros canais do carro!'
          : 'O pulso acústico do canal Main está com polaridade física negativa (-) enquanto o Compare está positivo (+). Inverta apenas o canal Main no DSP.'
      };
    }

    return {
      targetLabel: 'COMPARE',
      targetName: selectedCompareTrace?.name || 'Compare',
      keepName: selectedMainTrace?.name || 'Main',
      reason: `Mantenha a referência Main (${selectedMainTrace?.name || 'Main'}) em 0° Normal e inverta apenas o canal Compare (${selectedCompareTrace?.name || 'Compare'}) em 180° no DSP.`
    };
  };

  const polarityAdvice = getPolarityInversionTarget();

  const handleAnalyzeArrival = async () => {
    const mainTrace = history.find((h) => h.id === Number(mainTraceId));
    const compareTrace = history.find((h) => h.id === Number(compareTraceId));
    if (!mainTrace) return;

    setIsLoading(true);
    try {
      const res = await fetch('http://127.0.0.1:5050/api/timealignment/analyze', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          mainMeasurementId: mainTrace.measurementId,
          compareMeasurementId: compareTrace?.measurementId,
          mainImpulseResponse: mainTrace.impulse,
          compareImpulseResponse: compareTrace ? compareTrace.impulse : [],
          mainAbsolutePeakMs: mainTrace.peakMs || 0,
          compareAbsolutePeakMs: compareTrace ? compareTrace.peakMs || 0 : 0,
          sampleRate: mainTrace.sampleRate || 48000,
          bandMode,
          manualCenterHz: centerHz,
          manualPassOctaves: passOctaves,
          manualFadeOctaves: fadeOctaves
        })
      });

      const data = await res.json();
      if (data.success) {
        setResult(data);
      } else {
        alert(data.message || 'Falha ao analisar alinhamento de tempo.');
      }
    } catch (e) {
      console.error(e);
    } finally {
      setIsLoading(false);
    }
  };

  const handleAnalyzeJunction = async () => {
    const mainTrace = history.find((h) => h.id === Number(mainTraceId));
    const compareTrace = history.find((h) => h.id === Number(compareTraceId));
    if (!mainTrace || !compareTrace) {
      alert('Selecione ambos os canais (Referência Fixa e Canal Variável) para analisar a junção de fase.');
      return;
    }

    setIsLoading(true);
    try {
      const res = await fetch('http://127.0.0.1:5050/api/VirtualDsp/align', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          fixedMeasurementId: mainTrace.measurementId,
          variableMeasurementId: compareTrace.measurementId,
          fixedImpulse: mainTrace.impulse,
          variableImpulse: compareTrace.impulse,
          sampleRate: mainTrace.sampleRate || 48000,
          minFrequencyHz: Math.max(20, crossoverHz * 0.5),
          maxFrequencyHz: Math.min(20000, crossoverHz * 2.0),
          minDelayMs,
          maxDelayMs,
          filterType,
          filterFreqHz: crossoverHz,
          fixedRole,
          variableRole,
          levelMatch: true,
          allPassEnabled,
          allPassOrder,
          allPassFreqHz,
          allPassQ,
          phaseRotationDeg
        })
      });

      const data = await res.json();
      if (data.success) {
        setJunctionResult(data);
      } else {
        alert(data.message || 'Falha ao otimizar junção acústica.');
      }
    } catch (e) {
      console.error(e);
    } finally {
      setIsLoading(false);
    }
  };

  const getBandpassChartOptions = () => {
    if (!result?.bandpassCurve || result.bandpassCurve.length === 0) return null;
    return {
      backgroundColor: '#161616',
      title: {
        text: `Janela Passa-Faixa (${result.band?.lowHz ?? ''} – ${result.band?.highHz ?? ''} Hz)`,
        left: 'center',
        top: 4,
        textStyle: { color: '#aaa', fontSize: 11 }
      },
      tooltip: { trigger: 'axis' },
      grid: { left: 42, right: 16, top: 28, bottom: 24 },
      xAxis: {
        type: 'log',
        min: 20,
        max: 20000,
        axisLabel: { color: '#888', fontSize: 10 },
        splitLine: { lineStyle: { color: '#262626' } }
      },
      yAxis: {
        type: 'value',
        min: -60,
        max: 3,
        axisLabel: { color: '#888', fontSize: 10, formatter: '{value} dB' },
        splitLine: { lineStyle: { color: '#262626' } }
      },
      series: [
        {
          name: 'Peso do Filtro (dB)',
          type: 'line',
          showSymbol: false,
          data: result.bandpassCurve,
          lineStyle: { width: 2, color: '#00bcd4' },
          areaStyle: { color: 'rgba(0, 188, 212, 0.14)' }
        }
      ]
    };
  };

  const getEnvelopeOptions = () => {
    if (!result || !result.main) return {};

    const seriesData: any[] = [
      {
        name: 'Main Envelope (dB)',
        type: 'line',
        showSymbol: false,
        data: result.main.envelope || [],
        lineStyle: { width: 2, color: '#ff9800' }
      },
      {
        name: 'M First Arrival',
        type: 'scatter',
        symbolSize: 10,
        itemStyle: { color: '#ff5252' },
        data: [[result.main.firstArrivalMs || 0, 0]]
      },
      {
        name: 'M Energy Onset',
        type: 'scatter',
        symbol: 'triangle',
        symbolSize: 10,
        itemStyle: { color: '#8bc34a' },
        data: [[result.main.energyOnsetMs || 0, -6]]
      }
    ];

    if (result.compare) {
      seriesData.push({
        name: 'Compare Envelope (dB)',
        type: 'line',
        showSymbol: false,
        data: result.compare.envelope || [],
        lineStyle: { width: 2, color: '#2196f3' }
      });
      seriesData.push({
        name: 'C First Arrival',
        type: 'scatter',
        symbolSize: 10,
        itemStyle: { color: '#00e5ff' },
        data: [[result.compare.firstArrivalMs || 0, 0]]
      });
      seriesData.push({
        name: 'C Energy Onset',
        type: 'scatter',
        symbol: 'triangle',
        symbolSize: 10,
        itemStyle: { color: '#69f0ae' },
        data: [[result.compare.energyOnsetMs || 0, -6]]
      });
    }

    return {
      backgroundColor: '#161616',
      title: {
        text: 'Envelope Analítico ao Redor do Pico (Hilbert ETC dB)',
        left: 'center',
        top: 4,
        textStyle: { color: '#ccc', fontSize: 12 }
      },
      tooltip: { trigger: 'axis', axisPointer: { type: 'cross' } },
      legend: { bottom: 2, textStyle: { color: '#aaa', fontSize: 10 } },
      grid: { left: 44, right: 16, bottom: 42, top: 32 },
      xAxis: {
        type: 'value',
        name: 'ms',
        min: 'dataMin',
        max: 'dataMax',
        axisLabel: { color: '#888', fontSize: 10 },
        splitLine: { lineStyle: { color: '#262626' } }
      },
      yAxis: {
        type: 'value',
        name: 'dB',
        min: -60,
        max: 2,
        axisLabel: { color: '#888', fontSize: 10 },
        splitLine: { lineStyle: { color: '#262626' } }
      },
      dataZoom: [{ type: 'inside', xAxisIndex: 0 }],
      series: seriesData
    };
  };

  const getJunctionSplOptions = () => {
    if (!junctionResult) return {};
    return {
      backgroundColor: '#161616',
      title: {
        text: `Soma Coerente na Junção (${junctionResult.crossoverHz} Hz)`,
        left: 'center',
        top: 4,
        textStyle: { color: '#ccc', fontSize: 12 }
      },
      tooltip: { trigger: 'axis', axisPointer: { type: 'cross' } },
      legend: { bottom: 2, textStyle: { color: '#aaa', fontSize: 10 } },
      grid: { left: 44, right: 16, bottom: 42, top: 32 },
      xAxis: {
        type: 'log',
        min: 20,
        max: 20000,
        axisLabel: { color: '#888', fontSize: 10 },
        splitLine: { lineStyle: { color: '#262626' } }
      },
      yAxis: {
        type: 'value',
        name: 'dB',
        axisLabel: { color: '#888', fontSize: 10 },
        splitLine: { lineStyle: { color: '#262626' } }
      },
      series: [
        {
          name: 'Soma ANTES',
          type: 'line',
          showSymbol: false,
          data: junctionResult.sumMagnitudeBefore || [],
          lineStyle: { width: 1.5, type: 'dashed', color: '#ff5252' }
        },
        {
          name: 'Soma DEPOIS (Alinhada)',
          type: 'line',
          showSymbol: false,
          data: junctionResult.sumMagnitudeAfter || [],
          lineStyle: { width: 2.5, color: '#00e676' }
        },
        {
          name: 'Via Fixa',
          type: 'line',
          showSymbol: false,
          data: junctionResult.fixedMagnitude || [],
          lineStyle: { width: 1, color: '#ff9800', opacity: 0.7 }
        },
        {
          name: 'Via Variável (Alinhada)',
          type: 'line',
          showSymbol: false,
          data: junctionResult.variableMagnitude || [],
          lineStyle: { width: 1, color: '#29b6f6', opacity: 0.7 }
        }
      ]
    };
  };

  const renderBadge = (certificate: string, isModalLatch: boolean) => {
    if (isModalLatch || certificate === 'Latched') {
      return (
        <span
          style={{ backgroundColor: 'rgba(244,67,54,0.2)', border: '1px solid #f44336', color: '#ff5252', padding: '1px 6px', borderRadius: 4, fontSize: 10, fontWeight: 'bold', cursor: 'help' }}
          title="ArrivalHonestyProbe detectou que o pico da resposta ao impulso atrasa quando a banda de análise é deslocada para cima (> 3 ms), indicando que o pico está preso em uma ressonância/modo de cabine ou atraso de grupo do filtro, e não na frente de onda direta. Use a Fase na Junção (Aba 2) ou Energy Onset para subwoofers!"
        >
          ⚠ MODAL LATCH (Ressonância de Cabine)
        </span>
      );
    }
    if (certificate === 'Verified') {
      return (
        <span
          style={{ backgroundColor: 'rgba(76,175,80,0.2)', border: '1px solid #4caf50', color: '#69f0ae', padding: '1px 6px', borderRadius: 4, fontSize: 10, fontWeight: 'bold', cursor: 'help' }}
          title="ArrivalHonestyProbe confirmou que a frente de onda direta é estável entre sub-bandas (desvio ≤ 0.50 ms e SNR ≥ 15 dB). Seguro usar o tempo de chegada direto."
        >
          ✓ VERIFIED (Frente de Onda Direta)
        </span>
      );
    }
    return (
      <span
        style={{ backgroundColor: 'rgba(255,152,0,0.18)', border: '1px solid #ff9800', color: '#ffb74d', padding: '1px 6px', borderRadius: 4, fontSize: 10, cursor: 'help' }}
        title="Sinal com largura de banda estreita ou relação sinal-ruído moderada; confira também a Fase na Junção (Aba 2)."
      >
        {certificate || 'Unverified'}
      </span>
    );
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', height: '100%', padding: '10px', overflowY: 'auto', gap: '10px' }}>
      {/* Sub-mode switcher */}
      <div style={{ display: 'flex', gap: '6px' }}>
        <button
          onClick={() => setSubTab('arrival')}
          style={{
            flex: 1,
            padding: '7px',
            fontSize: '12px',
            fontWeight: 'bold',
            cursor: 'pointer',
            borderRadius: '4px',
            border: subTab === 'arrival' ? '1px solid #007ACC' : '1px solid #333',
            backgroundColor: subTab === 'arrival' ? '#007ACC' : '#181818',
            color: '#fff'
          }}
        >
          1. Chegada & Envelope (TimeAlignment)
        </button>
        <button
          onClick={() => setSubTab('junction')}
          style={{
            flex: 1,
            padding: '7px',
            fontSize: '12px',
            fontWeight: 'bold',
            cursor: 'pointer',
            borderRadius: '4px',
            border: subTab === 'junction' ? '1px solid #00bcd4' : '1px solid #333',
            backgroundColor: subTab === 'junction' ? '#00838f' : '#181818',
            color: '#fff'
          }}
        >
          2. Junção de Fase & Lóbulo (Pares)
        </button>
      </div>

      {/* Shared trace selectors */}
      <div className="winforms-container">
        <fieldset style={{ marginBottom: '8px' }}>
          <legend>Seleção de Vias / Canais</legend>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '6px', gap: '8px' }}>
            <div style={{ display: 'flex', flexDirection: 'column' }}>
              <span style={{ fontSize: '12px', color: '#ff9800', fontWeight: 'bold' }}>Main (Referência):</span>
              {selectedMainTrace && (
                <span style={{ fontSize: '10px', color: selectedMainTrace.polarityEstimate === 'Negative' ? '#ff5252' : '#8bc34a' }}>
                  Pulso: {selectedMainTrace.polarityEstimate === 'Negative' ? '− Invertido' : '+ Positivo'}
                  {simulations[selectedMainTrace.id] ? ` • Delay: +${simulations[selectedMainTrace.id].toFixed(2)} ms` : ''}
                </span>
              )}
            </div>
            <select
              className="dark-select"
              style={{ width: '240px' }}
              value={mainTraceId}
              onChange={(e) => setMainTraceId(e.target.value)}
            >
              <option value="">Selecione...</option>
              {history.map((h) => (
                <option key={h.id} value={h.id}>
                  {h.name} ({h.peakMs?.toFixed(2)} ms)
                </option>
              ))}
            </select>
          </div>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px' }}>
            <div style={{ display: 'flex', flexDirection: 'column' }}>
              <span style={{ fontSize: '12px', color: '#29b6f6', fontWeight: 'bold' }}>Compare (Variável):</span>
              {selectedCompareTrace && (
                <span style={{ fontSize: '10px', color: selectedCompareTrace.polarityEstimate === 'Negative' ? '#ff5252' : '#8bc34a' }}>
                  Pulso: {selectedCompareTrace.polarityEstimate === 'Negative' ? '− Invertido' : '+ Positivo'}
                  {simulations[selectedCompareTrace.id] ? ` • Delay: +${simulations[selectedCompareTrace.id].toFixed(2)} ms` : ''}
                </span>
              )}
            </div>
            <select
              className="dark-select"
              style={{ width: '240px' }}
              value={compareTraceId}
              onChange={(e) => setCompareTraceId(e.target.value)}
            >
              <option value="">- Nenhum -</option>
              {history.map((h) => (
                <option key={h.id} value={h.id}>
                  {h.name} ({h.peakMs?.toFixed(2)} ms)
                </option>
              ))}
            </select>
          </div>
        </fieldset>

        {subTab === 'arrival' ? (
          <>
            <fieldset style={{ marginBottom: '8px' }}>
              <legend>Janela Passa-Faixa (TimeAlignmentBand)</legend>
              <div style={{ display: 'flex', gap: '12px', marginBottom: '6px' }}>
                {(['Auto', 'Full', 'Manual'] as const).map((mode) => (
                  <label key={mode} style={{ fontSize: '12px', display: 'flex', alignItems: 'center', cursor: 'pointer' }}>
                    <input
                      type="radio"
                      name="bandmode"
                      checked={bandMode === mode}
                      onChange={() => setBandMode(mode)}
                      style={{ marginRight: '4px' }}
                    />
                    {mode === 'Auto' ? 'Auto (Banda Dominante)' : mode === 'Full' ? 'Full Band' : 'Manual'}
                  </label>
                ))}
              </div>

              {bandMode === 'Manual' && (
                <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr', gap: '8px', marginTop: '6px' }}>
                  <div>
                    <div style={{ fontSize: '10px', color: '#aaa' }}>Centro (Hz)</div>
                    <input
                      type="number"
                      className="dark-input"
                      style={{ width: '100%' }}
                      value={centerHz}
                      onChange={(e) => setCenterHz(Number(e.target.value))}
                    />
                  </div>
                  <div>
                    <div style={{ fontSize: '10px', color: '#aaa' }}>Passband (oct)</div>
                    <input
                      type="number"
                      step="0.25"
                      className="dark-input"
                      style={{ width: '100%' }}
                      value={passOctaves}
                      onChange={(e) => setPassOctaves(Number(e.target.value))}
                    />
                  </div>
                  <div>
                    <div style={{ fontSize: '10px', color: '#aaa' }}>Fade (oct)</div>
                    <input
                      type="number"
                      step="0.1"
                      className="dark-input"
                      style={{ width: '100%' }}
                      value={fadeOctaves}
                      onChange={(e) => setFadeOctaves(Number(e.target.value))}
                    />
                  </div>
                </div>
              )}
            </fieldset>

            <button
              className="btn-primary"
              style={{ width: '100%', padding: '8px', fontWeight: 'bold' }}
              onClick={handleAnalyzeArrival}
              disabled={!mainTraceId || isLoading}
            >
              {isLoading ? 'Analisando Envelope Hilbert + GCC-PHAT...' : 'Analisar Tempo de Voo & Honestidade Acústica'}
            </button>
          </>
        ) : (
          <>
            <fieldset style={{ marginBottom: '8px' }}>
              <legend>Crossover Virtual & Fase na Junção (JunctionPhaseAlignment)</legend>
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px', marginBottom: '6px' }}>
                <div>
                  <span style={{ fontSize: '11px', color: '#aaa' }}>Topologia do Filtro</span>
                  <select className="dark-select" style={{ width: '100%' }} value={filterType} onChange={(e) => setFilterType(e.target.value)}>
                    <option>Linkwitz-Riley 12dB/oct</option>
                    <option>Linkwitz-Riley 24dB/oct</option>
                    <option>Linkwitz-Riley 36dB/oct</option>
                    <option>Linkwitz-Riley 48dB/oct</option>
                    <option>Butterworth 12dB/oct</option>
                    <option>Butterworth 18dB/oct</option>
                    <option>Butterworth 24dB/oct</option>
                    <option>Bessel 12dB/oct</option>
                    <option>Bessel 24dB/oct</option>
                    <option value="None">Sem Filtro Adicional (Acústico Puro)</option>
                  </select>
                </div>
                <div>
                  <span style={{ fontSize: '11px', color: '#aaa' }}>Frequência de Corte Fc (Hz)</span>
                  <input
                    type="number"
                    className="dark-input"
                    style={{ width: '100%' }}
                    value={crossoverHz}
                    onChange={(e) => setCrossoverHz(Number(e.target.value))}
                  />
                </div>
              </div>

              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr 1fr', gap: '6px', marginBottom: '6px' }}>
                <div>
                  <span style={{ fontSize: '10px', color: '#aaa' }}>Papel Main</span>
                  <select className="dark-select" style={{ width: '100%' }} value={fixedRole} onChange={(e) => setFixedRole(e.target.value)}>
                    <option>Subwoofer</option>
                    <option>Midbass</option>
                    <option>Midrange</option>
                    <option>Tweeter</option>
                  </select>
                </div>
                <div>
                  <span style={{ fontSize: '10px', color: '#aaa' }}>Papel Compare</span>
                  <select className="dark-select" style={{ width: '100%' }} value={variableRole} onChange={(e) => setVariableRole(e.target.value)}>
                    <option>Subwoofer</option>
                    <option>Midbass</option>
                    <option>Midrange</option>
                    <option>Tweeter</option>
                  </select>
                </div>
                <div>
                  <span style={{ fontSize: '10px', color: '#aaa' }}>Min (ms)</span>
                  <input type="number" className="dark-input" style={{ width: '100%' }} value={minDelayMs} onChange={(e) => setMinDelayMs(Number(e.target.value))} />
                </div>
                <div>
                  <span style={{ fontSize: '10px', color: '#aaa' }}>Max (ms)</span>
                  <input type="number" className="dark-input" style={{ width: '100%' }} value={maxDelayMs} onChange={(e) => setMaxDelayMs(Number(e.target.value))} />
                </div>
              </div>

              <div style={{ display: 'flex', alignItems: 'center', gap: '10px', marginTop: '4px' }}>
                <label style={{ fontSize: '11px', display: 'flex', alignItems: 'center', gap: '4px' }}>
                  <input type="checkbox" checked={allPassEnabled} onChange={(e) => setAllPassEnabled(e.target.checked)} />
                  All-Pass na Variável
                </label>
                {allPassEnabled && (
                  <>
                    <select className="dark-select" value={allPassOrder} onChange={(e) => setAllPassOrder(Number(e.target.value))}>
                      <option value={1}>1ª Ordem (90°)</option>
                      <option value={2}>2ª Ordem (180°)</option>
                    </select>
                    <input
                      type="number"
                      className="dark-input"
                      style={{ width: '65px' }}
                      value={allPassFreqHz}
                      onChange={(e) => setAllPassFreqHz(Number(e.target.value))}
                      title="Frequência All-Pass (Hz)"
                    />
                    <input
                      type="number"
                      step="0.1"
                      className="dark-input"
                      style={{ width: '55px' }}
                      value={allPassQ}
                      onChange={(e) => setAllPassQ(Number(e.target.value))}
                      title="Q do All-Pass"
                    />
                  </>
                )}
                <div style={{ marginLeft: 'auto', display: 'flex', alignItems: 'center', gap: '4px' }}>
                  <span style={{ fontSize: '10px', color: '#aaa' }}>Rot. Fase (°):</span>
                  <input
                    type="number"
                    min={0}
                    max={180}
                    className="dark-input"
                    style={{ width: '55px' }}
                    value={phaseRotationDeg}
                    onChange={(e) => setPhaseRotationDeg(Number(e.target.value))}
                  />
                </div>
              </div>
            </fieldset>

            <button
              className="btn-primary"
              style={{ width: '100%', padding: '8px', backgroundColor: '#00838f', fontWeight: 'bold' }}
              onClick={handleAnalyzeJunction}
              disabled={!mainTraceId || !compareTraceId || isLoading}
            >
              {isLoading ? 'Otimizando Soma Complexa & Lóbulo...' : 'Otimizar Junção de Fase & Soma Coerente'}
            </button>
          </>
        )}
      </div>

      {/* Results for Tab 1: Arrival & Envelope */}
      {subTab === 'arrival' && result && (
        <div style={{ display: 'flex', flexDirection: 'column', gap: '10px' }}>
          {result.band?.warning && (
            <div style={{ backgroundColor: 'rgba(255,152,0,0.15)', border: '1px solid #ff9800', color: '#ffcc80', padding: '8px', borderRadius: 4, fontSize: 11 }}>
              ⚠ {result.band.warning}
            </div>
          )}

          {/* Detailed Metrics Table */}
          <div style={{ backgroundColor: '#161616', border: '1px solid #333', borderRadius: 4, padding: '10px', fontSize: '11px' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '6px' }}>
              <strong style={{ color: '#00bcd4' }}>
                Banda Ativa: {result.band?.mode} ({result.band?.lowHz} – {result.band?.highHz} Hz • Centro {result.band?.centerHz} Hz)
              </strong>
              <span style={{ color: '#888' }}>c = 343.2 m/s (20°C)</span>
            </div>

            <table style={{ width: '100%', borderCollapse: 'collapse', fontFamily: 'monospace', fontSize: '11px' }}>
              <thead>
                <tr style={{ borderBottom: '1px solid #333', color: '#888', textAlign: 'left' }}>
                  <th style={{ padding: '4px' }}>Métrica</th>
                  <th style={{ padding: '4px', color: '#ff9800' }}>Main</th>
                  {result.compare && <th style={{ padding: '4px', color: '#29b6f6' }}>Compare</th>}
                  {result.compare && <th style={{ padding: '4px', color: '#00e676' }}>Δ (Compare - Main)</th>}
                </tr>
              </thead>
              <tbody>
                <tr style={{ borderBottom: '1px solid #222' }}>
                  <td style={{ padding: '4px', color: '#ccc' }}>First Arrival</td>
                  <td style={{ padding: '4px' }}>
                    <strong>{result.main.firstArrivalMs} ms</strong> ({result.main.firstArrivalCm} cm / {result.main.firstArrivalSamples} smp)
                  </td>
                  {result.compare && (
                    <td style={{ padding: '4px' }}>
                      <strong>{result.compare.firstArrivalMs} ms</strong> ({result.compare.firstArrivalCm} cm)
                    </td>
                  )}
                  {result.compare && (
                    <td style={{ padding: '4px', color: '#00e676', fontWeight: 'bold' }}>
                      {result.compare.compareMinusMainArrivalMs > 0 ? '+' : ''}
                      {result.compare.compareMinusMainArrivalMs} ms ({(-result.compare.deltaArrivalCm).toFixed(1)} cm)
                    </td>
                  )}
                </tr>
                <tr style={{ borderBottom: '1px solid #222' }}>
                  <td style={{ padding: '4px', color: '#ccc' }}>Strongest Peak</td>
                  <td style={{ padding: '4px' }}>
                    {result.main.strongestPeakMs} ms ({result.main.strongestPeakCm} cm)
                  </td>
                  {result.compare && (
                    <td style={{ padding: '4px' }}>
                      {result.compare.strongestPeakMs} ms ({result.compare.strongestPeakCm} cm)
                    </td>
                  )}
                  {result.compare && (
                    <td style={{ padding: '4px' }}>
                      {result.compare.compareMinusMainPeakMs > 0 ? '+' : ''}
                      {result.compare.compareMinusMainPeakMs} ms
                    </td>
                  )}
                </tr>
                <tr style={{ borderBottom: '1px solid #222' }}>
                  <td style={{ padding: '4px', color: '#ccc' }}>Energy Onset (Sub)</td>
                  <td style={{ padding: '4px', color: '#8bc34a' }}>
                    {result.main.energyOnsetMs} ms ({result.main.energyOnsetCm} cm)
                  </td>
                  {result.compare && (
                    <td style={{ padding: '4px', color: '#8bc34a' }}>
                      {result.compare.energyOnsetMs} ms ({result.compare.energyOnsetCm} cm)
                    </td>
                  )}
                  {result.compare && (
                    <td style={{ padding: '4px', color: '#8bc34a' }}>
                      {result.compare.compareMinusMainOnsetMs > 0 ? '+' : ''}
                      {result.compare.compareMinusMainOnsetMs} ms
                    </td>
                  )}
                </tr>
                <tr style={{ borderBottom: '1px solid #222' }}>
                  <td style={{ padding: '4px', color: '#ccc' }}>SNR / Confiança</td>
                  <td style={{ padding: '4px' }}>
                    {result.main.snrDb} dB ({result.main.confidence}% {result.main.refinedByPhat ? 'PHAT' : 'Env'})
                  </td>
                  {result.compare && (
                    <td style={{ padding: '4px' }}>
                      {result.compare.snrDb} dB ({result.compare.confidence}% {result.compare.refinedByPhat ? 'PHAT' : 'Env'})
                    </td>
                  )}
                  {result.compare && (
                    <td style={{ padding: '4px' }}>
                      Polaridade:{' '}
                      <strong style={{ color: result.compare.invertPolarity ? '#ff5252' : '#69f0ae' }}>
                        {result.compare.invertPolarity
                          ? `INVERTER 180° (→ ${polarityAdvice.targetLabel})`
                          : 'NORMAL (0°)'}
                      </strong>
                    </td>
                  )}
                </tr>
                <tr>
                  <td style={{ padding: '4px', color: '#ccc' }}>Honesty Probe</td>
                  <td style={{ padding: '4px' }}>{renderBadge(result.main.probeCertificate, result.main.isModalLatch)}</td>
                  {result.compare && (
                    <td style={{ padding: '4px' }}>{renderBadge(result.compare.probeCertificate, result.compare.isModalLatch)}</td>
                  )}
                  {result.compare && (
                    <td style={{ padding: '4px' }}>
                      {(() => {
                        const hasModalLatch = Boolean(result.main?.isModalLatch || result.compare?.isModalLatch);
                        const rawDelta =
                          hasModalLatch && typeof result.compare.deltaEnergyOnsetMs === 'number' && result.compare.deltaEnergyOnsetMs !== 0
                            ? result.compare.deltaEnergyOnsetMs
                            : result.compare.deltaArrivalMs;
                        if (!rawDelta) return null;
                        const refId = rawDelta > 0 ? Number(mainTraceId) : Number(compareTraceId);
                        const targetId = rawDelta > 0 ? Number(compareTraceId) : Number(mainTraceId);
                        const targetLabel = rawDelta > 0 ? 'Compare' : 'Main';
                        const refDelay = simulations[refId] || 0;
                        const targetDelay = Number((refDelay + Math.abs(rawDelta)).toFixed(3));
                        const isApplied = Math.abs((simulations[targetId] || 0) - targetDelay) < 0.005;

                        return (
                          <button
                            onClick={() => {
                              onApplyDelay(targetId, targetDelay);
                            }}
                            title={
                              hasModalLatch
                                ? 'Define o delay de Compare usando o Energy Onset (Sub) em relação ao Main (não acumula cliques repetidos)'
                                : 'Define o delay exato em relação ao canal de referência (não acumula cliques repetidos)'
                            }
                            style={{
                              backgroundColor: isApplied ? '#2e7d32' : '#007ACC',
                              color: '#fff',
                              border: isApplied ? '1px solid #69f0ae' : 'none',
                              borderRadius: 3,
                              padding: '3px 8px',
                              cursor: 'pointer',
                              fontSize: '10px',
                              fontWeight: 'bold'
                            }}
                          >
                            {isApplied
                              ? `✓ Aplicado +${targetDelay.toFixed(2)} ms em ${targetLabel}`
                              : `Aplicar +${Math.abs(rawDelta).toFixed(2)} ms${hasModalLatch ? ' (Onset)' : ''} em ${targetLabel}`}
                          </button>
                        );
                      })()}
                    </td>
                  )}
                </tr>
              </tbody>
            </table>
            {result.compare?.invertPolarity && (
              <div style={{ marginTop: '8px', padding: '6px 8px', backgroundColor: 'rgba(255, 152, 0, 0.14)', border: '1px solid rgba(255, 152, 0, 0.45)', borderRadius: 4, fontSize: '10.5px', color: '#ffe0b2', lineHeight: 1.4 }}>
                <strong>🔄 Qual falante inverter (180°)? → Inverta o {polarityAdvice.targetLabel} ({polarityAdvice.targetName})</strong> e mantenha <strong>{polarityAdvice.keepName}</strong> em 0° Normal.{' '}
                {polarityAdvice.reason}
              </div>
            )}
            {(result.main?.isModalLatch || result.compare?.isModalLatch) && (
              <div style={{ marginTop: '8px', padding: '6px 8px', backgroundColor: 'rgba(244,67,54,0.12)', border: '1px solid rgba(244,67,54,0.4)', borderRadius: 4, fontSize: '10.5px', color: '#ffcdd2', lineHeight: 1.4 }}>
                <strong>💡 O que fazer quando aparece MODAL LATCH?</strong> Em subwoofers e midbass na cabine do carro, o pico da resposta ao impulso costuma refletir a ressonância da cabine ou o atraso de grupo do filtro passa-baixa, e não o início físico do som. O botão acima já usa automaticamente o <strong>Energy Onset (Sub)</strong>; para precisão máxima na transição, use a aba <strong>"2. Junção de Fase & Lóbulo"</strong>.
              </div>
            )}
          </div>

          {/* Bandpass Window Preview Chart */}
          {getBandpassChartOptions() && (
            <div style={{ height: '145px', backgroundColor: '#161616', border: '1px solid #333', borderRadius: 4 }}>
              <ReactECharts option={getBandpassChartOptions()!} style={{ height: '100%', width: '100%' }} notMerge={true} />
            </div>
          )}

          {/* Envelope Around Peak Chart */}
          <div style={{ height: '260px', backgroundColor: '#161616', border: '1px solid #333', borderRadius: 4 }}>
            <ReactECharts option={getEnvelopeOptions()} style={{ height: '100%', width: '100%' }} notMerge={true} />
          </div>
        </div>
      )}

      {/* Results for Tab 2: Junction Phase & Coherent Sum */}
      {subTab === 'junction' && junctionResult && (
        <div style={{ display: 'flex', flexDirection: 'column', gap: '10px' }}>
          <div style={{ backgroundColor: '#161616', border: '1px solid #333', borderRadius: 4, padding: '10px', fontSize: '12px' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '6px' }}>
              <span>Delay Ótimo na Via Variável:</span>
              <strong style={{ color: '#00e676', fontFamily: 'monospace' }}>
                {junctionResult.optimalDelayMs} ms ({junctionResult.optimalDelayCm} cm / {junctionResult.optimalDelaySamples} smp)
              </strong>
            </div>
            <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '6px' }}>
              <span>Polaridade Ótima:</span>
              <strong style={{ color: junctionResult.invertPolarity ? '#ff5252' : '#69f0ae' }}>
                {junctionResult.invertPolarity
                  ? `INVERTIDA 180° (→ Inverter ${polarityAdvice.targetLabel}: ${polarityAdvice.targetName})`
                  : 'NORMAL (0°)'}
              </strong>
            </div>
            <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '6px' }}>
              <span>Perda Média de Soma (SumLoss) / Vale:</span>
              <span style={{ fontFamily: 'monospace', color: '#ccc' }}>
                {junctionResult.lossDb} dB / Dip: {junctionResult.dipDb} dB
              </span>
            </div>
            {junctionResult.invertPolarity && (
              <div style={{ marginBottom: '6px', padding: '6px 8px', backgroundColor: 'rgba(255, 152, 0, 0.14)', border: '1px solid rgba(255, 152, 0, 0.45)', borderRadius: 4, fontSize: '10.5px', color: '#ffe0b2', lineHeight: 1.4 }}>
                <strong>🔄 Qual falante inverter no DSP?</strong> Inverta apenas o <strong>{polarityAdvice.targetLabel} ({polarityAdvice.targetName})</strong> em 180° e mantenha <strong>{polarityAdvice.keepName}</strong> em 0° Normal. {polarityAdvice.reason}
              </div>
            )}
            {junctionResult.junctionPhaseBefore && junctionResult.junctionPhaseAfter && (
              <div style={{ borderTop: '1px solid #2a2a2a', paddingTop: '6px', marginTop: '6px', fontSize: '11px' }}>
                <div style={{ display: 'flex', justifyContent: 'space-between' }}>
                  <span style={{ color: '#aaa' }}>Score de Fase na Junção (Σw·cos Δφ):</span>
                  <span style={{ fontFamily: 'monospace' }}>
                    <span style={{ color: '#ff5252' }}>{((junctionResult.junctionPhaseBefore.score ?? 0) * 100).toFixed(1)}%</span>
                    {' → '}
                    <strong style={{ color: '#00e676' }}>{((junctionResult.junctionPhaseAfter.score ?? 0) * 100).toFixed(1)}%</strong>
                  </span>
                </div>
                <div style={{ display: 'flex', justifyContent: 'space-between', marginTop: '3px' }}>
                  <span style={{ color: '#aaa' }}>Δφ em Fc / Consistência de Fase:</span>
                  <span style={{ fontFamily: 'monospace', color: '#00bcd4' }}>
                    {junctionResult.junctionPhaseAfter.phaseAtCrossoverDeg}° • Consistência {((junctionResult.junctionPhaseAfter.consistency ?? 0) * 100).toFixed(1)}%
                  </span>
                </div>
              </div>
            )}
            <button
              onClick={() => {
                if (compareTraceId) {
                  const refDelay = simulations[Number(mainTraceId)] || 0;
                  onApplyDelay(Number(compareTraceId), Number((refDelay + junctionResult.optimalDelayMs).toFixed(3)));
                }
              }}
              style={{
                width: '100%',
                marginTop: '8px',
                backgroundColor:
                  compareTraceId &&
                  Math.abs((simulations[Number(compareTraceId)] || 0) - ((simulations[Number(mainTraceId)] || 0) + junctionResult.optimalDelayMs)) < 0.005
                    ? '#2e7d32'
                    : '#00838f',
                color: '#fff',
                border: 'none',
                borderRadius: 4,
                padding: '6px',
                fontWeight: 'bold',
                cursor: 'pointer'
              }}
            >
              {compareTraceId &&
              Math.abs((simulations[Number(compareTraceId)] || 0) - ((simulations[Number(mainTraceId)] || 0) + junctionResult.optimalDelayMs)) < 0.005
                ? `✓ Delay Aplicado (${((simulations[Number(mainTraceId)] || 0) + junctionResult.optimalDelayMs).toFixed(2)} ms no Gráfico Principal)`
                : `Aplicar ${junctionResult.optimalDelayMs} ms no Gráfico Principal`}
            </button>
          </div>

          <div style={{ height: '270px', backgroundColor: '#161616', border: '1px solid #333', borderRadius: 4 }}>
            <ReactECharts option={getJunctionSplOptions()} style={{ height: '100%', width: '100%' }} notMerge={true} />
          </div>
        </div>
      )}
    </div>
  );
}
