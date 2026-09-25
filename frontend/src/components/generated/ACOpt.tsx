import React from 'react';

export function ACOpt() {
  return (
    <div className="winforms-container">
      <div style={{ marginTop: "10px", fontWeight: "bold" }}>Curves:</div>
      <label>
        <input type="checkbox" id="checkBoxShowAutocorrelation" /> Show autocorrelation
      </label>
    </div>
  );
}
