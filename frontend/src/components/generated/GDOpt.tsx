import React from 'react';

export function GDOpt() {
  return (
    <div className="winforms-container">
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Window</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>FDW cycles</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Gate offset (ms)</div>
      <label>
        <input type="checkbox" id="checkAutoFit" /> Auto
      </label>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Smoothing (octaves)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Reliable from ≈ — Hz</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Right Tukey (ms)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Left Tukey (ms)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Plateau (ms)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Curves:</div>
      <label>
        <input type="checkbox" id="checkBoxShowGroupDelay" /> Show group delay
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowMinimumPhaseGroupDelay" /> Show minimum-phase GD
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowExcessGroupDelay" /> Show excess GD
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowCoherence" /> Show γ² (coherence)
      </label>
    </div>
  );
}
