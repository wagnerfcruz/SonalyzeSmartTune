import './verify.css';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import type { CauseDto, SumComparisonDto, VerifyDto } from '../../api/types';
import {
  bandLine,
  causeLabel,
  formatDb,
  formatNumber,
  junctionLabel,
  rankedCauses,
  requiredSumStates,
  unreadableLine,
  sumLabel,
  sumOutcome,
  verdictLine
} from './labels';

/**
 * The verification panel of the Analisar area (Req. 23.1, 23.3): each sum the round measured beside the prediction the
 * applied configuration implies, band by band at the junction, and the suspected causes ordered by the part of the
 * difference each explains.
 *
 * Presentational only. The area owns the request and the session; this draws the report it is handed. A band with no
 * reading shows as "sem leitura", never as 0 dB — a capture measured too quietly is not an exact match.
 */
export function VerifyPanel({
  report,
  errorMessage,
  isLoading,
  canVerify,
  onVerify
}: {
  report: VerifyDto | null;
  /** Refusal from the backend, in Portuguese; null when the last request succeeded. */
  errorMessage: string | null;
  isLoading: boolean;
  /** False while the session has no round or no applied version to verify against. */
  canVerify: boolean;
  onVerify: () => void;
}) {
  return (
    <div className="verify-panel">
      <div className="area-toolbar">
        <Button variant="primary" onClick={onVerify} disabled={!canVerify || isLoading}
          title="Compara as somas medidas com a previsão da configuração aplicada.">
          {isLoading ? 'Verificando…' : 'Verificar somas'}
        </Button>
        {report !== null && (
          <Badge tone={report.passed ? 'ok' : 'fail'} title="Aprovação: até 1 dB por banda e sem deslocamento de chegada.">
            {report.passed ? 'Aprovado' : 'Reprovado'}
          </Badge>
        )}
        {report !== null && (
          <span className="verify-context">
            Rodada {report.context.roundId} · versão {report.context.appliedConfigVersionId ?? '—'} ·{' '}
            {report.context.intent === 'ExistingPreset' ? 'preset existente' : 'ajuste novo'}
          </span>
        )}
      </div>

      {!canVerify && (
        <p className="field-hint">
          Escolha uma rodada com somas medidas e a versão de configuração aplicada no DSP para verificar.
        </p>
      )}

      {errorMessage !== null && (
        <div className="verify-problem" role="alert">
          {errorMessage}
        </div>
      )}

      <RequiredSums report={report} />

      {report === null ? (
        <div className="chart-empty">
          <span className="chart-empty-icon">✓∿</span>
          <strong>Nada verificado ainda</strong>
          <span>Meça as quatro somas na rodada e clique em Verificar somas.</span>
        </div>
      ) : (
        <>
          <p className="verify-verdict">{verdictLine(report)}</p>
          {(report.refusals ?? []).map((refusal) => (
            <div key={refusal.measurementId} className="verify-problem">{refusal.message}</div>
          ))}

          <div className="verify-sums">
            {report.sums.map((sum) => (
              <SumCard key={`${sum.kind ?? sum.channelOrGroupId}-${sum.pointId}-${sum.measurementId}`} sum={sum} />
            ))}
          </div>

          <Card title="Causas prováveis" collapsible defaultCollapsed={report.causes.length === 0}>
            <Causes causes={report.causes} />
          </Card>
        </>
      )}
    </div>
  );
}

/**
 * The four sums the guided protocol requires (Req. 23.1), each showing whether it was captured — and, when it was, whether
 * the backend's own verdict for it passed. A pending sum says how to capture it, so the guide doubles as the protocol's
 * checklist; a sum that failed on arrival alone is called out as such rather than left looking like a level problem.
 */
