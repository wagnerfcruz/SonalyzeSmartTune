import { afterEach, expect, it, vi } from 'vitest';
import { createElement } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { ApiError, wizardApi } from '../../api/client';
import type { Channel, Setup } from '../../api/types';
import { emptyConfig, peqBankOf } from '../wizard/setup';
import { RewImportCard, canImportRew, importDestination } from './RewImportCard';
import { fineTuneChannels } from '../finetune/FineTuneArea';
import { sumRound } from '../verify/SumCaptureCard';

const sub: Channel = { channelId: 'sub', displayName: 'Sub', role: 'Subwoofer', side: 'Mono', dspOutput: 1, tapeDistanceCm: null };
const left: Channel = { channelId: 'mb-l', displayName: 'MB L', role: 'Midbass', side: 'Left', dspOutput: 2, tapeDistanceCm: 95 };
const right: Channel = { channelId: 'mb-r', displayName: 'MB R', role: 'Midbass', side: 'Right', dspOutput: 3, tapeDistanceCm: 95 };
const config = (channelId: string) => ({ ...emptyConfig(channelId), filtersDeclared: true, peqBank: peqBankOf('ConfirmedEmpty') });

const setup: Setup = {
  projectId: 'projeto',
  car: { channels: [sub, left, right], listeningPosition: 'Driver', steering: 'Lhd' },
  baseline: { id: 'v0', kind: 'Raw', channels: [config('sub'), config('mb-l'), config('mb-r')], note: null },
  round: { id: 'r1', configVersionId: 'v0', sampleRateHz: 48000 },
  currentVersion: 'v1',
  currentChannels: [config('sub'), config('mb-l'), config('mb-r')],
  captures: [],
  profile: { facts: [], grid: { maxDelayMs: 20, delayStepMs: 0.01 }, id: 'steg', displayName: 'STEG' },
  target: null
};

afterEach(() => vi.unstubAllGlobals());

it('mantém o status, o codigo e a mensagem do ProblemDetails na falha da API', async () => {
  const fetch = vi.fn().mockResolvedValue(Response.json(
    { title: 'Requisição inválida', detail: 'O canal de loopback precisa ser diferente do microfone.',
      codigo: 'CAPTURE_INVALID_INPUT', mensagem: 'O canal de loopback precisa ser diferente do microfone.' },
    { status: 400 }));
  vi.stubGlobal('fetch', fetch);

  const failure = await wizardApi.setup(new AbortController().signal).catch((cause: unknown) => cause);

  expect(failure).toBeInstanceOf(ApiError);
  const error = failure as ApiError;
  expect(error.status).toBe(400);
  expect(error.code).toBe('CAPTURE_INVALID_INPUT');
  expect(error.message).toBe('O canal de loopback precisa ser diferente do microfone.');
});

it('preserva a resposta que só traz detail', async () => {
  const fetch = vi.fn().mockResolvedValue(Response.json(
    { title: 'Conflito', detail: 'O projeto mudou durante o sweep.' }, { status: 409 }));
  vi.stubGlobal('fetch', fetch);

  const error = (await wizardApi.setup(new AbortController().signal).catch((cause: unknown) => cause)) as ApiError;

  expect(error.status).toBe(409);
  expect(error.code).toBeNull();
  expect(error.message).toBe('O projeto mudou durante o sweep.');
});

it('mantém a porta 5050 que o cliente e a API usam', async () => {
  const fetch = vi.fn().mockResolvedValue(Response.json({}));
  vi.stubGlobal('fetch', fetch);

  await wizardApi.setup(new AbortController().signal);

  expect(new URL(fetch.mock.calls[0][0]).port).toBe('5050');
});

it('guia a declaração da v0 quando a importação REW é aberta sem rodada', () => {
  // Sem v0 não há rodada, canal nem ponto a que a IR pertença: o cartão orienta a declaração em vez de importar.
  const markup = renderToStaticMarkup(createElement(RewImportCard, {}));

  expect(markup).toContain('Importar IR do REW');
  expect(markup).not.toContain('type="file"');
});

it('abre a importação já identificada com o canal e o ponto da rodada', () => {
  // Com uma rodada válida, a importação abre no canal e no ponto que o protocolo aponta como próximos.
  const destination = importDestination(setup);
  expect(destination).toEqual({ channelId: 'sub', pointId: 'p1' });
  expect(canImportRew(setup)).toBe(true);

  // Uma IR já aprovada no ponto leva a importação ao próximo ponto do mesmo canal.
  const approved = {
    ...setup,
    captures: [{ id: 'c1', channelId: 'sub', pointId: 'p1',
      quality: { overall: 'Passed' as const, checks: [] } }]
  };
  expect(importDestination(approved)).toEqual({ channelId: 'sub', pointId: 'p2' });

  // Sem rodada não há a que a IR pertença; com a v1 ativa e a rodada da v0, a importação continua válida — é a rodada
  // que decide a versão da captura.
  expect(canImportRew({ ...setup, round: null })).toBe(false);
  expect(canImportRew({ ...setup, currentVersion: 'v1' })).toBe(true);
});

