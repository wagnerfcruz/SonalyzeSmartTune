/**
 * The three areas of the interface and the actions each one offers (Req. 7.1, 7.5).
 *
 * This module is the single place that says what exists and where it lives, so a screen can be reorganized without
 * losing a function: every action the app has before the reorganization appears here exactly once, and the tests read
 * this list instead of grepping components.
 */

/** The areas, in the order the user walks through them. */
export type AreaId = 'measure' | 'adjust' | 'analyze';

/** An action of an area: what it is called and what it opens. */
export interface AreaAction {
  /** Stable id, used by the tabs and by the tests. */
  id: string;
  /** Label in Brazilian Portuguese, shown on the area's action list. */
  label: string;
  /** One line in Portuguese saying what the action does. */
  description: string;
  /**
   * `primary` is the one main action of the area (Req. 7.2); `secondary` is reached from it, either inline or from a
   * collapsible card.
   */
  role: 'primary' | 'secondary';
}

export interface AreaDefinition {
  id: AreaId;
  /** Label in Brazilian Portuguese. */
  label: string;
  /** What the area is for, in one sentence. */
  purpose: string;
  actions: AreaAction[];
  /**
   * True only for the area that carries the display-smoothing selector (Req. 7.6).
   */
  showsSmoothingSelector: boolean;
}

