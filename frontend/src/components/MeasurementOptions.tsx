/**
 * The sweep fields, in one panel: length, repetitions, level, band and the protection filter. Controlled: every field
 * writes back through its setter, so the Medir area owns the state and this component only renders it.
 */
export function MeasurementOptions({
  sweepLength,
  setSweepLength,
  sweepCount,
  setSweepCount,
  sweepLevelDbfs,
  setSweepLevelDbfs,
  lowFreq,
  setLowFreq,
  highFreq,
  setHighFreq,
  hpfType,
  setHpfType,
  hpfFreq,
  setHpfFreq,
  hpfSlope,
  setHpfSlope
}: {
  sweepLength: string;
  setSweepLength: (value: string) => void;
  sweepCount: number;
  setSweepCount: (value: number) => void;
  sweepLevelDbfs: number;
  setSweepLevelDbfs: (value: number) => void;
  lowFreq: number;
  setLowFreq: (value: number) => void;
  highFreq: number;
  setHighFreq: (value: number) => void;
  hpfType: string;
  setHpfType: (value: string) => void;
  hpfFreq: number;
  setHpfFreq: (value: number) => void;
  hpfSlope: string;
  setHpfSlope: (value: string) => void;
}) {
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: '10px', fontSize: '12px' }}>
      <div style={{ display: 'grid', gridTemplateColumns: '1.2fr 1fr 1.1fr', gap: '8px' }}>
        <div style={{ display: 'flex', flexDirection: 'column', gap: '4px' }}>
          <label style={{ fontWeight: 'bold', color: '#ccc' }}>Comprimento do Sweep</label>
          <select className="dark-select" value={sweepLength} onChange={(e) => setSweepLength(e.target.value)}>
            <option value="131072">131k (2.7s @ 48kHz)</option>
            <option value="262144">256k (5.4s @ 48kHz)</option>
            <option value="524288">512k (10.9s @ 48kHz)</option>
            <option value="1048576">1M (21.8s @ 48kHz)</option>
          </select>
        </div>
        <div style={{ display: 'flex', flexDirection: 'column', gap: '4px' }}>
          <label style={{ fontWeight: 'bold', color: '#ccc' }} title="Volume digital (dBFS) enviado para a placa de som tanto no botão 'Testar Nível' quanto no 'MEDIR CANAL'. 0 dBFS = 100% da escala digital.">
            Volume Sweep (dBFS)
          </label>
          <select className="dark-select" value={sweepLevelDbfs} onChange={(e) => setSweepLevelDbfs(Number(e.target.value))}>
            <option value={0}>0 dBFS (Máximo / Full Scale)</option>
            <option value={-3}>-3 dBFS (Alto)</option>
            <option value={-6}>-6 dBFS (Médio-Alto)</option>
            <option value={-12}>-12 dBFS (Moderado)</option>
            <option value={-18}>-18 dBFS (Baixo)</option>
            <option value={-24}>-24 dBFS (Mínimo / Tweeter)</option>
          </select>
        </div>
        <div style={{ display: 'flex', flexDirection: 'column', gap: '4px' }}>
          <label style={{ fontWeight: 'bold', color: '#ccc' }} title="Com 2 ou 4 varreduras consecutivas, o sistema calcula a Coerência Magnitude-Quadrática (MSC γ²) real entre frames, além de aumentar a relação sinal-ruído.">
            Repetições (MSC γ²)
          </label>
          <select className="dark-select" value={sweepCount} onChange={(e) => setSweepCount(Number(e.target.value))}>
            <option value={1}>1x Sweep (Rápido)</option>
            <option value={2}>2x Sweeps (MSC γ² Real)</option>
            <option value={4}>4x Sweeps (Alta Precisão)</option>
          </select>
        </div>
      </div>

      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
        <div>
          <label style={{ fontWeight: 'bold', color: '#ccc', display: 'block', marginBottom: 3 }}>Freq Inicial (Hz)</label>
          <input type="number" className="dark-input" style={{ width: '100%' }} value={lowFreq} onChange={(e) => setLowFreq(Number(e.target.value))} />
        </div>
        <div>
          <label style={{ fontWeight: 'bold', color: '#ccc', display: 'block', marginBottom: 3 }}>Freq Final (Hz)</label>
          <input type="number" className="dark-input" style={{ width: '100%' }} value={highFreq} onChange={(e) => setHighFreq(Number(e.target.value))} />
        </div>
      </div>

      <div style={{ display: 'grid', gridTemplateColumns: '1.2fr 1fr 1fr', gap: '6px' }}>
        <div>
          <label style={{ fontSize: '11px', color: '#aaa', display: 'block' }}>HPF Protetor (Tweeter)</label>
          <select className="dark-select" style={{ width: '100%' }} value={hpfType} onChange={(e) => setHpfType(e.target.value)}>
            <option value="Off">Desligado</option>
            <option value="Butterworth">Butterworth</option>
            <option value="LinkwitzRiley">Linkwitz-Riley</option>
          </select>
        </div>
        <div>
          <label style={{ fontSize: '11px', color: '#aaa', display: 'block' }}>Corte (Hz)</label>
          <input type="number" className="dark-input" style={{ width: '100%' }} value={hpfFreq} onChange={(e) => setHpfFreq(Number(e.target.value))} />
        </div>
        <div>
          <label style={{ fontSize: '11px', color: '#aaa', display: 'block' }}>Slope</label>
          <select className="dark-select" style={{ width: '100%' }} value={hpfSlope} onChange={(e) => setHpfSlope(e.target.value)}>
            <option value="12">12 dB/oct</option>
            <option value="24">24 dB/oct</option>
            <option value="48">48 dB/oct</option>
          </select>
        </div>
      </div>
    </div>
  );
}
