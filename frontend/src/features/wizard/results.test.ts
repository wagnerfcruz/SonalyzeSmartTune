import { afterEach, expect, it, vi } from 'vitest';
import { createElement } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { wizardApi } from '../../api/client';
import { CycleSkipConfirmDialog } from './CycleSkipConfirmDialog';
import { cycleSkipExplanation, diagnosisView, resultsView, subCandidateViews } from './results';
import type { ResultsInput } from './results';
import type { TrunkBassDiagnosisDto } from '../../api/types';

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

const diagnosis = (over: Partial<TrunkBassDiagnosisDto> = {}): TrunkBassDiagnosisDto => ({
  findings: [{
    cause: 'CYCLE_SKIP', priority: 2, severity: 71.5,
    title: 'Salto de ciclo do sub', detail: '2 ciclos, sub atrasado.',
    action: 'Adiante a frente em 2,76 ms.', harmonics: []
  }],
  location: 'RobustJunctionPredicted',
  locationStatement: 'A junção prevê um nulo robusto no assento.',
  residualGroupDelayMs: 2.76, residualGroupDelayReason: null, leakCrossingHz: 80, ...over
});

it('mostra os achados do diagnóstico na ordem do motor, com gravidade e números formatados', () => {
  const view = diagnosisView(diagnosis());
  expect(view.clean).toBe(false);
  expect(view.findings).toHaveLength(1);
  expect(view.findings[0]).toMatchObject({
    cause: 'CYCLE_SKIP', title: 'Salto de ciclo do sub', severityText: '71,50'
  });
  expect(view.residualDelayText).toBe('2,76 ms');
  expect(view.leakCrossingText).toBe('80 Hz');
  expect(view.location).toBe('RobustJunctionPredicted');
});

it('não inventa um delay residual quando o motor diz que ele é indisponível', () => {
  const view = diagnosisView(diagnosis({
    residualGroupDelayMs: null, residualGroupDelayReason: 'a frente já está no teto de delay.', leakCrossingHz: null
  }));
  expect(view.residualDelayText).toBeNull();
  expect(view.residualDelayReason).toBe('a frente já está no teto de delay.');
  expect(view.leakCrossingText).toBeNull();
});

it('marca como limpo um diagnóstico sem achados e leva as harmônicas com as suas frequências', () => {
  expect(diagnosisView(diagnosis({ findings: [] })).clean).toBe(true);
  const view = diagnosisView(diagnosis({ findings: [{
    cause: 'DISTORTION', priority: 6, severity: 12, title: 'Distorção audível', detail: 'HD2 acima do limite.',
    action: 'Reduza o nível do sub.', harmonics: [{ order: 2, fundamentalHz: 45, irradiatedHz: 90, ratioPercent: 7.25 }]
  }] }));
  expect(view.findings[0].harmonics).toEqual([
    { order: 2, fundamentalText: '45 Hz', irradiatedText: '90 Hz', ratioText: '7,25 %' }
  ]);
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

it('exporta o candidato aplicado, com a confirmação que ele recebeu', async () => {
  const fetch = vi.fn().mockResolvedValue(Response.json({ configVersionId: 'v2' }));
  vi.stubGlobal('fetch', fetch);
  const signal = new AbortController().signal;

  await wizardApi.exportSheet(
    { presetKind: 'Driver', roundId: 'r1', candidateId: '2', confirmCycleSkip: true }, signal);

  const [, init] = fetch.mock.calls[0];
  expect(JSON.parse(init.body)).toEqual(
    { presetKind: 'Driver', roundId: 'r1', candidateId: '2', confirmCycleSkip: true });
});

it('exporta o melhor candidato quando nenhum foi aplicado', async () => {
  const fetch = vi.fn().mockResolvedValue(Response.json({ configVersionId: 'v1' }));
  vi.stubGlobal('fetch', fetch);
  const signal = new AbortController().signal;

  await wizardApi.exportSheet({ presetKind: 'Driver', roundId: 'r1', candidateId: null, confirmCycleSkip: false }, signal);

  const [, init] = fetch.mock.calls[0];
  expect(JSON.parse(init.body).candidateId).toBeNull();
  expect(JSON.parse(init.body).confirmCycleSkip).toBe(false);
});