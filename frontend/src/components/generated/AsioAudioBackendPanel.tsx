import React from 'react';

export function AsioAudioBackendPanel() {
  return (
    <div className="winforms-container">
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>ASIO driver</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>ASIO input channel</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>ASIO output channels</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>ASIO loopback channel</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>ASIO sample rate</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>-</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Playback latency</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>-</div>
      <button id="buttonAsioInputProbe" className="btn-secondary">Test ASIO Inputs</button>
      <button id="buttonAsioControlPanel" className="btn-secondary">ASIO Control Panel</button>
    </div>
  );
}