function RequiredSums({ report }: { report: VerifyDto | null }) {
  const states = requiredSumStates(report);
  const captured = states.filter((state) => state.captured).length;

  return (
    <Card title="Somas obrigatórias" collapsible defaultCollapsed={captured === states.length}>
      <p className="field-hint">
        {captured} de {states.length} capturadas. Meça cada uma com o microfone no ponto do ajuste e só depois verifique.
      </p>
      <ul className="verify-required">
        {states.map((state) => {
          const sum = state.sum;
          return (
            <li key={state.kind} className="verify-required-row">
              <span className="verify-required-name">{state.label}</span>
              {state.refusal !== null ? (
                <Badge tone="fail" title="Esta soma não pôde ser comparada.">capturada · recusada</Badge>
              ) : state.outcome === null ? (
                <Badge tone="neutral" title="Ainda não capturada nesta rodada.">pendente</Badge>
              ) : state.outcome === 'passed' ? (
                <Badge tone="ok" title="Dentro de 1 dB em todas as bandas e sem deslocamento de chegada.">
                  capturada · aprovada
                </Badge>
              ) : state.outcome === 'arrival' ? (
                <Badge tone="fail" title="Chega em outro instante que a previsão.">capturada · deslocada</Badge>
              ) : state.outcome === 'level' ? (
                <Badge tone="fail" title="Alguma banda passa de 1 dB.">capturada · reprovada</Badge>
              ) : state.outcome === 'incomplete' ? (
                <Badge tone="warn" title="A captura não cobre todas as junções que esta soma nomeia.">
                  capturada · cobertura incompleta
                </Badge>
              ) : (
                <Badge tone="neutral" title="Nenhuma banda pôde ser lida.">capturada · sem leitura</Badge>
              )}
              <span className="field-hint">
                {state.refusal !== null ? state.refusal : sum === null
                  ? `Capture a soma ${state.label} nesta rodada.`
                  : state.outcome === 'arrival'
                    ? 'As magnitudes batem, mas as somas chegam em outro instante: refaça a captura nesta rodada.'
                    : state.outcome === 'level'
                      ? `Erro de ${formatDb(sum.worstRmsErrorDb, 2)}: confira os valores aplicados no DSP.`
                      : state.outcome === 'incomplete'
                        ? unreadableLine(sum)
                        : state.outcome === 'unreadable'
                          ? 'Nenhuma banda desta soma pôde ser lida; repita a captura.'
                          : `Pior banda em ${formatDb(sum.worstRmsErrorDb, 2)}.`}
              </span>
            </li>
          );
        })}
      </ul>
    </Card>
  );
}

function SumCard({ sum }: { sum: SumComparisonDto }) {
  // The badge carries the backend's own verdict, never a re-derivation from the worst band alone: a sum displaced past the
  // arrival tolerance fails even when every band's magnitude error is under the bar.
  const outcome = sumOutcome(sum);
  return (
    <Card
      title={sumLabel(sum)}
      actions={
        <Badge tone={outcome === 'passed' ? 'ok' : outcome === 'unreadable' ? 'neutral' : 'fail'}>
          {outcome === 'arrival'
            ? 'deslocada'
            : outcome === 'unreadable'
              ? 'sem leitura'
              : `pior ${formatDb(sum.worstRmsErrorDb, 2)}`}
        </Badge>
      }
    >
      <p className="verify-sum-meta">
        Ponto {sum.pointId} · membros {sum.memberChannelIds.join(', ')}
        {sum.measuredArrivalMs === null ? '' : ` · chega em ${formatNumber(sum.measuredArrivalMs, 2)} ms`}
      </p>
      <table className="verify-bands">
        <thead>
          <tr>
            <th scope="col">Junção</th>
            <th scope="col">Erro</th>
            <th scope="col">Vale previsto</th>
            <th scope="col">Vale medido</th>
          </tr>
        </thead>
        <tbody>
          {sum.bands.map((band) => (
            <tr key={band.junction}>
              <td>{junctionLabel(band.junction)}</td>
              <td title={bandLine(band)}>{band.rmsErrorDb === null ? '—' : formatDb(band.rmsErrorDb, 2)}</td>
              <td>{formatDb(band.predictedDipDb, 1)}</td>
              <td>{formatDb(band.measuredDipDb, 1)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </Card>
  );
}

function Causes({ causes }: { causes: CauseDto[] }) {
  const ranked = rankedCauses(causes);
  if (ranked.length === 0) {
    return <p className="field-hint">Nenhuma causa a apontar: a verificação não achou diferença a explicar.</p>;
  }

  return (
    <ol className="verify-causes">
      {ranked.map((cause, index) => {
        const { label, hint } = causeLabel(cause.kind);
        return (
          <li key={`${cause.kind}-${cause.channelId ?? index}`}>
            <div className="verify-cause-head">
              <strong>
                {index + 1}. {label}
                {cause.channelId === null ? '' : ` · ${cause.channelId}`}
              </strong>
              <Badge tone="info" title="Fração da diferença que esta hipótese explica.">
                {formatNumber(cause.explainedFraction * 100, 0)}%
              </Badge>
            </div>
            <p className="verify-cause-why">{cause.description}</p>
            {hint !== '' && <p className="field-hint">{hint}</p>}
            <p className="verify-cause-numbers">
              de {formatDb(cause.errorBeforeDb, 2)} para {formatDb(cause.errorAfterDb, 2)}
            </p>
          </li>
        );
      })}
    </ol>
  );
}