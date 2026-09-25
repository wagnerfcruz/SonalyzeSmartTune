import React from 'react';

export function AudioConfig() {
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: '10px', fontSize: '13px' }}>
      <h4 style={{ margin: '0 0 5px 0', color: '#007ACC' }}>AUDIO DEVICE (MAC)</h4>
      
      <div style={{ display: 'flex', flexDirection: 'column', gap: '4px' }}>
        <label>Motor de Áudio</label>
        <select className="dark-select">
          <option>CoreAudio (PortAudio)</option>
        </select>
      </div>

      <div style={{ display: 'flex', flexDirection: 'column', gap: '4px' }}>
        <label>Dispositivo de Saída (Playback)</label>
        <select className="dark-select">
          <option>MacBook Pro Speakers</option>
          <option>External DAC (USB)</option>
        </select>
      </div>

      <div style={{ display: 'flex', flexDirection: 'column', gap: '4px' }}>
        <label>Dispositivo de Entrada (Capture)</label>
        <select className="dark-select">
          <option>MacBook Pro Microphone</option>
          <option>Focusrite USB ASIO</option>
        </select>
      </div>

      <div style={{ display: 'flex', flexDirection: 'column', gap: '4px' }}>
        <label>Canal de Referência (Loopback)</label>
        <select className="dark-select">
          <option>Nenhum (Tempo Relativo)</option>
          <option>Input Channel 2 (Loopback)</option>
        </select>
      </div>

      <hr style={{ borderColor: '#333', width: '100%', margin: '10px 0' }} />

      <h4 style={{ margin: '0 0 5px 0', color: '#007ACC' }}>SINAL DE TESTE</h4>
      <div style={{ display: 'flex', flexDirection: 'column', gap: '4px' }}>
        <label>Tipo de Sinal</label>
        <select className="dark-select">
          <option>Exponential Sine Sweep (Log)</option>
          <option>Pink Noise</option>
        </select>
      </div>
      <div style={{ display: 'flex', gap: '10px' }}>
        <div style={{ flex: 1 }}>
          <label>Sweep Length</label>
          <select className="dark-select"><option>256k</option><option>512k</option></select>
        </div>
        <div style={{ flex: 1 }}>
          <label>Averages</label>
          <select className="dark-select"><option>1</option><option>2</option><option>4</option></select>
        </div>
      </div>
    </div>
  );
}
