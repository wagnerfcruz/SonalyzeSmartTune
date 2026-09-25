import React from 'react';

export function FROptions() {
  return (
    <div className="winforms-container">
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Window mode</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>FDW cycles</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Window</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Tukey Window Right</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Tukey Window Left</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Smoothing (octaves)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Calibration</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Scale</div>
      <label>
        <input type="checkbox" id="radioMagnitudeRelative" /> dBr/dBc
      </label>
      <label>
        <input type="checkbox" id="radioMagnitudeSpl" /> dB SPL
      </label>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Curves:</div>
      <label>
        <input type="checkbox" id="checkBoxShowPrimary" /> Show frequency response
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowCoherence" /> Show γ² (coherence)
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowHd2" /> Show HD2
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowHd3" /> Show HD3
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowHd4" /> Show HD4
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowThdPlusNoise" /> Show THD
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowNoiseFloor" /> Show noise floor
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowArrayAverage" /> Show array average
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowArrayMicrophones" /> Show array microphones
      </label>
      <label>
        <input type="checkbox" id="checkBoxShowArraySpread" /> Show array spread
      </label>
    </div>
  );
}
