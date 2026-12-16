import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Button } from '../../components/ui/Button';
import { wizardApi } from '../../api/client';
import type { AbDto, Setup, VerifyDto } from '../../api/types';
import { VerifyPanel } from './VerifyPanel';
import { AbPanel } from './AbPanel';
import { SumCaptureCard } from './SumCaptureCard';
import type { AudioSelection, SweepSettings } from '../../measurement/sweepSettings';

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
export function VerifyArea({ audio, settings }: { audio?: AudioSelection; settings?: SweepSettings }) {
  const [tab, setTab] = useState<VerifyTab>('verify');
  const [setup, setSetup] = useState<Setup | null>(null);
  const [setupError, setSetupError] = useState<string | null>(null);

  const [report, setReport] = useState<VerifyDto | null>(null);
  const [reportError, setReportError] = useState<string | null>(null);
  const [reportLoading, setReportLoading] = useState(false);

  const [ab, setAb] = useState<AbDto | null>(null);
  const [abError, setAbError] = useState<string | null>(null);
  const [abLoading, setAbLoading] = useState(false);
  const [roundNotice, setRoundNotice] = useState<string | null>(null);
  const [roundBusy, setRoundBusy] = useState(false);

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

  // The verification compares the APPLIED version against the sums measured after it was dialled, so the round it reads is
  // the applied version's own — not the raw v0 round the capture screen uses. A project with r0/v0 and r1/v1 verifies in
  // r1; combining the v0 round with the current version compared two different cars (Req. 23.1).
  const appliedId = setup?.currentVersion ?? null;
  const rounds = useMemo(() => setup?.rounds ?? [], [setup]);
  const [chosenRoundId, setChosenRoundId] = useState<string | null>(null);
  const defaultRoundId = useMemo(() => {
    if (appliedId === null) {
      return setup?.round?.id ?? null;
    }
    return rounds.find((round) => round.configVersionId === appliedId)?.id ?? setup?.round?.id ?? null;
  }, [appliedId, rounds, setup]);
  const roundId = chosenRoundId ?? defaultRoundId;
  const canRun = useMemo(() => roundId !== null && appliedId !== null, [roundId, appliedId]);
  // A round that belongs to the applied version is the only destination a verification sum may be recorded in: falling
  // back to the raw round would record sums of a car that no longer exists (Req. 23.1).
  const appliedRoundId = useMemo(
    () => (appliedId === null ? null : rounds.find((round) => round.configVersionId === appliedId)?.id ?? null),
    [appliedId, rounds]
  );

  // The one request runner of the area: it aborts the request it replaced, so switching tab or unmounting cancels the one
  // in flight. Declared BEFORE the actions that use it — `startRound` reads `run` in its own body, and a `const` read
  // before its declaration is a temporal-dead-zone error the moment the action runs.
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

  /** Opens — or reuses — the round the applied version's sums belong to, then reloads the project. */
  const startRound = () => {
    if (appliedId === null) return;
    setRoundBusy(true);
    setRoundNotice(null);
    void run(async (signal) => {
      const started = await wizardApi.startVerificationRound(appliedId, signal);
      const reloaded = await wizardApi.setup(signal);
      if (signal.aborted) return;
      setSetup(reloaded);
      setChosenRoundId(started.round.id);
      setRoundNotice(
        started.created
          ? `Rodada ${started.round.id} aberta para a versão ${started.configVersionId}.`
          : `A versão ${started.configVersionId} já tinha a rodada ${started.round.id}; ela foi reutilizada.`
      );
    }, setRoundBusy).finally(() => setRoundBusy(false));
  };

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

      {appliedId !== null && appliedRoundId === null && (
        <div className="verify-problem" role="status">
          <p>
            A versão aplicada {appliedId} ainda não tem rodada de verificação. As somas não podem ser gravadas na rodada
            da v0: aquela rodada mediu o carro antes desta folha.
          </p>
          <Button variant="primary" disabled={roundBusy} onClick={startRound}>
            {roundBusy ? 'Abrindo a rodada…' : 'Iniciar verificação desta versão'}
          </Button>
        </div>
      )}

      {roundNotice !== null && <p role="status">{roundNotice}</p>}

      {rounds.length > 0 && (
        <label className="verify-round">
          <span>Rodada</span>
          <select
            className="dark-select"
            value={roundId ?? ''}
            onChange={(event) => setChosenRoundId(event.target.value)}
            title="A verificação lê as somas da rodada em que a versão aplicada foi medida."
          >
            {rounds.map((round) => (
              <option key={round.id} value={round.id}>
                {round.id} · {round.configVersionId} · {round.sampleRateHz} Hz
              </option>
            ))}
          </select>
        </label>
      )}

      {tab === 'verify' && setup !== null && audio !== undefined && settings !== undefined && (
        <SumCaptureCard
          setup={setup}
          roundId={roundId}
          // The sums are only recorded in the applied version's own round; without one the card stays blocked.
          requireAppliedRound={appliedId}
          audio={audio}
          settings={settings}
          onCaptured={() => setReport(null)}
        />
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