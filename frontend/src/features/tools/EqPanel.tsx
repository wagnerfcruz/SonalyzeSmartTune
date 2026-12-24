import { useMemo, useState } from 'react';
import { eqApi } from '../../api/tools';
import type { EqBand, EqPair, EqProposal } from '../../api/tools';
import type { AcousticChartSpec } from '../../charts/option';
import { seriesPalette } from '../../charts/option';
import { AcousticChart } from '../../components/charts/AcousticChart';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { useWizardRequest } from '../wizard/useWizardRequest';
import { ChannelSelect, Field, NeedsBase, Problem, channelName, num, useSetup } from './common';

/** The proposals of a review, one or two, whatever shape the API answered with. */
export function proposalsOf(review: EqProposal | EqPair | null): EqProposal[] {
  return review === null ? [] : 'left' in review ? [review.left, review.right] : [review];
}

/** The declared bank with the proposed bands over it: a proposed slot replaces the one with the same number. */
export function mergeBank(declared: readonly EqBand[], proposed: readonly EqBand[]): EqBand[] {
  const slots = new Map(declared.map(band => [band.slot, band]));
  proposed.forEach(band => slots.set(band.slot, band));
  return [...slots.values()].sort((a, b) => a.slot - b.slot);
}

export function EqPanel() {
  const { setup, setupError, reload } = useSetup();
  const [channelId, setChannelId] = useState('');
  const [pairId, setPairId] = useState('');
  const [boost, setBoost] = useState('CutsOnly');
  const [review, setReview] = useState<EqProposal | EqPair | null>(null);
  const [reviewedVersion, setReviewedVersion] = useState<string | null>(null);
  const [notice, setNotice] = useState('');
  const { run, busy, error } = useWizardRequest();
  const channel = channelId || setup?.car.channels[0]?.channelId || '';
  const proposals = useMemo(() => proposalsOf(review), [review]);
  const discard = () => { setReview(null); setNotice(''); };

  const save = (proposal: EqProposal) => void run(async signal => {
    const declared = setup?.currentChannels?.find(entry => entry.channelId === proposal.channelId)?.peqBank?.slots ?? [];
    const bank = await eqApi.saveBank(
      proposal.channelId, mergeBank(declared, proposal.bands), reviewedVersion, 'auto-eq', signal);
    setReviewedVersion(bank.configVersionId);
    setReview(current => {
      const rest = proposalsOf(current).filter(item => item.channelId !== proposal.channelId);
      return rest[0] ?? null;
    });
    setNotice(`Banco de ${channelName(setup, proposal.channelId)} gravado no projeto como versão ${bank.configVersionId ?? 'nova'}. ` +
      'Digite-o no DSP ou use Exportar.' +
      (bank.junctionsToReverify?.length ? ` Meça de novo as junções: ${bank.junctionsToReverify.join(', ')}.` : ''));
    reload();
  });

  return (
    <div className="tool">
      <Card title="Auto-EQ">
        <p>
          Propõe os filtros do equalizador a partir da medição MMM do canal, dentro do que o seu DSP aceita. Cancelamentos não
          são preenchidos com ganho: isso só gastaria potência.
        </p>
        <Problem>{setupError}</Problem>
        {setup && !setup.currentVersion && <NeedsBase />}
        {setup?.currentVersion && (
          <div className="tool-row">
            <ChannelSelect setup={setup} value={channel} onChange={value => { setChannelId(value); discard(); }} />
            <ChannelSelect setup={setup} label="Par do outro lado" empty="Sem par" value={pairId} onChange={value => { setPairId(value); discard(); }} />
            <Field label="Ganho">
              <select className="dark-select" value={boost} onChange={event => { setBoost(event.target.value); discard(); }}>
                <option value="CutsOnly">Só cortes (mais seguro)</option>
                <option value="Allowed">Permitir reforço dentro do limite</option>
              </select>
            </Field>
            <Button variant="primary" disabled={busy || pairId === channel} onClick={() => void run(async signal => {
              discard();
              const version = setup.currentVersion;
              setReview(await eqApi.review(channel, pairId || null, boost, signal));
              setReviewedVersion(version);
            })}>{busy ? 'Calculando…' : 'Calcular EQ'}</Button>
          </div>
        )}
        {notice && <p className="tool-note" role="status">{notice}</p>}
        <Problem>{error}</Problem>
        {review && 'left' in review && (
          <p>Diferença entre os lados: {num(review.differenceBeforeDb, 2, 'dB')} antes, {num(review.differenceAfterDb, 2, 'dB')} depois (previsto).</p>
        )}
      </Card>
      {proposals.map(proposal => (
        <ProposalCard key={proposal.channelId} proposal={proposal} name={channelName(setup, proposal.channelId)} busy={busy} onSave={() => save(proposal)} />
      ))}
    </div>
  );
}

function ProposalCard({ proposal, name, busy, onSave }: { proposal: EqProposal; name: string; busy: boolean; onSave: () => void }) {
  const spec = useMemo<AcousticChartSpec>(() => ({
    kind: 'magnitude', yLabel: 'dB',
    series: [
      { id: 'eq', name: 'EQ total', color: seriesPalette[0], data: proposal.totalEqDb },
      { id: 'mask', name: 'Ganho máximo permitido', color: seriesPalette[2], data: proposal.maxGainMaskDb, dash: 'dashed' }
    ]
  }), [proposal]);
  return (
    <Card title={name}>
      <p>
        Erro contra a curva-alvo: {num(proposal.rmsErrorBeforeDb, 2, 'dB')} antes, {num(proposal.rmsErrorAfterDb, 2, 'dB')} depois
        (previsto). Maior reforço: {num(proposal.highestBoostDb, 1, 'dB')}.
      </p>
      {proposal.reason && <p className="tool-note">{proposal.reason}</p>}
      {proposal.warnings.map(warning => <p key={warning} className="tool-note">{warning}</p>)}
      <div className="tool-chart"><AcousticChart spec={spec} /></div>
      {proposal.bands.length > 0 && (
        <div className="tool-scroll">
          <table className="tool-table">
            <thead><tr><th>Slot</th><th>Tipo</th><th>Frequência</th><th>Ganho</th><th>Q</th></tr></thead>
            <tbody>{proposal.bands.map(band => (
              <tr key={band.slot}>
                <td>{band.slot}</td><td>{band.type}</td><td>{num(band.frequencyHz, 0, 'Hz')}</td>
                <td>{num(band.gainDb, 1, 'dB')}</td><td>{num(band.q, 2)}</td>
              </tr>
            ))}</tbody>
          </table>
        </div>
      )}
      <div className="tool-row">
        <Button variant="primary" disabled={busy || !proposal.changed} onClick={onSave}>Gravar no projeto</Button>
        {!proposal.changed && <span className="field-hint">Nada a corrigir neste canal.</span>}
      </div>
    </Card>
  );
}
