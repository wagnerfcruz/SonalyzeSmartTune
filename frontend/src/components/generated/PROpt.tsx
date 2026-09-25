import React from 'react';

export function PROpt() {
  return (
    <div className="winforms-container">
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Gate offset (ms)</div>
      <label>
        <input type="checkbox" id="checkAutoFit" /> Auto
      </label>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Smoothing (octaves)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Reliable from ≈ — Hz</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Right Tukey (ms)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Left Tukey (ms)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Plateau (ms)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>τ (ms)</div>
      <button id="buttonTauSlope" className="btn-secondary">Find τ (slope)</button>
      <button id="buttonTauPeak" className="btn-secondary">Find τ (peak)</button>
      <label>
        <input type="checkbox" id="checkBoxUnwrap" /> 
      </label>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Unwrap</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Curves:</div>
      <label>
        <input type="checkbox" id="checkBoxShowMeasured" /> Show measured phase
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowMinimum" /> Show minimum phase
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowExcess" /> Show excess phase
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowCoherence" /> Show γ² (coherence)
      </label>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Window</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>FDW cycles</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Detrend</div>
    </div>
  );
}
