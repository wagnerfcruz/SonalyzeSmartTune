import { useMemo, useState } from 'react';
import { wizardApi } from '../../api/client';
import type { ApplyCandidateDto, DspSheetDto } from '../../api/types';
import { AcousticChart } from '../../components/charts/AcousticChart';
import { SpectralQualityBar } from '../../components/charts/SpectralQualityBar';
import { Badge } from '../../components/ui/Badge';
import { Card } from '../../components/ui/Card';
import { JunctionFineTune } from '../finetune/JunctionFineTune';
import { resultsView } from './results';
import type { ResultsInput } from './results';
import { SubCandidatesPanel } from './SubCandidatesPanel';
import { TrunkBassPanel } from './TrunkBassPanel';
import { useWizardRequest } from './useWizardRequest';

/**
 * The results screen (Req. 21.1–21.4): each junction's three best crossovers with the chart of the predicted sum, the
 * subwoofer's candidates with their metrics and labels, the proposed gains and the trunk-bass diagnosis. Applying a
 * candidate hands the resulting sheet up, so the sheet screen shows exactly what the user chose.
 */
export function ResultsStep({
  solution,
  roundId,
  busy,
  onApplied,
  next
}: {
  solution: ResultsInput;
  /** The round the diagnosis runs on; null when the project has none yet. */
  roundId: string | null;
  busy: boolean;
  /** The sheet the applied candidate produced, and the candidate and confirmation that produced it. */
  onApplied: (sheet: DspSheetDto, rank: number, confirmed: boolean) => void;
  next: () => void;
}) {
  const view = useMemo(() => resultsView(solution), [solution]);
  const { run, busy: applying, error } = useWizardRequest();
  const [applied, setApplied] = useState<ApplyCandidateDto | null>(null);
  const [eqOnMag, setEqOnMag] = useState(true);

  function apply(rank: number, confirmed: boolean) {
    void run(async signal => {
      const result = await wizardApi.applyCandidate(
        { candidateId: String(rank), confirmCycleSkip: confirmed, presetKind: 'Driver' }, signal);
      if (signal.aborted) return;
      setApplied(result);
      if (result.sheet) onApplied(result.sheet, rank, confirmed);
    });
  }

  return <div className="wizard-results">
    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 12 }}>
      <p role="status" style={{ margin: 0 }}>Estado da solução: {view.status}</p>
      <label className="inline-toggle" style={{ cursor: 'pointer' }}>
        <input type="checkbox" checked={eqOnMag} onChange={(e) => setEqOnMag(e.target.checked)} />
        <span>Pré-visualizar filtros/ganhos (EQ on MAG)</span>
      </label>
    </div>
    {view.warnings.length > 0 && <ul role="alert" className="wizard-warnings">
      {view.warnings.map((warning, index) => <li key={index}>{warning}</li>)}
    </ul>}
    {view.junctions.map(junction => <Card key={junction.junction} title={junction.name}>
      {junction.chart ? (
        <>
          <SpectralQualityBar points={junction.chart.series[0]?.data} xRangeHz={[20, 20000]} />
          <AcousticChart
            spec={
              eqOnMag
                ? junction.chart
                : {
                    ...junction.chart,
                    series: junction.chart.series.slice(0, 1).map((s) => ({
                      ...s,
                      name: `${s.name} (referência sem alternativas)`,
                      color: '#94a3b8'
                    }))
                  }
            }
            height="240px"
          />
        </>
      ) : (
        <p role="status">Nenhum candidato desta junção tem soma prevista.</p>
      )}
      <table className="wizard-table">
        <thead>
          <tr>
            <th scope="col">#</th>
            <th scope="col">Passa-baixas</th>
            <th scope="col">Passa-altas</th>
            <th scope="col">Cruzamento</th>
            <th scope="col">Margem</th>
            <th scope="col">Perda</th>
          </tr>
        </thead>
        <tbody>
          {junction.candidates.map(candidate => <tr key={candidate.rank}>
            <td>{candidate.rank}</td>
            <td>{candidate.lowPassText}</td>
            <td>{candidate.highPassText}</td>
            <td>{candidate.crossingText} Hz</td>
            <td>{candidate.marginText}</td>
            <td>{candidate.lossText}</td>
          </tr>)}
        </tbody>
      </table>
    </Card>)}
    <SubCandidatesPanel candidates={view.subCandidates} busy={busy || applying} onApply={apply} />
    <Card title="Ajuste Fino de Junção (Cockpit)" collapsible defaultCollapsed>
      <JunctionFineTune roundId={roundId} />
    </Card>
    <TrunkBassPanel roundId={roundId} />
    <Card title="Ganhos propostos">
      <table className="wizard-table">
        <thead><tr><th scope="col">Canal</th><th scope="col">Ganho</th></tr></thead>
        <tbody>
          {view.gains.map(gain => <tr key={gain.channelId}>
            <td>{gain.channelId}</td>
            <td>{gain.gainText} dB {gain.isCut && <Badge tone="info">corte</Badge>}</td>
          </tr>)}
        </tbody>
      </table>
    </Card>
    <Card title="Registro de decisões">
      {view.logLines.length === 0
        ? <p role="status">A solução não registrou decisões.</p>
        : <ol className="wizard-log">
            {view.logLines.map((line, index) => <li key={index}>{line}</li>)}
          </ol>}
    </Card>
    {applied && <p role="status">{applied.message}</p>}
    {error && <p role="alert">{error}</p>}
    <button type="button" className="ui-button ui-button-primary" onClick={next}>Ver a folha do DSP</button>
  </div>;
}