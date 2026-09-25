import React, { useState, useEffect } from 'react';

export function AudioSettings({ 
  inDevice, setInDevice, 
  outDevice, setOutDevice, 
  micChan, setMicChan, 
  loopChan, setLoopChan,
  outChan, setOutChan 
}: any) {
  const [devices, setDevices] = useState<{inputs: any[], outputs: any[]}>({ inputs: [], outputs: [] });
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    fetch('http://localhost:5050/api/audiodevice/devices')
      .then(r => r.json())
      .then(d => {
        if(d.success) {
          setDevices(d);
          if (inDevice === -1) {
            const defIn = d.inputs.find((x: any) => x.isDefault);
            if (defIn) setInDevice(defIn.id);
          }
          if (outDevice === -1) {
            const defOut = d.outputs.find((x: any) => x.isDefault);
            if (defOut) setOutDevice(defOut.id);
          }
        }
        setLoading(false);
      })
      .catch(e => {
        console.error(e);
        setLoading(false);
      });
  }, []);

  const getChannels = (deviceId: number, isInput: boolean) => {
    const list = isInput ? devices.inputs : devices.outputs;
    const dev = list.find(x => x.id === deviceId);
    if (!dev) return [];
    return Array.from({length: dev.maxChannels}, (_, i) => i);
  };

  if (loading) return <div style={{fontSize: '11px', color: '#888'}}>Loading audio devices...</div>;

  return (
    <fieldset style={{marginBottom: '10px', fontSize: '12px'}}>
      <legend>Audio Device Settings (Mac CoreAudio)</legend>
      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '10px' }}>
        
        {/* Output */}
        <div>
          <div style={{marginBottom: '5px'}}>
            <label style={{display: 'block', color: '#ccc'}}>Playback Device</label>
            <select className="dark-select" style={{width: '100%'}} value={outDevice} onChange={e => setOutDevice(Number(e.target.value))}>
              {devices.outputs.map((o: any) => <option key={o.id} value={o.id}>{o.name}</option>)}
            </select>
          </div>
          <div>
            <label style={{display: 'block', color: '#ccc'}}>Output Channel</label>
            <select className="dark-select" style={{width: '100%'}} value={outChan} onChange={e => setOutChan(Number(e.target.value))}>
              {getChannels(outDevice, false).map(c => <option key={c} value={c}>Output {c + 1}</option>)}
            </select>
          </div>
        </div>

        {/* Input */}
        <div>
          <div style={{marginBottom: '5px'}}>
            <label style={{display: 'block', color: '#ccc'}}>Recording Device</label>
            <select className="dark-select" style={{width: '100%'}} value={inDevice} onChange={e => setInDevice(Number(e.target.value))}>
              {devices.inputs.map((i: any) => <option key={i.id} value={i.id}>{i.name}</option>)}
            </select>
          </div>
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '5px' }}>
            <div>
              <label style={{display: 'block', color: '#ccc'}}>Mic Channel</label>
              <select className="dark-select" style={{width: '100%'}} value={micChan} onChange={e => setMicChan(Number(e.target.value))}>
                {getChannels(inDevice, true).map(c => <option key={c} value={c}>In {c + 1}</option>)}
              </select>
            </div>
            <div>
              <label style={{display: 'block', color: '#ccc'}}>Loopback (Ref)</label>
              <select className="dark-select" style={{width: '100%'}} value={loopChan} onChange={e => setLoopChan(Number(e.target.value))}>
                <option value={-1}>None</option>
                {getChannels(inDevice, true).map(c => <option key={c} value={c}>In {c + 1}</option>)}
              </select>
            </div>
          </div>
        </div>
      </div>
    </fieldset>
  );
}
