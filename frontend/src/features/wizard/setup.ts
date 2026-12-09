import type { Car, ChannelConfig, Setup, Target } from '../../api/types';

export const steps = [
  { id: 'topology', label: 'Topologia e distâncias' },
  { id: 'profile', label: 'Perfil do DSP' },
  { id: 'listening', label: 'Posição de escuta' },
  { id: 'target', label: 'Curva-alvo' },
  { id: 'baseline', label: 'Configuração v0' },
  { id: 'capture', label: 'Captura' },
  { id: 'results', label: 'Resultados' },
  { id: 'sheet', label: 'Folha do STEG' },
] as const;
export const flat: Target = { kind: 'Parametric', name: 'Paramétrica', points: [], parametric: { lfBoostDb: 0, lfCornerHz: 100, tiltDbPerDecade: 0 } };
export const emptyConfig = (channelId: string): ChannelConfig => ({
  channelId, filtersDeclared: false, delayMs: 0, gainDb: 0, invert: false,
  highPass: null, lowPass: null, allPass: null, rotationDegrees: null,
});
export function declared(car: Car, configs: ChannelConfig[], confirmed: boolean) {
  return car.channels.length > 0 && car.channels.every(channel => {
    const config = configs.find(c => c.channelId === channel.channelId);
    return config?.filtersDeclared && (channel.role !== 'Subwoofer' || config.highPass !== null || confirmed);
  });
}
export function canCapture(setup: Setup, confirmed: boolean) {
  return setup.currentVersion === 'v0' && setup.baseline?.kind === 'Raw' && setup.round?.configVersionId === 'v0' &&
    declared(setup.car, setup.baseline.channels, confirmed);
}
