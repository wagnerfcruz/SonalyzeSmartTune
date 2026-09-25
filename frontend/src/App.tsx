import React, { useState } from 'react'
import ReactECharts from 'echarts-for-react'
import './App.css'

import { AudioSettings } from './components/AudioSettings'
import { MeasurementOptions } from './components/generated/MeasurementOptions'
import { VirtualDspPanel } from './components/VirtualDspPanel'
import { TimeAlignmentPanel } from './components/TimeAlignmentPanel'
import { AutomatedAlignmentStudio } from './components/AutomatedAlignmentStudio'

const MODES = [
  'Measurements', 
  'Micro-Alignment (Pairs)', 
  'Master Auto-Align (Chain)'
];

export type MeasurementRecord = {
  id: number;
  name: string;
  impulse: number[][];
  magnitude: number[][];
  phase: number[][];
  peakMs: number;
  color: string;
  visible: boolean;
};

const COLORS = ['#FF0055', '#00FFDD', '#FFFF00', '#0088FF', '#FF8800'];


  

function App() {
  const [currentMode, setCurrentMode] = useState(MODES[2])
  const [isMeasuring, setIsMeasuring] = useState(false)
  const [measureStatus, setMeasureStatus] = useState('Ready')
  
    const [history, setHistory] = useState<MeasurementRecord[]>([]);
  
  // Audio Settings State
  const [inDevice, setInDevice] = useState(-1);
  const [outDevice, setOutDevice] = useState(-1);
  const [micChan, setMicChan] = useState(0);
  const [loopChan, setLoopChan] = useState(1);
  const [outChan, setOutChan] = useState(0);
  
  const [sweepLength, setSweepLength] = useState("262144");
  const [lowFreq, setLowFreq] = useState(20);
  const [highFreq, setHighFreq] = useState(20000);
  const [hpfType, setHpfType] = useState("Off");
  const [hpfFreq, setHpfFreq] = useState(80);
  const [hpfSlope, setHpfSlope] = useState("24");
  
  // Stores the simulated delay in ms for a given trace ID
  const [simulations, setSimulations] = useState<Record<number, number>>({});

  const startMeasure = async () => {
    setIsMeasuring(true);
    setMeasureStatus('Measuring: Playing Sweep & Capturing Loopback...');
    try {
      const response = await fetch('http://localhost:5050/api/measure', { 
        method: 'POST', 
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          SweepLength: Number(sweepLength),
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
          SampleRate: 96000
        })
      });
      if (!response.ok) throw new Error(`HTTP error! status: ${response.status}`);
      const data = await response.json();
      
      if (data && data.impulse && data.magnitude && data.phase) {
          const newRecord: MeasurementRecord = {
              id: Date.now(),
              name: `Measurement ${history.length + 1}`,
              impulse: data.impulse,
              magnitude: data.magnitude,
              phase: data.phase,
              color: COLORS[history.length % COLORS.length],
              peakMs: data.peakMs,
              visible: true
          };
          setHistory([...history, newRecord]);
          setCurrentMode('Impulse'); 
          setMeasureStatus('Measurement complete. Added to history.');
      } else {
          throw new Error("Invalid data format from API");
      }
    } catch (err) {
      console.error(err);
      setMeasureStatus('Measurement failed. Ensure CoreAudio permissions.');
    }
    setIsMeasuring(false);
  };

  const toggleVisibility = (id: number) => {
      setHistory(history.map(h => h.id === id ? { ...h, visible: !h.visible } : h));
  };

  const handleSimulateDelay = (traceId: number, delayMs: number) => {
      setSimulations(prev => ({ ...prev, [traceId]: delayMs }));
  };

  const getChartOptions = () => {
    let xAxisType = 'value';
    let xAxisName = 'Time (ms)';
    let yAxisName = 'Amplitude (%)';
    
    let seriesList: any[] = [];
    
    let markLine: any = {
        symbol: 'none',
        lineStyle: { type: 'solid', color: '#00ff00', width: 2, opacity: 0.5 },
        data: [{ xAxis: 0, label: { formatter: 't=0 (Loopback)', position: 'insideStartTop', color: '#00ff00' } }]
    };

    if (currentMode === 'Frequency Response') {
      xAxisType = 'log';
      xAxisName = 'Frequency (Hz)';
      yAxisName = 'SPL (dB)';
      markLine = undefined;
      
      history.filter(h => h.visible).forEach(h => {
          seriesList.push({
              name: h.name,
              type: 'line',
              showSymbol: false,
              data: h.magnitude,
              itemStyle: { color: h.color },
              lineStyle: { width: 2 }
          });
      });
    } else if (currentMode === 'Phase') {
      xAxisType = 'log';
      xAxisName = 'Frequency (Hz)';
      yAxisName = 'Phase (Degrees)';
      markLine = undefined;
      
      history.filter(h => h.visible).forEach(h => {
          // If this trace has a simulated delay, we must rotate the phase mathematically
          // deltaPhase = -360 * freq * delayMs / 1000
          const delayMs = simulations[h.id] || 0;
          let phaseData = h.phase;
          
          if (delayMs !== 0) {
             phaseData = h.phase.map(p => {
                 const freq = p[0];
                 const oldPhase = p[1];
                 const phaseShift = -360 * freq * (delayMs / 1000);
                 let newPhase = oldPhase + phaseShift;
                 
                 // Wrap to -180 / +180
                 newPhase = ((newPhase + 180) % 360) - 180;
                 if (newPhase < -180) newPhase += 360;

                 return [freq, newPhase];
             });
          }

          seriesList.push({
              name: h.name,
              type: 'line',
              showSymbol: false,
              data: phaseData,
              itemStyle: { color: h.color },
              lineStyle: { width: 2 }
          });
      });
    } else { // Impulse
      history.filter(h => h.visible).forEach(h => {
          const delayMs = simulations[h.id] || 0;
          
          // Shift the impulse by adding the delay to the X axis (time)
          const impulseData = delayMs === 0 
            ? h.impulse 
            : h.impulse.map(p => [Number((p[0] + delayMs).toFixed(3)), p[1]]);

          seriesList.push({
              name: h.name + (delayMs !== 0 ? ` (+${delayMs}ms)` : ''),
              type: 'line',
              showSymbol: false,
              data: impulseData,
              sampling: 'lttb',
              itemStyle: { color: h.color },
              lineStyle: { width: 1 },
              markLine: seriesList.length === 0 ? markLine : undefined
          });
      });
    }

    return {
      backgroundColor: '#1E1E1E',
      tooltip: { 
        trigger: 'axis', 
        axisPointer: { type: 'cross' }
      },
      legend: {
          textStyle: { color: '#fff' },
          top: '2%'
      },
      grid: { left: '4%', right: '4%', bottom: '8%', top: '12%', containLabel: true },
      xAxis: { 
        type: xAxisType, 
        name: xAxisName,
        nameLocation: 'middle',
        nameGap: 25,
        min: xAxisType === 'log' ? 20 : undefined,
        max: xAxisType === 'log' ? 20000 : undefined,
        axisLine: { lineStyle: { color: '#888' } }, 
        splitLine: { show: true, lineStyle: { color: '#333' } },
        axisLabel: { color: '#aaa' }
      },
      yAxis: { 
        type: 'value', 
        name: yAxisName,
        axisLine: { lineStyle: { color: '#888' } }, 
        splitLine: { show: true, lineStyle: { color: '#333' } },
        axisLabel: { color: '#aaa' }
      },
      dataZoom: [
        { type: 'inside', xAxisIndex: 0 }, 
        { type: 'inside', yAxisIndex: 0 }
      ],
      series: seriesList
    };
  };

  return (
    
      <div className="app-container">
      <div className="top-menu">
        <span className="menu-item">File</span>
        <span className="menu-item">Edit</span>
        <span className="menu-item">View</span>
        <span className="menu-item">Tools</span>
        <span className="menu-item">Help</span>
      </div>

      <div className="toolbar">
        <div className="toolbar-group">
          <button className="btn-primary" onClick={startMeasure} disabled={isMeasuring}>
            {isMeasuring ? '■ STOP MEASURE' : '▶ START MEASURE'}
          </button>
          <button className="btn-secondary">Capture Live</button>
          <button className="btn-secondary">Signal Generator</button>
          <button className="btn-secondary" style={{backgroundColor: '#673ab7', color: 'white'}} onClick={() => {
              const fs = 96000;
              const N = 8192; 
              
              const makeWavelet = (id, name, fc, bw, delayMs, color) => {
                  const impulse = [];
                  const magnitude = [];
                  const phase = [];
                  
                  // In real life, the measurement starts at T=0. 
                  // The peak of the impulse happens exactly at T = delayMs.
                  // Since the frontend slices out [peakMs - 20, peakMs + 20], we just need to provide
                  // an impulse that has its peak at exactly +20ms from index 0 of this array.
                  const peakMs = delayMs;
                  
                  for (let i = 0; i < N; i++) {
                      let tRelMs = (i / fs) * 1000.0;
                      let tCenterMs = 20.0; // We force the peak to be exactly at 20.0ms of the local array 
                      
                      let tShifted = (tRelMs - tCenterMs) / 1000.0; 
                      
                      let env = Math.exp(-Math.pow(tShifted * bw, 2));
                      let val = Math.cos(2 * Math.PI * fc * tShifted) * env;
                      impulse.push([tRelMs - 20.0, val]); // X axis relative to peak
                  }
                  
                  for (let f = 10; f < 20000; f *= 1.2) {
                      magnitude.push([f, -10]);
                      phase.push([f, 0]);
                  }
                  
                  return { id, name, impulse, magnitude, phase, color, peakMs: peakMs, visible: true };
              };

              const sub = makeWavelet(Date.now(), "Subwoofer (70Hz) [2ms delay]", 50, 150, 2.0, "#f44336");
              const mid = makeWavelet(Date.now() + 1, "Midbass (500Hz) [1.6ms delay]", 500, 1500, 1.6, "#ff9800");
              const tw = makeWavelet(Date.now() + 2, "Tweeter (5kHz) [1ms delay]", 5000, 15000, 1.0, "#00bcd4");

              setHistory(prev => [...prev, sub, mid, tw]);
              setMeasureStatus('QA Mock Data injected successfully!');
          }}>Inject QA Mock Data</button>
        </div>
        <div className="toolbar-group">
          <span style={{color: '#888', fontSize: '12px'}}>Mode: Assisted (Automotive)</span>
        </div>
      </div>

      <div className="mode-tabs">
        {MODES.map(mode => (
          <button 
            key={mode} 
            className={`tab ${currentMode === mode ? 'active' : ''}`} 
            onClick={() => setCurrentMode(mode)}
          >
            {mode}
          </button>
        ))}
      </div>

      <div className="main-content">
        
        <div className="panel-left" style={{ display: 'flex', flexDirection: 'column' }}>
          
          <div className="panel-section history-panel">
            <div style={{fontSize: '11px', color: '#ffeb3b', marginBottom: '8px', borderBottom: '1px solid #333', paddingBottom: '5px'}}>Transfer IR Peak Zero Point anchored to Loopback Reference.</div>
            <h3 style={{ margin: '0 0 10px 0', fontSize: '14px', color: '#007ACC' }}>Measurements</h3>
            {history.length === 0 ? (
                <div style={{color: '#666', fontSize: '12px'}}>No measurements yet.</div>
            ) : (
                history.map(h => (
                    <div key={h.id} style={{ display: 'flex', alignItems: 'center', marginBottom: '8px' }}>
                        <input type="checkbox" checked={h.visible} onChange={() => toggleVisibility(h.id)} />
                        <div style={{ width: '12px', height: '12px', backgroundColor: h.color, margin: '0 8px', borderRadius: '50%' }}></div>
                        <input 
                            type="text" 
                            className="dark-input" 
                            style={{ flex: 1, backgroundColor: 'transparent', border: 'none', color: '#fff' }} 
                            value={h.name} 
                            onChange={(e) => setHistory(history.map(item => item.id === h.id ? { ...item, name: e.target.value } : item))} title={`Peak: ${h.peakMs} ms`}
                        />
                    </div>
                ))
            )}
          </div>
          
          <div className="panel-section" style={{ paddingBottom: '0' }}>
             <AudioSettings 
                inDevice={inDevice} setInDevice={setInDevice}
                outDevice={outDevice} setOutDevice={setOutDevice}
                micChan={micChan} setMicChan={setMicChan}
                loopChan={loopChan} setLoopChan={setLoopChan}
                outChan={outChan} setOutChan={setOutChan}
             />
          </div>

          <div className="panel-section" style={{ flex: 1, overflowY: 'auto' }}>
            <h3 style={{ margin: '0 0 10px 0', fontSize: '14px', color: '#007ACC' }}>{currentMode} Settings</h3>
            {currentMode === 'Measurements' && <MeasurementOptions sweepLength={sweepLength} setSweepLength={setSweepLength} lowFreq={lowFreq} setLowFreq={setLowFreq} highFreq={highFreq} setHighFreq={setHighFreq} hpfType={hpfType} setHpfType={setHpfType} hpfFreq={hpfFreq} setHpfFreq={setHpfFreq} hpfSlope={hpfSlope} setHpfSlope={setHpfSlope} />}
            
            {currentMode === 'Micro-Alignment (Pairs)' && <div style={{color:'#888', fontSize:'12px'}}>Utilize the Time Alignment panel on the right to align specific drivers acoustically. Use this for deep inspection of echoes, modal latch, and crossovers.</div>}
            
            {currentMode === 'Master Auto-Align (Chain)' && <div style={{color:'#888', fontSize:'12px'}}>Assign your captured traces to speaker roles to build the entire car's delay tree in one click.</div>}
          </div>
        </div>

        <div className="panel-center">
          {history.length > 0 ? (
            <ReactECharts 
              option={getChartOptions()} 
              style={{ height: '100%', width: '100%' }} 
              opts={{ renderer: 'canvas' }} 
              notMerge={false}
            />
          ) : (
            <div style={{color: '#666', display: 'flex', height: '100%', flexDirection: 'column', justifyContent: 'center', alignItems: 'center'}}>
                <div style={{fontSize: '48px', marginBottom: '20px', color: '#333'}}>∿</div>
                <div>Ready to measure. Hit START MEASURE to begin.</div>
            </div>
          )}
        </div>

        

        {currentMode === 'Master Auto-Align (Chain)' && (
          <div className="panel-right" style={{ width: '400px', minWidth: '400px', flexShrink: 0, backgroundColor: '#1e1e1e', overflowY: 'auto', borderLeft: '1px solid #333' }}>
            <AutomatedAlignmentStudio history={history} onApplyDelay={handleSimulateDelay} simulations={simulations} />
          </div>
        )}
        
        {currentMode === 'Micro-Alignment (Pairs)' && (
          <div className="panel-right" style={{ width: '400px', minWidth: '400px', flexShrink: 0, backgroundColor: '#1e1e1e', overflowY: 'auto', borderLeft: '1px solid #333' }}>
            <TimeAlignmentPanel history={history} onApplyDelay={handleSimulateDelay} simulations={simulations} />
          </div>
        )}
      </div>

      <div className="status-bar">
        <span>Resonalyze Next (CoreAudio Hybrid)</span>
        <span>{measureStatus}</span>
        <span>96000 Hz • 32-bit Float</span>
      </div>
    </div>
    
  )
}
export default App
