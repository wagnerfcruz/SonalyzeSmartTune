import { useEffect, useMemo, useState } from 'react';
import { wizardApi } from '../../api/client';
import { listeningApi } from '../../api/tools';
import type { ListeningPreset, ListeningSession, Rubric } from '../../api/tools';
import type { CurrentProjectDto } from '../../api/types';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { useWizardRequest } from '../wizard/useWizardRequest';
import { Field, Problem, num, orNull, parseNum } from './common';

/** Blind A/B listening: presets are hidden behind letters until the user reveals them, and no official score is claimed. */
export function ListeningPanel() {
  const [rubrics, setRubrics] = useState<Rubric[]>([]);
  const [sessions, setSessions] = useState<ListeningSession[]>([]);
  const [project, setProject] = useState<CurrentProjectDto | null>(null);
  const [openId, setOpenId] = useState('');
  const [name, setName] = useState('');
  const [rubricId, setRubricId] = useState('');
  const [seat, setSeat] = useState('Motorista');
  const [picked, setPicked] = useState<Record<string, string>>({});
  const { run, busy, error } = useWizardRequest();
  useEffect(() => {
    void run(async signal => {
      setRubrics(await listeningApi.rubrics(signal));
      setSessions(await listeningApi.sessions(signal));
      setProject(await orNull(wizardApi.currentProject(signal)));
    });
  }, [run]);

  const options = useMemo(() => [
    ...(project?.configVersions ?? []).map(item => ({ key: `ConfigVersion:${item.id}`, applied: item.id, label: `Versão ${item.id}` })),
    ...(project?.variants ?? []).map(item => ({ key: `Variant:${item.id}`, applied: item.baseConfigVersionId, label: `Variante ${item.name}` }))
  ], [project]);
  const session = sessions.find(item => item.id === openId) ?? null;
  const rubric = rubrics.find(item => item.id === (rubricId || rubrics[0]?.id));
  const replace = (next: ListeningSession) => { setSessions(current => [...current.filter(item => item.id !== next.id), next]); setOpenId(next.id); };
  const chosen = options.filter(item => item.key in picked);

  return (
    <div className="tool">
      <Card title="Audição às cegas">
        <p>
          Compare ajustes sem saber qual é qual. Os nomes viram letras e só aparecem no fim. O ganho de compensação serve para que
          um não vença apenas por tocar mais alto.
        </p>
        <Problem>{error}</Problem>
        {options.length < 2 ? <p className="field-hint">É preciso ter pelo menos duas versões ou variantes gravadas no projeto.</p> : (
          <>
            <div className="tool-row">
              <Field label="Nome da sessão"><input value={name} onChange={event => setName(event.target.value)} /></Field>
              <Field label="Assento"><input value={seat} onChange={event => setSeat(event.target.value)} /></Field>
              <Field label="Roteiro">
                <select className="dark-select" value={rubric?.id ?? ''} onChange={event => setRubricId(event.target.value)}>
                  {rubrics.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}
                </select>
              </Field>
            </div>
            {rubric && <p className="field-hint">{rubric.disclaimer}</p>}
            {options.map(option => (
              <div key={option.key} className="tool-row">
                <label className="inline-toggle">
                  <input type="checkbox" checked={option.key in picked} onChange={event => setPicked(current => {
                    const next = { ...current };
                    if (event.target.checked) next[option.key] = ''; else delete next[option.key];
                    return next;
                  })} />
                  {option.label}
                </label>
                {option.key in picked && (
                  <Field label="Compensação de volume (dB)">
                    <input inputMode="decimal" value={picked[option.key]} onChange={event => setPicked(current => ({ ...current, [option.key]: event.target.value }))} />
                  </Field>
                )}
              </div>
            ))}
            <div className="tool-row"><Button variant="primary" disabled={busy || chosen.length < 2 || !name.trim() || !seat.trim() || !rubric} onClick={() => void run(async signal => {
              const presets = chosen.map((option): ListeningPreset => {
                const [kind, ...rest] = option.key.split(':');
                return { kind: kind as ListeningPreset['kind'], presetId: rest.join(':'), appliedConfigVersionId: option.applied, trimDb: parseNum(picked[option.key]) };
              });
              replace(await listeningApi.create({
                name: name.trim(), rubricId: rubric!.id, seat: seat.trim(), season: String(new Date().getFullYear()), presets
              }, signal));
            })}>Começar sessão</Button></div>
          </>
        )}
        {sessions.length > 0 && (
          <Field label="Sessões gravadas">
            <select className="dark-select" value={openId} onChange={event => setOpenId(event.target.value)}>
              <option value="">Escolha uma sessão</option>
              {sessions.map(item => <option key={item.id} value={item.id}>{item.name} · {new Date(item.createdUtc).toLocaleDateString('pt-BR')}</option>)}
            </select>
          </Field>
        )}
      </Card>
      {session && <SessionCard key={session.id} session={session} rubrics={rubrics} busy={busy}
        onEntry={body => void run(async signal => replace(await listeningApi.addEntry(session.id, body, signal)))}
        onReveal={() => void run(async signal => replace(await listeningApi.reveal(session.id, signal)))} />}
    </div>
  );
}

