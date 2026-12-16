import { useEffect, useMemo, useRef, useState } from 'react';
import { wizardApi } from '../../api/client';
import type { Capture, Channel, Round, Setup } from '../../api/types';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { pointDescriptions } from '../wizard/pointDescriptions';
import type { PointId } from '../wizard/pointDescriptions';
import { protocolProgress } from '../wizard/protocolProgress';
import { verdictBadge } from '../wizard/verdictBadge';

/** The microphone points of the protocol, in the order the map walks them (Req. 3.3). */
export const POINTS: PointId[] = ['p1', 'p2', 'p3', 'p4', 'p5', 'p6', 'p7', 'p8', 'p9', 'pa1', 'pa2', 'pa3'];

/**
 * The destination an import opens on: the channel and point the protocol says are next, so a valid round opens the import
 * already identified instead of asking the user to pick both. A project with every point approved falls back to the first
 * channel and p1.
 */
export function importDestination(setup: Setup): { channelId: string; pointId: PointId } {
  const next = protocolProgress(setup.car, setup.captures).rows
    .flatMap(row => row.slots.map(slot => ({ channel: row.channel, slot })))
    .find(entry => !entry.slot.approved);
  return {
    channelId: next?.channel.channelId ?? setup.car.channels[0]?.channelId ?? '',
    pointId: next?.slot.pointId ?? 'p1'
  };
}

/**
 * True when the project can receive an imported IR: a round exists to hold it. The round carries its own configuration
 * version, so a project already on v1 can still import into the round its captures belong to — the import is bound to the
 * round, not to the version that happens to be active.
 */
export function canImportRew(setup: Setup): boolean {
  return setup.round !== null;
}

/**
 * "Importar IR do REW" in the Medir area (Req. 7.5): the same `.txt` flow the guided capture uses, reached from the area
 * the user is already in.
 *
 * With a valid round the import opens on the channel and the point the protocol says are next, and the user can pick
 * another pair. Without a v0 the screen guides the declaration instead of importing: an imported IR needs a round, a
 * channel and a point to belong to, and importing one into nothing would leave the session with a capture no round can
 * read.
 */
export function RewImportCard({
  onImported,
  onDeclareBaseline
}: {
  onImported?: (capture: Capture) => void;
  /**
   * Opens the wizard's declaration step, which is the only place a v0 and its round can be created (Req. 3.1). The card
   * used to answer "go back to Ajustar and declare it" in prose, which left the user to find the step themselves; the
   * button calls this and the screen switches area.
   */
  onDeclareBaseline?: () => void;
}) {
  const [setup, setSetup] = useState<Setup | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [channelId, setChannelId] = useState<string>('');
  const [pointId, setPointId] = useState<PointId>('p1');
  const [file, setFile] = useState<File | null>(null);
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<Capture | null>(null);
  const active = useRef<AbortController | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    active.current = controller;
    void wizardApi
      .setup(controller.signal)
      .then(loaded => {
        if (controller.signal.aborted) return;
        setSetup(loaded);
        const destination = importDestination(loaded);
        setChannelId(destination.channelId);
        setPointId(destination.pointId);
      })
      .catch((cause: unknown) => {
        if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : 'O projeto não pôde ser lido.');
      });
    return () => controller.abort();
  }, []);

  const channel: Channel | undefined = useMemo(
    () => setup?.car.channels.find(candidate => candidate.channelId === channelId),
    [setup, channelId]
  );
  const round: Round | null = setup?.round ?? null;

  async function importFile(signal: AbortSignal) {
    if (!channel || !round || !file) return;
    setBusy(true);
    setError(null);
    try {
      const receipt = await wizardApi.importRew(channel, pointId, round, file, signal);
      // The verdict is re-read from the project, exactly as the guided capture does: the quality gates ran on the
      // imported IR and the screen must show their verdict, not the receipt's.
      const current = await wizardApi.setup(signal);
      if (signal.aborted) return;
      setSetup(current);
      const stored = current.captures.find(candidate => candidate.id === receipt.id);
      if (!stored) throw new Error('A rodada mudou. Confira o projeto e o ponto antes de importar novamente.');
      setResult(stored);
      setFile(null);
      onImported?.(stored);
    } catch (cause) {
      if (!signal.aborted) setError(cause instanceof Error ? cause.message : 'A IR não pôde ser importada.');
    } finally {
      if (!signal.aborted) setBusy(false);
    }
  }

  if (!setup) {
    return <Card title="Importar IR do REW" collapsible defaultCollapsed>
      {error ? <p role="alert">{error}</p> : <p role="status">Lendo o projeto…</p>}
    </Card>;
  }

  if (!canImportRew(setup) || !round) {
    return <Card title="Importar IR do REW" collapsible defaultCollapsed>
      <p className="field-hint">
        A importação precisa de uma rodada da v0: a IR entra como a captura de um canal num ponto de microfone, e é a
        rodada que diz a que configuração ela pertence.
      </p>
      <ol className="field-hint">
        <li>Declare a topologia, o perfil e o banco PEQ de cada canal.</li>
        <li>Grave a v0 e a rodada.</li>
        <li>Volte aqui: a importação abre no canal e no ponto que o protocolo aponta.</li>
      </ol>
      {onDeclareBaseline
        ? <Button variant="primary" onClick={onDeclareBaseline}
            title="Abre o assistente na declaração da v0; ao gravá-la, a importação volta identificada.">
            Declarar a v0 e a rodada
          </Button>
        : <p role="status">A declaração da v0 fica em <strong>Ajustar → Assistente de alinhamento</strong>.</p>}
    </Card>;
  }

  const badge = result ? verdictBadge(result.quality) : null;
  return <Card title="Importar IR do REW" collapsible defaultCollapsed>
    <p className="field-hint">
      Importa uma exportação de resposta ao impulso do REW (texto, janela desligada) para a rodada {round.id}.
    </p>
    <div className="inline-row">
      <label className="field">
        <span className="field-label">Canal</span>
        <select className="dark-select" value={channelId} onChange={event => setChannelId(event.target.value)}>
          {setup.car.channels.map(candidate => (
            <option key={candidate.channelId} value={candidate.channelId}>{candidate.displayName}</option>
          ))}
        </select>
      </label>
      <label className="field">
        <span className="field-label">Ponto de microfone</span>
        <select className="dark-select" value={pointId} onChange={event => setPointId(event.target.value as PointId)}>
          {POINTS.map(point => <option key={point} value={point}>{point}</option>)}
        </select>
      </label>
    </div>
    <p className="field-hint">{pointDescriptions[pointId]}</p>
    <label className="field">
      <span className="field-label">IR exportada em texto</span>
      <input type="file" accept=".txt,text/plain" onChange={event => setFile(event.target.files?.[0] ?? null)} />
    </label>
    <Button
      variant="primary"
      disabled={busy || !file || !channel}
      onClick={() => {
        const controller = new AbortController();
        active.current?.abort();
        active.current = controller;
        void importFile(controller.signal);
      }}
    >
      {busy ? 'Importando…' : `Importar para ${channel?.displayName ?? '—'} · ${pointId}`}
    </Button>
    {error && <p role="alert">{error}</p>}
    {result && badge && <p role="status">
      <strong>{result.pointId} </strong><Badge tone={badge.tone}>{badge.label}</Badge>
    </p>}
  </Card>;
}
