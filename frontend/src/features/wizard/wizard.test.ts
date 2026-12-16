import { afterEach, expect, it, vi } from 'vitest';
import { createElement } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { CaptureStep } from './CaptureStep';
import { MicrophoneGuide } from './MicrophoneGuide';
import { wizardApi } from '../../api/client';
import type { Channel, Setup, Status } from '../../api/types';
import { canCapture, emptyConfig, peqBankOf, steps } from './setup';
import { protocolProgress } from './protocolProgress';
import { verdictBadge } from './verdictBadge';
import { DEFAULT_SWEEP_SETTINGS } from '../../measurement/sweepSettings';

const channel: Channel = { channelId: 'sub & esq', displayName: 'Sub', role: 'Subwoofer', side: 'Mono', dspOutput: 1, tapeDistanceCm: null };
const config = { ...emptyConfig(channel.channelId), filtersDeclared: true, peqBank: peqBankOf('ConfirmedEmpty') };
const setup: Setup = { projectId: null, car: { channels: [channel], listeningPosition: 'Driver', steering: 'Lhd' },
  baseline: { id: 'v0', kind: 'Raw', channels: [config], note: null },
  round: { id: 'rodada 1', configVersionId: 'v0', sampleRateHz: 48000 }, currentVersion: 'v0', captures: [],
  currentChannels: [config],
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
it('exige o banco PEQ declarado e nunca trata a ausência como banco vazio', () => {
  const unknown = { ...config, peqBank: null };
  const declaredUnknown = { ...config, peqBank: peqBankOf('Unknown') };
  expect(canCapture({ ...setup, baseline: { ...setup.baseline!, channels: [unknown] } }, true)).toBeFalsy();
  expect(canCapture({ ...setup, baseline: { ...setup.baseline!, channels: [declaredUnknown] } }, true)).toBeFalsy();
  expect(canCapture({ ...setup, baseline: { ...setup.baseline!, channels: [{ ...config, peqBank: peqBankOf('Known', []) }] } }, true)).toBe(true);
  expect(canCapture(setup, true)).toBe(true);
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

it('recupera a rodada, o candidato e a folha ao voltar para o assistente', async () => {
  // O assistente é desmontado quando o usuário abre outra área; sem guardar a sessão, voltar re-solvia o projeto e perdia
  // o candidato aplicado e a folha que ele estava lendo (Req. 21.3, 22.7).
  const { clearWizardSession, readWizardSession, resetWizardSessions, writeWizardSession } = await import('./session');
  resetWizardSessions();
  expect(readWizardSession('projeto-a')).toBeNull();

  const solution = { solutionId: 's1' } as never;
  writeWizardSession('projeto-a', { step: 7, solution, driverSheet: null, bothSheet: null, applied: { rank: 2, confirmed: true } });

  expect(readWizardSession('projeto-a')).toMatchObject({ step: 7, applied: { rank: 2, confirmed: true } });
  // A sessão é do projeto: outro projeto nunca herda a solução do primeiro.
  expect(readWizardSession('projeto-b')).toBeNull();
  expect(readWizardSession(null)).toBeNull();

  clearWizardSession('projeto-a');
  expect(readWizardSession('projeto-a')).toBeNull();
  resetWizardSessions();
});

it('abre o ajuste fino da junção a partir da folha exportada', async () => {
  const { SheetStep } = await import('./SheetStep');
  const sheet = {
    context: { roundId: 'r1', pointId: 'p5', candidateId: null, metrics: [] },
    rows: []
  } as never;
  const opened = vi.fn();
  const markup = renderToStaticMarkup(createElement(SheetStep, {
    driver: sheet, both: null, driverLoss: null, applied: null, busy: false, onOpenFineTune: opened
  }));

  expect(markup).toContain('Ajuste fino da junção');
  // Sem o dono do ajuste fino, a folha não oferece um botão que não levaria a lugar nenhum.
  const alone = renderToStaticMarkup(createElement(SheetStep, {
    driver: sheet, both: null, driverLoss: null, applied: null, busy: false
  }));
  expect(alone).not.toContain('Ajuste fino da junção');
  expect(opened).not.toHaveBeenCalled();
});

it('recupera a folha de um projeto ainda não salvo e não a herda ao abrir outro', async () => {
  // O projeto que o usuário está montando tem projectId null até ser salvo. Guardar a sessão só pela chave do projeto
  // perdia exatamente esse caso: chegar à folha sem salvar, trocar de área e voltar reiniciava o assistente.
  const { clearWizardSession, readWizardSession, resetWizardSessions, rotateDraftSession, sessionKeyOf, writeWizardSession } =
    await import('./session');
  resetWizardSessions();

  expect(sessionKeyOf(null)).toBe('draft');
  expect(sessionKeyOf('carro-do-joao')).toBe('carro-do-joao');
  expect(readWizardSession(null)).toBeNull();

  const sheet = { context: { roundId: 'r0', pointId: 'p5', metrics: [] }, rows: [] } as never;
  writeWizardSession(null, { step: 7, solution: null, driverSheet: sheet, bothSheet: null, applied: { rank: 1, confirmed: false } });

  // Voltar para o assistente no mesmo rascunho devolve a mesma folha.
  expect(readWizardSession(null)).toMatchObject({ step: 7, driverSheet: sheet });

  // Abrir outro projeto roda o rascunho: o projeto aberto não herda o candidato nem a folha do rascunho.
  rotateDraftSession();
  expect(readWizardSession(null)).toBeNull();

  // Um projeto salvo continua com a sessão dele, e o rascunho novo é independente.
  writeWizardSession('carro-do-joao', { step: 6, solution: null, driverSheet: sheet, bothSheet: null, applied: null });
  expect(readWizardSession('carro-do-joao')).toMatchObject({ step: 6 });
  expect(readWizardSession(null)).toBeNull();

  clearWizardSession('carro-do-joao');
  expect(readWizardSession('carro-do-joao')).toBeNull();
  resetWizardSessions();
});

it('salvar o projeto leva a sessão do rascunho para o projeto gravado', async () => {
  // O item 7: o usuário chega à folha sem salvar e então grava o projeto. A sessão do rascunho tem de passar para o id
  // gravado — rodar o rascunho no salvamento jogava fora o candidato e a folha que ele tinha acabado de produzir.
  const { promoteDraftSession, readWizardSession, resetWizardSessions, writeWizardSession } = await import('./session');
  resetWizardSessions();

  const sheet = { context: { roundId: 'r0', pointId: 'p5', metrics: [] }, rows: [] } as never;
  writeWizardSession(null, { step: 7, solution: null, driverSheet: sheet, bothSheet: null, applied: { rank: 2, confirmed: true } });

  promoteDraftSession('carro-do-joao');

  // A sessão está no projeto gravado, com o candidato e a folha intactos...
  expect(readWizardSession('carro-do-joao')).toMatchObject({ step: 7, driverSheet: sheet, applied: { rank: 2, confirmed: true } });
  // ...e o rascunho deixou de existir, para o próximo projeto não salvo não herdar esta sessão.
  expect(readWizardSession(null)).toBeNull();

  resetWizardSessions();
});