function SessionCard({ session, rubrics, busy, onEntry, onReveal }: {
  session: ListeningSession; rubrics: Rubric[]; busy: boolean; onEntry: (body: unknown) => void; onReveal: () => void;
}) {
  const [track, setTrack] = useState('');
  const [excerpt, setExcerpt] = useState('');
  const [seat, setSeat] = useState('Motorista');
  const [verdicts, setVerdicts] = useState<Record<string, string>>({});
  const [frontToken, setFrontToken] = useState('');
  const criteria = [...new Map(rubrics.flatMap(rubric => rubric.criteria).map(item => [item.attribute, item])).values()];
  const judgements = Object.entries(verdicts).filter(([, value]) => value).map(([attribute, value]) =>
    value.startsWith('token:')
      ? { attribute, verdict: 'Preferred', preferredToken: value.slice(6), notes: null }
      : { attribute, verdict: value, preferredToken: null, notes: null });
  return (
    <Card title={session.name}>
      <p className="field-hint">{session.disclaimer}</p>
      <p>{session.presets.map(preset => (
        <span key={preset.token}>
          <Badge tone="info">{preset.token}</Badge>{' '}
          {session.isRevealed ? `${preset.presetId ?? ''}${preset.trimDb === null ? '' : ` (${num(preset.trimDb, 1, 'dB')})`} ` : ''}
        </span>
      ))}</p>
      {!session.isRevealed && (
        <>
          <div className="tool-row">
            <Field label="Música"><input value={track} onChange={event => setTrack(event.target.value)} /></Field>
            <Field label="Trecho"><input value={excerpt} placeholder="1:10 a 1:40" onChange={event => setExcerpt(event.target.value)} /></Field>
            <Field label="Assento"><input value={seat} onChange={event => setSeat(event.target.value)} /></Field>
          </div>
          {criteria.map(item => (
            <div key={item.attribute}>
              <Field label={item.attributeLabel}>
                <select className="dark-select" value={verdicts[item.attribute] ?? ''} onChange={event => setVerdicts(current => ({ ...current, [item.attribute]: event.target.value }))}>
                  <option value="">Não avaliei</option>
                  {session.presets.map(preset => <option key={preset.token} value={`token:${preset.token}`}>Preferi {preset.token}</option>)}
                  <option value="Tie">Empate</option><option value="Inconclusive">Não consegui decidir</option>
                </select>
              </Field>
              <p className="field-hint">{item.guidance}</p>
            </div>
          ))}
          <Field label="O ataque do grave veio do painel?">
            <select className="dark-select" value={frontToken} onChange={event => setFrontToken(event.target.value)}>
              <option value="">Não confirmei</option>
              {session.presets.map(preset => <option key={preset.token} value={preset.token}>Sim, no {preset.token}</option>)}
            </select>
          </Field>
          <div className="tool-row">
            <Button variant="primary" disabled={busy || !track.trim() || !excerpt.trim() || judgements.length === 0} onClick={() => {
              onEntry({
                trackId: track.trim(), trackName: track.trim(), excerpt: excerpt.trim(), seat: seat.trim(),
                round: session.entries.filter(entry => entry.trackName === track.trim() && entry.excerpt === excerpt.trim()).length + 1,
                judgements, frontBassAttackConfirmed: frontToken !== '', frontBassToken: frontToken || null, evidence: null
              });
              setVerdicts({});
              setFrontToken('');
            }}>Gravar resposta</Button>
            <Button disabled={busy || session.entries.length === 0} onClick={onReveal}>Encerrar e revelar</Button>
          </div>
        </>
      )}
      <p>{session.entries.length} resposta(s) gravada(s).</p>
      {session.isRevealed && (
        <>
          <ul>{session.summary.attributes.map(item => (
            <li key={item.attribute}>
              {item.label}: {item.tallies.map(tally => `${tally.token} ${tally.wins}`).join(', ')}; empates {item.ties}; sem decisão {item.inconclusive}
            </li>
          ))}</ul>
          {session.summary.messages.map(message => <p key={message}>{message}</p>)}
        </>
      )}
    </Card>
  );
}