export const AREAS: readonly AreaDefinition[] = [
  {
    id: 'measure',
    label: 'Medir',
    purpose: 'Capturar cada via do carro com o loopback, conferindo nível, coerência e chegada.',
    showsSmoothingSelector: false,
    actions: [
      {
        id: 'measure',
        label: 'Medir canal (sweep + loopback)',
        description: 'Dispara o sweep na saída escolhida e mede a resposta ao impulso.',
        role: 'primary'
      },
      {
        id: 'check-level',
        label: 'Testar nível',
        description: 'Toca um pulso curto no mesmo volume do sweep para validar o ganho sem clipar.',
        role: 'secondary'
      },
      {
        id: 'simulate-car',
        label: 'Demonstração sintética de 10 canais',
        description: 'Carrega o carro virtual com reflexões, coerência e fase para estudar sem hardware.',
        role: 'secondary'
      },
      {
        id: 'import-rew',
        label: 'Importar IR do REW',
        description: 'Traz uma exportação de resposta ao impulso do REW para a sessão.',
        role: 'secondary'
      },
      {
        id: 'rew-live',
        label: 'Trazer direto do REW aberto',
        description: 'Importa para o projeto uma medição da API local do REW.',
        role: 'secondary'
      },
      {
        id: 'fingerprint',
        label: 'Impressão elétrica do DSP',
        description: 'Mede a saída do DSP ligada à entrada da interface para verificar filtros e leis.',
        role: 'secondary'
      },
      {
        id: 'audio-settings',
        label: 'Configurações de áudio',
        description: 'Escolhe placa, canais de microfone e loopback, e o volume do sweep.',
        role: 'secondary'
      }
    ]
  },
  {
    id: 'adjust',
    label: 'Ajustar',
    purpose: 'Alinhar tempo, fase, crossover e nível do sistema, com o sub do porta-malas à frente.',
    showsSmoothingSelector: false,
    actions: [
      {
        id: 'workbench',
        label: 'Bancada unificada',
        description: 'Rack de vias, ponte com o REW e cockpit de junção em uma tela só.',
        role: 'primary'
      },
      {
        id: 'wizard',
        label: 'Assistente de alinhamento',
        description: 'Roda portões, crossovers, frente, sub e traseiros e entrega a folha do DSP.',
        role: 'secondary'
      },
      {
        id: 'studio',
        label: 'Estúdio automático (6 fases)',
        description: 'Auto-crossover e auto-alinhamento por lado, com simulação da cadeia DSP.',
        role: 'secondary'
      },
      {
        id: 'finetune',
        label: 'Ajuste fino de junção',
        description: 'Cockpit com IR Filter, alças de banda arrastáveis, EQ on MAG e delay em ms + cm.',
        role: 'secondary'
      },
      {
        id: 'time-alignment',
        label: 'Alinhamento de tempo por par',
        description: 'Chegada, envelope e fase na junção de um par de vias.',
        role: 'secondary'
      },
      {
        id: 'envelope',
        label: 'Falantes e limites seguros',
        description: 'Fs, potência e ensaio de ganho: definem o corte mínimo e a folga de cada canal.',
        role: 'secondary'
      },
      {
        id: 'eq',
        label: 'Auto-EQ',
        description: 'Propõe o banco PEQ do canal a partir do MMM, dentro do que o DSP aceita.',
        role: 'secondary'
      },
      {
        id: 'refinement',
        label: 'Refinar preset',
        description: 'Confere o ajuste atual contra a medição e testa mudanças pequenas na memória B.',
        role: 'secondary'
      },
      {
        id: 'copilot',
        label: 'Copiloto IA',
        description: 'Pede uma segunda opinião à IA sobre os candidatos já calculados pelo motor.',
        role: 'secondary'
      },
      {
        id: 'export',
        label: 'Exportar para o DSP',
        description: 'Gera os arquivos de EQ e confere o que o DSP devolveu.',
        role: 'secondary'
      }
    ]
  },
  {
    id: 'analyze',
    label: 'Analisar',
    purpose: 'Ler as curvas com a suavização escolhida, comparar vias e julgar o resultado.',
    showsSmoothingSelector: true,
    actions: [
      {
        id: 'analysis',
        label: 'Curvas de análise',
        description: 'SPL, coerência, fase FDW, fase mínima, excesso de fase, group delay e impulso.',
        role: 'primary'
      },
      {
        id: 'distortion',
        label: 'Distorção harmônica',
        description: 'Fundamental, HD2, HD3, THD e piso de ruído, com os trechos abaixo do piso esmaecidos.',
        role: 'secondary'
      },
      {
        id: 'filtered-ir',
        label: 'IR filtrada',
        description: 'Impulso em bandas de 1/1, 1/2 ou 1/3 de oitava em torno de uma frequência.',
        role: 'secondary'
      },
      {
        id: 'verify',
        label: 'Verificação e A/B',
        description: 'Confere as somas medidas contra a previsão e compara variantes.',
        role: 'secondary'
      },
      {
        id: 'mmm',
        label: 'Medidor MMM',
        description: 'Média com o microfone em movimento, ao vivo ou de um arquivo WAV.',
        role: 'secondary'
      },
      {
        id: 'engine-review',
        label: 'Conferir o motor',
        description: 'Refaz o cálculo em Python e guia o teste da sugestão no carro.',
        role: 'secondary'
      },
      {
        id: 'listening',
        label: 'Audição às cegas',
        description: 'Compara versões e variantes sem mostrar qual está tocando.',
        role: 'secondary'
      }
    ]
  }
] as const;

/** Every action id the registry knows, in area order. */
export const ALL_ACTION_IDS: readonly string[] = AREAS.flatMap((area) =>
  area.actions.map((action) => action.id)
);

/** The area of an action id, or `null` when the id is unknown. */
export function areaOfAction(actionId: string): AreaDefinition | null {
  for (const area of AREAS) {
    if (area.actions.some((action) => action.id === actionId)) {
      return area;
    }
  }
  return null;
}

/** The single primary action of an area (Req. 7.2). */
export function primaryActionOf(areaId: AreaId): AreaAction {
  const area = AREAS.find((entry) => entry.id === areaId);
  if (area === undefined) {
    throw new Error(`Área desconhecida: ${areaId}`);
  }
  const primaries = area.actions.filter((action) => action.role === 'primary');
  if (primaries.length !== 1) {
    throw new Error(`A área ${areaId} precisa de exatamente uma ação primária.`);
  }
  return primaries[0];
}

/** Ids of the areas that show the display-smoothing selector; exactly one (Req. 7.6). */
export const SMOOTHING_AREAS: readonly AreaId[] = AREAS.filter(
  (area) => area.showsSmoothingSelector
).map((area) => area.id);
