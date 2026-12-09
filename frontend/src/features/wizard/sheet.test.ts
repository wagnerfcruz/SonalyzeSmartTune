import { expect, it } from 'vitest';
import type { DspSheetDto, DspSheetRowDto, SheetMetricDto } from '../../api/types';
import {
  crossoverText, driverLossLines, phaseLawUnverified, ptNumber, sheetFileMime, sheetFileStem, sheetMetrics,
  toSheetLine, toSheetPreset
} from './sheet';

const filter = (family: string, slope: number, hz: number) => ({ family, slopeDbPerOctave: slope, frequencyHz: hz });

const row = (over: Partial<DspSheetRowDto> = {}): DspSheetRowDto => ({
  channelId: 'mb-l',
  channelName: 'MB L',
  delayMs: 1.38,
  delayCm: 47.36,
  polarityDegrees: 180,
  rotationDegrees: null,
  allPass: null,
  highPass: filter('Butterworth', 24, 80),
  lowPass: null,
  gainDb: -1.5,
  delayMsText: '1,38',
  delayCmText: '47,36',
  gainText: '-1,50',
  ...over
});

const metric = (over: Partial<SheetMetricDto> = {}): SheetMetricDto => ({
  key: 'marginOct', label: 'Margem da Largura_30', unit: 'oct', value: 0.25, reason: null, display: '0,25 oct',
  reasonCode: null, ...over
});

const sheet = (rows: DspSheetRowDto[], metrics: SheetMetricDto[] = [metric()]): DspSheetDto => ({
  context: {
    intent: 'NewTuning',
    presetConfigVersionId: null,
    baseConfigVersionId: 'v0',
    candidateId: 'sol-1/driver',
    profileRevision: 'preset:steg-ss-dsp12',
    solutionId: 'sol-1',
    roundId: 'r1',
    pointId: 'p1–p9',
    channelOrGroupId: null,
    quantity: 'soma prevista na junção',
    metrics
  },
  rows
});

it('escreve o delay em ms com duas casas e em cm, e a polaridade em graus', () => {
  const line = toSheetLine(row());
  expect(line.delayMsText).toBe('1,38');
  expect(line.delayCmText).toBe('47,36');
  expect(line.polarityDegrees).toBe(180);
  expect(line.polarityText).toBe('180°');
  expect(line.gainText).toBe('-1,50');
  expect(toSheetLine(row({ polarityDegrees: 0 })).polarityText).toBe('0°');
});

it('mostra a fase somente quando verificada e mantém o crossover legível', () => {
  expect(toSheetLine(row()).rotation).toEqual({ text: null, verified: false });
  expect(toSheetLine(row()).allPass).toEqual({ text: null, verified: false });
  expect(toSheetLine(row({ rotationDegrees: 15 })).rotation).toEqual({ text: '15°', verified: true });
  const allPass = toSheetLine(row({ allPass: { order: 2, frequencyHz: 80, q: 0.707 } }));
  expect(allPass.allPass.verified).toBe(true);
  expect(allPass.allPass.text).toBe('All-pass 2ª ordem · 80 Hz · Q 0,707');
  expect(toSheetLine(row()).highPass.text).toBe('Butterworth 24 dB/oct · 80 Hz');
  expect(toSheetLine(row({ lowPass: filter('LinkwitzRiley', 24, 3150) })).lowPass.text)
    .toBe('LinkwitzRiley 24 dB/oct · 3150 Hz');
});

it('marca a fase como não verificada só quando a lei do perfil é que não foi verificada', () => {
  const unverifiedLaw = metric({
    key: 'rotationDegrees', label: 'Rotação de fase', unit: 'graus', value: null,
    reason: 'A lei de rotação deste perfil não está verificada; nenhuma rotação é proposta.',
    display: 'indisponível', reasonCode: 'LAW_NOT_VERIFIED'
  });
  const notProposed = metric({
    key: 'rotationDegrees', label: 'Rotação de fase', unit: 'graus', value: null,
    reason: 'Nenhuma rotação foi proposta para esta solução.', display: 'indisponível', reasonCode: 'NOT_PROPOSED'
  });

  expect(phaseLawUnverified(sheet([row()], [unverifiedLaw]))).toBe(true);
  expect(phaseLawUnverified(sheet([row()], [notProposed]))).toBe(false);
  expect(phaseLawUnverified(sheet([row()], [metric()]))).toBe(false);

  // The line carries the decision, so the screen never re-derives it from the row: a dash with a verified law gets no
  // warning, and the same dash with an unverified law does (Req. 21.5).
  expect(toSheetPreset(sheet([row()], [notProposed]), 'Driver').lines[0])
    .toMatchObject({ phaseText: '—', phaseUnverified: false });
  expect(toSheetPreset(sheet([row()], [unverifiedLaw]), 'Driver').lines[0])
    .toMatchObject({ phaseText: '—', phaseUnverified: true });
  expect(toSheetPreset(sheet([row({ rotationDegrees: 15 })], [unverifiedLaw]), 'Driver').lines[0])
    .toMatchObject({ phaseText: '15°', phaseUnverified: false });
});

it('formata números com vírgula decimal e sem -0', () => {
  expect(ptNumber(1.379, 2)).toBe('1,38');
  expect(ptNumber(-0.0, 2)).toBe('0,00');
  expect(ptNumber(-3.5, 2)).toBe('-3,50');
  expect(ptNumber(3150, 0)).toBe('3150');
});

it('monta os dois presets com os títulos do assistente', () => {
  const driver = toSheetPreset(sheet([row()]), 'Driver');
  expect(driver.title).toBe('Preset 1 — Motorista');
  expect(driver.lines).toHaveLength(1);
  expect(toSheetPreset(sheet([]), 'Both').title).toBe('Preset 2 — Ambos');
});

it('mostra a perda do motorista em octaves e dB, e nada quando não foi lida', () => {
  expect(driverLossLines(null)).toEqual([]);
  expect(driverLossLines([{ junction: 'sub-midbass', marginLossOct: 0.05, sumLossDeltaDb: 0.3 }])).toEqual([
    { junction: 'sub-midbass', marginLossText: '0,05 oct', sumLossText: '0,30 dB' }
  ]);
});

it('separa as métricas lidas das indisponíveis e nomeia os arquivos', () => {
  const unavailable = metric({ key: 'powerSumDb', value: null, reason: 'sem soma de potência', display: 'indisponível' });
  const split = sheetMetrics(sheet([row()], [metric(), unavailable]));
  expect(split.available.map(m => m.key)).toEqual(['marginOct']);
  expect(split.unavailable.map(m => m.key)).toEqual(['powerSumDb']);
  expect(sheetFileStem('Driver')).toBe('folha-steg-motorista');
  expect(sheetFileStem('Both')).toBe('folha-steg-ambos');
});

it('devolve nulo para um crossover ausente', () => {
  expect(crossoverText(null)).toBeNull();
  expect(toSheetLine(row({ highPass: null })).highPass.text).toBeNull();
});

it('dá a cada arquivo exportado o tipo que a extensão pede', () => {
  expect(sheetFileMime('folha-steg-motorista.json')).toBe('application/json');
  expect(sheetFileMime('folha-steg-motorista.csv')).toBe('text/csv');
});