it('monta o ajuste fino com os canais da junção do projeto', () => {
  // O ajuste fino lê o sub e os dois midbasses do projeto, e a variante parte da versão atual com os canais dela.
  expect(fineTuneChannels(setup).map(channel => channel.channelId)).toEqual(['sub', 'mb-l', 'mb-r']);
  expect(fineTuneChannels({ ...setup, car: { ...setup.car, channels: [sub, left] } })).toEqual([]);
  expect(setup.currentChannels?.map(channel => channel.channelId)).toEqual(['sub', 'mb-l', 'mb-r']);
});

it('grava e abre o projeto pelas rotas que já existiam', async () => {
  // As rotas de salvar e abrir existiam e nenhuma tela as alcançava: um projeto fechado perdia as capturas da sessão.
  const fetch = vi.fn()
    .mockResolvedValueOnce(Response.json([{ projectId: 'carro', lastWriteUtc: '2026-12-15T10:00:00Z' }]))
    .mockResolvedValueOnce(Response.json({ projectId: 'carro', name: 'Carro', createdUtc: '', updatedUtc: '',
      currentConfigVersionId: 'v1', captureCount: 8 }))
    .mockResolvedValueOnce(Response.json({ projectId: 'carro', name: 'Carro', createdUtc: null, updatedUtc: null,
      profileId: 'steg', currentConfigVersion: null, configVersions: [], rounds: [], variants: [], totalCaptures: 8 }));
  vi.stubGlobal('fetch', fetch);

  const signal = new AbortController().signal;
  const listed = await wizardApi.projects(signal);
  const saved = await wizardApi.saveProject('carro', 'Carro', signal);
  const opened = await wizardApi.loadProject('carro', signal);

  expect(listed).toEqual([{ projectId: 'carro', lastWriteUtc: '2026-12-15T10:00:00Z' }]);
  expect(saved.captureCount).toBe(8);
  expect(opened.totalCaptures).toBe(8);
  expect(fetch.mock.calls.map(call => new URL(call[0]).pathname)).toEqual([
    '/api/project', '/api/project/save', '/api/project/load'
  ]);
  // Abrir é POST com o identificador no corpo: a recusa de um projeto mantém o aberto intacto do lado da API.
  expect(fetch.mock.calls[2][1]).toMatchObject({ method: 'POST', body: JSON.stringify({ projectId: 'carro' }) });
});

it('compõe as quatro somas com os canais do projeto, sem a via traseira', async () => {
  // A composição que o cartão envia é a mesma que o motor resolve: o traseiro é ambiente e não entra em soma nenhuma (Req. 17).
  const { sumMembers } = await import('../verify/SumCaptureCard');
  const rear: Channel = { channelId: 'rear-l', displayName: 'Rear L', role: 'Rear', side: 'Left', dspOutput: 5, tapeDistanceCm: null };
  const withRear = { ...setup, car: { ...setup.car, channels: [sub, left, right, rear] } };

  expect(sumMembers(withRear)).toEqual({
    SubMidbassLeft: ['sub', 'mb-l'],
    SubMidbassRight: ['sub', 'mb-r'],
    FrontLeftRight: ['mb-l', 'mb-r'],
    System: ['sub', 'mb-l', 'mb-r']
  });
  // Sem o sub ou um dos midbasses, a soma daquele lado fica vazia em vez de tocar um canal só.
  expect(sumMembers({ ...setup, car: { ...setup.car, channels: [left, right] } }).SubMidbassLeft).toEqual([]);
});

it('não grava soma de v1 na rodada da v0', () => {
  // A rodada aberta é a da v0 e a versão aplicada é a v1: o destino fica nulo e a captura é bloqueada, em vez de cair na
  // rodada errada — uma soma gravada ali descreve um carro que a verificação não vai comparar (Req. 23.1).
  const raw = { id: 'r0', configVersionId: 'v0', sampleRateHz: 48000 };
  const applied = { id: 'r1', configVersionId: 'v1', sampleRateHz: 48000 };
  const setupWithRounds = { ...setup, rounds: [raw, applied], currentVersion: 'v1' };

  expect(sumRound(setupWithRounds, 'r0', 'v1')).toBeNull();
  expect(sumRound(setupWithRounds, 'r1', 'v1')).toEqual(applied);
  // Sem versão aplicada exigida, o comportamento anterior continua: a rodada escolhida é a que vale.
  expect(sumRound(setupWithRounds, 'r0')).toEqual(raw);
  // E a rodada da própria v1 serve mesmo quando o projeto abre na v0.
  expect(sumRound({ ...setupWithRounds, round: raw }, null, 'v1')).toBeNull();
});
