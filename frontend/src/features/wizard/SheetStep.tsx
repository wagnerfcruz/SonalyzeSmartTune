import { useMemo, useState } from 'react';
import type { FineTuneContext } from '../finetune/context';
import { fineTuneContextOf } from '../finetune/context';
import { wizardApi } from '../../api/client';
import type { DspSheetDto, ExportSheetDto } from '../../api/types';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { driverLossLines, saveSheetFile, sheetMetrics, toSheetPreset } from './sheet';
import type { SheetPreset } from './sheet';
import { useWizardRequest } from './useWizardRequest';

/**
 * The Folha_STEG screen (Req. 21.5–21.7): one table per channel with the delay in ms (two decimals) and in cm, the
 * polarity at 0° or 180°, the phase controls only when the profile verified their laws, the crossover and the gain;
 * the driver's preset and, when the solution has it, "Ambos" with what the driver loses; and the export that writes the
 * JSON and the CSV and records the sheet as the project's next configuration version.
 */
export function SheetStep({
  driver,
  both,
  driverLoss,
  applied,
  busy,
  onOpenFineTune
}: {
  driver: DspSheetDto;
  /** The "Ambos" preset's sheet; null when the solution has none (Req. 21.6). */
  both: DspSheetDto | null;
  driverLoss: { junction: string; marginLossOct: number; sumLossDeltaDb: number }[] | null;
  /** The candidate the user applied on the results screen, and the confirmation they gave it; null when the sheet came
   * from the best candidate. The export sends it so the files and the recorded version are the sheet on screen. */
  applied: { rank: number; confirmed: boolean } | null;
  busy: boolean;
  /**
   * Opens the junction fine tune on the version this sheet was exported as (Req. 22.1, 22.7). It receives the sheet's own
   * context — the exported version, the preset and candidate, the round and the point — so the tool never opens on
   * whatever version the project happens to report.
   */
  onOpenFineTune?: (context: FineTuneContext) => void;
}) {
  const { run, busy: exporting, error } = useWizardRequest();
  const [kind, setKind] = useState<'Driver' | 'Both'>('Driver');
  const [saved, setSaved] = useState<ExportSheetDto | null>(null);
  const preset: SheetPreset = useMemo(
    () => toSheetPreset(kind === 'Both' && both ? both : driver, kind === 'Both' && both ? 'Both' : 'Driver'),
    [kind, driver, both]);
  const loss = useMemo(() => driverLossLines(driverLoss), [driverLoss]);
  // The metrics follow the preset on screen: the "Ambos" sheet has its own context and its own readings.
  const sheet = kind === 'Both' && both ? both : driver;
  const metrics = useMemo(() => sheetMetrics(sheet), [sheet]);

  function exportSheet() {
    void run(async signal => {
      const result = await wizardApi.exportSheet({
        presetKind: preset.kind,
        roundId: sheet.context.roundId,
        candidateId: applied ? String(applied.rank) : null,
        confirmCycleSkip: applied?.confirmed ?? false
      }, signal);
      if (!signal.aborted) setSaved(result);
    });
  }

  return <div className="wizard-sheet">
    <div className="wizard-sheet-tabs" role="tablist" aria-label="Presets da folha">
      <Button variant={preset.kind === 'Driver' ? 'primary' : 'ghost'} onClick={() => setKind('Driver')}
        title="Folha do preset do motorista.">Preset 1 — Motorista</Button>
      {both && <Button variant={preset.kind === 'Both' ? 'primary' : 'ghost'} onClick={() => setKind('Both')}
        title="Folha do preset Ambos, com a perda do motorista.">Preset 2 — Ambos</Button>}
    </div>
    <Card title={preset.title} actions={<Badge>{preset.lines.length} canais</Badge>}>
      <table className="wizard-table wizard-sheet-table">
        <thead>
          <tr>
            <th scope="col">Canal</th>
            <th scope="col">Delay (ms)</th>
            <th scope="col">Delay (cm)</th>
            <th scope="col">Polaridade</th>
            <th scope="col">Fase</th>
            <th scope="col">Passa-altas</th>
            <th scope="col">Passa-baixas</th>
            <th scope="col">Ganho (dB)</th>
          </tr>
        </thead>
        <tbody>
          {preset.lines.map(line => <tr key={line.channelId}>
            <th scope="row">{line.channelName}</th>
            <td>{line.delayMsText}</td>
            <td>{line.delayCmText}</td>
            <td>{line.polarityText}</td>
            <td>
              {line.phaseText}
              {line.phaseUnverified && (
                <Badge tone="neutral" title="A lei de fase deste perfil não está verificada.">não verificada</Badge>
              )}
            </td>
            <td>{line.highPass.text ?? '—'}</td>
            <td>{line.lowPass.text ?? '—'}</td>
            <td>{line.gainText}</td>
          </tr>)}
        </tbody>
      </table>
      {preset.kind === 'Both' && <div className="wizard-driver-loss">
        <h4>Perda do motorista</h4>
        {loss.length === 0
          ? <p role="status">A perda do motorista não foi lida para esta solução.</p>
          : <table className="wizard-table">
              <thead><tr><th scope="col">Junção</th><th scope="col">Margem perdida</th><th scope="col">Perda de soma</th></tr></thead>
              <tbody>
                {loss.map(line => <tr key={line.junction}>
                  <td>{line.junction}</td>
                  <td>{line.marginLossText}</td>
                  <td>{line.sumLossText}</td>
                </tr>)}
              </tbody>
            </table>}
      </div>}
    </Card>
    <Card title="Métricas da solução">
      <dl className="wizard-metrics">
        {metrics.available.map(metric => <div key={metric.key}>
          <dt>{metric.label}</dt>
          <dd>{metric.display}</dd>
        </div>)}
        {metrics.unavailable.map(metric => <div key={metric.key} className="wizard-metric-unavailable">
          <dt>{metric.label}</dt>
          <dd>{metric.reason}</dd>
        </div>)}
      </dl>
    </Card>
    <div className="wizard-sheet-actions">
      <Button variant="primary" disabled={busy || exporting} onClick={exportSheet}
        title="Grava o JSON e o CSV e registra a folha como nova versão de configuração do projeto.">
        {exporting ? 'Exportando…' : 'Exportar a folha'}
      </Button>
      <p className="wizard-hint">A exportação grava o JSON e o CSV e acrescenta a folha como nova versão de configuração.</p>
      {onOpenFineTune && <Button
        disabled={busy || exporting || saved === null}
        title={saved === null
          ? 'Exporte a folha primeiro: o ajuste fino precisa da versão que a exportação grava.'
          : 'Abre o ajuste fino da junção sobre a versão exportada, para gravar a variante a partir dela.'}
        onClick={() => {
          // The tool opens on the version the EXPORT recorded, never on the project's current one: a sheet exported as v1
          // while the project still reports v0 must not open the fine tune on v0.
          if (saved !== null) onOpenFineTune(fineTuneContextOf(saved.sheet, saved.configVersionId, saved.presetKind));
        }}
      >
        Ajuste fino da junção
      </Button>}
      {onOpenFineTune && saved === null && (
        <p className="wizard-hint" role="status">
          Exporte a folha para abrir o ajuste fino sobre a versão que ela grava.
        </p>
      )}
    </div>
    {saved && <div className="wizard-sheet-files" role="status">
      <p>Folha exportada como {saved.configVersionId}.</p>
      <Button onClick={() => saveSheetFile(saved.jsonFileName, saved.json)} title="Baixar o JSON da folha.">
        {saved.jsonFileName}
      </Button>
      <Button onClick={() => saveSheetFile(saved.csvFileName, saved.csv)} title="Baixar o CSV da folha.">
        {saved.csvFileName}
      </Button>
    </div>}
    {error && <p role="alert">{error}</p>}
  </div>;
}