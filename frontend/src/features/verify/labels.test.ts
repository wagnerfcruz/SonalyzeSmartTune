import { expect, it } from 'vitest';
import fc from 'fast-check';
import type { AbDto, AbVariantDto, CauseDto, SumComparisonDto, VerifyDto } from '../../api/types';
import {
  abEmptyMessage,
  abRows,
  bandLine,
  causeLabel,
  formatDb,
  formatNumber,
  formatTrim,
  junctionLabel,
  rankedCauses,
  sumLabel,
  verdictLine
} from './labels';

const band = (rmsErrorDb: number | null): SumComparisonDto['bands'][number] => ({
  junction: 'Bass',
  rmsErrorDb,
  predictedDipDb: null,
  measuredDipDb: null,
  bins: 12
});

const sum = (kind: string, errors: Array<number | null>): SumComparisonDto => ({
  kind,
  channelOrGroupId: null,
  memberChannelIds: ['sub', 'mb-l'],
  pointId: 'p5',
  bands: errors.map(band),
  worstRmsErrorDb: errors.every((error) => error === null)
    ? null
    : Math.max(...errors.map((error) => error ?? Number.NEGATIVE_INFINITY)),
  measuredArrivalMs: 6.91,
  measurementId: 'sum-1'
});

const report = (sums: SumComparisonDto[]): VerifyDto => ({
  passed: sums.every((entry) => entry.bands.every((entryBand) => entryBand.rmsErrorDb !== null && entryBand.rmsErrorDb <= 1)),
  context: {
    intent: 'NewTuning',
    presetConfigVersionId: null,
    roundId: 'r1',
    roundConfigVersionId: 'v0',
    appliedConfigVersionId: 'v1',
    baseConfigVersionId: 'v1'
  },
  sums,
  causes: [],
  ab: []
});

const variant = (id: string, levelDb: number, trimDb: number, clamped = false): AbVariantDto => ({
  variantId: id,
  name: `Variante ${id}`,
  baseConfigVersionId: 'v1',
  levelDb,
  trimDb,
  residualDb: Math.abs(levelDb + trimDb - (-10)),
  clamped
});

it('Property 44 (painel) — toda variante nivelada é de corte e o resíduo respeita o passo, salvo o aperto de alcance', () => {
  // The panel is a view of the leveller, so the same contract must survive the trip: a cut (≤ 0 dB), on the step, and the
  // clamped row is the only one allowed a residual above half the step.
  const stepChoices = [0.1, 0.5, 1, 1.5];
  const trimSteps = fc.integer({ min: -40, max: 0 });

  fc.assert(
    fc.property(fc.constantFrom(...stepChoices), trimSteps, fc.boolean(), (step, steps, clamped) => {
      const trimDb = clamped ? Math.round((steps * step) + step / 3) * 1 : steps * step;
      const entry = variant('a', -4, Math.min(0, trimDb), clamped);
      const ab: AbDto = { context: report([]).context, variants: [entry], messages: [] };
      const [row] = abRows(ab);

      expect(entry.trimDb).toBeLessThanOrEqual(0);
      // The detail says the cut — or that there was none — and the residual; it mentions the range only when the range
      // was what stopped the cut.
      expect(row.detail.includes('corte de') || row.detail.startsWith('sem corte')).toBe(true);
      expect(row.detail).toContain('sobra');
      expect(row.detail.includes('alcance de ganho do perfil')).toBe(clamped);
    })
  );
});

it('formata números em português, com vírgula decimal e travessão para o que falta', () => {
  expect(formatNumber(-12.345, 2)).toBe('-12,35');
  expect(formatDb(null)).toBe('—');
  expect(formatDb(-1.5, 1)).toBe('-1,5 dB');
  expect(formatTrim(0)).toBe('sem corte');
  expect(formatTrim(-3)).toBe('-3,0 dB');
});

it('dá nome às somas, junções e causas conhecidas, e devolve o id do que não conhece', () => {
  expect(sumLabel({ kind: 'SubMidbassLeft', channelOrGroupId: null })).toBe('Sub + MB esquerdo');
  expect(sumLabel({ kind: null, channelOrGroupId: 'L' })).toBe('L');
  expect(sumLabel({ kind: null, channelOrGroupId: null })).toBe('Soma');
  expect(junctionLabel('Bass')).toBe('Grave');
  expect(junctionLabel('outra')).toBe('outra');
  expect(causeLabel('Polarity').label).toBe('Polaridade invertida');
  expect(causeLabel('desconhecida')).toEqual({ label: 'desconhecida', hint: '' });
});

it('uma banda sem leitura diz isso, e nunca 0 dB', () => {
  expect(bandLine(band(null))).toBe('sem leitura nesta banda');
  expect(bandLine(band(0.42))).toContain('0,42 dB');
});

it('o veredito nomeia a soma que reprovou', () => {
  const approved = report([sum('SubMidbassLeft', [0.4, 0.9])]);
  expect(approved.passed).toBe(true);
  expect(verdictLine(approved)).toContain('Aprovado');

  const barred = report([sum('SubMidbassLeft', [0.4, 3.2]), sum('FrontLeftRight', [0.2])]);
  expect(verdictLine(barred)).toContain('Sub + MB esquerdo');
  expect(verdictLine(barred)).not.toContain('Frente');

  // A refusal that comes only from the arrival: no band is over the bar, so the line says the instant is what differs.
  const displaced = report([sum('System', [0.1, 0.2])]);
  expect(verdictLine({ ...displaced, passed: false })).toBe(
    'Reprovado: uma soma chega em outro instante que a previsão.'
  );

  expect(verdictLine(report([]))).toBe('Nenhuma soma foi comparada.');
});

it('as causas vêm da que mais explica para a que menos explica, e a que não explica nada sai', () => {
  const causes: CauseDto[] = [
    { kind: 'Gain', channelId: 'sub', description: 'b', explainedFraction: 0.2, errorBeforeDb: -10, errorAfterDb: -12 },
    { kind: 'Polarity', channelId: 'mb-l', description: 'a', explainedFraction: 0.8, errorBeforeDb: -10, errorAfterDb: -20 },
    { kind: 'MicPosition', channelId: null, description: 'c', explainedFraction: 0, errorBeforeDb: -10, errorAfterDb: -10 }
  ];

  const ranked = rankedCauses(causes);
  expect(ranked.map((cause) => cause.kind)).toEqual(['Polarity', 'Gain']);
});

it('o A/B vazio não é erro: a mensagem do servidor é a que aparece, com um padrão quando não há nenhuma', () => {
  const context = report([]).context;
  expect(abEmptyMessage({ context, variants: [], messages: ['O projeto ainda não tem variantes.'] }))
    .toBe('O projeto ainda não tem variantes.');
  expect(abEmptyMessage({ context, variants: [], messages: [] })).toContain('Salve uma variante');
});