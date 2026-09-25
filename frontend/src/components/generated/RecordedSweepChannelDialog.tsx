import React from 'react';

export function RecordedSweepChannelDialog() {
  return (
    <div className="winforms-container">
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>More than one channel holds this sweep. A track that recorded the sweep itself — a reference or loopback written beside the microphone — matches best of all, and measures as a flat response. Pick the microphone.</div>
      <button id="buttonMeasure" className="btn-secondary">Measure</button>
      <button id="buttonCancel" className="btn-secondary">Cancel</button>
    </div>
  );
}
