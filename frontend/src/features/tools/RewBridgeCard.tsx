import { useState } from 'react';
import { rewApi } from '../../api/tools';
import type { RewMeasurement, RewStatus } from '../../api/tools';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { POINTS, importDestination } from '../rew/RewImportCard';
import { useWizardRequest } from '../wizard/useWizardRequest';
import { ChannelSelect, Field, NeedsBase, Problem, num, useSetup } from './common';

/** Brings a measurement straight from the open REW into the project's round, through the same quality gates as a file. */
export function RewBridgeCard({ onImported }: { onImported?: () => void }) {
  const { setup, setupError, reload } = useSetup();
  const [status, setStatus] = useState<RewStatus | null>(null);
  const [measurements, setMeasurements] = useState<RewMeasurement[]>([]);
  const [uuid, setUuid] = useState('');
  const [channelId, setChannelId] = useState('');
  const [pointId, setPointId] = useState('');
  const [notice, setNotice] = useState('');
  const { run, busy, error } = useWizardRequest();
  const next = setup ? importDestination(setup) : null;
  const channel = channelId || next?.channelId || '';
  const point = pointId || next?.pointId || 'p1';
  const usable = measurements.filter(item => item.hasImpulseResponse);
  const measurement = uuid || usable[0]?.uuid || '';

  return (
    <Card title="Trazer direto do REW aberto" collapsible defaultCollapsed>
      <p className="field-hint">No REW, abra Preferences, API e ligue o servidor. As medições abertas aparecem aqui, sem exportar arquivo.</p>
      <Problem>{setupError}</Problem>
      <Button disabled={busy} onClick={() => void run(async signal => {
        setNotice('');
        const current = await rewApi.status(signal);
        setStatus(current);
        setMeasurements(current.reachable ? (await rewApi.measurements(signal)).measurements : []);
      })}>{busy ? 'Aguarde…' : 'Procurar o REW'}</Button>
      {status && (
        <p className="tool-note" role="status">
          {status.message ?? (status.reachable ? `REW ${status.applicationVersion ?? ''} conectado.` : `O REW não respondeu na porta ${status.port}.`)}
          {status.reachable && usable.length === 0 && ' Nenhuma medição aberta tem resposta ao impulso; médias RMS e MMM não servem aqui.'}
        </p>
      )}
      <Problem>{error}</Problem>
      {setup && !setup.round && <NeedsBase />}
      {setup?.round && usable.length > 0 && (
        <div className="tool-row">
          <Field label="Medição">
            <select className="dark-select" value={measurement} onChange={event => setUuid(event.target.value)}>
              {usable.map(item => <option key={item.uuid} value={item.uuid}>{item.name ?? item.uuid} · {num(item.sampleRateHz, 0, 'Hz')}</option>)}
            </select>
          </Field>
          <ChannelSelect setup={setup} value={channel} onChange={setChannelId} />
          <Field label="Ponto do microfone">
            <select className="dark-select" value={point} onChange={event => setPointId(event.target.value)}>
              {POINTS.map(item => <option key={item} value={item}>{item}</option>)}
            </select>
          </Field>
          <Button variant="primary" disabled={busy || !status?.canImport} onClick={() => void run(async signal => {
            const result = await rewApi.import([{ measurementUuid: measurement, channelId: channel, pointId: point, roundId: setup.round!.id }], signal);
            setNotice(result.importedCount > 0 ? 'Medição importada para o projeto.'
              : result.items[0]?.failureMessage ?? result.message ?? 'A medição foi recusada.');
            if (result.importedCount === 0) return;
            setChannelId(''); setPointId('');
            reload();
            onImported?.();
          })}>Importar</Button>
        </div>
      )}
      {notice && <p className="tool-note" role="status">{notice}</p>}
    </Card>
  );
}
