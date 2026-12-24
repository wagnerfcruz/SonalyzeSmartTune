import { useEffect, useState } from 'react';
import { copilotApi } from '../../api/tools';
import type {
  AcceptedOpinion, CopilotAnswer, CopilotConfig, CopilotContext, CopilotMode, CopilotRole, CopilotSeatInput
} from '../../api/tools';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { useWizardRequest } from '../wizard/useWizardRequest';
import { Field, Problem, num } from './common';

const PROVIDER = 'openai-compatible';
/** The services the copilot can talk to. The model is free text because providers rename them; the example is a start. */
export const PRESETS = [
  { name: 'ChatGPT (OpenAI)', endpoint: null, example: 'gpt-6.2-sol' },
  { name: 'Claude (Anthropic)', endpoint: 'https://api.anthropic.com/v1/chat/completions', example: 'claude-opus-5-6' },
  { name: 'Gemini (Google)', endpoint: 'https://generativelanguage.googleapis.com/v1beta/openai/chat/completions', example: 'gemini-4-hydrogen' },
  { name: 'Ollama (neste computador, sem chave)', endpoint: 'http://127.0.0.1:11434/v1/chat/completions', example: 'llama3.1' }
] as const;

const MODES: { id: CopilotMode; label: string }[] = [
  { id: 'Offline', label: 'Desligado' },
  { id: 'Copilot', label: 'Uma IA' },
  { id: 'CopilotWithReviewer', label: 'IA + revisora' }
];

/** The preset at this address, or -1: an address the list does not know is shown as it is, never under another service's name. */
const presetOf = (endpoint: string | null) => PRESETS.findIndex(preset => preset.endpoint === (endpoint || null));
const seatOf = (seat: CopilotSeatInput | null | undefined, preset: number): CopilotSeatInput =>
  seat?.model
    ? { providerId: PROVIDER, model: seat.model, endpoint: seat.endpoint || null }
    : { providerId: PROVIDER, model: PRESETS[preset].example, endpoint: PRESETS[preset].endpoint };

