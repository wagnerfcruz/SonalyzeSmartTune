import { useEffect, useRef, useState } from 'react';
import { wizardApi } from '../../api/client';
import type { ProjectListing } from '../../api/types';
import { promoteDraftSession, rotateDraftSession } from '../wizard/session';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';

/**
 * The open project's own actions: save it under an identifier, and open one the repository already holds (Req. 4.2, 4.7).
 *
 * The routes existed and nothing reached them, so a user who closed the app lost the project: the captures lived only in
 * the session. The card is where the shell offers the two actions, and it re-reads the listing after a save so the project
 * just written is the one on offer.
 */
export function ProjectCard({ onOpened }: { onOpened?: () => void }) {
  const [projects, setProjects] = useState<ProjectListing[] | null>(null);
  const [projectId, setProjectId] = useState('');
  const [name, setName] = useState('');
  const [selected, setSelected] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [status, setStatus] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  // One request at a time: a new save or open aborts the one it replaced, and unmounting aborts whatever is running.
  const active = useRef<AbortController | null>(null);

  async function refresh(signal: AbortSignal) {
    const listed = await wizardApi.projects(signal);
    if (signal.aborted) return;
    setProjects(listed);
    setSelected(current => (current || listed[0]?.projectId || ''));
  }

  useEffect(() => {
    const controller = new AbortController();
    active.current = controller;
    void refresh(controller.signal).catch((cause: unknown) => {
      if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : 'Os projetos não puderam ser lidos.');
    });
    return () => controller.abort();
  }, []);

  /** Runs one action under the card's own controller, aborting the one it replaced. */
  function start(action: (signal: AbortSignal) => Promise<void>) {
    active.current?.abort();
    const controller = new AbortController();
    active.current = controller;
    void action(controller.signal);
  }

  async function save(signal: AbortSignal) {
    if (!projectId.trim()) return;
    setBusy(true);
    setError(null);
    setStatus(null);
    try {
      const saved = await wizardApi.saveProject(projectId.trim(), name.trim() || null, signal);
      if (signal.aborted) return;
      // The draft the user was working on IS this project now: its wizard session moves to the saved id, so the candidate
      // and the sheet they had reached survive the save. Rotating the draft here threw that work away.
      promoteDraftSession(saved.projectId);
      setStatus(`Projeto ${saved.name} gravado com ${saved.captureCount} captura(s).`);
      await refresh(signal);
    } catch (cause) {
      if (!signal.aborted) setError(cause instanceof Error ? cause.message : 'O projeto não pôde ser gravado.');
    } finally {
      if (!signal.aborted) setBusy(false);
    }
  }

  async function open(signal: AbortSignal) {
    if (!selected) return;
    setBusy(true);
    setError(null);
    setStatus(null);
    try {
      const loaded = await wizardApi.loadProject(selected, signal);
      if (signal.aborted) return;
      // The project just opened replaces whatever was in the session, including an unsaved draft: the draft's wizard
      // session is dropped so the opened project never inherits its candidate or its sheet (Req. 21.3).
      rotateDraftSession();
      setStatus(`Projeto ${loaded.name} aberto com ${loaded.totalCaptures} captura(s).`);
      onOpened?.();
    } catch (cause) {
      if (!signal.aborted) setError(cause instanceof Error ? cause.message : 'O projeto não pôde ser aberto.');
    } finally {
      if (!signal.aborted) setBusy(false);
    }
  }

  return <Card title="Projeto" collapsible defaultCollapsed>
    <div className="inline-row">
      <label className="field">
        <span className="field-label">Identificador para gravar</span>
        <input
          className="dark-input"
          value={projectId}
          placeholder="carro-do-joao"
          onChange={event => setProjectId(event.target.value)}
        />
      </label>
      <label className="field">
        <span className="field-label">Nome (opcional)</span>
        <input className="dark-input" value={name} onChange={event => setName(event.target.value)} />
      </label>
    </div>
    <Button
      variant="primary"
      disabled={busy || !projectId.trim()}
      title="Grava a configuração, as rodadas e as capturas do projeto aberto."
      onClick={() => start(save)}
    >
      {busy ? 'Gravando…' : 'Salvar projeto'}
    </Button>

    <label className="field">
      <span className="field-label">Projetos gravados</span>
      <select
        className="dark-select"
        value={selected}
        disabled={busy || !projects || projects.length === 0}
        onChange={event => setSelected(event.target.value)}
      >
        {projects?.length
          ? projects.map(listing => (
              <option key={listing.projectId} value={listing.projectId}>{listing.projectId}</option>
            ))
          : <option value="">{projects ? 'Nenhum projeto gravado' : 'Lendo os projetos…'}</option>}
      </select>
    </label>
    <Button
      disabled={busy || !selected}
      title="Abre o projeto no lugar do atual; uma recusa mantém o projeto aberto intacto."
      onClick={() => start(open)}
    >
      Abrir projeto
    </Button>

    {status && <p role="status">{status}</p>}
    {error && <p role="alert">{error}</p>}
  </Card>;
}
