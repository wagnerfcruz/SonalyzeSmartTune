import React from 'react';

export function LiveSpectrumOpt() {
  return (
    <div className="winforms-container">
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Mode</div>
      <label>
        <input type="checkbox" id="radioModeTransfer" /> Transfer
      </label>
      <label>
        <input type="checkbox" id="radioModeRta" /> RTA
      </label>
      <label>
        <input type="checkbox" id="radioModeMmm" /> MMM
      </label>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Calibration</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Signal Type</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Sequence Length</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Overlap</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Smoothing</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Window</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Averaging</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Peak Hold</div>
      <label>
        <input type="checkbox" id="checkPeakHold" /> 
      </label>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Coherence</div>
      <label>
        <input type="checkbox" id="checkCoherence" /> 
      </label>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Coherence Limit</div>
      <button id="buttonResetAverage" className="btn-secondary">Reset Average</button>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>dB SPL</div>
      <label>
        <input type="checkbox" id="checkSpl" /> 
      </label>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Slope compensation</div>
      <label>
        <input type="checkbox" id="checkTilt" /> 
      </label>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Curves:</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Main curve</div>
      <label>
        <input type="checkbox" id="checkMainCurve" /> 
      </label>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>RTA (input)</div>
      <label>
        <input type="checkbox" id="checkInputMagnitude" /> 
      </label>
    </div>
  );
}
