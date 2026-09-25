import React from 'react';

export function MicrophoneCalibrationsDialog() {
  return (
    <div className="winforms-container">
      <button id="buttonAddFile" className="btn-secondary">Add file...</button>
      <button id="buttonAddAngle" className="btn-secondary">Add angle...</button>
      <button id="buttonEdit" className="btn-secondary">Edit...</button>
      <button id="buttonRename" className="btn-secondary">Rename</button>
      <button id="buttonRemove" className="btn-secondary">Remove</button>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>An angle entry is ESTIMATED from the geometry of your microphone and GRAS reference measurements — it is not a measurement of your own microphone off axis.</div>
      <button id="buttonOk" className="btn-secondary">OK</button>
      <button id="buttonCancel" className="btn-secondary">Cancel</button>
    </div>
  );
}
