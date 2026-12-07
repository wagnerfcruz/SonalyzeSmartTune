import { useMemo, useState } from 'react';
import { AcousticChart } from '../../components/charts/AcousticChart';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { seriesPalette } from '../../charts/option';
import { CycleSkipConfirmDialog } from './CycleSkipConfirmDialog';
import { cycleSkipExplanation } from './results';
import type { SubCandidateView } from './results';

/**
 * The subwoofer's three candidates (Req. 21.2): each with its metrics, its predicted sum and, when it carries a
 * Salto_de_Ciclo label, the confirmation the user must give before it is applied (Req. 21.3). Choosing a labelled
 * candidate opens the dialog instead of applying it; choosing an unlabelled one applies it straight away.
 */
export function SubCandidatesPanel({
  candidates,
  busy,
  onApply
}: {
  candidates: SubCandidateView[];
  busy: boolean;
  /** Applies the candidate at `rank`; `confirmed` is true only when the dialog was accepted. */
  onApply: (rank: number, confirmed: boolean) => void;
}) {
  const [pending, setPending] = useState<SubCandidateView | null>(null);
  const chart = useMemo(() => {
    const series = candidates
      .filter(candidate => candidate.predictedSum.length > 0)
      .map((candidate, index) => ({
        id: `sub-${candidate.rank}`,
        name: `${candidate.rank}º candidato`,
        color: seriesPalette[index % seriesPalette.length],
        data: candidate.predictedSum
      }));
    return series.length === 0 ? null : { kind: 'sum' as const, series, yLabel: 'Soma prevista (dB)' };
  }, [candidates]);

  return <>
    <Card title="Candidatos do sub" actions={<Badge>{candidates.length}</Badge>}>
      {candidates.length === 0 && <p role="status">Nenhum candidato do sub foi certificado para esta solução.</p>}
      {chart && <AcousticChart spec={chart} height="240px" />}
      <table className="wizard-table">
        <thead>
          <tr>
            <th scope="col">#</th>
            <th scope="col">Frente</th>
            <th scope="col">cm</th>
            <th scope="col">Polaridade</th>
            <th scope="col">Ganho</th>
            <th scope="col">Margem</th>
            <th scope="col">Perda</th>
            <th scope="col">Cruzamento</th>
            <th scope="col">Ação</th>
          </tr>
        </thead>
        <tbody>
          {candidates.map(candidate => <tr key={candidate.rank}>
            <td>{candidate.rank}</td>
            <td>{candidate.frontShiftText} ms</td>
            <td>{candidate.frontShiftCmText}</td>
            <td>{candidate.polarityText}</td>
            <td>{candidate.subGainText} dB</td>
            <td>{candidate.marginText}</td>
            <td>{candidate.lossText}</td>
            <td>{candidate.crossingText} Hz</td>
            <td>
              {candidate.requiresConfirmation && <Badge tone="warn" title={candidate.skipMessages.join(' ')}>Salto de ciclo</Badge>}
              <Button
                disabled={busy}
                onClick={() => (candidate.requiresConfirmation ? setPending(candidate) : onApply(candidate.rank, false))}
                title={candidate.requiresConfirmation
                  ? cycleSkipExplanation(candidate)
                  : 'Aplica este candidato e monta a folha do STEG.'}
              >
                {candidate.requiresConfirmation ? 'Confirmar…' : 'Aplicar'}
              </Button>
            </td>
          </tr>)}
        </tbody>
      </table>
    </Card>
    {pending && <CycleSkipConfirmDialog
      candidate={pending}
      busy={busy}
      cancel={() => setPending(null)}
      confirm={() => {
        const rank = pending.rank;
        setPending(null);
        onApply(rank, true);
      }}
    />}
  </>;
}