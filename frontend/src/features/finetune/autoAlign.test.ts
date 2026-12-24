import { describe, expect, it } from 'vitest';
import type { MeasurementRecord } from '../../measurement/types';
import { buildAutoAlignRequest, readAutoAlign, sideDeltaMs } from './autoAlign';

const record = (id: number, name: string, peakMs: number): MeasurementRecord => ({
  id, name, peakMs, acousticDistanceMeters: 0, sampleRate: 48000, color: '#fff', visible: true,
  impulse: [[0, 100]], magnitude: [], phase: [], phaseWrapped: []
}) as unknown as MeasurementRecord;
const history = [record(1, 'SUB_1', 10), record(2, 'MBL_1', 4), record(3, 'MBR_1', 6)];
const limits = { maxDelayMs: 8, delayStepMs: 0 };
const channel = (id: string, newDelayMs: number) => ({ id, newDelayMs, newInvertPolarity: id === '3', newGainDb: -1 });

describe('auto alinhamento da bancada', () => {
  it('identifica as vias e não equilibra ganho sem captura gravada', () => {
    const request = buildAutoAlignRequest(history, limits, {});
    expect(request.channels.map(item => `${item.zone}/${item.role}/${item.side}`))
      .toEqual(['Sub/Subwoofer/Mono', 'Front/Midbass/Left', 'Front/Midbass/Right']);
    expect(request.balanceGains).toBe(false);
    expect(request.maxDelayMs).toBe(8);
  });

  it('lê a resposta do motor com o sub em zero e aplica a polaridade', () => {
    const read = readAutoAlign({ success: true, channels: [channel('1', 1), channel('2', 7), channel('3', 5)] }, history, 1, limits);
    expect(read?.channels.map(item => item.delayMs)).toEqual([0, 6, 4]);
    expect(read?.channels[2].invert).toBe(true);
    expect(read?.clipped).toEqual([]);
  });

  it('recusa resposta incompleta e avisa quando o delay não cabe', () => {
    expect(readAutoAlign({ success: true, channels: [channel('1', 0)] }, history, 1, limits)).toBeNull();
    expect(readAutoAlign({ success: false }, history, 1, limits)).toBeNull();
    expect(readAutoAlign({ success: true, channels: [channel('1', 2), channel('2', 0), channel('3', 20)] }, history, 1, limits)?.clipped)
      .toEqual(['MBL_1', 'MBR_1']);
  });

  it('mede a diferença entre os lados com o mesmo sinal a partir de qualquer um deles', () => {
    expect(sideDeltaMs(history[1], history, () => 0)).toBe(-2);
    expect(sideDeltaMs(history[2], history, () => 0)).toBe(-2);
    expect(sideDeltaMs(history[0], history, () => 0)).toBeNull();
  });
});
