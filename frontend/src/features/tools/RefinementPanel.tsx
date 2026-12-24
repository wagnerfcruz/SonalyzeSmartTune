import { useEffect, useState } from 'react';
import { refinementApi } from '../../api/tools';
import type { BaseCheck, RefinementCandidate, RefinementEvaluation, RefinementSession } from '../../api/tools';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { useWizardRequest } from '../wizard/useWizardRequest';
import { Field, NeedsBase, Problem, appliedRoundId, channelName, num, useSetup } from './common';

/** Refines a preset that already plays: checks it matches the measurement, then offers small changes kept in memory B. */
export function RefinementPanel() {
  const { setup, setupError } = useSetup();
  const [chosenRound, setChosenRound] = useState('');
  const [check, setCheck] = useState<BaseCheck | null>(null);
  const [evaluation, setEvaluation] = useState<RefinementEvaluation | null>(null);
  const [sessions, setSessions] = useState<RefinementSession[]>([]);
  const [notice, setNotice] = useState('');
  const { run, busy, error } = useWizardRequest();
  useEffect(() => { void run(async signal => setSessions(await refinementApi.sessions(signal))); }, [run]);

  const roundId = chosenRound || appliedRoundId(setup) || '';
  const session = [...sessions].reverse().find(item => item.roundId === roundId) ?? null;
  const input = { roundId, appliedConfigVersionId: setup?.currentVersion ?? null };
  const act = (work: (signal: AbortSignal) => Promise<{ message: string }>) => void run(async signal => {
    const result = await work(signal);
    setNotice(result.message);
    setSessions(await refinementApi.sessions(signal));
  });

  return (
    <div className="tool">
      <Card title="Refinar o ajuste que já está tocando">
        <p>
          Primeiro o programa confere se o que ele calcula bate com o que o microfone mediu. Só então propõe mudanças pequenas. O
          ajuste atual fica guardado na memória A e o teste vai para a memória B.
        </p>
        <Problem>{setupError}</Problem>
        {setup && !setup.currentVersion && <NeedsBase />}
        {setup?.currentVersion && (
          <div className="tool-row">
            <Field label="Rodada com as somas medidas">
              <select className="dark-select" value={roundId} onChange={event => {
                setChosenRound(event.target.value); setCheck(null); setEvaluation(null); setNotice('');
              }}>
                {(setup.rounds ?? []).map(round => <option key={round.id} value={round.id}>{round.id} · {round.configVersionId}</option>)}
              </select>
            </Field>
            <Button variant="primary" disabled={busy || !roundId} onClick={() => void run(async signal => {
              setCheck(null); setEvaluation(null); setNotice('');
              setCheck(await refinementApi.baseCheck(input, signal));
              setEvaluation(await refinementApi.evaluate(input, signal));
            })}>{busy ? 'Conferindo…' : 'Conferir e buscar melhorias'}</Button>
          </div>
        )}
        {notice && <p className="tool-note" role="status">{notice}</p>}
        <Problem>{error}</Problem>
        {check && (
          <>
            <p><Badge tone={check.passed ? 'ok' : 'warn'}>{check.passed ? 'Cálculo confere com a medição' : 'Cálculo não confere'}</Badge> {check.guidance}</p>
            <ul>{check.sums.map(sum => <li key={sum.key + sum.pointId}>{sum.key} em {sum.pointId}: erro de {num(sum.worstRmsErrorDb, 2, 'dB')}</li>)}</ul>
          </>
        )}
      </Card>
      {evaluation && (
        <Card title="Mudanças avaliadas">
          <p>{evaluation.justification}</p>
          <Candidates candidates={evaluation.candidates} name={id => channelName(setup, id)} />
          <Button variant="primary" disabled={busy} onClick={() => act(signal => refinementApi.create(input, signal))}>Abrir sessão de teste A/B</Button>
        </Card>
      )}
      {session && (
        <Card title="Sessão de teste">
          <p>Tocando agora: memória {session.currentSlot}{session.onBase ? ', o ajuste original.' : ', com a mudança em teste.'}</p>
          <Candidates candidates={session.candidates} name={id => channelName(setup, id)} busy={busy} appliedId={session.onBase ? null : session.appliedDeltaId}
            onApply={deltaId => act(signal => refinementApi.apply(session.id, deltaId, signal))} />
          <Button disabled={busy || session.onBase} onClick={() => act(signal => refinementApi.goBack(session.id, signal))}>Voltar para a memória A</Button>
          <p className="field-hint">O programa registra a escolha. A troca de memória é feita por você no DSP; o arquivo sai em Exportar.</p>
        </Card>
      )}
    </div>
  );
}

function Candidates({ candidates, name, busy = false, appliedId = null, onApply }: {
  candidates: RefinementCandidate[]; name: (channelId: string) => string; busy?: boolean; appliedId?: string | null; onApply?: (deltaId: string) => void;
}) {
  return (
    <>
      {candidates.map(item => (
        <article key={item.deltaId} className="tool-note">
          <p>
            <strong>{item.summary}</strong> {item.recommended && <Badge tone="ok">Recomendada</Badge>}{' '}
            {item.comparison.withinRepeatability && <Badge>Ganho menor que o erro de medição</Badge>}
          </p>
          <p>Ganho previsto: {num(item.comparison.gainDb, 2, 'dB')}. {item.reason}</p>
          <ul>{item.changes.map(change => <li key={change.channelId + change.kind}>{name(change.channelId)}: {change.before} → {change.after}</li>)}</ul>
          {onApply && item.changes.length > 0 && (
            <Button disabled={busy || appliedId === item.deltaId} onClick={() => onApply(item.deltaId)}>
              {appliedId === item.deltaId ? 'Em teste' : 'Testar na memória B'}
            </Button>
          )}
        </article>
      ))}
    </>
  );
}
