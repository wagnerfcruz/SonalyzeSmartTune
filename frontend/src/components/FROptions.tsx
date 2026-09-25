import React from 'react';

export function FROptions() {
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: '15px', fontSize: '13px' }}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: '5px' }}>
        <label style={{ fontWeight: 'bold' }}>Smoothing</label>
        <select className="dark-select">
          <option>1/48 octave</option>
          <option>1/24 octave</option>
          <option>1/12 octave</option>
          <option>1/6 octave</option>
          <option>1/3 octave</option>
          <option>Psychoacoustic</option>
          <option>ERB</option>
          <option>No smoothing</option>
        </select>
      </div>

      <div style={{ display: 'flex', flexDirection: 'column', gap: '5px' }}>
        <label style={{ fontWeight: 'bold' }}>Frequency Dependent Window (FDW)</label>
        <label><input type="checkbox" /> Apply FDW</label>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <span>Cycles:</span>
          <input type="number" defaultValue={15} className="dark-input" style={{ width: '60px' }}/>
        </div>
      </div>

      <div style={{ display: 'flex', flexDirection: 'column', gap: '5px' }}>
        <label style={{ fontWeight: 'bold' }}>Ações de Curva</label>
        <button className="btn-secondary">Invert Phase</button>
        <button className="btn-secondary">Vector Average</button>
        <button className="btn-secondary">Trace Arithmetic</button>
      </div>
    </div>
  );
}
