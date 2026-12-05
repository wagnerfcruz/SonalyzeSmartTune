import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Button } from '../../components/ui/Button';
import { wizardApi } from '../../api/client';
import type { AbDto, Setup, VerifyDto } from '../../api/types';
import { VerifyPanel } from './VerifyPanel';
import { AbPanel } from './AbPanel';

/** The two reads of the verification area: the sums' verification and the A/B of the saved variants. */
type VerifyTab = 'verify' | 'ab';

const TABS: Array<{ id: VerifyTab; label: string }> = [
  { id: 'verify', label: 'Verificação das somas' },
  { id: 'ab', label: 'A/B de variantes' }
];

/**
 * The verification and A/B area (Req. 23.1–23.4).
 *
 * It owns the round and the applied version, which it reads from the project's setup rather than from the curves: the
 * verification compares against what is on the DSP, and the panel must not guess it from whichever capture is selected.
 * Each request carries its own `AbortController`, so switching tab or unmounting cancels the one in flight.
 */
export function VerifyArea() {
  const [tab, setTab] = useState<VerifyTab>('verify');
  const [setup, setSetup] = useState<Setup | null>(null);
  const [setupError, setSetupError] = useState<string | null>(null);

  const [report, setReport] = useState<VerifyDto | null>(null);
  const [reportError, setReportError] = useState<string | null>(null);
  const [reportLoading, setReportLoading] = useState(false);

  const [ab, setAb] = useState<AbDto | null>(null);
  const [abError, setAbError] = useState<string | null>(null);
  const [abLoading, setAbLoading] = useState(false);

  const inFlight = useRef<AbortController | null>(null);

  // The round and the applied version come from the session, once.
  useEffect(() => {
    const controller = new AbortController();
    setSetupError(null);
    wizardApi
      .setup(controller.signal)
      .then(setSetup)
      .catch((error: unknown) => {
        if (controller.signal.aborted) {
          return;
        }
        setSetup(null);
        setSetupError(error instanceof Error ? error.message : 'A configuração do projeto não pôde ser lida.');
      });
    return () => controller.abort();
  }, []);

  useEffect(() => () => inFlight.current?.abort(), []);

  const roundId = setup?.round?.id ?? null;
  const appliedId = setup?.currentVersion ?? null;
  const canRun = useMemo(() => roundId !== null && appliedId !== null, [roundId, appliedId]);

  const run = useCallback(
    async (work: (signal: AbortSignal) => Promise<void>, setLoading: (value: boolean) => void) => {
      inFlight.current?.abort();
      const controller = new AbortController();
      inFlight.current = controller;
      setLoading(true);
      try {
        await work(controller.signal);
      } catch (error: unknown) {
        if (controller.signal.aborted) {
          return;
        }
        const message = error instanceof Error ? error.message : 'A verificação falhou.';
        if (tab === 'ab') {
          setAb(null);
          setAbError(message);
        } else {
          setReport(null);
          setReportError(message);
        }
      } finally {
        if (!controller.signal.aborted) {
          setLoading(false);
        }
      }
    },
    [tab]
  );

  const verify = () => {
    if (roundId === null || appliedId === null) {
      return;
    }
    setReportError(null);
    void run(async (signal) => {
      setReport(await wizardApi.verify({ roundId, appliedConfigVersionId: appliedId }, signal));
    }, setReportLoading);
  };

  const level = () => {
    if (roundId === null || appliedId === null) {
      return;
    }
    setAbError(null);
    void run(async (signal) => {
      setAb(await wizardApi.variantsAb(roundId, appliedId, signal));
    }, setAbLoading);
  };

  return (
    <div className="verify-area">
      <div className="area-toolbar">
        <div className="segmented">
          {TABS.map((entry) => (
            <Button
              key={entry.id}
              variant={tab === entry.id ? 'primary' : 'ghost'}
              onClick={() => setTab(entry.id)}
            >
              {entry.label}
            </Button>
          ))}
        </div>
      </div>

      {setupError !== null && (
        <div className="verify-problem" role="alert">
          {setupError}
        </div>
      )}

      {tab === 'verify' ? (
        <VerifyPanel
          report={report}
          errorMessage={reportError}
          isLoading={reportLoading}
          canVerify={canRun}
          onVerify={verify}
        />
      ) : (
        <AbPanel ab={ab} errorMessage={abError} isLoading={abLoading} canLevel={canRun} onLevel={level} />
      )}
    </div>
  );
}