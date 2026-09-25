import React from 'react';

export function SplCalibrationDialog() {
  return (
    <div className="winforms-container">
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Fit the acoustic calibrator over the microphone capsule and select the reference level it is set to.</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Reference level</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>⚠ Calibrate at the input gain you measure with, then leave the preamp untouched. A moved gain knob silently invalidates the SPL scale — software cannot detect it.</div>
      <button id="buttonStart" className="btn-secondary">Start calibration</button>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Idle.</div>
      <button id="buttonSave" className="btn-secondary">Save calibration</button>
      <button id="buttonCancel" className="btn-secondary">Cancel</button>
    </div>
  );
}
