import { useEffect, useState } from 'react';
import { envelopeApi } from '../../api/tools';
import type { Envelope, EnvelopeLimit, GainMap, JunctionLimits } from '../../api/tools';
import type { Setup } from '../../api/types';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { useWizardRequest } from '../wizard/useWizardRequest';
import { ChannelSelect, Field, NeedsBase, Problem, channelName, num, orNull, parseNum, useSetup } from './common';

type DriverRow = { fsHz: string; nominalPowerW: string; impedanceOhms: string };
const EMPTY: DriverRow = { fsHz: '', nominalPowerW: '', impedanceOhms: '' };
const text = (value: number | null) => value === null ? '' : String(value).replace('.', ',');

export function driverRows(setup: Setup, map: GainMap | null): Record<string, DriverRow> {
  return Object.fromEntries(setup.car.channels.map(channel => {
    const known = map?.drivers.find(driver => driver.channelId === channel.channelId);
    return [channel.channelId, known
      ? { fsHz: text(known.fsHz), nominalPowerW: text(known.nominalPowerW), impedanceOhms: text(known.impedanceOhms) }
      : EMPTY];
  }));
}

/** The gain map the API stores: everything already declared is kept, and each DSP output gets its own control. */
export function mapRequest(setup: Setup, map: GainMap | null, rows: Record<string, DriverRow>) {
  return {
    source: { name: map?.sourceName || 'Central multimídia' },
    dspInputs: map?.dspInputs ?? [],
    dspOutputs: setup.car.channels.map(channel => ({ outputNumber: channel.dspOutput, channelId: channel.channelId })),
    amplifiers: map?.amplifiers ?? [],
    drivers: setup.car.channels.map(channel => {
      const row = rows[channel.channelId] ?? EMPTY;
      return {
        channelId: channel.channelId, name: channel.displayName,
        fsHz: parseNum(row.fsHz), nominalPowerW: parseNum(row.nominalPowerW), impedanceOhms: parseNum(row.impedanceOhms)
      };
    }),
    controls: map?.controls.length ? map.controls : setup.car.channels.map(channel => ({
      controlId: `saida-${channel.dspOutput}`, displayName: `Ganho da saída ${channel.dspOutput} (${channel.displayName})`,
      kind: 'DspOutput', shared: false, channels: [channel.channelId]
    }))
  };
}

