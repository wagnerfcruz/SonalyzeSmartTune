import React, { useState } from 'react';
import type { MeasurementRecord } from '../App';

export function AutomatedAlignmentStudio({ 
  history, 
  onApplyDelay, 
  simulations 
}: { 
  history: MeasurementRecord[],
  onApplyDelay: (traceId: number, delayMs: number) => void,
  simulations: Record<number, number>
}) {
  const [slots, setSlots] = useState({
    tweeterL: '', midrangeL: '', midbassL: '',
    tweeterR: '', midrangeR: '', midbassR: '',
    subwoofer: ''
  });
  const [chainResult, setChainResult] = useState<any>(null);
  const [isProcessing, setIsProcessing] = useState(false);

  const handleSlotChange = (role: string, id: string) => {
    setSlots(prev => ({ ...prev, [role]: id }));
  };

  const runAnalysis = async (mainTrace: MeasurementRecord, compareTrace: MeasurementRecord) => {
    const res = await fetch('http://localhost:5050/api/timealignment/analyze', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          mainImpulseResponse: mainTrace.impulse,
          compareImpulseResponse: compareTrace.impulse,
          mainAbsolutePeakMs: mainTrace.peakMs || 0,
          compareAbsolutePeakMs: compareTrace.peakMs || 0,
          sampleRate: 96000,
          bandMode: "Auto",
        })
    });
    return await res.json();
  };

  const processSideChain = async (side: 'Left' | 'Right', sub: any, mb: any, mid: any, tw: any, logs: any[], suggestedDelays: any, suggestedPolarities: any) => {
      let currentZeroMs = 0;
      let nextAnchor = sub;

      const suffix = side === 'Left' ? 'L' : 'R';

      // 1. Anchor -> Midbass
      if (nextAnchor && mb) {
          logs.push({ step: `Sub ↔ Midbass ${side}`, text: `Analyzing acoustic crossover...` });
          const res = await runAnalysis(nextAnchor, mb);
          if (res.success && res.compare) {
              const delta = res.compare.firstArrivalMs - res.main.firstArrivalMs; 
              const delay = Math.max(0, res.main.firstArrivalMs - res.compare.firstArrivalMs);
              currentZeroMs += delay;
              suggestedDelays[`midbass${suffix}`] = currentZeroMs;
              suggestedPolarities[`midbass${suffix}`] = res.compare.invertPolarity;
              logs.push({ step: `Sub ↔ Midbass ${side}`, text: `Midbass arrives ${Math.abs(delta).toFixed(3)}ms ${delta < 0 ? 'BEFORE' : 'AFTER'} Subwoofer. Added ${delay.toFixed(3)}ms.` });
              nextAnchor = mb;
          } else {
              logs.push({ step: `Sub ↔ Midbass ${side}`, text: `FAILED: Signal too poor or modal latch detected.` });
          }
      }

      // 2. Anchor -> Midrange
      if (nextAnchor && mid) {
          const anchorName = nextAnchor === sub ? "Subwoofer" : `Midbass ${side}`;
          logs.push({ step: `${anchorName} ↔ Midrange ${side}`, text: `Analyzing acoustic crossover...` });
          const res = await runAnalysis(nextAnchor, mid);
          if (res.success && res.compare) {
              const delta = res.compare.firstArrivalMs - res.main.firstArrivalMs; 
              const delay = Math.max(0, res.main.firstArrivalMs - res.compare.firstArrivalMs);
              currentZeroMs += delay;
              suggestedDelays[`midrange${suffix}`] = currentZeroMs;
              suggestedPolarities[`midrange${suffix}`] = res.compare.invertPolarity;
              logs.push({ step: `${anchorName} ↔ Midrange ${side}`, text: `Midrange arrives ${Math.abs(delta).toFixed(3)}ms ${delta < 0 ? 'BEFORE' : 'AFTER'} ${anchorName}. Added ${delay.toFixed(3)}ms.` });
              nextAnchor = mid;
          } else {
              logs.push({ step: `${anchorName} ↔ Midrange ${side}`, text: `FAILED: Signal too poor.` });
          }
      }

      // 3. Anchor -> Tweeter
      if (nextAnchor && tw) {
          const anchorName = nextAnchor === sub ? "Subwoofer" : (nextAnchor === mb ? `Midbass ${side}` : `Midrange ${side}`);
          logs.push({ step: `${anchorName} ↔ Tweeter ${side}`, text: `Analyzing acoustic crossover...` });
          const res = await runAnalysis(nextAnchor, tw);
          if (res.success && res.compare) {
              const delta = res.compare.firstArrivalMs - res.main.firstArrivalMs; 
              const delay = Math.max(0, res.main.firstArrivalMs - res.compare.firstArrivalMs);
              currentZeroMs += delay;
              suggestedDelays[`tweeter${suffix}`] = currentZeroMs;
              suggestedPolarities[`tweeter${suffix}`] = res.compare.invertPolarity;
              logs.push({ step: `${anchorName} ↔ Tweeter ${side}`, text: `Tweeter arrives ${Math.abs(delta).toFixed(3)}ms ${delta < 0 ? 'BEFORE' : 'AFTER'} ${anchorName}. Added ${delay.toFixed(3)}ms.` });
          } else {
              logs.push({ step: `${anchorName} ↔ Tweeter ${side}`, text: `FAILED: Signal too poor.` });
          }
      }
  };

  const handleAutoAlign = async () => {
    setIsProcessing(true);
    setChainResult(null);

    try {
      const logs: any[] = [];
      const suggestedDelays: Record<string, number> = {};
      const suggestedPolarities: Record<string, boolean> = {};

      const sub = history.find(h => h.id === Number(slots.subwoofer));
      const mbL = history.find(h => h.id === Number(slots.midbassL));
      const midL = history.find(h => h.id === Number(slots.midrangeL));
      const twL = history.find(h => h.id === Number(slots.tweeterL));
      
      const mbR = history.find(h => h.id === Number(slots.midbassR));
      const midR = history.find(h => h.id === Number(slots.midrangeR));
      const twR = history.find(h => h.id === Number(slots.tweeterR));

      if (sub) {
          suggestedDelays['subwoofer'] = 0.00;
          logs.push({ step: "Anchor", text: "Subwoofer established as Universal Zero (0.00 ms)" });
      }

      // Process Left Side
      if (sub && (mbL || midL || twL)) {
          logs.push({ step: "--- LEFT STAGE ---", text: "Building left array..." });
          await processSideChain('Left', sub, mbL, midL, twL, logs, suggestedDelays, suggestedPolarities);
      }

      // Process Right Side
      if (sub && (mbR || midR || twR)) {
          logs.push({ step: "--- RIGHT STAGE ---", text: "Building right array..." });
          await processSideChain('Right', sub, mbR, midR, twR, logs, suggestedDelays, suggestedPolarities);
      }

      setChainResult({ logs, suggestedDelays, suggestedPolarities });

    } catch (e) {
      console.error(e);
      alert("Error processing the chain.");
    }
    setIsProcessing(false);
  };

  const renderSelect = (label: string, role: string, icon: string) => (
    <div style={{ display: 'flex', flexDirection: 'column', marginBottom: '8px' }}>
      <span style={{fontSize: '11px', color: '#888', marginBottom: '2px'}}>{icon} {label}</span>
      <select 
         className="dark-select" 
         style={{backgroundColor: '#111', border: '1px solid #333', color: '#fff', padding: '6px', fontSize: '12px'}} 
         value={(slots as any)[role]} 
         onChange={e => handleSlotChange(role, e.target.value)}
      >
        <option value="">-- Unassigned --</option>
        {history.map(h => <option key={h.id} value={h.id}>{h.name}</option>)}
      </select>
    </div>
  );

  return (
    <div style={{ display: 'flex', flexDirection: 'column', height: '100%', padding: '10px', overflowY: 'auto' }}>
      
      <div className="winforms-container" style={{ marginBottom: '10px' }}>
        <h3 style={{ margin: '0 0 5px 0', fontSize: '14px', color: '#007ACC' }}>Global Array Topology</h3>
        <div style={{fontSize: '11px', color: '#aaa', marginBottom: '15px', lineHeight: '1.4'}}>
          <b>Goal: Upfront Bass & Dead-Center Stage.</b><br/>
          Map your 3-way/2-way setup. The engine uses the Subwoofer as the absolute anchor to seamlessly stitch the Left and Right stages together across acoustic crossovers.
        </div>
        
        <div style={{ display: 'flex', gap: '15px' }}>
            <div style={{ flex: 1, backgroundColor: '#1a1a1a', padding: '10px', border: '1px solid #333', borderRadius: '4px' }}>
                <h4 style={{ margin: '0 0 10px 0', color: '#ff9800', fontSize: '12px', textAlign: 'center' }}>LEFT STAGE</h4>
                {renderSelect("Tweeter L", "tweeterL", "🔈")}
                {renderSelect("Midrange L", "midrangeL", "🔉")}
                {renderSelect("Midbass L", "midbassL", "🔉")}
            </div>
            <div style={{ flex: 1, backgroundColor: '#1a1a1a', padding: '10px', border: '1px solid #333', borderRadius: '4px' }}>
                <h4 style={{ margin: '0 0 10px 0', color: '#2196f3', fontSize: '12px', textAlign: 'center' }}>RIGHT STAGE</h4>
                {renderSelect("Tweeter R", "tweeterR", "🔈")}
                {renderSelect("Midrange R", "midrangeR", "🔉")}
                {renderSelect("Midbass R", "midbassR", "🔉")}
            </div>
        </div>

        <div style={{ marginTop: '15px', backgroundColor: '#1a1a1a', padding: '10px', border: '1px solid #333', borderRadius: '4px' }}>
            <h4 style={{ margin: '0 0 10px 0', color: '#8bc34a', fontSize: '12px', textAlign: 'center' }}>UNIVERSAL ANCHOR</h4>
            {renderSelect("Subwoofer (Trunk)", "subwoofer", "🔊")}
        </div>

        <button 
           className="winforms-button" 
           style={{width: '100%', marginTop: '15px', backgroundColor: '#007ACC', color: '#fff', border: 'none', padding: '12px', fontWeight: 'bold', fontSize: '14px', borderRadius: '4px'}} 
           onClick={handleAutoAlign} 
           disabled={isProcessing || !slots.subwoofer}
        >
          {isProcessing ? 'Stitching Global Acoustic Phase...' : 'RUN GLOBAL ARRAY ALIGNMENT'}
        </button>
      </div>

      {chainResult && (
        <div className="winforms-container" style={{ flex: 1, display: 'flex', flexDirection: 'column' }}>
          <h3 style={{ margin: '0 0 10px 0', fontSize: '14px', color: '#4caf50' }}>DSP Routing Table</h3>
          
          <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '12px', marginBottom: '15px' }}>
            <thead>
              <tr style={{ borderBottom: '1px solid #444', textAlign: 'left', color: '#aaa', backgroundColor: '#111' }}>
                <th style={{ padding: '6px' }}>Channel</th>
                <th style={{ padding: '6px' }}>Delay (ms)</th>
                <th style={{ padding: '6px' }}>Dist. (cm)</th>
                <th style={{ padding: '6px' }}>Polarity</th>
              </tr>
            </thead>
            <tbody>
              {['tweeterL', 'midrangeL', 'midbassL', 'tweeterR', 'midrangeR', 'midbassR', 'subwoofer'].map(role => {
                 if (chainResult.suggestedDelays[role] === undefined) return null;
                 const delayMs = chainResult.suggestedDelays[role];
                 const isInv = chainResult.suggestedPolarities[role];
                 const distanceCm = delayMs * 34.3; 
                 return (
                 <tr key={role} style={{ borderBottom: '1px solid #222' }}>
                    <td style={{ padding: '6px', color: '#fff', fontWeight: role.includes('sub') ? 'bold' : 'normal' }}>
                       {role.replace('L', ' Left').replace('R', ' Right').toUpperCase()}
                    </td>
                    <td style={{ padding: '6px', color: '#8bc34a', fontWeight: 'bold', fontSize: '14px' }}>{delayMs.toFixed(3)}</td>
                    <td style={{ padding: '6px', color: '#888' }}>{distanceCm.toFixed(1)} cm</td>
                    <td style={{ padding: '6px' }}>
                       {isInv ? (
                           <span style={{ color: '#f44336', fontWeight: 'bold', display: 'flex', alignItems: 'center', gap: '4px' }}><div style={{width:'8px',height:'8px',borderRadius:'50%',backgroundColor:'#f44336'}}></div> Invertido (180°)</span>
                       ) : (
                           <span style={{ color: '#4caf50', display: 'flex', alignItems: 'center', gap: '4px' }}><div style={{width:'8px',height:'8px',borderRadius:'50%',backgroundColor:'#4caf50'}}></div> Normal (0°)</span>
                       )}
                    </td>
                 </tr>
                 );
              })}
            </tbody>
          </table>

          <div style={{ flex: 1, backgroundColor: '#000', padding: '10px', fontFamily: 'monospace', fontSize: '11px', color: '#00ff00', overflowY: 'auto', border: '1px solid #333' }}>
             {chainResult.logs.map((log: any, idx: number) => (
                 <div key={idx} style={{ marginBottom: '6px' }}>
                    {log.step.includes('---') ? (
                        <div style={{ color: '#fff', fontWeight: 'bold', marginTop: '10px' }}>{log.step}</div>
                    ) : (
                        <>
                            <span style={{ color: '#007ACC' }}>[{log.step}]</span> {log.text}
                        </>
                    )}
                 </div>
             ))}
          </div>
        </div>
      )}
    </div>
  );
}
