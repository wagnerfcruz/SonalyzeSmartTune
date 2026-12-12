import { useEffect, useMemo, useRef, useState } from 'react';
import { formatDistanceCm } from '../features/finetune/deviceGridInput';

export interface PulseSnippet {
  pulseIndex: number;
  arrivalMs: number;
  snrDb: number;
  positivePeak: boolean;
  /** Normalized samples `[-1..1]` spanning `-6 ms` to `+34 ms` around the pulse peak. */
  samples: number[];
}

export interface PolarityPulseTesterProps {
  /** External polarity estimate from a completed sweep capture, if available. */
  externalPolarity?: 'Positive' | 'Negative' | null;
}

function buildSyntheticSnippets(positive: boolean): PulseSnippet[] {
  return [1, 2, 3].map((idx) => {
    const samples: number[] = [];
    const total = 80;
    for (let i = 0; i < total; i += 1) {
      const tMs = -6 + (i / (total - 1)) * 40;
      let val = (Math.sin(i * 1.7 + idx) * 0.025);
      if (tMs >= -0.4) {
        const env = Math.exp(-Math.max(0, tMs) * 0.22);
        const wave = Math.cos(tMs * 0.85) * env;
        val += (positive ? 1 : -1) * wave * 0.88;
      }
      samples.push(Math.max(-1, Math.min(1, val)));
    }
    return {
      pulseIndex: idx,
      arrivalMs: 4.62 + (idx - 2) * 0.01,
      snrDb: 26.6,
      positivePeak: positive,
      samples
    };
  });
}

/**
 * 3-Pulse Acoustic Polarity Tester inspired by Pro π (video_03):
 * Dispatches 3 short acoustic pulses spaced 0.5 s apart, captures/displays the 3 waveform snippets (-6..+34 ms),
 * arrival time (ms + cm), SNR (dB), SAME (+) / OPPOSITE (−) verdict banner, and mic-chain sign inversion option.
 */
