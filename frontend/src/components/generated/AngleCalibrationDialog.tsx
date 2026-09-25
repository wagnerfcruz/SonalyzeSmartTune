import React from 'react';

export function AngleCalibrationDialog() {
  return (
    <div className="winforms-container">
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Name</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Derived from</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Angle of incidence</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>degrees off axis (0 = on axis)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Front diameter</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>mm, across the front</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Protection grid</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Model</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Estimated.</div>
      <button id="buttonOk" className="btn-secondary">OK</button>
      <button id="buttonCancel" className="btn-secondary">Cancel</button>
    </div>
  );
}
