import React from 'react';

export function MeasurementOptions() {
  return (
    <div className="winforms-container">
      <fieldset>
        <legend></legend>
      </fieldset>
      <button id="buttonSaveSweepFile" className="btn-secondary">Save sweep as WAV...</button>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Actual range</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Per octave (ms)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>High frequency (Hz)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Low frequency (Hz)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>HPF</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Bits</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Sample Rate</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Channel</div>
      <fieldset>
        <legend></legend>
      </fieldset>
      <button id="button1" className="btn-secondary">Apply settings</button>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Audio backend</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Measurements</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Mic calibration 0°</div>
      <button id="buttonCalibration0" className="btn-secondary">Select file...</button>
      <button id="buttonClearCalibration0" className="btn-secondary">X</button>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>More calibrations</div>
      <button id="buttonCalibrationExtra" className="btn-secondary">Manage...</button>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Measure through</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Array microphones</div>
      <button id="buttonArrayMicrophones" className="btn-secondary">None...</button>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>SPL calibration</div>
      <button id="buttonSplCalibration" className="btn-secondary">Calibrate...</button>
      <button id="buttonClearSplCalibration" className="btn-secondary">X</button>
    </div>
  );
}
