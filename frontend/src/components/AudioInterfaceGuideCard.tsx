/**
 * Visual Audio Interface Setup Card (inspired by Pro π video_04):
 * Highlights 48 kHz locked sample rate (Nyquist 24 kHz > 20 kHz, 20,8 µs/sample, zero SRC)
 * and compares small live-monitoring buffers (64–128) against 2-channel measurement buffers (512–1024)
 * where reference loopback and microphone share the same buffer so latency cancels out cleanly.
 */
export function AudioInterfaceGuideCard() {
  return (
    <div className="audio-guide-card" role="note" aria-label="Configuração visual recomendada da interface de áudio">
      <div className="audio-guide-head">
        <strong>Configuração da Interface · Regra Prática (2 Canais + Loopback)</strong>
        <span className="audio-guide-badge">48 kHz · 20,8 µs/amostra</span>
      </div>

      <div className="audio-guide-cols">
        <div className="audio-guide-box is-warn">
          <div className="audio-guide-box-title">Buffer Pequeno (64 – 128 amostras)</div>
          <p>Latência 1,3 – 2,7 ms. Indicado só para monitoramento ao vivo; na medição pode gerar clicks/dropouts.</p>
        </div>

        <div className="audio-guide-box is-ok">
          <div className="audio-guide-box-title">✓ Buffer Recomendado (512 – 1024 amostras)</div>
          <p>
            No modo <strong>2 canais (Microfone + Loopback)</strong>, ambos passam pelo mesmo buffer: o atraso se
            <strong> auto-cancela</strong> com 100% de estabilidade e sem clicks.
          </p>
        </div>
      </div>

      <div className="audio-guide-footer">
        <span>✓ <strong>48 kHz fixo</strong> (cobre até 24 kHz &gt; 20 kHz audível)</span>
        <span>⚠️ Evite <strong>Sample Rate Conversion</strong> (mesma placa/clock na entrada e saída)</span>
      </div>
    </div>
  );
}
