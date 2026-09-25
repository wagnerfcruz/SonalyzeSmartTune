import React, { useState, useEffect } from 'react';
import { fetch as tauriFetch } from '@tauri-apps/api/http';

export function AudioSettings({ 
  inDevice, setInDevice, 
  outDevice, setOutDevice, 
  micChan, setMicChan, 
  loopChan, setLoopChan,
  outChan, setOutChan 
}: any) {
  const [devices, setDevices] = useState<{inputs: any[], outputs: any[]}>({ inputs: [], outputs: [] });
  const [loading, setLoading] = useState(true);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [retryCount, setRetryCount] = useState(0);

  const loadDevices = async (isRetry = false, attempt = 1, forceRefresh = false) => {
    if (!isRetry) setLoading(true);
    setErrorMsg(null);
    
    try {
      const url = `http://127.0.0.1:5050/api/audiodevice/devices?cb=${Date.now()}${forceRefresh ? '&refresh=true' : ''}`;
      const response = await tauriFetch(url, {
        method: 'GET',
        timeout: 5
      });

      if (!response.ok) {
        throw new Error(`API returned HTTP ${response.status}`);
      }

      const d: any = response.data;
      if (d && d.success) {
        setDevices(d);
        if (inDevice === -1) {
          const defIn = d.inputs.find((x: any) => x.isDefault);
          if (defIn) setInDevice(defIn.id);
        }
        if (outDevice === -1) {
          const defOut = d.outputs.find((x: any) => x.isDefault);
          if (defOut) setOutDevice(defOut.id);
        }
        setLoading(false);
      } else {
        throw new Error("Invalid format from API");
      }
    } catch (e: any) {
      console.error(e);
      const errMsg = e.message || JSON.stringify(e);
      
      if (attempt < 10 && !forceRefresh) {
        setRetryCount(attempt);
        setTimeout(() => loadDevices(true, attempt + 1, false), 1000);
      } else {
        setErrorMsg(errMsg);
        setLoading(false);
      }
    }
  };

  useEffect(() => {
    loadDevices(false, 1, false);
  }, []);

  const getChannels = (deviceId: number, isInput: boolean) => {
    const list = isInput ? devices.inputs : devices.outputs;
    const dev = list.find(x => x.id === deviceId);
    if (!dev) return [];
    return Array.from({length: dev.maxChannels}, (_, i) => i);
  };

  if (loading) {
    return (
      <div style={{fontSize: '11px', color: '#888', padding: '10px'}}>
        ⏳ Conectando ao Motor DSP... {retryCount > 0 ? `(Tentativa ${retryCount}/10)` : ''}
      </div>
    );
  }

  if (errorMsg) {
    return (
      <div style={{fontSize: '12px', color: '#f44336', padding: '10px', border: '1px solid #f44336', borderRadius: '4px'}}>
        <strong>❌ Erro de Comunicação com a Placa de Som</strong><br/>
        O motor de processamento (Backend) falhou ou não respondeu.<br/>
        <em>Detalhe técnico: {errorMsg}</em>
      </div>
    );
  }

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

        <button 
          className="btn-secondary" 
          style={{marginTop: '15px', width: '100%', fontSize: '11px', padding: '6px', gridColumn: '1 / -1'}}
          onClick={(e) => {
            e.preventDefault();
            loadDevices(false, 1, true); // forceRefresh = true
          }}
        >
          🔄 Refresh Hardware (Rescan USB)
        </button>

      </div>
    </fieldset>
  );
}
