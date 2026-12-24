import { useCallback, useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { ApiError, wizardApi } from '../../api/client';
import type { Setup } from '../../api/types';
import './tools.css';

/** A number as the user reads it; a missing reading is said, never shown as zero. */
export function num(value: number | null | undefined, digits = 1, unit = ''): string {
  if (value === null || value === undefined || !Number.isFinite(value)) return 'sem leitura';
  return value.toLocaleString('pt-BR', { minimumFractionDigits: digits, maximumFractionDigits: digits }) + (unit ? ` ${unit}` : '');
}

/** Reads a typed number, accepting the Brazilian comma; empty or invalid is null. */
export function parseNum(text: string): number | null {
  const value = Number(text.trim().replace(',', '.'));
  return text.trim() === '' || !Number.isFinite(value) ? null : value;
}

/** Null instead of an error when the API says the thing does not exist yet (404/409). */
export async function orNull<T>(work: Promise<T>): Promise<T | null> {
  try {
    return await work;
  } catch (error) {
    if (error instanceof ApiError && (error.status === 404 || error.status === 409)) return null;
    throw error;
  }
}

/** The project the tools work on, re-read on demand. */
export function useSetup() {
  const [setup, setSetup] = useState<Setup | null>(null);
  const [setupError, setSetupError] = useState('');
  const [turn, setTurn] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    wizardApi.setup(controller.signal).then(
      value => { setSetup(value); setSetupError(''); },
      (error: unknown) => {
        if (!controller.signal.aborted) setSetupError(error instanceof Error ? error.message : 'O projeto não pôde ser lido.');
      });
    return () => controller.abort();
  }, [turn]);
  const reload = useCallback(() => setTurn(value => value + 1), []);
  return { setup, setupError, reload };
}

export function channelName(setup: Setup | null, channelId: string | null): string {
  return setup?.car.channels.find(channel => channel.channelId === channelId)?.displayName ?? channelId ?? '';
}

/** The round of the applied version, or the one the captures belong to. */
export function appliedRoundId(setup: Setup | null): string | null {
  return setup?.rounds?.find(round => round.configVersionId === setup.currentVersion)?.id ?? setup?.round?.id ?? null;
}

export function Problem({ children }: { children: ReactNode }) {
  return children ? <div className="tool-problem" role="alert">{children}</div> : null;
}

export function Field({ label, children }: { label: string; children: ReactNode }) {
  return <label className="tool-field"><span>{label}</span>{children}</label>;
}

export function ChannelSelect({ setup, value, onChange, label = 'Canal', empty }: {
  setup: Setup; value: string; onChange: (channelId: string) => void; label?: string; empty?: string;
}) {
  return (
    <Field label={label}>
      <select className="dark-select" value={value} onChange={event => onChange(event.target.value)}>
        {empty !== undefined && <option value="">{empty}</option>}
        {setup.car.channels.map(channel => <option key={channel.channelId} value={channel.channelId}>{channel.displayName}</option>)}
      </select>
    </Field>
  );
}

/** What a tool shows before the project has a declared base. */
export function NeedsBase() {
  return <p className="field-hint">Declare a configuração atual do DSP (v0) no Assistente. Esta ferramenta trabalha sobre ela.</p>;
}

/** The API's candidate key ("6|1|-4.000|rotation|all-pass") in words; an unknown shape is shown as it came. */
export function candidateLabel(key: string): string {
  const [shift, invert, level, rotation] = key.split('|');
  if (level === undefined || !Number.isFinite(Number(shift)) || !Number.isFinite(Number(level))) return key;
  return `frente com ${shift} passo(s) de delay, sub ${invert === '1' ? 'invertido' : 'normal'} a ${num(Number(level), 1, 'dB')}` +
    (Number(rotation) ? `, rotação de ${num(Number(rotation), 1, '°')}` : '');
}
