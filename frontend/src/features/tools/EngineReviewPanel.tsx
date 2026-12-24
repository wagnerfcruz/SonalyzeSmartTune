import { useEffect, useState } from 'react';
import { reviewApi } from '../../api/tools';
import type { GuidedDecision, PythonReview } from '../../api/tools';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { useWizardRequest } from '../wizard/useWizardRequest';
import { candidateLabel, Field, Problem, num, parseNum, useSetup } from './common';

const VERDICT: Record<string, string> = {
  Pending: 'Em aberto', ConfirmedChange: 'Mudança confirmada', KeptOriginal: 'Manter o original', RevealedEngineError: 'O motor errou aqui'
};
type Reading = { level: string; width: string; loss: string; dip: string };
const EMPTY: Reading = { level: '', width: '', loss: '', dip: '' };

/** Two ways to doubt the engine: a second implementation in Python, and measuring its suggestion in the car. */
export function EngineReviewPanel() {
  const { setup, setupError } = useSetup();
  const [chosenRound, setChosenRound] = useState('');
  const [python, setPython] = useState<PythonReview | null>(null);
  const [decisions, setDecisions] = useState<GuidedDecision[]>([]);
  const [benchmark, setBenchmark] = useState('');
  const [repeatDb, setRepeatDb] = useState('');
  const [repeatOct, setRepeatOct] = useState('');
  const [readings, setReadings] = useState<Record<string, Reading>>({});
  const [preferred, setPreferred] = useState('');
  const [comparisons, setComparisons] = useState('');
  const { run, busy, error } = useWizardRequest();
  const refresh = async (signal: AbortSignal) => {
    setDecisions(await reviewApi.guided(signal));
    setBenchmark((await reviewApi.benchmark(signal)).conclusion);
  };
  useEffect(() => {
    void run(async signal => {
      setDecisions(await reviewApi.guided(signal));
      setBenchmark((await reviewApi.benchmark(signal)).conclusion);
    });
  }, [run]);

  const roundId = chosenRound || setup?.round?.id || null;
  const open = decisions.find(item => item.finalizedUtc === null && item.plan.trialNeeded) ?? null;
  const edit = (stepId: string, change: Partial<Reading>) =>
    setReadings(current => ({ ...current, [stepId]: { ...(current[stepId] ?? EMPTY), ...change } }));

  return (
    <div className="tool">
      <Card title="Segunda opinião: C# contra Python">
        <p>O mesmo cálculo é refeito por um programa independente. Se os dois escolhem o mesmo ajuste, um erro de programação fica bem menos provável.</p>
        <Problem>{setupError}</Problem>
        <div className="tool-row">
          {setup && (
            <Field label="Rodada">
              <select className="dark-select" value={roundId ?? ''} onChange={event => { setChosenRound(event.target.value); setPython(null); }}>
                {(setup.rounds ?? []).map(round => <option key={round.id} value={round.id}>{round.id} · {round.configVersionId}</option>)}
              </select>
            </Field>
          )}
          <Button variant="primary" disabled={busy || !roundId} onClick={() => void run(async signal => {
            setPython(null);
            setPython(await reviewApi.python(roundId, signal));
          })}>{busy ? 'Calculando…' : 'Comparar'}</Button>
        </div>
        <Problem>{error}</Problem>
        {python && python.status !== 'Ok' && <p className="tool-note">{python.message ?? 'O Python não respondeu. O motor principal continua funcionando sem ele.'}</p>}
        {python?.status === 'Ok' && (
          <>
            <p>
              <Badge tone={!python.criterion.compared ? 'neutral' : python.criterion.agrees ? 'ok' : 'fail'}>
                {!python.criterion.compared ? 'Não comparado' : python.criterion.agrees ? 'Os dois concordam' : 'Discordam'}
              </Badge>{' '}
              C#: {python.criterion.cSharpChosen === null ? 'nenhum' : candidateLabel(python.criterion.cSharpChosen)}. Python: {python.criterion.pythonChosen === null ? 'nenhum' : candidateLabel(python.criterion.pythonChosen)}.
            </p>
            {python.divergence && <p className="tool-note">{python.divergence}</p>}
            <ul>{python.positions.map(item => (
              <li key={item.position}>{item.position}: {item.agrees ? 'mesma escolha' : `C# ${item.cSharpChosen === null ? 'nenhum' : candidateLabel(item.cSharpChosen)}, Python ${item.pythonChosen === null ? 'nenhum' : candidateLabel(item.pythonChosen)}`}</li>
            ))}</ul>
            <p>Contas dentro da tolerância: {python.calculation.filter(item => item.withinTolerance).length} de {python.calculation.length}.</p>
          </>
        )}
      </Card>

      <Card title="Teste a sugestão no carro">
        <p>
          O programa diz o que medir para saber se a mudança vale a pena. Antes, meça a mesma coisa duas vezes sem mexer em nada: a
          diferença entre elas é o seu erro de medição.
        </p>
        <div className="tool-row">
          <Field label="Erro de medição (dB)"><input inputMode="decimal" value={repeatDb} onChange={event => setRepeatDb(event.target.value)} /></Field>
          <Field label="Erro na largura (oitavas)"><input inputMode="decimal" value={repeatOct} onChange={event => setRepeatOct(event.target.value)} /></Field>
          <Button variant="primary" disabled={busy || parseNum(repeatDb) === null || parseNum(repeatOct) === null} onClick={() => void run(async signal => {
            setReadings({});
            await reviewApi.plan({ roundId, repeatabilityDb: parseNum(repeatDb)!, repeatabilityWidthOct: parseNum(repeatOct)! }, signal);
            await refresh(signal);
          })}>Montar plano</Button>
        </div>
        {open && (
          <>
            <p className="tool-note">{open.plan.reason}</p>
            {open.plan.steps.map(step => (
              <div key={step.id}>
                <p>{step.description}{step.required ? '' : ' (opcional)'}</p>
                <div className="tool-row">
                  <Field label="Nível (dB)"><input value={readings[step.id]?.level ?? ''} onChange={event => edit(step.id, { level: event.target.value })} /></Field>
                  <Field label="Largura (oitavas)"><input value={readings[step.id]?.width ?? ''} onChange={event => edit(step.id, { width: event.target.value })} /></Field>
                  <Field label="Perda (dB)"><input value={readings[step.id]?.loss ?? ''} onChange={event => edit(step.id, { loss: event.target.value })} /></Field>
                  <Field label="Pior vale (dB)"><input value={readings[step.id]?.dip ?? ''} onChange={event => edit(step.id, { dip: event.target.value })} /></Field>
                </div>
              </div>
            ))}
            {open.plan.requiresListening && (
              <div className="tool-row">
                <Field label="Qual você preferiu ouvindo">
                  <select className="dark-select" value={preferred} onChange={event => setPreferred(event.target.value)}>
                    <option value="">Empate ou não ouvi</option>
                    {open.plan.candidateKeys.map(key => <option key={key} value={key}>{candidateLabel(key)}</option>)}
                  </select>
                </Field>
                <Field label="Quantas comparações"><input inputMode="numeric" value={comparisons} onChange={event => setComparisons(event.target.value)} /></Field>
              </div>
            )}
            <Button variant="primary" disabled={busy} onClick={() => void run(async signal => {
              const heard = parseNum(comparisons);
              const measured = open.plan.steps.flatMap(step => {
                const reading = readings[step.id];
                const levelDb = parseNum(reading?.level ?? '');
                return !reading || levelDb === null ? [] : [{
                  stepId: step.id, levelDb, widthOct: parseNum(reading.width), lossDb: parseNum(reading.loss), dipDb: parseNum(reading.dip)
                }];
              });
              await reviewApi.decide(open.id, measured, heard ? { preferredCandidateKey: preferred || null, comparisons: Math.round(heard) } : null, signal);
              await refresh(signal);
            })}>Decidir com as medições</Button>
          </>
        )}
        {[...decisions].reverse().filter(item => item !== open).map(item => (
          <div key={item.id} className="tool-note">
            <p><strong>{!item.outcome && !item.plan.trialNeeded ? 'Nada a testar' : VERDICT[item.outcome?.verdict ?? item.verdict] ?? item.verdict}</strong> · {candidateLabel(item.candidateKey)}</p>
            <p>{item.outcome?.explanation ?? item.plan.reason}</p>
            {item.outcome && item.outcome.missingSteps.length > 0 && <p>Faltou medir: {num(item.outcome.missingSteps.length, 0)} etapa(s).</p>}
          </div>
        ))}
        {benchmark && <p className="field-hint">{benchmark}</p>}
      </Card>
    </div>
  );
}
