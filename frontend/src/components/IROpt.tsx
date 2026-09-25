import React from 'react';

export function IROpt() {
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: '15px', fontSize: '13px' }}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: '5px' }}>
        <label style={{ fontWeight: 'bold' }}>Impulse Window</label>
        
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <span>Left Window (ms):</span>
          <input type="number" defaultValue={125} className="dark-input" style={{ width: '60px' }}/>
        </div>
        
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <span>Right Window (ms):</span>
          <input type="number" defaultValue={500} className="dark-input" style={{ width: '60px' }}/>
        </div>

        <label style={{ marginTop: '10px' }}>Window Type</label>
        <select className="dark-select">
          <option>Tukey 0.25</option>
          <option>Hann</option>
          <option>Blackman-Harris</option>
          <option>Rectangular</option>
        </select>
      </div>

      <button className="btn-primary" style={{ marginTop: '10px' }}>Apply Windows</button>
    </div>
  );
}
