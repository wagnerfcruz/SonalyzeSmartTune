import React from 'react';

export function WaterfallOptions() {
  return (
    <div className="winforms-container">
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Sample Rate</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Window Samples</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Tukey Window Left</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Tukey Window Right</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Slices</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Step</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Capture Time (ms)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>dB Range</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Smoothing (octaves)</div>
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Offset</div>
    </div>
  );
}
