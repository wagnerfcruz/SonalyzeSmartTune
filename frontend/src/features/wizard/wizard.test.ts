import { afterEach, expect, it, vi } from 'vitest';
import { createElement } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { CaptureStep } from './CaptureStep';
import { MicrophoneGuide } from './MicrophoneGuide';
import { wizardApi } from '../../api/client';
import type { Channel, Setup, Status } from '../../api/types';
import { canCapture, emptyConfig, steps } from './setup';
import { protocolProgress } from './protocolProgress';
import { verdictBadge } from './verdictBadge';
import { DEFAULT_SWEEP_SETTINGS } from '../../measurement/sweepSettings';

const channel: Channel = { channelId: 'sub & esq', displayName: 'Sub', role: 'Subwoofer', side: 'Mono', dspOutput: 1, tapeDistanceCm: null };
const config = { ...emptyConfig(channel.channelId), filtersDeclared: true };
const setup: Setup = { projectId: null, car: { channels: [channel], listeningPosition: 'Driver', steering: 'Lhd' },
  baseline: { id: 'v0', kind: 'Raw', channels: [config], note: null },
  round: { id: 'rodada 1', configVersionId: 'v0', sampleRateHz: 48000 }, currentVersion: 'v0', captures: [],
  profile: { facts: [], grid: { maxDelayMs: 1, delayStepMs: 1 }, id: 'test', displayName: 'Teste' }, target: null };
const audio = { inDevice: 1, outDevice: 2, micChan: 0, loopChan: 1, outChan: -1, sampleRate: 96000 };
afterEach(() => vi.unstubAllGlobals());

it('percorre as etapas de configuração, captura, resultados e folha na ordem', () => {
  expect(steps.map(s => s.id)).toEqual([
    'topology','profile','listening','target','baseline','capture','results','sheet'
  ]);
});
it('orienta o mapa pelo para-brisa e mantém o ponto do passageiro indicado durante a captura', () => {
  const driver = renderToStaticMarkup(createElement(MicrophoneGuide, { point: 'p6', busy: false }));
  const markers = Array.from(driver.matchAll(/class="mic-guide-point"[^>]*>(p\d)<\/span>/g), match => match[1]);
  expect(markers).toEqual(['p2', 'p1', 'p6', 'p3', 'p5', 'p7', 'p4', 'p9', 'p8']);
  const passenger = renderToStaticMarkup(createElement(MicrophoneGuide, { point: 'pa1', busy: true }));
  expect(passenger).toContain('data-current="true" data-highlight="false">pa1');
  expect(passenger).toContain('orelha esquerda do passageiro');
  expect(passenger).not.toContain('data-highlight="true"');
});
it.each<[Status, string]>([['Passed', 'ok'], ['Warning', 'warn'], ['Failed', 'fail'], ['NotEvaluated', 'neutral']])(
  'mostra a cor do veredito %s', (status, tone) => expect(verdictBadge({ overall: status, checks: [] }).tone).toBe(tone));

it('mantém a captura bloqueada até gravar v0, a rodada, as declarações e a confirmação do subsônico', () => {
  expect(canCapture({ ...setup, baseline: null }, true)).toBeFalsy();
  expect(canCapture({ ...setup, round: null }, true)).toBeFalsy();
  expect(canCapture({ ...setup, currentVersion: 'v1' }, true)).toBeFalsy();
  expect(canCapture(setup, false)).toBeFalsy();
  expect(canCapture({ ...setup, baseline: { ...setup.baseline!, channels: [emptyConfig(channel.channelId)] } }, true)).toBeFalsy();
  expect(canCapture(setup, true)).toBe(true);
  expect(canCapture({ ...setup, baseline: { ...setup.baseline!, channels: [{ ...config,
    highPass: { family: 'Butterworth', slopeDbPerOctave: 12, frequencyHz: 20 } }] } }, false)).toBe(true);
});
it('oferece Refazer como a única ação primária para o ponto reprovado', () => {
  const captures = [{ id: '1', channelId: channel.channelId, pointId: 'p1',
    quality: { overall: 'Failed' as const, checks: [{ code: 'clip', status: 'Failed' as const, message: 'Reduza o nível.' }] } }];
  const markup = renderToStaticMarkup(createElement(CaptureStep, { setup: { ...setup, captures },
    progress: protocolProgress(setup.car, captures), confirmed: true, audio, settings: DEFAULT_SWEEP_SETTINGS, refresh: () => {}, onMeasured: () => {} }));
  expect(markup.match(/ui-button-primary/g)).toHaveLength(1);
  expect(markup).toMatch(/ui-button-primary[^>]*>Refazer<\/button>/);
  expect(markup).toContain('Sub · p1');
});
it('importa o texto REW bruto com os metadados do destino e o sinal de cancelamento', async () => {
  const fetch = vi.fn().mockResolvedValue(Response.json({ id: 'rew' }));
  vi.stubGlobal('fetch', fetch);
  const file = new Blob(['* IR']) as File;
  const signal = new AbortController().signal;
  await wizardApi.importRew(channel, 'pa2', setup.round!, file, signal);
  const [url, init] = fetch.mock.calls[0];
  expect(new URL(url).pathname).toBe('/api/measure/import-rew');
  expect(Object.fromEntries(new URL(url).searchParams)).toEqual({ channelId: channel.channelId,
    role: 'Subwoofer', side: 'Mono', roundId: 'rodada 1', pointId: 'pa2' });
  expect(init).toMatchObject({ method: 'POST', body: file, signal });
});
it('envia o sweep do sub desde 10 Hz na taxa da rodada, com canal, ponto e rodada nativos', async () => {
  const fetch = vi.fn().mockResolvedValue(Response.json({ id: 'native' }));
  vi.stubGlobal('fetch', fetch);
  await wizardApi.measure(channel, 'p3', setup.round!, audio, DEFAULT_SWEEP_SETTINGS, new AbortController().signal);
  expect(JSON.parse(fetch.mock.calls[0][1].body)).toMatchObject({ Canal: channel.channelId, Ponto: 'p3',
    Rodada: 'rodada 1', SampleRate: 48000, LowFrequencyHz: 10, OutputChannel: -1 });
});
