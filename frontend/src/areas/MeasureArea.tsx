import { Button } from '../components/ui/Button';
import { Card } from '../components/ui/Card';
import { Badge } from '../components/ui/Badge';
import { MeasurementOptions } from '../components/MeasurementOptions';
import { AudioSettings } from '../components/AudioSettings';
import type { ActiveAudioSummary } from '../components/AudioSettings';
import { CAR_SPEAKER_SEQUENCE } from '../measurement/speakerSequence';
import { FingerprintPanel } from '../features/fingerprint/FingerprintPanel';
import { ProjectCard } from '../features/project/ProjectCard';
import { RewImportCard } from '../features/rew/RewImportCard';
import type { FingerprintCapture, FingerprintFitResult, FingerprintPlan } from '../features/fingerprint/types';
import type { MeasurementRecord } from '../measurement/types';
import type { LevelMeterState } from '../components/AudioStatusBar';
import type { SweepSettings } from '../measurement/sweepSettings';

/**
 * The Medir area (Req. 7.1, 7.2): one primary action, the guided channel sequence, the level reading that protects the
 * sweep, and the list of captures.
 *
 * Everything that is not the primary action lives in a collapsible card, so a first-time user sees "Medir canal" and
 * nothing else competing for the click.
 */
export function MeasureArea({
  history,
  sequenceStepIdx,
  customChannelName,
  autoAdvanceSequence,
  level,
  isMeasuring,
  settings,
  captureSampleRate,
  onCaptureSampleRateChange,
  simRhd,
  onSimRhdChange,
  audio,
  fingerprintApiBase,
  onSelectStep,
  onCustomNameChange,
  onAutoAdvanceChange,
  onChangeSettings,
  onMeasure,
  onCheckLevel,
  onSimulateCar,
  onToggleVisibility,
  onRename,
  onRemove,
  fingerprintPlan,
  fingerprintCaptures,
  onFingerprintMeasure,
  onFingerprintFit,
  onRewImported,
  onDeclareBaseline,
}: {
  history: MeasurementRecord[];
  sequenceStepIdx: number;
  customChannelName: string;
  autoAdvanceSequence: boolean;
  level: LevelMeterState;
  isMeasuring: boolean;
  settings: SweepSettings;
  /** Capture rate of the sweep and of the simulated car. */
  captureSampleRate: number;
  onCaptureSampleRateChange: (rate: number) => void;
  /** Steering side of the synthetic car. */
  simRhd: boolean;
  onSimRhdChange: (enabled: boolean) => void;
  audio: {
    inDevice: number;
    setInDevice: (id: number) => void;
    outDevice: number;
    setOutDevice: (id: number) => void;
    micChan: number;
    setMicChan: (ch: number) => void;
    loopChan: number;
    setLoopChan: (ch: number) => void;
    outChan: number;
    setOutChan: (ch: number) => void;
    onSummaryChange?: (summary: ActiveAudioSummary) => void;
  };
  /** Base URL of the API the fingerprint panel reads its sheet from. */
  fingerprintApiBase: string;
  onSelectStep: (index: number) => void;
  onCustomNameChange: (name: string) => void;
  onAutoAdvanceChange: (enabled: boolean) => void;
  onChangeSettings: (patch: Partial<SweepSettings>) => void;
  onMeasure: () => void;
  onCheckLevel: () => void;
  onSimulateCar: () => void;
  onToggleVisibility: (id: number) => void;
  onRename: (id: number, name: string) => void;
  onRemove: (id: number) => void;
  /** The electrical-fingerprint sheet (Req. 12.1), or null while it loads. */
  fingerprintPlan: FingerprintPlan | null;
  /** The electrical captures taken this session, by sheet entry. */
  fingerprintCaptures: FingerprintCapture[];
  onFingerprintMeasure: (stepId: string) => Promise<void>;
  onFingerprintFit: () => Promise<FingerprintFitResult>;
  /** Called after an IR is imported from the REW, so the shell re-reads the session it shows. */
  onRewImported?: () => void;
  /**
   * Sends the user to the wizard's declaration, which is where a v0 and its round are created (Req. 3.1). The REW import
   * calls it when the project has no round to receive an imported IR.
   */
  onDeclareBaseline?: () => void;
}) {
  const preset = CAR_SPEAKER_SEQUENCE[sequenceStepIdx] ?? CAR_SPEAKER_SEQUENCE[0];
  const protectTweeter = settings.hpfType !== 'Off';

  return (
    <div className="area">
      <header className="area-header">
        <div>
          <h2 className="area-title">Medir</h2>
          <p className="area-purpose">Capture cada via com o loopback, conferindo nível, coerência e chegada.</p>
        </div>
        <div className="area-primary">
          <Button variant="primary" onClick={onMeasure} disabled={isMeasuring} title="Dispara o sweep exponencial na saída escolhida e mede a resposta ao impulso com referência de loopback.">
            {isMeasuring ? '⏳ Medindo…' : '▶ Medir canal'}
          </Button>
          <Button onClick={onCheckLevel} disabled={isMeasuring || level.isChecking} title="Toca um pulso curto no mesmo volume do sweep, para validar o ganho sem clipar.">
            {level.isChecking ? 'Lendo…' : 'Testar nível'}
          </Button>
        </div>
      </header>

      <div className="area-body">
        <div className="area-column">
          <Card
            title="Sequência guiada"
            actions={
              <label className="inline-toggle" title="Avança para o próximo alto-falante da lista após cada medição concluída.">
                <input
                  type="checkbox"
                  checked={autoAdvanceSequence}
                  onChange={(e) => onAutoAdvanceChange(e.target.checked)}
                />
                Auto-avançar
              </label>
            }
          >
            <label className="field">
              <span className="field-label">Canal a medir</span>
              <select
                className="dark-select"
                value={sequenceStepIdx}
                onChange={(e) => onSelectStep(Number(e.target.value))}
              >
                {CAR_SPEAKER_SEQUENCE.map((step, idx) => (
                  <option key={step.id} value={idx}>
                    {step.label}
                  </option>
                ))}
              </select>
            </label>

            <label className="field">
              <span className="field-label">Nome da medição</span>
              <input
                type="text"
                className="dark-input"
                value={customChannelName}
                placeholder="Nome do canal a medir…"
                onChange={(e) => onCustomNameChange(e.target.value)}
              />
            </label>

            <p className="field-hint">{preset.tip}</p>

            <div className="inline-row">
              <Badge tone={protectTweeter ? 'ok' : 'neutral'} title="HPF de proteção aplicado ao sweep. Sem ele, um tweeter pode ser danificado.">
                🛡️ Proteção do tweeter: {protectTweeter ? `ligada em ${settings.hpfFreq} Hz` : 'desligada'}
              </Badge>
              <Button
                variant="ghost"
                onClick={() =>
                  onChangeSettings(
                    protectTweeter
                      ? { hpfType: 'Off' }
                      : { hpfType: 'Butterworth', hpfFreq: settings.hpfFreq < 500 ? 1200 : settings.hpfFreq }
                  )
                }
                title={protectTweeter ? 'Desligar a proteção HPF no sweep.' : 'Ligar a proteção HPF para não danificar o tweeter durante o sweep.'}
              >
                {protectTweeter ? 'Desligar HPF' : 'Ligar HPF'}
              </Button>
            </div>
          </Card>

          <Card
            title="Captura"
            collapsible
            defaultCollapsed
          >
            <MeasurementOptions
              {...settings}
              setSweepLength={(value: string) => onChangeSettings({ sweepLength: value })}
              setSweepCount={(value: number) => onChangeSettings({ sweepCount: value })}
              setSweepLevelDbfs={(value: number) => onChangeSettings({ sweepLevelDbfs: value })}
              setLowFreq={(value: number) => onChangeSettings({ lowFreq: value })}
              setHighFreq={(value: number) => onChangeSettings({ highFreq: value })}
              setHpfType={(value: string) => onChangeSettings({ hpfType: value })}
              setHpfFreq={(value: number) => onChangeSettings({ hpfFreq: value })}
              setHpfSlope={(value: string) => onChangeSettings({ hpfSlope: value })}
            />
          </Card>

          <RewImportCard
            onImported={() => onRewImported?.()}
            onDeclareBaseline={onDeclareBaseline}
          />

          <ProjectCard onOpened={() => onRewImported?.()} />

          <FingerprintPanel
            apiBase={fingerprintApiBase}
            plan={fingerprintPlan}
            captures={fingerprintCaptures}
            onMeasure={onFingerprintMeasure}
            onFit={onFingerprintFit}
            isBusy={isMeasuring}
          />

          <Card title="Interface de áudio" collapsible defaultCollapsed>
            <AudioSettings {...audio} />
          </Card>

          <Card title="Sem hardware" collapsible defaultCollapsed>
            <p className="field-hint">
              Carrega o carro virtual de 10 canais, com reflexões, coerência e fase, para estudar o fluxo sem ligar
              microfone.
            </p>
            <div className="inline-row">
              <label className="field-inline" title="Taxa de amostragem da captura e da simulação.">
                <span>Taxa</span>
                <select
                  className="dark-select"
                  value={captureSampleRate}
                  onChange={(e) => onCaptureSampleRateChange(Number(e.target.value))}
                >
                  <option value={48000}>48 kHz</option>
                  <option value={96000}>96 kHz</option>
                  <option value={192000}>192 kHz</option>
                </select>
              </label>
              <label
                className="inline-toggle"
                title="Inverte a geometria do motorista para carros com volante à direita (RHD)."
              >
                <input type="checkbox" checked={simRhd} onChange={(e) => onSimRhdChange(e.target.checked)} />
                Volante à direita (RHD)
              </label>
            </div>
            <Button onClick={onSimulateCar} disabled={isMeasuring}>
              🧪 Abrir demonstração de 10 canais
            </Button>
          </Card>
        </div>

        <div className="area-column area-column-wide">
          <Card
            title={`Canais medidos (${history.length})`}
            actions={
              history.length > 0 ? (
                <Button
                  variant="ghost"
                  onClick={() => {
                    const allVisible = history.every((h) => h.visible);
                    history.forEach((h) => {
                      if (h.visible === allVisible) {
                        onToggleVisibility(h.id);
                      }
                    });
                  }}
                >
                  Mostrar/ocultar todos
                </Button>
              ) : undefined
            }
          >
            {history.length === 0 ? (
              <p className="field-hint">
                Nenhuma medição ainda. Conecte a interface com loopback e clique em <strong>Medir canal</strong>, ou abra
                a demonstração sintética.
              </p>
            ) : (
              <ul className="trace-list">
                {history.map((h) => (
                  <li key={h.id} className={`trace-item ${h.clippingDetected ? 'is-clipping' : ''}`}>
                    <input type="checkbox" checked={h.visible} onChange={() => onToggleVisibility(h.id)} />
                    <span className="trace-swatch" style={{ backgroundColor: h.color }} />
                    <input
                      type="text"
                      className="trace-name"
                      value={h.name}
                      onChange={(e) => onRename(h.id, e.target.value)}
                    />
                    {h.isSyntheticDemo && <Badge tone="info" title="Canal de demonstração sintética.">DEMO</Badge>}
                    {h.clippingDetected && <Badge tone="fail" title="A captura clipou: o nível precisa descer.">clip</Badge>}
                    <span className="trace-meta">
                      Voo {h.peakMs.toFixed(2)} ms ·{' '}
                      {((h.acousticDistanceMeters || h.peakMs * 0.3432) * 100).toFixed(0)} cm
                    </span>
                    <Button variant="ghost" onClick={() => onRemove(h.id)} title="Remover este canal da sessão.">
                      ✕
                    </Button>
                    {h.qualityWarnings && h.qualityWarnings.length > 0 && (
                      <ul className="trace-warnings">
                        {h.qualityWarnings.map((warning, index) => (
                          <li key={index}>⚠️ {warning}</li>
                        ))}
                      </ul>
                    )}
                  </li>
                ))}
              </ul>
            )}
          </Card>
        </div>
      </div>
    </div>
  );
}
