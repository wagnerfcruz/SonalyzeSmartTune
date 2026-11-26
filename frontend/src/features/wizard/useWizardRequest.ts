import { useCallback, useEffect, useRef, useState } from 'react';

/** One user action at a time. Changing steps unmounts the owner and cancels its request. */
export function useWizardRequest() {
  const active = useRef<AbortController | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  useEffect(() => () => active.current?.abort(), []);
  const run = useCallback(async (work: (signal: AbortSignal) => Promise<void>) => {
    active.current?.abort();
    const controller = new AbortController();
    active.current = controller;
    setBusy(true);
    setError('');
    try {
      await work(controller.signal);
    } catch (cause) {
      if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : 'A requisição falhou.');
    } finally {
      if (!controller.signal.aborted) setBusy(false);
    }
  }, []);
  return { run, busy, error };
}
