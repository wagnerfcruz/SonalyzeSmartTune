import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import type { FingerprintCapture, FingerprintFitResult, FingerprintPlan } from './types';
import {
  captureBadgeTone,
  formatFitError,
  isPlanComplete,
  missingSteps,
  stepBadgeTone
} from './types';
import './fingerprint.css';

/**
 * The electrical-fingerprint panel of the Medir area (Req. 12.1, 12.2, 12.6): the wiring instruction, the sheet of
 * settings to dial, one button per setting to capture it, and — once the captures exist — the fit, with each setting's
 * best hypothesis, its error and whether the fact was verified.
 *
 * It never talks to the API on its own: `onMeasure` and `onFit` are the caller's, so the requests live with the rest of
 * the app's transport and this panel stays a view.
 */
export function FingerprintPanel({
  apiBase,
  plan,
  captures,
  onMeasure,
  onFit,
  isBusy = false
}: {
  apiBase: string;
  /** The sheet to dial; null while it loads. */
  plan: FingerprintPlan | null;
  captures: FingerprintCapture[];
  /** Runs one capture of the sheet, or rejects with a reason in Portuguese. */
  onMeasure: (stepId: string) => Promise<void>;
  /** Fits what was captured. */
  onFit: () => Promise<FingerprintFitResult>;
  isBusy?: boolean;
}) {
  const [fitResult, setFitResult] = useState<FingerprintFitResult | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [pendingStep, setPendingStep] = useState<string | null>(null);
  const [planState, setPlanState] = useState<FingerprintPlan | null>(plan);
  const requestRef = useRef<AbortController | null>(null);

  useEffect(() => {
    setPlanState(plan);
  }, [plan]);

  // The sheet, when the caller did not bring one: one read, cancelled on unmount.
  useEffect(() => {
    if (plan !== null) {
      return;
    }
    const controller = new AbortController();
    requestRef.current = controller;
    fetch(`${apiBase}/api/fingerprint/plan`, { method: 'POST', signal: controller.signal })
      .then((response) => (response.ok ? (response.json() as Promise<FingerprintPlan>) : Promise.reject(response)))
      .then((loaded) => setPlanState(loaded))
      .catch((reason: unknown) => {
        if (!controller.signal.aborted) {
          setError(reason instanceof Error ? reason.message : 'Não foi possível carregar o plano de impressão elétrica.');
        }
      });
    return () => controller.abort();
  }, [apiBase, plan]);

  const pending = useMemo(
    () => (planState === null ? [] : missingSteps(planState, captures)),
    [planState, captures]
  );

  const measure = useCallback(
    async (stepId: string) => {
      setError(null);
      setPendingStep(stepId);
      try {
        await onMeasure(stepId);
      } catch (reason: unknown) {
        setError(reason instanceof Error ? reason.message : 'A captura elétrica falhou.');
      } finally {
        setPendingStep(null);
      }
    },
    [onMeasure]
  );

  const fit = useCallback(async () => {
    setError(null);
    try {
      setFitResult(await onFit());
    } catch (reason: unknown) {
      setError(reason instanceof Error ? reason.message : 'O ajuste da impressão elétrica falhou.');
    }
  }, [onFit]);

  const fittedBy = useMemo(() => {
    const map = new Map<string, FingerprintFitResult['fits'][number]>();
    for (const fit of fitResult?.fits ?? []) {
      map.set(fit.testId, fit);
    }
    return map;
  }, [fitResult]);

  return (
    <Card
      title="Impressão elétrica do STEG"
      collapsible
      defaultCollapsed
      actions={
        planState === null ? undefined : (
          <Badge tone={pending.length === 0 ? 'ok' : 'neutral'} title="Configurações medidas e o plano completo.">
            {planState.steps.length - pending.length}/{planState.steps.length}
          </Badge>
        )
      }
    >
      {planState === null ? (
        <p className="field-hint">{error ?? 'Carregando o plano de impressão elétrica…'}</p>
      ) : (
        <>
          <p className="field-hint fingerprint-wiring">{planState.wiring}</p>
          <p className="field-hint">
            Varredura de {planState.sweepLowHz} a {(planState.sweepHighHz / 1000).toFixed(0)} kHz. Toque cada
            configuração no DSP e clique em <strong>Medir</strong> na linha dela; a de bypass (E0) é a referência de
            todas as outras.
          </p>

          <ul className="fingerprint-list">
            {planState.steps.map((step) => {
              const capture = captures.find((entry) => entry.stepId === step.id);
              const fitted = fittedBy.get(step.id);
              return (
                <li key={step.id} className="fingerprint-step">
                  <div className="fingerprint-step-main">
                    <Badge tone={stepBadgeTone(step.kind)} title={`Configuração ${step.id}`}>
                      {step.kind === 'Bypass' ? 'E0' : step.id}
                    </Badge>
                    <span className="fingerprint-step-title">{step.title}</span>
                  </div>

                  <div className="fingerprint-step-actions">
                    {capture !== undefined ? (
                      <Badge
                        tone={captureBadgeTone(capture.quality.overall)}
                        title={`Nível de pico ${capture.peakDbfs.toFixed(1)} dBFS`}
                      >
                        medida
                      </Badge>
                    ) : (
                      <Button
                        onClick={() => void measure(step.id)}
                        disabled={isBusy || pendingStep !== null}
                        title="Captura esta configuração pelo sweep elétrico."
                      >
                        {pendingStep === step.id ? 'Medindo…' : 'Medir'}
                      </Button>
                    )}
                    {fitted !== undefined && (
                      <Badge
                        tone={fitted.verified ? 'ok' : 'warn'}
                        title={fitted.message}
                      >
                        {fitted.verified ? 'verificado' : 'fora do limite'}
                      </Badge>
                    )}
                  </div>

                  {fitted !== undefined && (
                    <p className="fingerprint-result">
                      {fitted.hypothesis} — {formatFitError(fitted.error)}
                    </p>
                  )}
                </li>
              );
            })}
          </ul>

          <div className="inline-row">
            <Button
              variant="primary"
              onClick={() => void fit()}
              disabled={isBusy || captures.length === 0}
              title="Ajusta as capturas, verifica os fatos dentro dos limites e mantém os demais como estavam."
            >
              Ajustar impressão elétrica
            </Button>
            <Badge tone={isPlanComplete(planState, captures) ? 'ok' : 'neutral'}>
              {isPlanComplete(planState, captures)
                ? 'Plano completo'
                : `${pending.length} configuração(ões) sem medir`}
            </Badge>
          </div>

          {error !== null && <p className="fingerprint-error">{error}</p>}

          {fitResult !== null && fitResult.messages.length > 0 && (
            <ul className="fingerprint-messages">
              {fitResult.messages.map((message, index) => (
                <li key={index}>{message}</li>
              ))}
            </ul>
          )}
        </>
      )}
    </Card>
  );
}