export function EnvelopePanel() {
  const { setup, setupError } = useSetup();
  const [map, setMap] = useState<GainMap | null>(null);
  const [envelope, setEnvelope] = useState<Envelope | null>(null);
  const [junctions, setJunctions] = useState<JunctionLimits[]>([]);
  const [rows, setRows] = useState<Record<string, DriverRow>>({});
  const [notice, setNotice] = useState('');
  const [controlId, setControlId] = useState('');
  const { run, busy, error } = useWizardRequest();

  useEffect(() => {
    if (!setup) return;
    void run(async signal => {
      const stored = await orNull(envelopeApi.map(signal));
      setMap(stored);
      setRows(driverRows(setup, stored));
      setEnvelope(await orNull(envelopeApi.get(signal)));
      setJunctions(await envelopeApi.junctions(signal));
    });
  }, [setup, run]);

  const save = () => void run(async signal => {
    const stored = await envelopeApi.saveMap(mapRequest(setup!, map, rows), signal);
    setMap(stored);
    setEnvelope(await orNull(envelopeApi.get(signal)));
    setJunctions(await envelopeApi.junctions(signal));
    setNotice('Dados dos falantes salvos. Os pisos de corte foram recalculados.');
  });

  const control = controlId || map?.controls[0]?.controlId || '';
  return (
    <div className="tool">
      <Card title="Falantes e limites seguros">
        <p>
          A Fs do falante, que vem na ficha técnica, define a frequência mais baixa em que ele pode ser cortado sem risco. Sem
          ela, o programa não inventa um limite.
        </p>
        <Problem>{setupError}</Problem>
        {setup && setup.car.channels.length === 0 && <NeedsBase />}
        {setup && setup.car.channels.length > 0 && (
          <>
            <div className="tool-scroll">
              <table className="tool-table">
                <thead><tr><th>Canal</th><th>Fs (Hz)</th><th>Potência (W)</th><th>Impedância (ohms)</th></tr></thead>
                <tbody>{setup.car.channels.map(channel => (
                  <tr key={channel.channelId}>
                    <td>{channel.displayName}</td>
                    {(['fsHz', 'nominalPowerW', 'impedanceOhms'] as const).map(key => (
                      <td key={key}>
                        <input inputMode="decimal" aria-label={`${key} de ${channel.displayName}`} value={rows[channel.channelId]?.[key] ?? ''}
                          onChange={event => setRows(current => ({
                            ...current, [channel.channelId]: { ...(current[channel.channelId] ?? EMPTY), [key]: event.target.value }
                          }))} />
                      </td>
                    ))}
                  </tr>
                ))}</tbody>
              </table>
            </div>
            <div className="tool-row"><Button variant="primary" disabled={busy} onClick={save}>Salvar falantes</Button></div>
          </>
        )}
        {notice && <p className="tool-note" role="status">{notice}</p>}
        <Problem>{error}</Problem>
      </Card>

      {junctions.length > 0 && (
        <Card title="Piso de corte por junção">
          {junctions.map(junction => (
            <div key={junction.junction}>
              <p><strong>{junction.name}</strong> · distorção máxima aceita {num(junction.thdWarnPercent, 0, '%')}</p>
              {Object.keys(junction.minSafeHighPassHzByChannel).length === 0
                ? <p className="field-hint">Informe a Fs ou meça a distorção para calcular o piso.</p>
                : <ul>{Object.entries(junction.minSafeHighPassHzByChannel).map(([channelId, hz]) => (
                  <li key={channelId}>{channelName(setup, channelId)}: não corte abaixo de {num(hz, 0, 'Hz')}</li>
                ))}</ul>}
            </div>
          ))}
        </Card>
      )}

      {envelope && setup && (
        <>
          <Card title="Margem de ganho por canal">
            <div className="tool-scroll">
              <table className="tool-table">
                <thead><tr><th>Canal</th><th>Folga digital</th><th>Folga elétrica</th><th>Reforço máximo</th><th>Compressão</th><th>Clipagem</th></tr></thead>
                <tbody>{envelope.channels.map(row => (
                  <tr key={row.channelId}>
                    <td>{channelName(setup, row.channelId)}</td>
                    <Limit limit={row.digitalHeadroomDb} /><Limit limit={row.electricalHeadroomDb} /><Limit limit={row.maxGainCeilingDb} />
                    <Limit limit={row.compressionOnsetDb} /><Limit limit={row.clippingOnsetDb} />
                  </tr>
                ))}</tbody>
              </table>
            </div>
          </Card>
          <TrialCard setup={setup} busy={busy} onSave={body => void run(async signal => {
            setEnvelope(await envelopeApi.trial({ ...body, mapRevision: envelope.mapRevision }, signal));
            setNotice('Ensaio registrado.');
          })} />
          {map && map.controls.length > 0 && (
            <Card title="Mexi em um ganho físico" collapsible defaultCollapsed>
              <p>Se você girou um ganho, veja quais versões e variantes deixaram de valer e precisam de nova medição.</p>
              <div className="tool-row">
                <Field label="Controle">
                  <select className="dark-select" value={control} onChange={event => setControlId(event.target.value)}>
                    {map.controls.map(item => <option key={item.controlId} value={item.controlId}>{item.displayName}</option>)}
                  </select>
                </Field>
                <Button disabled={busy} onClick={() => void run(async signal => {
                  const result = await envelopeApi.invalidate(control, signal);
                  const affected = [...result.invalidatedConfigVersionIds, ...result.invalidatedVariantIds];
                  setNotice(`Canais afetados: ${result.channels.map(item => channelName(setup, item)).join(', ') || 'nenhum'}. ` +
                    `Medir de novo: ${affected.join(', ') || 'nada'}.`);
                })}>Ver o que mudou</Button>
              </div>
            </Card>
          )}
        </>
      )}
    </div>
  );
}

