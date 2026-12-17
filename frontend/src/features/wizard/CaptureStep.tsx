import { useEffect, useMemo, useRef, useState } from 'react';
import type { MeasurementDto } from '../../measurement/mapping';
import { wizardApi } from '../../api/client';
import type { Capture, Setup } from '../../api/types';
import type { AudioSelection, SweepSettings } from '../../measurement/sweepSettings';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { PolarityPulseTester } from '../../components/PolarityPulseTester';
import { nextCapture } from './nextCapture';
import { MicrophoneGuide } from './MicrophoneGuide';
import { pointDescriptions } from './pointDescriptions';
import type { PointId } from './pointDescriptions';
import type { Progress, Slot } from './protocolProgress';
import { canCapture } from './setup';
import { captureAction, verdictBadge } from './verdictBadge';
import { useWizardRequest } from './useWizardRequest';

type Destination = { channelId: string; pointId: PointId };
export function CaptureStep({ setup, progress, confirmed, audio, settings, refresh, onMeasured }: {
  setup: Setup; progress: Progress; confirmed: boolean; audio: AudioSelection; settings: SweepSettings;
  refresh: (state: Setup) => void; onMeasured: (dto: MeasurementDto) => void;
}) {
  const [selected, setSelected] = useState<Destination | null>(null);
  const [resultId, setResultId] = useState<string | null>(null);
  const [importing, setImporting] = useState(false);
  const [file, setFile] = useState<File | null>(null);
  const [polarityResult, setPolarityResult] = useState<'Positive' | 'Negative' | null>(null);
  const { busy, error, run } = useWizardRequest();
  const next = useMemo(() => nextCapture(progress), [progress]);
  const slot = progress.rows.find(r => r.channel.channelId === selected?.channelId)?.slots.find(s => s.pointId === selected.pointId) ?? next;
  const result = setup.captures.find(c => c.id === resultId) ?? slot?.latest;
  const ready = canCapture(setup, confirmed);
  const captureRef = useRef<() => void>(() => {});

  function select(s: Slot) {
    setSelected({ channelId: s.channel.channelId, pointId: s.pointId });
    setResultId(s.latest?.id ?? null);
    setFile(null);
  }
  async function capture(signal: AbortSignal) {
    if (!slot || !ready || !setup.round || (importing && !file)) return;
    const { channel, pointId } = slot;
    const receipt = importing
      ? await wizardApi.importRew(channel, pointId, setup.round, file!, signal)
      : await wizardApi.measure(channel, pointId, setup.round, audio, settings, signal);
    const current = await wizardApi.setup(signal);
    if (signal.aborted) return;
    refresh(current);
    const stored = current.captures.find(c => c.id === receipt.id);
    if (!stored) throw new Error('A rodada mudou. Confira o projeto e o ponto antes de medir novamente.');
    setResultId(stored.id);
    setSelected(stored.quality?.overall === 'Failed' ? { channelId: channel.channelId, pointId } : null);
    setFile(null);
    const measurement = 'magnitude' in receipt ? receipt : await wizardApi.measurement(receipt.id, signal);
    if (measurement && !signal.aborted) {
      const polarity = 'polarityEstimate' in measurement ? measurement.polarityEstimate : undefined;
      if (polarity === 'Positive' || polarity === 'Negative') {
        setPolarityResult(polarity);
      }
      onMeasured(measurement);
    }
  }

  captureRef.current = () => {
    if (!slot || !ready || busy || (importing && !file)) return;
    void run(capture);
  };

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.code !== 'Space' || event.repeat) return;
      const target = event.target as HTMLElement | null;
      const tag = target?.tagName;
      if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || tag === 'BUTTON' || target?.isContentEditable) {
        return;
      }
      event.preventDefault();
      captureRef.current();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, []);

  return <>
    {!next && <p role="status">Todos os pontos obrigatórios estão aprovados.</p>}
    {result && <CaptureResult result={result} channel={setup.car.channels.find(ch => ch.channelId === result.channelId)?.displayName} />}
    {slot && <Card title={slot.channel.displayName + ' · ' + slot.pointId}>
      {!importing && <MicrophoneGuide key={slot.pointId} point={slot.pointId} busy={busy} />}
      <fieldset disabled={busy}><legend>Origem da captura</legend>
        <label><input type="radio" checked={!importing} onChange={() => setImporting(false)} /> Captura nativa</label>
        <label><input type="radio" checked={importing} onChange={() => setImporting(true)} /> Importação REW</label>
        {importing ? <>
          <p>Selecione a medição feita neste ponto. {pointDescriptions[slot.pointId]}</p>
          <label>IR exportada em texto<input key={slot.channel.channelId + slot.pointId + String(resultId)} type="file" accept=".txt,text/plain"
            onChange={e => setFile(e.target.files?.[0] ?? null)} /></label>
        </> : <p>Deixe somente a saída {slot.channel.dspOutput} do DSP aberta para medir {slot.channel.displayName}.</p>}
      </fieldset>
      <div className="capture-actions-row">
        <Button variant="primary" disabled={busy || !ready || (importing && !file)} onClick={() => void run(capture)}>
          {busy ? 'Aguarde…' : captureAction(slot.latest?.quality, importing)}
        </Button>
        {!importing && <span className="capture-shortcut-hint">Atalho: pressione Space para capturar</span>}
      </div>
      {!importing && <PolarityPulseTester externalPolarity={polarityResult} />}
    </Card>}
    {error && <p role="alert">{error}</p>}
    <div className="wizard-grid">
      {progress.rows.map(row => <Card key={row.channel.channelId} title={row.channel.displayName}
        actions={<Badge>{row.done} de {row.required}</Badge>}>
        <div className="wizard-points">{row.slots.map(s => {
          const badge = verdictBadge(s.latest?.quality ?? null);
          const current = slot?.channel.channelId === row.channel.channelId && slot.pointId === s.pointId;
          return <button type="button" key={s.pointId} aria-pressed={current} disabled={busy} onClick={() => select(s)}
            title={pointDescriptions[s.pointId]}>{s.pointId} {s.optional && '· opcional'}
            {s.latest && <Badge tone={badge.tone}>{badge.label}</Badge>}
          </button>;
        })}</div>
      </Card>)}
    </div>
    <Button disabled={busy} onClick={() => void run(async signal => {
      const current = await wizardApi.setup(signal);
      if (!signal.aborted) refresh(current);
    })}>Atualizar vereditos</Button>
  </>;
}

function CaptureResult({ result, channel }: { result: Capture; channel?: string }) {
  const badge = verdictBadge(result.quality);
  return <div role="status"><strong>{channel} · {result.pointId} </strong><Badge tone={badge.tone}>{badge.label}</Badge>
    {result.quality ? <ul>{result.quality.checks.map(check => <li key={check.code}>{check.message}</li>)}</ul> :
      <p>A captura foi gravada. O portão de qualidade ainda não forneceu o veredito.</p>}
  </div>;
}
