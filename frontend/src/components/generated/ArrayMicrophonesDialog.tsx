import React from 'react';

export function ArrayMicrophonesDialog() {
  return (
    <div className="winforms-container">
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Input</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Calibration</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Position</div>
      <button id="buttonAdd" className="btn-secondary">Add</button>
      <button id="buttonUpdate" className="btn-secondary">Update</button>
      <button id="buttonRemove" className="btn-secondary">Remove</button>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Array microphones are further inputs of the SAME interface, recorded through the same sweep and the same loopback. They are averaged into one spatially averaged curve and are never used for timing, so their placement is free — spread them through the listening volume.</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}></div>
      <button id="buttonOk" className="btn-secondary">OK</button>
      <button id="buttonCancel" className="btn-secondary">Cancel</button>
    </div>
  );
}