function Limit({ limit }: { limit: EnvelopeLimit }) {
  if (limit.value === null) return <td>{num(null)}</td>;
  return <td>{num(limit.value, 1, 'dB')} <Badge tone={limit.origin === 'Measured' ? 'ok' : 'neutral'}>{limit.originLabel}</Badge></td>;
}

type Step = { level: string; volts: string; compression: boolean; clipping: boolean };
const STEP: Step = { level: '', volts: '', compression: false, clipping: false };

function TrialCard({ setup, busy, onSave }: { setup: Setup; busy: boolean; onSave: (body: Record<string, unknown>) => void }) {
  const [channelId, setChannelId] = useState(setup.car.channels[0]?.channelId ?? '');
  const [instrument, setInstrument] = useState('Oscilloscope');
  const [frequency, setFrequency] = useState('');
  const [ceiling, setCeiling] = useState('');
  const [steps, setSteps] = useState<Step[]>([STEP]);
  const edit = (index: number, change: Partial<Step>) => setSteps(current => current.map((step, at) => at === index ? { ...step, ...change } : step));
  const valid = parseNum(frequency) !== null && steps.every(step => parseNum(step.level) !== null);
  return (
    <Card title="Registrar ensaio de ganho" collapsible defaultCollapsed>
      <p>Suba o nível em degraus com um tom na frequência indicada e anote onde o sinal começa a comprimir ou deformar.</p>
      <div className="tool-row">
        <ChannelSelect setup={setup} value={channelId} onChange={setChannelId} />
        <Field label="Instrumento">
          <select className="dark-select" value={instrument} onChange={event => setInstrument(event.target.value)}>
            <option value="Oscilloscope">Osciloscópio</option><option value="Multimeter">Multímetro</option>
            <option value="AudioAnalyzer">Analisador de áudio</option><option value="DspMeter">Medidor do DSP</option>
          </select>
        </Field>
        <Field label="Frequência (Hz)"><input inputMode="decimal" value={frequency} onChange={event => setFrequency(event.target.value)} /></Field>
        <Field label="Reforço máximo (dB, opcional)"><input inputMode="decimal" value={ceiling} onChange={event => setCeiling(event.target.value)} /></Field>
      </div>
      <table className="tool-table">
        <thead><tr><th>Nível (dB)</th><th>Tensão (V)</th><th>Comprimiu</th><th>Clipou</th></tr></thead>
        <tbody>{steps.map((step, index) => (
          <tr key={index}>
            <td><input aria-label={`Nível do degrau ${index + 1}`} value={step.level} onChange={event => edit(index, { level: event.target.value })} /></td>
            <td><input aria-label={`Tensão do degrau ${index + 1}`} value={step.volts} onChange={event => edit(index, { volts: event.target.value })} /></td>
            <td><input type="checkbox" aria-label="Comprimiu" checked={step.compression} onChange={event => edit(index, { compression: event.target.checked })} /></td>
            <td><input type="checkbox" aria-label="Clipou" checked={step.clipping} onChange={event => edit(index, { clipping: event.target.checked })} /></td>
          </tr>
        ))}</tbody>
      </table>
      <div className="tool-row">
        <Button onClick={() => setSteps(current => [...current, STEP])}>Adicionar degrau</Button>
        <Button variant="primary" disabled={busy || !valid} onClick={() => onSave({
          channelId, maxGainCeilingDb: parseNum(ceiling),
          steps: steps.map(step => ({
            outputLevelDb: parseNum(step.level), rmsVoltage: parseNum(step.volts), bridged: false, frequencyHz: parseNum(frequency),
            instrument, compressionObserved: step.compression, clippingObserved: step.clipping
          }))
        })}>Salvar ensaio</Button>
      </div>
    </Card>
  );
}