export function CopilotPanel() {
  const [config, setConfig] = useState<CopilotConfig | null>(null);
  const [mode, setMode] = useState<CopilotMode>('Offline');
  const [primary, setPrimary] = useState<CopilotSeatInput>(() => seatOf(null, 0));
  const [reviewer, setReviewer] = useState<CopilotSeatInput>(() => seatOf(null, 1));
  const [context, setContext] = useState<CopilotContext | null>(null);
  const [question, setQuestion] = useState('');
  const [answer, setAnswer] = useState<CopilotAnswer | null>(null);
  const [opinions, setOpinions] = useState<AcceptedOpinion[]>([]);
  const [comparison, setComparison] = useState('');
  const [notice, setNotice] = useState('');
  const setupTask = useWizardRequest();
  const askTask = useWizardRequest();
  const { run } = setupTask;

  const adopt = (next: CopilotConfig) => {
    setConfig(next);
    setMode(next.mode);
    setPrimary(seatOf(next.primary, 0));
    setReviewer(seatOf(next.reviewer, 1));
  };

  useEffect(() => {
    void run(async signal => {
      adopt(await copilotApi.config(signal));
      setContext(await copilotApi.context(signal));
      setOpinions(await copilotApi.opinions(signal));
    });
  }, [run]);

  const save = async (signal: AbortSignal) => {
    const next = await copilotApi.saveConfig(
      { mode, primary, reviewer: mode === 'CopilotWithReviewer' ? reviewer : null }, signal);
    adopt(next);
    setContext(await copilotApi.context(signal));
  };

  const ask = () => void askTask.run(async signal => {
    setAnswer(null);
    const next = await copilotApi.ask(question, signal);
    setAnswer(next);
    setOpinions(await copilotApi.opinions(signal));
  });

  const seatCard = (role: CopilotRole, title: string, seat: CopilotSeatInput, change: (next: CopilotSeatInput) => void) => (
    <SeatEditor
      title={title}
      seat={seat}
      hasKey={(role === 'Primary' ? config?.primary : config?.reviewer)?.hasCredential ?? false}
      busy={setupTask.busy}
      onChange={change}
      onKey={secret => void run(async signal => {
        await save(signal);
        const stored = await copilotApi.saveKey(seat, secret, signal);
        adopt(await copilotApi.config(signal));
        setNotice(stored.hasCredential ? 'Chave guardada no cofre do sistema.' : 'Chave removida.');
      })}
      onTest={() => void run(async signal => {
        await save(signal);
        const result = await copilotApi.test(role, signal);
        setNotice(`${seat.model}: ${result.message}`);
      })}
    />
  );

  const ready = config !== null && config.mode !== 'Offline';
  const missing = context === null ? null
    : context.baseId === null ? 'Falta declarar a configuração atual do DSP (v0) no Assistente.'
      : context.evidence.length === 0 ? 'Ainda não há evidência medida. Meça o carro e rode a verificação em Analisar.' : null;

  return (
    <div className="tool">
      <Card title="Copiloto de IA">
        <p>
          A IA lê as medições já calculadas pelo motor e sugere uma hipótese e um teste para confirmá-la. Ela nunca altera o
          DSP: quem aplica é você.
        </p>
        <div className="segmented" role="group" aria-label="Modo do copiloto">
          {MODES.map(entry => (
            <Button key={entry.id} variant={mode === entry.id ? 'primary' : 'ghost'} onClick={() => setMode(entry.id)}>{entry.label}</Button>
          ))}
        </div>
        {mode !== 'Offline' && seatCard('Primary', 'IA principal', primary, setPrimary)}
        {mode === 'CopilotWithReviewer' && (
          <>
            {seatCard('Reviewer', 'IA revisora', reviewer, setReviewer)}
            {reviewer.model.trim() === primary.model.trim() && <Problem>A revisora precisa ser um modelo diferente da principal.</Problem>}
          </>
        )}
        <div className="tool-row">
          <Button variant="primary" disabled={setupTask.busy} onClick={() => void run(async signal => {
            await save(signal);
            setNotice('Configuração salva.');
          })}>Salvar configuração</Button>
          {config && <Badge tone={ready ? 'ok' : 'neutral'}>{config.modeLabel}</Badge>}
          {setupTask.busy && <span role="status">Aguarde…</span>}
        </div>
        {notice && <p className="tool-note" role="status">{notice}</p>}
        <Problem>{setupTask.error}</Problem>
      </Card>

      <Card title="Perguntar">
        {!ready && <p className="field-hint">Ligue o copiloto e salve a configuração para perguntar.</p>}
        {missing && <p className="tool-note">{missing}</p>}
        <label className="tool-field tool-field-wide">
          <span>Sua dúvida (em branco: qual é o principal problema desta sessão)</span>
          <textarea value={question} onChange={event => setQuestion(event.target.value)}
            placeholder="Exemplo: por que o grave some perto de 70 Hz?" />
        </label>
        {ready && <p className="field-hint">Ao perguntar, o contexto abaixo é enviado para {seatName(config!.primary)}{config!.reviewer ? ` e ${seatName(config!.reviewer)}` : ''}.</p>}
        <div className="tool-row">
          <Button variant="primary" disabled={!ready || missing !== null || askTask.busy} onClick={ask}>
            {askTask.busy ? 'A IA está analisando…' : 'Perguntar à IA'}
          </Button>
        </div>
        <Problem>{askTask.error}</Problem>
        {answer && (
          <>
            <Opinion item={answer.accepted} />
            {answer.messages.map(message => <p key={message} className="tool-note">{message}</p>)}
            <p className="field-hint">
              {num(answer.latencyMs / 1000, 1, 's')}
              {answer.promptTokens !== null && ` · ${answer.promptTokens} tokens enviados, ${answer.completionTokens ?? 0} recebidos`}
            </p>
          </>
        )}
      </Card>

      <Card title="O que a IA recebe" collapsible defaultCollapsed>
        {context === null ? <p className="field-hint">Contexto ainda não lido.</p> : (
          <>
            {context.messages.map(message => <p key={message} className="field-hint">{message}</p>)}
            {context.evidence.map(item => <p key={item.evidenceId}>{item.summary}</p>)}
            <pre className="tool-pre">{context.prompt}</pre>
          </>
        )}
      </Card>

      <Card title={`Respostas anteriores (${opinions.length})`} collapsible defaultCollapsed>
        {opinions.length === 0 && <p className="field-hint">Nenhuma resposta registrada nesta sessão.</p>}
        {[...opinions].reverse().map(item => <Opinion key={item.acceptedUtc} item={item} />)}
        <Button disabled={setupTask.busy} onClick={() => void run(async signal => {
          const result = await copilotApi.comparison(signal);
          setComparison(result.rendered || result.messages.join('\n'));
        })}>Comparar os modos com e sem IA</Button>
        {comparison && <pre className="tool-pre">{comparison}</pre>}
      </Card>
    </div>
  );
}

