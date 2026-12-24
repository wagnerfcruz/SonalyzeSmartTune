import { useEffect, useState } from 'react';
import { ApiError } from '../../api/client';
import { exportApi, refinementApi } from '../../api/tools';
import type { DspExport, ExportFormat, RefinementSession } from '../../api/tools';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { useWizardRequest } from '../wizard/useWizardRequest';
import { Field, NeedsBase, Problem, channelName, num, useSetup } from './common';

const VERDICTS: Record<string, { label: string; tone: 'ok' | 'fail' | 'warn' }> = {
  Equivalent: { label: 'Conferido', tone: 'ok' },
  Pending: { label: 'Falta conferir', tone: 'warn' }, Unsupported: { label: 'Conferir à mão', tone: 'warn' }
};
const verdictOf = (value: string) => VERDICTS[value] ?? { label: 'Diferente do projeto', tone: 'fail' as const };

function download(name: string, content: string) {
  const url = URL.createObjectURL(new Blob([content], { type: 'text/plain' }));
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  link.click();
  URL.revokeObjectURL(url);
}

export function ExportPanel() {
  const { setup, setupError } = useSetup();
  const [formats, setFormats] = useState<ExportFormat[]>([]);
  const [formatId, setFormatId] = useState('');
  const [sessions, setSessions] = useState<RefinementSession[]>([]);
  const [sessionId, setSessionId] = useState('');
  const [current, setCurrent] = useState<DspExport | null>(null);
  const [history, setHistory] = useState<DspExport[]>([]);
  const [needsHighPass, setNeedsHighPass] = useState('');
  const { run, busy, error } = useWizardRequest();

  useEffect(() => {
    void run(async signal => {
      setFormats((await exportApi.formats(signal)).filter(format => format.canExport));
      setSessions((await refinementApi.sessions(signal)).filter(session => !session.onBase));
      setHistory(await exportApi.list(signal));
    });
  }, [run]);

  const format = formats.find(item => item.id === (formatId || formats[0]?.id));
  const create = (confirmMissingHighPass: boolean) => void run(async signal => {
    setNeedsHighPass('');
    try {
      const made = await exportApi.create({ formatId: format!.id, refinementSessionId: sessionId || null, confirmMissingHighPass }, signal);
      setCurrent(made);
      setHistory(await exportApi.list(signal));
    } catch (cause) {
      if (!(cause instanceof ApiError) || cause.code !== 'DSP_EXPORT_MISSING_HIGH_PASS') throw cause;
      setNeedsHighPass(cause.message);
    }
  });

  return (
    <div className="tool">
      <Card title="Exportar para o DSP">
        <p>Gera um arquivo de EQ por canal e a lista do que precisa ser digitado à mão. Depois, exporte do DSP e confira aqui se entrou certo.</p>
        <Problem>{setupError}</Problem>
        {setup && !setup.currentVersion && <NeedsBase />}
        {setup?.currentVersion && format && (
          <>
            <div className="tool-row">
              <Field label="Formato">
                <select className="dark-select" value={format.id} onChange={event => setFormatId(event.target.value)}>
                  {formats.map(item => <option key={item.id} value={item.id}>{item.name} (.{item.extension.replace(/^\./, '')})</option>)}
                </select>
              </Field>
              <Field label="O que exportar">
                <select className="dark-select" value={sessionId} onChange={event => setSessionId(event.target.value)}>
                  <option value="">Versão atual ({setup.currentVersion})</option>
                  {sessions.map(item => <option key={item.id} value={item.id}>Teste da memória B · {new Date(item.createdUtc).toLocaleString('pt-BR')}</option>)}
                </select>
              </Field>
              <Button variant="primary" disabled={busy} onClick={() => create(false)}>{busy ? 'Gerando…' : 'Gerar arquivos'}</Button>
            </div>
            {format.manualFields.length > 0 && <p className="field-hint">Este formato não leva: {format.manualFields.join(', ')}. Digite no DSP pela tabela.</p>}
          </>
        )}
        {needsHighPass && (
          <div className="tool-problem" role="alert">
            <p>{needsHighPass}</p>
            <Button onClick={() => create(true)}>Conferi a proteção, exportar assim</Button>
          </div>
        )}
        <Problem>{error}</Problem>
      </Card>

      {current && (
        <Card title={`Arquivos · ${current.formatName}`}>
          {current.files.map(file => {
            const verdict = verdictOf(file.roundTripVerdict);
            const content = current.contents[file.channelId];
            return (
              <div key={file.channelId} className="tool-note">
                <div className="tool-row">
                  <strong>{channelName(setup, file.channelId)}</strong>
                  <Badge tone={verdict.tone}>{verdict.label}</Badge>
                  {content !== undefined && <Button onClick={() => download(file.suggestedFileName, content)}>Baixar {file.suggestedFileName}</Button>}
                  {file.roundTripVerdict === 'Pending' && (
                    <Field label="Conferir com o arquivo salvo pelo DSP">
                      <input type="file" disabled={busy} onChange={event => {
                        const picked = event.target.files?.[0];
                        event.target.value = '';
                        if (picked) void run(async signal => {
                          const next = await exportApi.verify(current.id, file.channelId, await picked.text(), signal);
                          setCurrent({ ...next, contents: current.contents });
                        });
                      }} />
                    </Field>
                  )}
                </div>
                {file.roundTripNote && <p>{file.roundTripNote}</p>}
                {file.divergences.map(item => <p key={item.code + item.message}>{item.message}</p>)}
              </div>
            );
          })}
          <div className="tool-scroll">
            <table className="tool-table">
              <thead><tr><th>Saída</th><th>Canal</th><th>Delay</th><th>Polaridade</th><th>Ganho</th><th>Passa-altas</th><th>Passa-baixas</th><th>Fase</th></tr></thead>
              <tbody>{current.sheet.rows.map(row => (
                <tr key={row.channelId}>
                  <td>{row.dspOutput}</td><td>{row.channelName}</td><td>{num(row.delayMs, 2, 'ms')} ({num(row.delayCm, 1, 'cm')})</td>
                  <td>{row.invert ? 'Invertida' : 'Normal'}</td><td>{num(row.gainDb, 1, 'dB')}</td><td>{row.highPass ?? 'sem filtro'}</td>
                  <td>{row.lowPass ?? 'sem filtro'}</td><td>{row.rotationDegrees !== null ? num(row.rotationDegrees, 1, '°') : row.allPass ?? 'sem ajuste'}</td>
                </tr>
              ))}</tbody>
            </table>
          </div>
        </Card>
      )}

      {history.length > 0 && (
        <Card title={`Exportações anteriores (${history.length})`} collapsible defaultCollapsed>
          {[...history].reverse().map(item => (
            <div key={item.id} className="tool-row">
              <span>{new Date(item.createdUtc).toLocaleString('pt-BR')} · {item.formatName} · {item.configVersionId}</span>
              <Badge tone={verdictOf(item.roundTripVerdict).tone}>{verdictOf(item.roundTripVerdict).label}</Badge>
              <Button variant="ghost" onClick={() => setCurrent(item)}>Abrir</Button>
            </div>
          ))}
        </Card>
      )}
    </div>
  );
}
