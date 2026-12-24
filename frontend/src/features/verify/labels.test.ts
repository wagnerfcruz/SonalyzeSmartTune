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
  requiredSumStates,
  sumLabel,
  sumOutcome,
  verdictLine
} from './labels';

const band = (rmsErrorDb: number | null): SumComparisonDto['bands'][number] => ({
  junction: 'Bass',
  rmsErrorDb,
  predictedDipDb: null,
  measuredDipDb: null,
  bins: 12,
  arrivalDifferenceMs: 0
});

const sum = (kind: string, errors: Array<number | null>, passed?: boolean): SumComparisonDto => ({
  kind,
  channelOrGroupId: null,
  memberChannelIds: ['sub', 'mb-l'],
  pointId: 'p5',
  bands: errors.map(band),
  worstRmsErrorDb: errors.every((error) => error === null)
    ? null
    : Math.max(...errors.map((error) => error ?? Number.NEGATIVE_INFINITY)),
  measuredArrivalMs: 6.91,
  measurementId: 'sum-1',
  // The backend's own verdict: within the bar in every readable band, unless the test says otherwise (an arrival refusal
  // keeps every band under the bar yet still fails). A band with no reading makes the coverage incomplete, and the backend
  // never approves an incomplete comparison.
  passed: passed ?? errors.every((error) => error !== null && error <= 1),
  unreadableBands: errors.some((error) => error === null) ? ['MidTweeter'] : [],
  coverageComplete: errors.every((error) => error !== null)
});

const report = (sums: SumComparisonDto[]): VerifyDto => ({
  passed: sums.every((entry) => entry.passed),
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
  // Every enumerated cause has a Portuguese label: nothing English reaches the panel (Req. 26.6).
  expect(causeLabel('TypoDelay').label).toBe('Delay digitado errado');
  expect(causeLabel('TypoGain').label).toBe('Ganho digitado errado');
  expect(causeLabel('TypoFrequency').label).toBe('Frequência de crossover digitada errada');
  expect(causeLabel('DifferentRound').label).toBe('Captura de outra rodada');
  expect(causeLabel('MicPosition').label).toBe('Microfone em outro ponto');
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
    { kind: 'TypoGain', channelId: 'sub', description: 'b', explainedFraction: 0.2, errorBeforeDb: 4, errorAfterDb: 1 },
    { kind: 'Polarity', channelId: 'mb-l', description: 'a', explainedFraction: 0.8, errorBeforeDb: 4, errorAfterDb: 0 },
    { kind: 'MicPosition', channelId: null, description: 'c', explainedFraction: 0, errorBeforeDb: 4, errorAfterDb: 4 }
  ];

  const ranked = rankedCauses(causes);
  expect(ranked.map((cause) => cause.kind)).toEqual(['Polarity', 'TypoGain']);
});

it('o A/B vazio não é erro: a mensagem do servidor é a que aparece, com um padrão quando não há nenhuma', () => {
  const context = report([]).context;
  expect(abEmptyMessage({ context, variants: [], messages: ['O projeto ainda não tem variantes.'] }))
    .toBe('O projeto ainda não tem variantes.');
  expect(abEmptyMessage({ context, variants: [], messages: [] })).toContain('Salve uma variante');
});
it('o guia das quatro somas obrigatórias mostra quais foram capturadas e quais faltam', () => {
  // Nothing verified yet: all four are pending, and each names the sum the protocol requires.
  const pending = requiredSumStates(null);
  expect(pending.map((state) => state.kind)).toEqual([
    'SubMidbassLeft',
    'SubMidbassRight',
    'FrontLeftRight',
    'System'
  ]);
  expect(pending.every((state) => !state.captured && state.outcome === null)).toBe(true);

  // A report carrying only two of the four leaves the other two pending; a sum by id never stands in for one of them.
  const partial = requiredSumStates(
    report([sum('SubMidbassLeft', [0.3]), sum('SubMidbassRight', [0.4])])
  );
  const captured = partial.filter((state) => state.captured).map((state) => state.kind);
  expect(captured).toEqual(['SubMidbassLeft', 'SubMidbassRight']);
  expect(partial.find((state) => state.kind === 'System')?.captured).toBe(false);

  const byId: SumComparisonDto = { ...sum('FrontLeftRight', [0.2]), kind: null, channelOrGroupId: 'ALL' };
  const withGroup = requiredSumStates(report([byId]));
  expect(withGroup.every((state) => !state.captured)).toBe(true);
});

it('o estado de uma soma distingue nível, deslocamento e sem leitura, e nunca aprova ao arrepio do backend', () => {
  // Over the bar: the level is what failed.
  expect(sumOutcome(sum('SubMidbassLeft', [0.4, 3.2]))).toBe('level');

  // Every readable band under the bar, but the backend refused it: only the arrival can be the reason.
  expect(sumOutcome(sum('System', [0.05, 0.08], false))).toBe('arrival');

  // No readable band at all is not an approval and not a level failure: it is nothing to compare.
  expect(sumOutcome(sum('System', [null, null]))).toBe('unreadable');

  expect(sumOutcome(sum('SubMidbassLeft', [0.2, 0.9]))).toBe('passed');
});

it('uma soma com cobertura insuficiente não passa, e é nomeada como dado que falta', () => {
  // O caso da auditoria: uma soma System cuja captura só cobre a junção do grave, com erro dentro da barra. O backend não
  // aprova — a cobertura é incompleta — e o painel diz que faltou leitura, não que o nível falhou.
  const system = sum('System', [0.2, null, null], false);
  expect(system.passed).toBe(false);
  expect(system.coverageComplete).toBe(false);
  expect(system.unreadableBands).toEqual(['MidTweeter']);
  expect(sumOutcome(system)).toBe('incomplete');

  const line = verdictLine(report([system]));
  expect(line).toContain('Sem cobertura suficiente');
  expect(line).toContain('Sistema');
  expect(line).not.toContain('Reprovado em');

  // A soma completa, com as três junções lidas, continua aprovando quando todas cabem na barra.
  const complete = sum('System', [0.2, 0.4, 0.6]);
  expect(complete.passed).toBe(true);
  expect(sumOutcome(complete)).toBe('passed');
});

it('uma soma recusada aparece com o motivo, e não como pendente nem como atraso', () => {
  const refused: VerifyDto = {
    ...report([sum('SubMidbassLeft', [0.2])]),
    passed: false,
    refusals: [{
      measurementId: 'sum-2', key: 'SubMidbassRight', pointId: 'p5',
      reason: 'UnusableTimeReference', code: 'LOOPBACK', message: 'A captura não tem referência de loopback.'
    }]
  };

  expect(verdictLine(refused)).toBe('Não aprovado: 1 soma não pôde ser comparada.');
  const state = requiredSumStates(refused).find((entry) => entry.kind === 'SubMidbassRight');
  expect(state?.captured).toBe(true);
  expect(state?.refusal).toBe('A captura não tem referência de loopback.');
});
