import { afterEach, expect, it, vi } from 'vitest';
import { createElement } from 'react';
import { act, create } from 'react-test-renderer';
import type { Setup } from '../../api/types';
import { safeFloorsOf } from '../finetune/FineTuneArea';
import { toFloat32Base64, wavSampleRate } from './audio';
import { candidateLabel } from './common';
import { CopilotPanel, seatName } from './CopilotPanel';
import { mergeBank } from './EqPanel';
import { mapRequest } from './EnvelopePanel';
import { gapNote } from './MmmPanel';

afterEach(() => vi.unstubAllGlobals());

const car: Setup['car'] = {
  listeningPosition: 'Driver', steering: 'Lhd',
  channels: [
    { channelId: 'sub', displayName: 'Sub', dspOutput: 1, role: 'Subwoofer', side: 'Mono', tapeDistanceCm: null },
    { channelId: 'mb-l', displayName: 'Midbass', dspOutput: 2, role: 'Midbass', side: 'Left', tapeDistanceCm: null }
  ]
};
const band = (slot: number, gainDb: number) =>
  ({ slot, type: 'Peaking', frequencyHz: 100, gainDb, q: 1, convention: 'Rbj', bypassed: false });

it('lê a taxa do cabeçalho WAV mesmo com outro bloco antes do fmt', () => {
  const bytes = new Uint8Array(60);
  const view = new DataView(bytes.buffer);
  const text = (at: number, value: string) => [...value].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
  text(0, 'RIFF'); text(8, 'WAVE'); text(12, 'JUNK'); view.setUint32(16, 3, true);
  text(24, 'fmt '); view.setUint32(28, 16, true); view.setUint32(36, 44100, true);
  expect(wavSampleRate(bytes.buffer)).toBe(44100);
  expect(wavSampleRate(new ArrayBuffer(60))).toBeNull();
});

it('envia as amostras em float32 little-endian', () => {
  // 1.0 is 00 00 80 3f in IEEE 754 little-endian.
  expect(toFloat32Base64(new Float32Array([1]))).toBe('AACAPw==');
});

it('o EQ proposto troca só os slots dele e mantém os outros declarados', () => {
  expect(mergeBank([band(1, -3), band(2, -2)], [band(2, -5), band(3, -1)]).map(item => [item.slot, item.gainDb]))
    .toEqual([[1, -3], [2, -5], [3, -1]]);
});

it('o mapa salvo leva a Fs informada e deixa nula a que falta', () => {
  const body = mapRequest({ car } as Setup, null, { 'mb-l': { fsHz: '65,5', nominalPowerW: '', impedanceOhms: '4' } });
  expect(body.drivers.map(item => [item.channelId, item.fsHz, item.impedanceOhms])).toEqual([['sub', null, null], ['mb-l', 65.5, 4]]);
});

it('o piso de corte é o mais alto entre as junções e não existe sem dado', () => {
  expect(safeFloorsOf({ car }, [
    { minSafeHighPassHzByChannel: { 'mb-l': 80 } }, { minSafeHighPassHzByChannel: { 'mb-l': 130 } }
  ])).toEqual({ 'Midbass:Left': 130 });
});

it('descreve o candidato em palavras', () => {
  expect(candidateLabel('6|1|-4.000|0.000|0:0.000:0.000')).toBe('frente com 6 passo(s) de delay, sub invertido a -4,0 dB');
  expect(candidateLabel('outro')).toBe('outro');
});

it('um endereço fora da lista nunca aparece com o nome de outro serviço', () => {
  expect(seatName({ providerId: 'x', model: 'm', endpoint: 'http://10.0.0.2/v1' })).toBe('http://10.0.0.2/v1, modelo m');
  expect(seatName({ providerId: 'x', model: 'm', endpoint: null })).toContain('ChatGPT');
});

it('o copiloto manda a pergunta e mostra a hipótese e o teste', async () => {
  const sent: { path: string; body: unknown }[] = [];
  const accepted = {
    opinion: { hypothesis: 'O sub chega atrasado.', discriminatingTest: 'Inverter e medir.', observations: [], uncertainties: [],
      provenance: { model: 'm', createdUtc: '2026-01-01T00:00:00Z' } },
    review: null, acceptedUtc: '2026-01-01T00:00:00Z'
  };
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const path = new URL(url).pathname.replace('/api/copilot/', '');
    sent.push({ path, body: init?.body ? JSON.parse(String(init.body)) : null });
    return Response.json({
      config: { mode: 'Copilot', modeLabel: 'uma IA', reviewer: null, acceptedOpinions: 0,
        primary: { role: 'Primary', providerId: 'openai-compatible', model: 'm', endpoint: null, requiresCredential: true, hasCredential: true } },
      context: { sessionRevisionId: 'r', baseId: 'v0', evidence: [{ evidenceId: 'e', kind: 'Verification', pointId: null, readings: [], summary: 's' }], values: [], prompt: 'p', messages: [] },
      opinions: [],
      ask: { accepted, promptTokens: 1, completionTokens: 1, latencyMs: 10, messages: [] }
    }[path]);
  }));
  let view!: ReturnType<typeof create>;
  await act(async () => { view = create(createElement(CopilotPanel)); });
  await act(async () => { view.root.findByType('textarea').props.onChange({ target: { value: 'E o grave?' } }); });
  const button = view.root.findAllByType('button').find(item => item.children.includes('Perguntar à IA'))!;
  expect(button.props.disabled).toBe(false);
  await act(async () => { button.props.onClick(); });
  expect(sent.find(item => item.path === 'ask')?.body).toEqual({ question: 'E o grave?' });
  const text = JSON.stringify(view.toJSON());
  expect(text).toContain('O sub chega atrasado.');
  expect(text).toContain('Inverter e medir.');
  act(() => view.unmount());
});

it('separa silêncio medido de faixa sem medição na curva MMM', () => {
  const meanDb: [number, number | null][] = [[100, null], [125, null], [160, -30], [200, null], [16000, null]];
  expect(gapNote({ meanDb, validFrameCountsByBand: [4, 4, 4, 2, 0] }))
    .toBe('Silêncio medido: 100 a 125 Hz, 200 Hz. Sem medição: 16.000 Hz.');
  expect(gapNote({ meanDb: [[100, -20]], validFrameCountsByBand: [3] })).toBe('');
  expect(gapNote({ meanDb: [[100, -20]] })).toBe('');
  expect(gapNote({ meanDb, validFrameCountsByBand: null })).toContain('medição é antiga');
});
