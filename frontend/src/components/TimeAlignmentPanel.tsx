import React, { useState } from 'react';
import ReactECharts from 'echarts-for-react';

export function TimeAlignmentPanel({ history, onApplyDelay, simulations }: any) {
  const [mainTraceId, setMainTraceId] = useState<string>('');
  const [compareTraceId, setCompareTraceId] = useState<string>('');
  const [bandMode, setBandMode] = useState<'Full' | 'Auto' | 'Manual'>('Full');
  const [centerHz, setCenterHz] = useState(1000);
  const [passOctaves, setPassOctaves] = useState(1.0);
  const [fadeOctaves, setFadeOctaves] = useState(0.5);
  const [result, setResult] = useState<any>(null);

  const handleAnalyze = async () => {
    const mainTrace = history.find((h: any) => h.id === Number(mainTraceId));
    const compareTrace = history.find((h: any) => h.id === Number(compareTraceId));
    
    if (!mainTrace) return;

    try {
      const res = await fetch('http://localhost:5050/api/timealignment/analyze', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          mainImpulseResponse: mainTrace.impulse,
          compareImpulseResponse: compareTrace ? compareTrace.impulse : [],
          mainAbsolutePeakMs: mainTrace.peakMs || 0,
          compareAbsolutePeakMs: compareTrace ? compareTrace.peakMs || 0 : 0,
          sampleRate: 96000,
          bandMode: bandMode,
          manualCenterHz: centerHz,
          manualPassOctaves: passOctaves,
          manualFadeOctaves: fadeOctaves,
        })
      });

      const data = await res.json();
      if (data.success) {
        setResult(data);
      } else {
        alert(data.message);
      }
    } catch (e) {
      console.error(e);
    }
  };

  const getEnvelopeOptions = () => {
    if (!result || !result.main) return {};
    
    try {
      const seriesData = [
        {
          name: 'Main Envelope',
          type: 'line',
          showSymbol: false,
          data: result.main.envelope || [],
          lineStyle: { width: 2, color: '#ff9800' }
        },
        {
          name: 'Main Arrival',
          type: 'scatter',
          symbolSize: 10,
          itemStyle: { color: '#f44336' },
          data: [[result.main.firstArrivalMs || 0, 0]]
        },
        {
          name: 'Main Onset',
          type: 'scatter',
          symbol: 'triangle',
          symbolSize: 10,
          itemStyle: { color: '#8bc34a' },
          data: [[result.main.energyOnsetMs || 0, -5]]
        }
      ];

      if (result.compare) {
        seriesData.push({
          name: 'Compare Envelope',
          type: 'line',
          showSymbol: false,
          data: result.compare.envelope || [],
          lineStyle: { width: 2, color: '#2196f3' }
        });
        seriesData.push({
          name: 'Compare Arrival',
          type: 'scatter',
          symbolSize: 10,
          itemStyle: { color: '#00bcd4' },
          data: [[result.compare.firstArrivalMs || 0, 0]]
        });
        seriesData.push({
          name: 'Compare Onset',
          type: 'scatter',
          symbol: 'triangle',
          symbolSize: 10,
          itemStyle: { color: '#4caf50' },
          data: [[result.compare.energyOnsetMs || 0, -5]]
        });
      }

      return {
        title: { text: 'Time Alignment Envelope', left: 'center', textStyle: { color: '#ccc', fontSize: 14 } },
        tooltip: { trigger: 'axis', axisPointer: { type: 'cross' } },
        legend: { bottom: 0, textStyle: { color: '#ccc' } },
        grid: { left: '8%', right: '5%', bottom: '15%', top: '15%' },
        xAxis: {
          type: 'value',
          name: 'ms',
          min: 'dataMin',
          max: 'dataMax',
          axisLabel: { formatter: '{value}' }
        },
        yAxis: {
          type: 'value',
          name: 'dB',
          min: -60,
          max: 0,
          axisLabel: { formatter: '{value}' }
        },
        series: seriesData
      };
    } catch (e) {
      console.error(e);
      return {};
    }
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', height: '100%', padding: '10px', overflowY: 'auto' }}>
      <div className="winforms-container" style={{ marginBottom: '10px' }}>
        <fieldset style={{marginBottom: '10px'}}>
          <legend>Measurements</legend>
          <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '8px' }}>
            <span style={{fontSize: '12px'}}>Source (Main):</span>
            <select className="dark-select" style={{width: '200px'}} value={mainTraceId} onChange={e => setMainTraceId(e.target.value)}>
              <option value="">Select...</option>
              {(history || []).map((h: any) => <option key={h.id} value={h.id}>{h.name}</option>)}
            </select>
          </div>
          <div style={{ display: 'flex', justifyContent: 'space-between' }}>
            <span style={{fontSize: '12px'}}>Compare:</span>
            <select className="dark-select" style={{width: '200px'}} value={compareTraceId} onChange={e => setCompareTraceId(e.target.value)}>
              <option value="">- None -</option>
              {(history || []).map((h: any) => <option key={h.id} value={h.id}>{h.name}</option>)}
            </select>
          </div>
        </fieldset>

        <fieldset style={{marginBottom: '10px'}}>
          <legend>Bandpass Window</legend>
          <div style={{ display: 'flex', flexDirection: 'column', gap: '5px', marginBottom: '10px' }}>
            <label style={{fontSize: '12px', display: 'flex', alignItems: 'center'}}>
              <input type="radio" name="bandmode" checked={bandMode === 'Full'} onChange={() => setBandMode('Full')} style={{marginRight: '5px'}}/>
              Full band (bypass)
            </label>
            <label style={{fontSize: '12px', display: 'flex', alignItems: 'center'}}>
              <input type="radio" name="bandmode" checked={bandMode === 'Auto'} onChange={() => setBandMode('Auto')} style={{marginRight: '5px'}}/>
              Auto band from the driver's response
            </label>
            <label style={{fontSize: '12px', display: 'flex', alignItems: 'center'}}>
              <input type="radio" name="bandmode" checked={bandMode === 'Manual'} onChange={() => setBandMode('Manual')} style={{marginRight: '5px'}}/>
              Manual bandpass window
            </label>
          </div>

          {bandMode === 'Manual' && (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '5px', marginLeft: '20px' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between' }}>
                <span style={{fontSize: '11px'}}>Center frequency, Hz</span>
                <input type="number" className="dark-input" value={centerHz} onChange={e => setCenterHz(Number(e.target.value))} style={{width: '80px', padding: '2px'}}/>
              </div>
              <div style={{ display: 'flex', justifyContent: 'space-between' }}>
                <span style={{fontSize: '11px'}}>Pass width, oct</span>
                <input type="number" className="dark-input" value={passOctaves} onChange={e => setPassOctaves(Number(e.target.value))} style={{width: '80px', padding: '2px'}}/>
              </div>
              <div style={{ display: 'flex', justifyContent: 'space-between' }}>
                <span style={{fontSize: '11px'}}>Fade width, oct</span>
                <input type="number" className="dark-input" value={fadeOctaves} onChange={e => setFadeOctaves(Number(e.target.value))} style={{width: '80px', padding: '2px'}}/>
              </div>
            </div>
          )}
        </fieldset>

        <button className="winforms-button" style={{width: '100%'}} onClick={handleAnalyze} disabled={!mainTraceId}>
          Analyze Time Alignment
        </button>
      </div>

      {result && (() => {
        const mainSimDelay = (simulations && simulations[Number(mainTraceId)]) || 0;
        const compareSimDelay = (simulations && simulations[Number(compareTraceId)]) || 0;
        
        let effectiveDelta = 0;
        let deltaText = "";
        let needsDelayChannel = "";
        let delayAmount = 0;

        // Subwoofer / Energy onset delta (ideal para baixas frequencias)
        let effectiveEnergyDelta = 0;

        if (result.compare) {
           const mainEffectiveArrival = result.main.firstArrivalMs + mainSimDelay;
           const compareEffectiveArrival = result.compare.firstArrivalMs + compareSimDelay;
           effectiveDelta = compareEffectiveArrival - mainEffectiveArrival;
           
           effectiveEnergyDelta = (result.compare.energyOnsetMs + compareSimDelay) - (result.main.energyOnsetMs + mainSimDelay);

           deltaText = effectiveDelta > 0 ? "BEFORE" : "AFTER";
           needsDelayChannel = effectiveDelta > 0 ? "Main" : "Compare";
           delayAmount = Math.abs(effectiveDelta);
        }

        return (
        <div style={{ flex: 1, display: 'flex', flexDirection: 'column', gap: '10px' }}>
          
          <div style={{ backgroundColor: '#1e1e1e', border: '1px solid #333', padding: '15px', fontFamily: 'monospace' }}>
            <h3 style={{color: '#ff9800', marginTop: 0, marginBottom: '5px'}}>Main Source {mainSimDelay !== 0 ? ` (+${mainSimDelay}ms applied)` : ''}</h3>
            <div style={{color: '#ccc', marginBottom: '15px'}}>
              First Arrival: <strong style={{color: '#fff'}}>{(result.main.firstArrivalMs + mainSimDelay).toFixed(3)} ms</strong> 
              {result.main.isModalLatch && <span style={{color: '#f44336', marginLeft: '10px'}}>(⚠ Modal Latch Detected)</span>}<br/>
              Energy Onset (Subwoofers): <strong style={{color: '#8bc34a'}}>{(result.main.energyOnsetMs + mainSimDelay).toFixed(3)} ms</strong> <br/>
              Alignment Confidence: {result.main.confidence}% ({result.main.refinedByPhat ? 'GCC-PHAT' : 'Envelope Fallback'}) <br/>
              Signal-to-Noise: <span style={{color: result.main.snrDb < 12 ? '#f44336' : '#ccc'}}>{result.main.snrDb.toFixed(1)} dB</span> <br/>
              {result.band && (
                <span style={{color: '#aaa', fontSize: '11px'}}>
                  {result.band.shared ? "Shared Auto Band:" : "Auto Band:"} {result.band.lowHz} - {result.band.highHz} Hz
                </span>
              )}
            </div>

            {result.compare && (
              <>
                <h3 style={{color: '#2196f3', marginTop: 0, marginBottom: '5px'}}>Compare Source {compareSimDelay !== 0 ? ` (+${compareSimDelay}ms applied)` : ''}</h3>
                <div style={{color: '#ccc', marginBottom: '15px'}}>
                  First Arrival: <strong style={{color: '#fff'}}>{(result.compare.firstArrivalMs + compareSimDelay).toFixed(3)} ms</strong> 
                  {result.compare.isModalLatch && <span style={{color: '#f44336', marginLeft: '10px'}}>(⚠ Modal Latch Detected)</span>}<br/>
                  Energy Onset: <strong style={{color: '#8bc34a'}}>{(result.compare.energyOnsetMs + compareSimDelay).toFixed(3)} ms</strong> <br/>
                  Alignment Confidence: {result.compare.confidence}% ({result.compare.refinedByPhat ? 'GCC-PHAT' : 'Envelope Fallback'}) <br/>
                  Signal-to-Noise: <span style={{color: result.compare.snrDb < 12 ? '#f44336' : '#ccc'}}>{result.compare.snrDb.toFixed(1)} dB</span>
                </div>

                <div style={{borderTop: '1px solid #444', paddingTop: '10px', display: 'flex', flexDirection: 'column', gap: '10px'}}>
                  <div style={{ display: 'flex', alignItems: 'center', gap: '10px' }}>
                    <div style={{ 
                      width: '20px', height: '20px', borderRadius: '50%', 
                      backgroundColor: Math.abs(effectiveDelta) < 0.05 ? '#4caf50' : (Math.abs(effectiveDelta) < 0.5 ? '#ffeb3b' : '#f44336'),
                      boxShadow: '0 0 10px rgba(0,0,0,0.5)'
                    }}></div>
                    <div style={{fontSize: '14px', color: '#fff'}}>
                      <strong>Main arrives {Math.abs(effectiveDelta).toFixed(3)} ms {deltaText} Compare.</strong>
                    </div>
                  </div>
                  
                  {Math.abs(effectiveDelta) >= 0.05 && (
                      <>
                      <div style={{fontSize: '12px', color: '#aaa'}}>
                        O novo motor utiliza GCC-PHAT com First Arrival (Alta Frequência) ou Energy Onset (Subwoofers) para alinhar a fase.
                        <br/><br/>
                        Atraso sugerido (First Arrival): <strong>{delayAmount.toFixed(3)} ms</strong> no canal <strong>{needsDelayChannel}</strong>.<br/>
                        Atraso sugerido (Energy Onset p/ Subs): <strong>{Math.abs(effectiveEnergyDelta).toFixed(3)} ms</strong> no canal {effectiveEnergyDelta > 0 ? "Main" : "Compare"}.
                      </div>
                      <div style={{ display: 'flex', gap: '10px' }}>
                        <button className="winforms-button" style={{flex: 1, backgroundColor: '#007ACC', color: 'white', border: 'none', padding: '5px', cursor: 'pointer', marginTop: '5px'}} 
                          onClick={() => {
                             if (onApplyDelay) {
                                const targetId = effectiveDelta > 0 ? Number(mainTraceId) : Number(compareTraceId);
                                const currentDelay = simulations[targetId] || 0;
                                onApplyDelay(targetId, currentDelay + delayAmount);
                             }
                          }}>
                          Align by Arrival
                        </button>
                      </div>
                      </>
                  )}
                  {Math.abs(effectiveDelta) < 0.05 && (
                      <div style={{fontSize: '12px', color: '#4caf50'}}>
                         Perfeitamente Alinhado! Os Envelopes estão sobrepostos!
                      </div>
                  )}
                </div>
              </>
            )}
          </div>

          <div style={{ flex: 1, backgroundColor: '#1e1e1e', border: '1px solid #333', padding: '10px', minHeight: '300px' }}>
            <ReactECharts option={getEnvelopeOptions()} style={{ height: '100%', width: '100%' }} notMerge={false} />
          </div>
        </div>
        );
      })()}
    </div>
  );
}
