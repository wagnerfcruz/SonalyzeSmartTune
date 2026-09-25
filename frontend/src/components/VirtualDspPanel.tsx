import React, { useState, useEffect } from 'react';
import type { MeasurementRecord } from '../App';

export function VirtualDspPanel({ 
  history, 
  onSimulateDelay 
}: { 
  history: MeasurementRecord[],
  onSimulateDelay: (traceId: number, delayMs: number) => void
}) {
  const [targetFreq, setTargetFreq] = useState(80);
  const [minDelay, setMinDelay] = useState(-20);
  const [maxDelay, setMaxDelay] = useState(20);
  
  const [varId, setVarId] = useState<number | ''>(history.length > 0 ? history[0].id : '');
  const [fixId, setFixId] = useState<number | ''>(history.length > 1 ? history[1].id : (history.length > 0 ? history[0].id : ''));
  
  const [varRole, setVarRole] = useState("Midbass");
  const [fixRole, setFixRole] = useState("Subwoofer");
  const [filterType, setFilterType] = useState("Linkwitz-Riley 24dB/oct");

  const [isCalculating, setIsCalculating] = useState(false);
  const [result, setResult] = useState<any>(null);
  const [sliderValue, setSliderValue] = useState<number>(0);

  // When result changes, set slider to optimal delay
  useEffect(() => {
      if (result && result.optimalDelayMs !== undefined) {
          setSliderValue(result.optimalDelayMs);
          if (varId) {
             onSimulateDelay(Number(varId), result.optimalDelayMs);
          }
      }
  }, [result]);

  const handleSliderChange = (e: React.ChangeEvent<HTMLInputElement>) => {
      const val = Number(e.target.value);
      setSliderValue(val);
      if (varId) {
          onSimulateDelay(Number(varId), val);
      }
  };

  const handleAlign = async () => {
    if (!varId || !fixId) {
      alert("Please select both a variable and a fixed trace.");
      return;
    }
    
    const varTrace = history.find(h => h.id === Number(varId));
    const fixTrace = history.find(h => h.id === Number(fixId));

    if (!varTrace || !fixTrace) return;
    
    setIsCalculating(true);
    try {
      const response = await fetch('http://localhost:5050/api/VirtualDsp/align', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          VariableImpulse: varTrace.impulse,
          FixedImpulse: fixTrace.impulse,
          SampleRate: 96000,
          MinFrequencyHz: targetFreq * 0.8,
          MaxFrequencyHz: targetFreq * 1.2,
          MinDelayMs: minDelay,
          MaxDelayMs: maxDelay,
          FilterType: filterType,
          FilterFreqHz: targetFreq,
          FixedRole: fixRole,
          VariableRole: varRole
        })
      });
      
      const data = await response.json();
      if (data.success) {
        setResult(data);
      } else {
        alert("Alignment failed: " + data.message);
      }
    } catch (e) {
      console.error(e);
      alert("Error reaching DSP API.");
    }
    setIsCalculating(false);
  };

  return (
    <div className="panel-section" style={{ padding: '15px', width: '100%', backgroundColor: '#1e1e1e' }}>
      <h3 style={{ color: '#007ACC', margin: '0 0 15px 0' }}>Virtual DSP (Auto-Aligner)</h3>
      
      <div className="winforms-container">
        
        <fieldset style={{ marginBottom: '15px' }}>
          <legend>Crossover Details</legend>
          <div style={{ display: "flex", flexDirection: 'column', marginBottom: '8px' }}>
            <span style={{ fontSize: '12px', color: '#aaa', marginBottom: '4px' }}>Filter Type</span>
            <select className="dark-input" value={filterType} onChange={e => setFilterType(e.target.value)}>
                <option>Linkwitz-Riley 12dB/oct</option>
                <option>Linkwitz-Riley 24dB/oct</option>
                <option>Linkwitz-Riley 36dB/oct</option>
                <option>Linkwitz-Riley 48dB/oct</option>
                <option>Butterworth 12dB/oct</option>
                <option>Butterworth 24dB/oct</option>
            </select>
          </div>

          <div style={{ display: "flex", justifyContent: "space-between", marginBottom: '8px', alignItems: 'center' }}>
            <span style={{ fontSize: '12px' }}>Target Freq (Hz)</span>
            <input type="number" value={targetFreq} onChange={e => setTargetFreq(Number(e.target.value))} className="dark-input" style={{ width: "60px" }} />
          </div>
        </fieldset>

        <fieldset style={{ marginBottom: '15px' }}>
          <legend>Junction Traces</legend>
          
          <div style={{ display: "flex", flexDirection: 'column', marginBottom: '10px' }}>
            <div style={{display:'flex', justifyContent:'space-between'}}>
                <span style={{ fontSize: '12px', color: '#aaa', marginBottom: '4px' }}>Fixed Trace</span>
                <select className="dark-input" style={{width:'100px', fontSize:'10px', height:'20px', padding:'0'}} value={fixRole} onChange={e=>setFixRole(e.target.value)}>
                    <option>Subwoofer</option><option>Midbass</option><option>Midrange</option><option>Tweeter</option>
                </select>
            </div>
            <select className="dark-input" value={fixId} onChange={e => setFixId(e.target.value === '' ? '' : Number(e.target.value))}>
                <option value="">-- Select --</option>
                {history.map(h => <option key={h.id} value={h.id}>{h.name}</option>)}
            </select>
          </div>
          
          <div style={{ display: "flex", flexDirection: 'column', marginBottom: '10px' }}>
            <div style={{display:'flex', justifyContent:'space-between'}}>
                <span style={{ fontSize: '12px', color: '#aaa', marginBottom: '4px' }}>Variable Trace</span>
                <select className="dark-input" style={{width:'100px', fontSize:'10px', height:'20px', padding:'0'}} value={varRole} onChange={e=>setVarRole(e.target.value)}>
                    <option>Subwoofer</option><option>Midbass</option><option>Midrange</option><option>Tweeter</option>
                </select>
            </div>
            <select className="dark-input" value={varId} onChange={e => setVarId(e.target.value === '' ? '' : Number(e.target.value))}>
                <option value="">-- Select --</option>
                {history.map(h => <option key={h.id} value={h.id}>{h.name}</option>)}
            </select>
          </div>

          <div style={{ display: "flex", justifyContent: "space-between", marginBottom: '8px', alignItems: 'center' }}>
            <span style={{ fontSize: '12px' }}>Search (ms)</span>
            <div style={{display: 'flex', gap: '5px'}}>
              <input type="number" value={minDelay} onChange={e => setMinDelay(Number(e.target.value))} className="dark-input" style={{ width: "45px" }} />
              <span style={{color: '#666'}}>to</span>
              <input type="number" value={maxDelay} onChange={e => setMaxDelay(Number(e.target.value))} className="dark-input" style={{ width: "45px" }} />
            </div>
          </div>
        </fieldset>

        <button 
          className="btn-primary" 
          style={{ width: '100%', marginTop: '5px', backgroundColor: '#d32f2f' }}
          onClick={handleAlign}
          disabled={isCalculating || history.length < 2}
        >
          {isCalculating ? 'Calculating...' : 'Run Auto Alignment'}
        </button>

        {result && (
          <div style={{ marginTop: '20px', padding: '10px', backgroundColor: '#222', borderRadius: '4px', border: '1px solid #444' }}>
            <h4 style={{ color: '#4CAF50', margin: '0 0 10px 0' }}>Alignment Solved</h4>
            
            <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '5px', fontSize: '13px' }}>
              <span style={{ color: '#aaa' }}>Optimal Delay:</span>
              <strong style={{ color: '#fff' }}>{result.optimalDelayMs} ms</strong>
            </div>
            
            <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '15px', fontSize: '13px' }}>
              <span style={{ color: '#aaa' }}>Polarity:</span>
              <strong style={{ color: result.invertPolarity ? '#ff5252' : '#4CAF50' }}>
                {result.invertPolarity ? 'INVERT (180°)' : 'NORMAL (0°)'}
              </strong>
            </div>
            
            <div style={{ marginBottom: '10px' }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '12px', marginBottom: '4px' }}>
                    <span style={{color:'#aaa'}}>Simulate Delay (ms):</span>
                    <span style={{color:'#fff'}}>{sliderValue.toFixed(3)} ms</span>
                </div>
                <input 
                    type="range" 
                    min={-20} 
                    max={20} 
                    step={0.01} 
                    value={sliderValue} 
                    onChange={handleSliderChange}
                    style={{width: '100%'}}
                />
            </div>

            <hr style={{ borderColor: '#444', margin: '10px 0' }} />
            <div style={{ fontSize: '11px', color: '#888' }}>
                Slide to visually shift the {varRole} trace in the Impulse/Phase graphs.
            </div>
          </div>
        )}
      </div>
    </div>
  );
}
