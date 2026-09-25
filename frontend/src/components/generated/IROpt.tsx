import React from 'react';

export function IROpt() {
  return (
    <div className="winforms-container">
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Length (samples)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Band filter</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Band centre</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Amplitude scale</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Time axis</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Time zero</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>ETC smoothing (ms)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Invert polarity</div>
      <label>
        <input type="checkbox" id="checkInvert" /> 
      </label>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Step against IR peak</div>
      <label>
        <input type="checkbox" id="checkNormalizeStep" /> 
      </label>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Curves:</div>
      <label>
        <input type="checkbox" id="checkBoxShowImpulse" /> Show impulse response
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowEnvelope" /> Show envelope (ETC)
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowStep" /> Show step response
      </label>
    </div>
  );
}
