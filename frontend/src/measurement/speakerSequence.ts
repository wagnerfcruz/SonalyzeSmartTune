/**
 * The guided measurement sequence: the order the channels of a car are captured in, each with the protection HPF the
 * sweep should carry and one line of advice in Portuguese. `selectSequenceStep` copies the preset's HPF into the sweep
 * settings, so choosing "Tweeter FL" arms the protection without the user having to remember it.
 */
export type SpeakerSequencePreset = {
  id: string;
  label: string;
  name: string;
  role: string;
  side: string;
  zone: string;
  hpfType: 'Off' | 'Butterworth' | 'LinkwitzRiley';
  hpfFreq: number;
  hpfSlope: string;
  tip: string;
};

export const CAR_SPEAKER_SEQUENCE: SpeakerSequencePreset[] = [
  {
    id: 'sub',
    label: '1. Subwoofer (Porta-Malas)',
    name: 'Subwoofer (Porta-Malas)',
    role: 'Subwoofer',
    side: 'Sub',
    zone: 'Sub',
    hpfType: 'Off',
    hpfFreq: 80,
    hpfSlope: '24',
    tip: 'Deixe apenas o Subwoofer aberto no DSP (EQ OFF, Delay 0 ms).'
  },
  {
    id: 'wf_l',
    label: '2. Midbass FL (Porta Esq)',
    name: 'Midbass FL (Porta Esq)',
    role: 'Woofer',
    side: 'L',
    zone: 'Front',
    hpfType: 'Off',
    hpfFreq: 80,
    hpfSlope: '24',
    tip: 'Deixe apenas o Midbass da Porta Esquerda aberto no DSP.'
  },
  {
    id: 'wf_r',
    label: '3. Midbass FR (Porta Dir)',
    name: 'Midbass FR (Porta Dir)',
    role: 'Woofer',
    side: 'R',
    zone: 'Front',
    hpfType: 'Off',
    hpfFreq: 80,
    hpfSlope: '24',
    tip: 'Deixe apenas o Midbass da Porta Direita aberto no DSP.'
  },
  {
    id: 'mr_l',
    label: '4. Midrange FL (Coluna Esq)',
    name: 'Midrange FL (Coluna Esq)',
    role: 'Midrange',
    side: 'L',
    zone: 'Front',
    hpfType: 'Off',
    hpfFreq: 300,
    hpfSlope: '24',
    tip: 'Deixe apenas o Midrange Esquerdo aberto (em kit 2 vias, pule para o Passo 6).'
  },
  {
    id: 'mr_r',
    label: '5. Midrange FR (Coluna Dir)',
    name: 'Midrange FR (Coluna Dir)',
    role: 'Midrange',
    side: 'R',
    zone: 'Front',
    hpfType: 'Off',
    hpfFreq: 300,
    hpfSlope: '24',
    tip: 'Deixe apenas o Midrange Direito aberto.'
  },
  {
    id: 'tw_l',
    label: '6. Tweeter FL (Coluna Esq) 🛡️ HPF',
    name: 'Tweeter FL (Coluna Esq)',
    role: 'Tweeter',
    side: 'L',
    zone: 'Front',
    hpfType: 'Butterworth',
    hpfFreq: 1200,
    hpfSlope: '24',
    tip: '⚠️ Tweeter: mantenha um HPF de proteção no DSP (ex: 1200 Hz) — o software compensa a fase automaticamente!'
  },
  {
    id: 'tw_r',
    label: '7. Tweeter FR (Coluna Dir) 🛡️ HPF',
    name: 'Tweeter FR (Coluna Dir)',
    role: 'Tweeter',
    side: 'R',
    zone: 'Front',
    hpfType: 'Butterworth',
    hpfFreq: 1200,
    hpfSlope: '24',
    tip: '⚠️ Tweeter: mantenha um HPF de proteção no DSP (ex: 1200 Hz) — o software compensa a fase automaticamente!'
  },
  {
    id: 'center',
    label: '8. Center (Painel Central)',
    name: 'Center (Painel Central)',
    role: 'Center',
    side: 'Center',
    zone: 'Center',
    hpfType: 'Off',
    hpfFreq: 250,
    hpfSlope: '24',
    tip: 'Opcional: canal central do painel.'
  },
  {
    id: 'rear_l',
    label: '9. Rear Fill L (Traseiro Esq)',
    name: 'Rear Fill L (Porta Traseira)',
    role: 'Rear',
    side: 'L',
    zone: 'Rear',
    hpfType: 'Off',
    hpfFreq: 80,
    hpfSlope: '24',
    tip: 'Opcional: alto-falante traseiro esquerdo.'
  },
  {
    id: 'rear_r',
    label: '10. Rear Fill R (Traseiro Dir)',
    name: 'Rear Fill R (Porta Traseira)',
    role: 'Rear',
    side: 'R',
    zone: 'Rear',
    hpfType: 'Off',
    hpfFreq: 80,
    hpfSlope: '24',
    tip: 'Opcional: alto-falante traseiro direito.'
  },
  {
    id: 'custom',
    label: '✏️ Canal Personalizado (Nome Livre)',
    name: '',
    role: '',
    side: '',
    zone: '',
    hpfType: 'Off',
    hpfFreq: 80,
    hpfSlope: '24',
    tip: 'Digite abaixo o nome livre da medição.'
  }
];

