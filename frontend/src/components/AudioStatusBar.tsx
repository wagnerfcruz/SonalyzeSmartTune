import type { ActiveAudioSummary } from '../components/AudioSettings';

/** The pre-sweep level reading, shared by the status bar and the measure area. */
export interface LevelMeterState {
  micPeakDbfs: number | null;
  loopbackPeakDbfs: number | null;
  clippingDetected: boolean;
  status: 'idle' | 'ok' | 'hot' | 'clip' | 'low';
  message: string;
  isChecking: boolean;
}

/**
 * The compact audio status (Req. 7.3): which devices are open, the capture rate, whether a loopback channel is armed, and
 * peak meters for the microphone and the loopback.
 *
 * The meters are the point: a clipped loopback makes every curve wrong, so the two bars sit in the header where they are
 * visible from every area, not only from the one that measured.
 */
export function AudioStatusBar({
  summary,
  sampleRate,
  loopbackChannel,
  micChannel,
  level,
}: {
  summary: ActiveAudioSummary;
  sampleRate: number;
  /** Channel index of the loopback, or -1 when none is armed. */
  loopbackChannel: number;
  micChannel: number;
  level: LevelMeterState;
}) {
  return (
    <div className="audio-status-bar" title={level.message}>
      <span className="audio-status-device">
        🎛️ {summary.inName} → {summary.outName}
      </span>
      <span className="audio-status-rate">{sampleRate / 1000} kHz</span>
      <span
        className={`audio-status-loop ${loopbackChannel >= 0 ? 'is-armed' : 'is-missing'}`}
        title={
          loopbackChannel >= 0
            ? 'Loopback presente: a chegada é referenciada à saída, então o tempo medido é o tempo acústico.'
            : 'Sem loopback: a chegada não tem referência e o tempo absoluto não é confiável.'
        }
      >
        {loopbackChannel >= 0 ? `Loopback In ${loopbackChannel + 1}` : '⚠ Sem loopback'}
      </span>
      <PeakMeter label={`Mic In ${micChannel + 1}`} dbfs={level.micPeakDbfs} />
      <PeakMeter
        label={loopbackChannel >= 0 ? `Loop In ${loopbackChannel + 1}` : 'Loop Off'}
        dbfs={level.loopbackPeakDbfs}
      />
    </div>
  );
}

/** One peak meter on the 60 dB scale the sweep lives in; red at the top, amber just below. */
function PeakMeter({ label, dbfs }: { label: string; dbfs: number | null }) {
  const percent = dbfs === null || dbfs <= -60 ? 3 : Math.max(3, Math.min(100, ((dbfs + 60) / 60) * 100));
  const color =
    dbfs === null ? '#475569' : dbfs >= -0.5 ? '#f44336' : dbfs >= -4 ? '#ffb300' : dbfs < -48 ? '#38bdf8' : '#00e676';

  return (
    <span className="audio-status-meter" title={`Pico de ${label}: ${dbfs === null ? 'sem leitura' : `${dbfs.toFixed(1)} dBFS`}`}>
      <span className="audio-status-meter-label">{label}</span>
      <span className="audio-status-meter-track">
        <span className="audio-status-meter-fill" style={{ width: `${percent}%`, backgroundColor: color }} />
      </span>
      <strong style={{ color }}>{dbfs === null ? '—' : dbfs.toFixed(1)}</strong>
    </span>
  );
}