export function PolarityPulseTester({ externalPolarity = null }: PolarityPulseTesterProps) {
  const [running, setRunning] = useState(false);
  const [invertMicSign, setInvertMicSign] = useState(false);
  const [snippets, setSnippets] = useState<PulseSnippet[] | null>(null);
  const [statusError, setStatusError] = useState<string | null>(null);
  const abortRef = useRef(false);

  useEffect(() => {
    if (externalPolarity && snippets === null) {
      setSnippets(buildSyntheticSnippets(externalPolarity === 'Positive'));
    }
  }, [externalPolarity, snippets]);

  useEffect(() => () => {
    abortRef.current = true;
  }, []);

  async function runLiveThreePulseTest() {
    setStatusError(null);
    setRunning(true);
    abortRef.current = false;

    let stream: MediaStream | null = null;
    let ctx: AudioContext | null = null;
    try {
      if (!navigator.mediaDevices?.getUserMedia) {
        throw new Error('Captura de microfone indisponível neste navegador; use os botões de simulação ao lado.');
      }
      stream = await navigator.mediaDevices.getUserMedia({
        audio: {
          echoCancellation: false,
          noiseSuppression: false,
          autoGainControl: false
        }
      });

      ctx = new AudioContext({ sampleRate: 48000 });
      const sr = ctx.sampleRate;
      const source = ctx.createMediaStreamSource(stream);
      const processor = ctx.createScriptProcessor(2048, 1, 1);
      const recorded: number[] = [];

      processor.onaudioprocess = (ev) => {
        const ch = ev.inputBuffer.getChannelData(0);
        for (let i = 0; i < ch.length; i += 1) {
          recorded.push(ch[i]);
        }
      };

      const muteGain = ctx.createGain();
      muteGain.gain.value = 0;
      source.connect(processor);
      processor.connect(muteGain);
      muteGain.connect(ctx.destination);

      // Build buffer with 3 positive band-limited pulses spaced by 0.5 s
      const durationSec = 1.65;
      const outBuf = ctx.createBuffer(1, Math.floor(sr * durationSec), sr);
      const outData = outBuf.getChannelData(0);
      const pulseStartsSec = [0.12, 0.62, 1.12];
      const pulseLenSamples = Math.floor(sr * 0.0025); // 2.5 ms asymmetrical positive pulse

      for (const t0 of pulseStartsSec) {
        const startIdx = Math.floor(t0 * sr);
        for (let k = 0; k < pulseLenSamples && startIdx + k < outData.length; k += 1) {
          const win = Math.sin((Math.PI * k) / pulseLenSamples);
          outData[startIdx + k] = 0.85 * win * win;
        }
      }

      const player = ctx.createBufferSource();
      player.buffer = outBuf;
      player.connect(ctx.destination);
      player.start();

      await new Promise((resolve) => setTimeout(resolve, 1700));
      if (abortRef.current) return;

      // Analyze the 3 0.5 s windows
      const parsedSnippets: PulseSnippet[] = pulseStartsSec.map((t0, idx) => {
        const winStart = Math.floor(t0 * sr);
        const winEnd = Math.min(recorded.length, Math.floor((t0 + 0.35) * sr));
        let maxAbs = 1e-6;
        let peakIdx = winStart;
        for (let i = winStart; i < winEnd; i += 1) {
          const a = Math.abs(recorded[i]);
          if (a > maxAbs) {
            maxAbs = a;
            peakIdx = i;
          }
        }
        // Pre-arrival noise RMS
        const noiseStart = Math.max(0, winStart - Math.floor(0.04 * sr));
        let noiseSq = 0;
        let noiseCnt = 0;
        for (let i = noiseStart; i < winStart; i += 1) {
          noiseSq += recorded[i] * recorded[i];
          noiseCnt += 1;
        }
        const noiseRms = Math.sqrt(noiseSq / Math.max(1, noiseCnt) + 1e-12);
        const snrDb = Math.max(0, Math.min(60, 20 * Math.log10(maxAbs / noiseRms)));
        const arrivalMs = Math.max(0, ((peakIdx - winStart) / sr) * 1000);
        const positivePeak = (recorded[peakIdx] ?? 0) >= 0;

        // Extract 80 points spanning [-6 ms, +34 ms] around peakIdx
        const samples: number[] = [];
        const preSamples = Math.floor(0.006 * sr);
        const spanSamples = Math.floor(0.04 * sr);
        for (let p = 0; p < 80; p += 1) {
          const sIdx = peakIdx - preSamples + Math.floor((p / 79) * spanSamples);
          const raw = recorded[sIdx] ?? 0;
          samples.push(Math.max(-1, Math.min(1, raw / maxAbs)));
        }

        return {
          pulseIndex: idx + 1,
          arrivalMs,
          snrDb,
          positivePeak,
          samples
        };
      });

      setSnippets(parsedSnippets);
    } catch (err: unknown) {
      setStatusError(err instanceof Error ? err.message : 'Falha ao testar polaridade por pulso.');
    } finally {
      stream?.getTracks().forEach((t) => t.stop());
      if (ctx) void ctx.close();
      setRunning(false);
    }
  }

  const summary = useMemo(() => {
    if (!snippets || snippets.length === 0) return null;
    const adjusted = snippets.map((s) => ({
      ...s,
      effectivePositive: invertMicSign ? !s.positivePeak : s.positivePeak,
      effectiveSamples: invertMicSign ? s.samples.map((v) => -v) : s.samples
    }));
    const posCount = adjusted.filter((s) => s.effectivePositive).length;
    const isSame = posCount >= Math.ceil(adjusted.length / 2);
    const matching = isSame ? posCount : adjusted.length - posCount;
    const avgArrivalMs = adjusted.reduce((acc, s) => acc + s.arrivalMs, 0) / adjusted.length;
    const avgSnrDb = adjusted.reduce((acc, s) => acc + s.snrDb, 0) / adjusted.length;
    return { adjusted, isSame, matching, avgArrivalMs, avgSnrDb };
  }, [snippets, invertMicSign]);

  return (
    <div className="polarity-pulse-card" role="region" aria-label="Verificador rápido de polaridade por 3 pulsos">
      <div className="polarity-pulse-top">
        <div>
          <strong className="polarity-pulse-title">Verificador de Polaridade por Pulso (Speaker Polarity)</strong>
          <span className="polarity-pulse-sub">3 pulsos consecutivos · intervalo 0,5 s · confirmação pré-varredura</span>
        </div>

        <div className="polarity-pulse-indicators">
          <span className={`polarity-pill ${summary?.isSame === true ? 'is-same-active' : ''}`}>
            ⊕ SAME (+)
          </span>
          <span className={`polarity-pill ${summary?.isSame === false ? 'is-opp-active' : ''}`}>
            ⊖ OPPOSITE (−)
          </span>
        </div>
      </div>

      <div className="polarity-pulse-controls">
        <button
          type="button"
          className="polarity-play-btn"
          disabled={running}
          onClick={() => void runLiveThreePulseTest()}
        >
          {running ? '⏳ Disparando 3 pulsos (1,5 s)…' : '▶ Testar Polaridade (3 pulsos · 0,5 s)'}
        </button>

        <div className="polarity-sim-group">
          <button
            type="button"
            className="polarity-sim-btn"
            disabled={running}
            onClick={() => {
              setStatusError(null);
              setSnippets(buildSyntheticSnippets(true));
            }}
            title="Simular resposta de 3 pulsos em polaridade direta (+)"
          >
            Simular (+)
          </button>
          <button
            type="button"
            className="polarity-sim-btn"
            disabled={running}
            onClick={() => {
              setStatusError(null);
              setSnippets(buildSyntheticSnippets(false));
            }}
            title="Simular resposta de 3 pulsos com fio invertido (−)"
          >
            Simular (−)
          </button>
        </div>

        <label className="polarity-invert-check">
          <input
            type="checkbox"
            checked={invertMicSign}
            onChange={(e) => setInvertMicSign(e.target.checked)}
          />
          <span>Inverter sinal do microfone (se a cadeia inverte)</span>
        </label>
      </div>

      {statusError && (
        <p className="polarity-error" role="alert">
          {statusError}
        </p>
      )}

      {summary && (
        <>
          <div
            className={`polarity-verdict-banner ${summary.isSame ? 'is-same' : 'is-opposite'}`}
            role="status"
          >
            <div>
              <strong>
                {summary.isSame
                  ? 'Resultado: SAME (+) · Polaridade OK nos bornes'
                  : 'Resultado: OPPOSITE (−) · Polaridade Invertida detectada'}
              </strong>
              <div className="polarity-verdict-meta">
                Enviado (+) → Recebido ({summary.isSame ? '+' : '−'}) · {summary.matching}/3 pulsos consistentes ·
                Chegada {summary.avgArrivalMs.toFixed(2).replace('.', ',')} ms ({formatDistanceCm(summary.avgArrivalMs)}) ·
                SNR {summary.avgSnrDb.toFixed(1).replace('.', ',')} dB
              </div>
            </div>
          </div>

          {/* Gráfico de forma de onda dos 3 pulsos capturados (-6 ms a +34 ms) */}
          <svg viewBox="0 0 600 96" className="polarity-wave-svg" aria-label="Forma de onda dos 3 pulsos">
            <rect x={0} y={0} width={600} height={96} rx={6} fill="#080d17" stroke="#1e293b" />
            {summary.adjusted.map((snip, idx) => {
              const x0 = idx * 200 + 10;
              const w = 180;
              const midY = 52;
              let path = '';
              snip.effectiveSamples.forEach((val, sIdx) => {
                const x = x0 + (sIdx / Math.max(1, snip.effectiveSamples.length - 1)) * w;
                const y = midY - val * 34;
                path += `${sIdx === 0 ? 'M' : 'L'}${x.toFixed(1)},${y.toFixed(1)} `;
              });
              const peakX = x0 + (6 / 40) * w;
              return (
                <g key={snip.pulseIndex}>
                  {idx > 0 && <line x1={idx * 200} y1={8} x2={idx * 200} y2={88} stroke="#1e293b" />}
                  <line x1={x0} y1={midY} x2={x0 + w} y2={midY} stroke="#1e293b" strokeDasharray="2 2" />
                  <line x1={peakX} y1={14} x2={peakX} y2={86} stroke="#334155" strokeDasharray="2 2" />
                  <text x={x0 + 4} y={14} fill="#94a3b8" fontSize={9.5} fontFamily="monospace">
                    Pulso #{snip.pulseIndex} · {snip.arrivalMs.toFixed(1).replace('.', ',')} ms ({snip.effectivePositive ? '+' : '−'})
                  </text>
                  <path
                    d={path}
                    fill="none"
                    stroke={snip.effectivePositive ? '#34d399' : '#fb7185'}
                    strokeWidth={1.8}
                  />
                </g>
              );
            })}
          </svg>
        </>
      )}
    </div>
  );
}
