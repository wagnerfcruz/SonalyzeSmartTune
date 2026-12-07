import { afterEach, expect, it, vi } from 'vitest';
import { createElement } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { wizardApi } from '../../api/client';
import { CycleSkipConfirmDialog } from './CycleSkipConfirmDialog';
import { cycleSkipExplanation, resultsView, subCandidateViews } from './results';
import type { ResultsInput } from './results';

const filter = (family: string, slope: number, hz: number) => ({ family, slopeDbPerOctave: slope, frequencyHz: hz });
const sum = (bias: number): [number, number | null][] => [[80, -3 + bias], [100, -1 + bias], [125, -2 + bias]];

const candidate = (over: Partial<ResultsInput['subCandidates'][number]> = {}): ResultsInput['subCandidates'][number] => ({
  frontShiftMs: 1.38, frontShiftCm: 47.36, subInvert: false, subGainDb: -3, marginOct: 0.25, worstLossDb: -2.5,
  crossingHz: 80, requiresConfirmation: false, cycleSkips: [], predictedSum: sum(0), ...over
});

const input = (over: Partial<ResultsInput> = {}): ResultsInput => ({
  status: 'Solved',
  decisionLog: 'Rodada r1.\nSolução concluída.',
  warnings: [],
  presets: [{ sheet: [{ channelId: 'sub', gainDb: 0 }, { channelId: 'mb-l', gainDb: -1.5 }] }],
  subCandidates: [candidate()],
  crossovers: [{
    junction: 'midbass-mid', name: 'Midbass ↔ mid', top: [1, 2, 3].map(rank => ({
      rank,
      lowerLowPass: filter('Butterworth', 24, 300 + rank),
      upperHighPass: filter('LinkwitzRiley', 24, 300 + rank),
      crossingHz: 320 + rank,
      worstMarginOct: 0.2 * rank,
      worstLossDb: -1 * rank,
      predictedSum: sum(rank / 10)
    }))
  }],
  ...over
});

afterEach(() => vi.unstubAllGlobals());

it('monta o top-3 de cada junção com o gráfico da soma prevista', () => {
  const view = resultsView(input());
  expect(view.junctions).toHaveLength(1);
  const junction = view.junctions[0];
  expect(junction.candidates.map(c => c.rank)).toEqual([1, 2, 3]);
  expect(junction.candidates[0].lowPassText).toBe('Butterworth 24 dB/oct · 301 Hz');
  expect(junction.candidates[0].marginText).toBe('0,20 oct');
  expect(junction.candidates[0].lossText).toBe('-1,00 dB');
  expect(junction.chart?.kind).toBe('sum');
  expect(junction.chart?.series).toHaveLength(3);
  expect(junction.chart?.series[0].data).toEqual(sum(0.1));
});

it('não desenha o gráfico quando nenhum candidato tem soma prevista', () => {
  const view = resultsView(input({ crossovers: [{
    junction: 'midbass-mid', name: 'Midbass ↔ mid',
    top: [{ rank: 1, lowerLowPass: filter('Butterworth', 24, 300), upperHighPass: filter('Butterworth', 24, 300),
      crossingHz: 300, worstMarginOct: 0.2, worstLossDb: -1, predictedSum: [] }]
  }] }));
  expect(view.junctions[0].chart).toBeNull();
});

it('mostra os candidatos do sub com métricas, rótulos e o pedido de confirmação', () => {
  const skip = { isCycleSkip: true, cycles: 2, subLate: true,
    message: 'Salto de ciclo: 2 ciclo(s), sub atrasado em relação ao candidato melhor. Confirme antes de aplicar.' };
  const views = subCandidateViews(input({ subCandidates: [
    candidate(),
    candidate({ frontShiftMs: 2.76, requiresConfirmation: true, cycleSkips: [skip] })
  ] }));

  expect(views[0]).toMatchObject({ rank: 1, requiresConfirmation: false, cycles: 0, polarityText: 'Normal' });
  expect(views[0].frontShiftText).toBe('1,38');
  expect(views[1]).toMatchObject({ rank: 2, requiresConfirmation: true, cycles: 2, subLate: true });
  expect(views[1].skipMessages).toHaveLength(1);
});

it('explica o salto de ciclo nomeando a quantidade e a direção', () => {
  const labelled = subCandidateViews(input({ subCandidates: [candidate({
    requiresConfirmation: true, cycleSkips: [{ isCycleSkip: true, cycles: 1, subLate: false, message: 'x' }]
  })] }))[0];
  expect(cycleSkipExplanation(labelled)).toBe(
    'Este candidato adianta o sub em 1 ciclo em relação ao melhor classificado. Aplicar mesmo assim?');
  expect(cycleSkipExplanation(subCandidateViews(input())[0])).toBe('');
});

it('lista os ganhos propostos, marcando os que cortam, e as linhas do registro de decisões', () => {
  const view = resultsView(input());
  expect(view.gains).toEqual([
    { channelId: 'sub', gainText: '0,00', isCut: true },
    { channelId: 'mb-l', gainText: '-1,50', isCut: true }
  ]);
  expect(view.logLines).toEqual(['Rodada r1.', 'Solução concluída.']);
});

it('o diálogo exige a confirmação explícita e não aplica nada por conta própria', () => {
  const labelled = subCandidateViews(input({ subCandidates: [candidate({
    requiresConfirmation: true, cycleSkips: [{ isCycleSkip: true, cycles: 2, subLate: true, message: 'Salto de ciclo: 2 ciclo(s).' }]
  })] }))[0];
  const confirm = vi.fn();
  const cancel = vi.fn();
  const markup = renderToStaticMarkup(createElement(CycleSkipConfirmDialog, {
    candidate: labelled, busy: false, confirm, cancel
  }));

  expect(markup).toContain('role="dialog"');
  expect(markup).toContain('Aplicar mesmo assim');
  expect(markup).toContain('Voltar aos candidatos');
  expect(markup).toContain('atrasa o sub em 2 ciclos');
  expect(confirm).not.toHaveBeenCalled();
  expect(cancel).not.toHaveBeenCalled();
});

it('envia o candidato com a confirmação e devolve a folha que a API montou', async () => {
  const fetch = vi.fn().mockResolvedValue(Response.json({
    status: 'AppliedWithConfirmation', message: 'Aplicado.', cycles: 2, subLate: true, sheet: null
  }));
  vi.stubGlobal('fetch', fetch);
  const signal = new AbortController().signal;

  await wizardApi.applyCandidate({ candidateId: '2', confirmCycleSkip: true, presetKind: 'Driver' }, signal);

  const [url, init] = fetch.mock.calls[0];
  expect(new URL(url).pathname).toBe('/api/wizard/apply-candidate');
  expect(JSON.parse(init.body)).toEqual({ candidateId: '2', confirmCycleSkip: true, presetKind: 'Driver' });
});

it('exporta o preset pedido pelo endpoint de exportação', async () => {
  const fetch = vi.fn().mockResolvedValue(Response.json({ configVersionId: 'v1' }));
  vi.stubGlobal('fetch', fetch);
  const signal = new AbortController().signal;

  await wizardApi.exportSheet({ presetKind: 'Both', roundId: 'r1' }, signal);

  const [url, init] = fetch.mock.calls[0];
  expect(new URL(url).pathname).toBe('/api/wizard/export');
  expect(JSON.parse(init.body)).toEqual({ presetKind: 'Both', roundId: 'r1' });
});