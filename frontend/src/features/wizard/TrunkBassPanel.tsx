import { useState } from 'react';
import { wizardApi } from '../../api/client';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { diagnosisView } from './results';
import type { DiagnosisView } from './results';
import { useWizardRequest } from './useWizardRequest';

/**
 * The trunk-bass diagnosis on the results screen (Req. 21.4): the findings the engine ordered by priority and severity,
 * the localization statement and the residual delay the front still has — or the reason it has none. The diagnosis is
 * run on demand, over the configuration being evaluated, so the screen never shows a reading of another configuration.
 * The "confirmo de ouvido" box is the only evidence that may state a confirmed frontal localization (Req. 19.14).
 */
export function TrunkBassPanel({ roundId }: { roundId: string | null }) {
  const { run, busy, error } = useWizardRequest();
  const [view, setView] = useState<DiagnosisView | null>(null);
  const [confirmed, setConfirmed] = useState(false);

  function diagnose() {
    void run(async signal => {
      const result = await wizardApi.diagnoseTrunkBass(
        { roundId: roundId ?? undefined, frontalConfirmedByListening: confirmed }, signal);
      if (!signal.aborted) setView(diagnosisView(result));
    });
  }

  return <Card title="Diagnóstico do grave no porta-malas" actions={view && <Badge>{view.findings.length}</Badge>}>
    <p className="wizard-hint">
      Responde por que o grave se localiza no porta-malas na configuração atual, com os valores a corrigir.
    </p>
    <label>
      <input type="checkbox" checked={confirmed} onChange={event => setConfirmed(event.target.checked)} />
      Confirmo, de ouvido nesta configuração, que o grave se localiza na frente
    </label>
    <div className="wizard-sheet-actions">
      <Button variant="primary" disabled={busy} onClick={diagnose} title="Roda o diagnóstico na configuração atual.">
        {busy ? 'Diagnosticando…' : 'Diagnosticar o grave'}
      </Button>
    </div>
    {view && <>
      <p role="status">{view.locationStatement}</p>
      {view.clean
        ? <p role="status">Nenhum achado foi registrado para esta configuração.</p>
        : <ol className="wizard-findings">
            {view.findings.map((finding, index) => <li key={`${finding.cause}-${index}`}>
              <strong>{finding.title}</strong>
              <Badge tone="neutral" title="Gravidade na escala do motor, de 0 a 100.">{finding.severityText}</Badge>
              <p>{finding.detail}</p>
              <p>{finding.action}</p>
              {finding.harmonics.length > 0 && <table className="wizard-table">
                <thead><tr>
                  <th scope="col">Harmônica</th>
                  <th scope="col">Fundamental</th>
                  <th scope="col">Irradia em</th>
                  <th scope="col">Nível</th>
                </tr></thead>
                <tbody>
                  {finding.harmonics.map(tone => <tr key={tone.order}>
                    <td>HD{tone.order}</td>
                    <td>{tone.fundamentalText}</td>
                    <td>{tone.irradiatedText}</td>
                    <td>{tone.ratioText}</td>
                  </tr>)}
                </tbody>
              </table>}
            </li>)}
          </ol>}
      <dl className="wizard-metrics">
        <div>
          <dt>Delay residual para a frente</dt>
          <dd>{view.residualDelayText ?? view.residualDelayReason ?? 'indisponível'}</dd>
        </div>
        {view.leakCrossingText && <div>
          <dt>Cruzamento da leitura de vazamento</dt>
          <dd>{view.leakCrossingText}</dd>
        </div>}
      </dl>
    </>}
    {error && <p role="alert">{error}</p>}
  </Card>;
}