import React from 'react';

export function WaveAudioBackendPanel() {
  return (
    <div className="winforms-container">
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Playback device</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Recording device</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Wave input channel</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Wave loopback channel</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>-</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Hardware clock</div>
      <button id="buttonDeviceSettings" className="btn-secondary">Open Device Settings</button>
    </div>
  );
}