export function seatName(seat: CopilotSeatInput): string {
  return `${PRESETS[presetOf(seat.endpoint)]?.name ?? seat.endpoint}, modelo ${seat.model}`;
}

function SeatEditor({ title, seat, hasKey, busy, onChange, onKey, onTest }: {
  title: string; seat: CopilotSeatInput; hasKey: boolean; busy: boolean;
  onChange: (next: CopilotSeatInput) => void; onKey: (secret: string) => void; onTest: () => void;
}) {
  const [secret, setSecret] = useState('');
  const preset = presetOf(seat.endpoint);
  const local = seat.endpoint?.startsWith('http://127.0.0.1') ?? false;
  return (
    <div className="tool-row" role="group" aria-label={title}>
      <Field label={title}>
        <select className="dark-select" value={preset} onChange={event => {
          const next = PRESETS[Number(event.target.value)];
          onChange({ providerId: PROVIDER, model: next.example, endpoint: next.endpoint });
        }}>
          {preset < 0 && <option value={-1} disabled>{seat.endpoint}</option>}
          {PRESETS.map((entry, index) => <option key={entry.name} value={index}>{entry.name}</option>)}
        </select>
      </Field>
      <Field label="Modelo">
        <input value={seat.model} onChange={event => onChange({ ...seat, model: event.target.value })} />
      </Field>
      {!local && (
        <>
          <Field label={hasKey ? 'Chave (já guardada)' : 'Chave de API'}>
            <input type="password" autoComplete="off" value={secret} placeholder={hasKey ? 'Digite para trocar' : 'Cole a chave'}
              onChange={event => setSecret(event.target.value)} />
          </Field>
          <Button disabled={busy || (!secret.trim() && !hasKey)} onClick={() => { onKey(secret.trim()); setSecret(''); }}>
            {!secret.trim() && hasKey ? 'Remover chave' : 'Guardar chave'}
          </Button>
        </>
      )}
      <Button disabled={busy || !seat.model.trim()} onClick={onTest}>Testar conexão</Button>
    </div>
  );
}

function Opinion({ item }: { item: AcceptedOpinion }) {
  const { opinion, review } = item;
  return (
    <article className="tool-note">
      <p><strong>Hipótese:</strong> {opinion.hypothesis}</p>
      <p><strong>Teste para confirmar:</strong> {opinion.discriminatingTest}</p>
      {opinion.observations.length > 0 && (
        <ul>{opinion.observations.map(entry => (
          <li key={entry.evidenceId + entry.quantity.key}>{entry.quantity.label}: {num(entry.quantity.value, 2, entry.quantity.unit)}</li>
        ))}</ul>
      )}
      {opinion.uncertainties.map(entry => <p key={entry.key}>Incerteza: {entry.description}</p>)}
      {review && <p><Badge tone={review.verdict === 'Agrees' ? 'ok' : 'warn'}>{review.verdictLabel}</Badge> {review.reasoning}</p>}
      <p className="field-hint">{opinion.provenance.model} · {new Date(item.acceptedUtc).toLocaleString('pt-BR')}</p>
    </article>
  );
}
