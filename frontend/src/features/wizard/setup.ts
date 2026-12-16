import type { Car, ChannelConfig, DeclaredPeqBank, DeclaredPeqSlot, Setup, Target } from '../../api/types';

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
  // A channel nobody declared carries no bank at all, which is NOT a confirmed-empty one (Req. 11.11).
  peqBank: null,
});

/** A PEQ slot as the user dials it: a bell at 1 kHz, unity gain, Q 1, in the RBJ convention. */
export const emptyPeqSlot = (slot: number): DeclaredPeqSlot => ({
  slot, type: 'Peaking', frequencyHz: 1000, gainDb: 0, q: 1, convention: 'Rbj', bypassed: false,
  declarationSource: 'usuário',
});

/** The bank a channel declares: unknown, confirmed empty, or the slots the user listed. */
export function peqBankOf(state: DeclaredPeqBank['state'], slots: DeclaredPeqSlot[] = []): DeclaredPeqBank {
  return { state, slots: state === 'Known' ? slots : [] };
}

/** True when the channel's PEQ bank is declared at all — empty is a declaration, unknown is not. */
export function peqDeclared(config: ChannelConfig | undefined): boolean {
  const bank = config?.peqBank;
  if (!bank) return false;
  if (bank.state === 'Unknown') return false;
  return bank.state !== 'Known' || Array.isArray(bank.slots);
}

export function declared(car: Car, configs: ChannelConfig[], confirmed: boolean) {
  return car.channels.length > 0 && car.channels.every(channel => {
    const config = configs.find(c => c.channelId === channel.channelId);
    return config?.filtersDeclared && peqDeclared(config) &&
      (channel.role !== 'Subwoofer' || config.highPass !== null || confirmed);
  });
}
export function canCapture(setup: Setup, confirmed: boolean) {
  return setup.currentVersion === 'v0' && setup.baseline?.kind === 'Raw' && setup.round?.configVersionId === 'v0' &&
    declared(setup.car, setup.baseline.channels, confirmed);
}
