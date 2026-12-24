import { afterEach, expect, it, vi } from 'vitest';
import { createElement } from 'react';
import { act, create } from 'react-test-renderer';
import type { ChannelConfig, JunctionEvaluationDto, Setup } from '../../api/types';
import { FineTuneArea } from './FineTuneArea';
import { JunctionFineTune } from './JunctionFineTune';
import type { JunctionFineTuneProps } from './JunctionFineTune';
import { SheetStep } from '../wizard/SheetStep';
import { RewImportCard } from '../rew/RewImportCard';
import type { FineTuneContext } from './context';

/**
 * The fine tune's own requests (Req. 22.1, 22.3, 22.7), captured from the component rather than built by the test.
 *
 * Every case here drives `JunctionFineTune` and reads the JSON it actually sent to `/api/variants`, because the defect the
 * revalidation confirmed lived in the component: `saveVariant` rebuilt the front block from the shift alone and zeroed the
 * subwoofer's delay, so a polarity flip saved a car with no crossover, no PEQ and 0 ms on both midbasses. A test that
 * assembles the correct payload itself would pass on that code.
 */

const grid = { delayStepMs: 0.01, maxDelayMs: 20, gainMinDb: -12, gainMaxDb: 0, gainStepDb: 0.5 };

/** The base version's channels: the sub with its low-pass and declared PEQ, and two midbasses with DIFFERENT delays. */
function baseChannels(): ChannelConfig[] {
  return [
    {
      channelId: 'sub', delayMs: 0, gainDb: -1.5, invert: false,
      highPass: null, lowPass: { family: 'LinkwitzRiley', slopeDbPerOctave: 24, frequencyHz: 80 },
      rotationDegrees: null, allPass: null, filtersDeclared: true,
      peqBank: {
        state: 'Known',
        slots: [{ slot: 1, type: 'Peaking', frequencyHz: 45, gainDb: -3, q: 1.2, convention: 'Rbj', bypassed: false, declarationSource: 'usuário' }]
      }
    },
    {
      channelId: 'mb-l', delayMs: 2.0, gainDb: -2.5, invert: true,
      highPass: { family: 'LinkwitzRiley', slopeDbPerOctave: 24, frequencyHz: 80 }, lowPass: null,
      rotationDegrees: null, allPass: null, filtersDeclared: true, peqBank: { state: 'ConfirmedEmpty', slots: [] }
    },
    {
      channelId: 'mb-r', delayMs: 3.0, gainDb: -4.0, invert: false,
      highPass: { family: 'LinkwitzRiley', slopeDbPerOctave: 24, frequencyHz: 80 }, lowPass: null,
      rotationDegrees: null, allPass: null, filtersDeclared: true, peqBank: { state: 'ConfirmedEmpty', slots: [] }
    }
  ];
}

/** The evaluation the API answers with: it only has to be a shape the component can read. */
function evaluation(overrides: Partial<JunctionEvaluationDto> = {}): JunctionEvaluationDto {
  return {
    context: {
      intent: 'NewTuning', presetConfigVersionId: null, baseConfigVersionId: 'v1', candidateId: null,
      profileRevision: 'preset:steg', solutionId: null, roundId: 'r0', pointId: 'p5',
      channelOrGroupId: null, quantity: 'Point', metrics: []
    },
    frontShiftTicks: 0, frontShiftMs: 0, subInvert: false, subLevelDb: 0, subGainDb: -1.5, frontGainDb: 0,
    rotationDegrees: null, cursorHz: 70, crossingHz: 72, marginOct: 0.3, width30Oct: 0.28, lossDb: 0.4,
    dipDb: -1.2, meetsDipLimit: true, robustNullDb: -18, rotationOffered: false, cycleSkipMarks: [],
    predictedSum: [], lowerFilteredIr: [], upperFilteredIr: [],
    ...overrides
  };
}

const calls: { path: string; body: unknown }[] = [];

/** The project the area reads: v1 with the junction's three channels, and the profile's own grid and gain range. */
function setupFixture(channels: ChannelConfig[] = baseChannels()): Setup {
  return {
    projectId: 'carro-do-joao',
    car: {
      channels: [
        { channelId: 'sub', displayName: 'Sub', dspOutput: 1, role: 'Subwoofer', side: 'Mono', tapeDistanceCm: null },
        { channelId: 'mb-l', displayName: 'MB L', dspOutput: 2, role: 'Midbass', side: 'Left', tapeDistanceCm: null },
        { channelId: 'mb-r', displayName: 'MB R', dspOutput: 3, role: 'Midbass', side: 'Right', tapeDistanceCm: null }
      ],
      listeningPosition: 'Driver',
      steering: 'Lhd'
    },
    profile: {
      id: 'steg',
      displayName: 'STEG',
      facts: [{
        key: 'gainRange', label: 'Ganho', unit: 'dB',
        value: { minDb: -12, maxDb: 0, stepDb: 0.5 }, status: 'Verified', statusLabel: 'verificado'
      }],
      grid: { delayStepMs: 0.01, maxDelayMs: 20 }
    },
    target: null,
    baseline: null,
    currentVersion: 'v1',
    currentChannels: channels,
    round: { id: 'r0', configVersionId: 'v1', sampleRateHz: 48000 },
    captures: []
  };
}

/** Answers the routes the components use and records what they were actually sent. */
function stubApi(
  evaluated: JunctionEvaluationDto = evaluation(),
  extra: { setup?: Setup; alignTicks?: number } = {}
): void {
  calls.length = 0;
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const path = new URL(url).pathname;
    calls.push({ path, body: init?.body ? JSON.parse(String(init.body)) : null });
    if (path.endsWith('/project/wizard-setup')) {
      return Response.json(extra.setup ?? setupFixture());
    }
    if (path.endsWith('/envelope/junctions')) return Response.json([]);
    if (path.endsWith('/wizard/junction/evaluate')) {
      return Response.json(evaluated);
    }
    if (path.endsWith('/variants')) {
      return Response.json({ id: 'variant-1', name: 'Variante', baseConfigVersionId: 'v1', origin: 'ajuste fino', channels: [] });
    }
    if (path.endsWith('/wizard/export')) {
      return Response.json({
        solutionId: 'sol-1', presetKind: 'Driver', configVersionId: 'v1', configVersionSequence: 1,
        json: '{}', csv: '', jsonFileName: 'folha.json', csvFileName: 'folha.csv',
        sheet: {
          context: { roundId: 'r0', pointId: 'p5', candidateId: '2', metrics: [] },
          rows: []
        }
      });
    }
    if (path.endsWith('/wizard/junction/align-at-cursor')) {
      const ticks = extra.alignTicks ?? 200;
      return Response.json({
        rawDelayMs: ticks / 100, ticks, delayMs: ticks / 100, isFeasible: true, isUsable: true, coefficient: 0.9,
        invertPolarity: false, edgePinned: false, cursorHz: 70, bandLowHz: 50, bandHighHz: 100, pointId: 'p5', reason: null
      });
    }
    return Response.json({});
  }));
}

type Tree = ReturnType<typeof create>;

/** Mounts the tool and lets the debounced evaluation settle. */
async function mount(props: Partial<JunctionFineTuneProps> = {}): Promise<Tree> {
  let tree!: Tree;
  await act(async () => {
    tree = create(createElement(JunctionFineTune, {
      grid,
      roundId: 'r0',
      baseConfigVersionId: 'v1',
      channelIds: { sub: 'sub', left: 'mb-l', right: 'mb-r' },
      baseChannels: baseChannels(),
      initial: { frontShiftTicks: 0, subInvert: false, subLevelDb: 0, rotationDegrees: null },
      ...props
    }));
    await new Promise(resolve => setTimeout(resolve, 160));
  });
  return tree;
}

/** The text a rendered node shows, walking its children without touching the React elements' own properties. */
function textOf(node: unknown): string {
  if (typeof node === 'string' || typeof node === 'number') return String(node);
  if (Array.isArray(node)) return node.map(textOf).join('');
  if (node && typeof node === 'object' && 'children' in node) {
    return textOf((node as { children: unknown }).children);
  }
  return '';
}

function buttonByText(tree: Tree, text: string) {
  return tree.root.findAll(node => node.type === 'button' && textOf(node.children).includes(text))[0];
}

/** The variant body the component sent, as the API would receive it. */
function sentVariant(): { baseConfigVersionId: string; channels: ChannelConfig[] } {
  const call = calls.find(entry => entry.path.endsWith('/variants'));
  expect(call, 'o componente não enviou a variante').toBeDefined();
  return call!.body as { baseConfigVersionId: string; channels: ChannelConfig[] };
}

function channelOf(body: { channels: ChannelConfig[] }, channelId: string): ChannelConfig {
  const channel = body.channels.find(candidate => candidate.channelId === channelId);
  expect(channel, `a variante não trouxe o canal ${channelId}`).toBeDefined();
  return channel!;
}

afterEach(() => vi.unstubAllGlobals());

it('mudar só a polaridade do sub grava só a polaridade do sub', async () => {
  // O caso obrigatório (a). A variante parte da v1 e a única coisa que o usuário tocou foi a polaridade do sub: o
  // crossover, o banco PEQ, os ganhos distintos e os delays de 2,00 e 3,00 ms têm de chegar intactos.
  stubApi();
  const tree = await mount();

  await act(async () => {
    tree.root.findByProps({ id: 'finetune-polarity' }).props.onChange({ target: { value: '180' } });
  });
  await act(async () => {
    buttonByText(tree, 'Salvar variante').props.onClick();
    await new Promise(resolve => setTimeout(resolve, 20));
  });

  const body = sentVariant();
  expect(body.baseConfigVersionId).toBe('v1');
  expect(body.channels.map(channel => channel.channelId)).toEqual(['sub', 'mb-l', 'mb-r']);

  const sub = channelOf(body, 'sub');
  expect(sub.invert).toBe(true);
  expect(sub.delayMs).toBe(0);
  expect(sub.lowPass).toEqual({ family: 'LinkwitzRiley', slopeDbPerOctave: 24, frequencyHz: 80 });
  expect(sub.peqBank).toEqual(baseChannels()[0].peqBank);
  expect(sub.filtersDeclared).toBe(true);
  expect(sub.gainDb).toBe(-1.5);

  const left = channelOf(body, 'mb-l');
  const right = channelOf(body, 'mb-r');
  expect(left.delayMs).toBe(2.0);
  expect(right.delayMs).toBe(3.0);
  // Os ganhos são os de CADA canal da base: a polaridade do sub não pode arrastar o ganho do bloco frontal.
  expect(left.gainDb).toBe(-2.5);
  expect(right.gainDb).toBe(-4.0);
  // E a polaridade frontal invertida da base continua invertida: o controle do sub não é o dela.
  expect(left.invert).toBe(true);
  expect(right.invert).toBe(false);
  expect(left.highPass).toEqual(baseChannels()[1].highPass);
});

it('+0,50 ms sobre a base avalia e grava 2,50 e 3,50 ms', async () => {
  // O caso obrigatório (b): o controle é o deslocamento ADICIONAL. Zero mantém a base; 0,50 ms soma aos dois lados,
  // cada um partindo do seu próprio delay.
  stubApi(evaluation({ frontShiftTicks: 50, frontShiftMs: 0.5 }));
  const tree = await mount();

  const evaluate = calls.filter(entry => entry.path.endsWith('/wizard/junction/evaluate'));
  expect((evaluate.at(-1)!.body as { frontShiftTicks: number }).frontShiftTicks).toBe(0);

  await act(async () => {
    tree.root.findByProps({ id: 'finetune-delay-range' }).props.onChange({ target: { value: '50' } });
    await new Promise(resolve => setTimeout(resolve, 160));
  });

  const after = calls.filter(entry => entry.path.endsWith('/wizard/junction/evaluate'));
  expect((after.at(-1)!.body as { frontShiftTicks: number }).frontShiftTicks).toBe(50);

  await act(async () => {
    buttonByText(tree, 'Salvar variante').props.onClick();
    await new Promise(resolve => setTimeout(resolve, 20));
  });

  const body = sentVariant();
  expect(channelOf(body, 'mb-l').delayMs).toBe(2.5);
  expect(channelOf(body, 'mb-r').delayMs).toBe(3.5);
  expect(channelOf(body, 'sub').delayMs).toBe(0);
});

it('o alinhamento no cursor entrega o deslocamento adicional, não o delay total', async () => {
  // O caso obrigatório (c): o cursor lê 2,00 ms TOTAIS para o lado esquerdo, que já diala 2,00 ms na base. O controle
  // tem de receber 0 tick adicional, e a reavaliação tem de continuar em 2,00 ms.
  stubApi(evaluation({ frontShiftTicks: 0, frontShiftMs: 0 }));
  const tree = await mount();

  await act(async () => {
    buttonByText(tree, 'Alinhar no cursor').props.onClick();
    await new Promise(resolve => setTimeout(resolve, 40));
  });

  const evaluations = calls.filter(entry => entry.path.endsWith('/wizard/junction/evaluate'));
  expect((evaluations.at(-1)!.body as { frontShiftTicks: number }).frontShiftTicks).toBe(0);

  await act(async () => {
    buttonByText(tree, 'Salvar variante').props.onClick();
    await new Promise(resolve => setTimeout(resolve, 20));
  });

  const body = sentVariant();
  expect(channelOf(body, 'mb-l').delayMs).toBe(2.0);
  expect(channelOf(body, 'mb-r').delayMs).toBe(3.0);
});

it('recusa salvar quando a base necessária não foi entregue', async () => {
  // Sem os canais da versão base o componente não pode fabricar uma configuração vazia: salvar gravaria um carro sem
  // crossover nenhum, que é exatamente o defeito. O salvamento fica bloqueado.
  stubApi();
  const tree = await mount({ baseChannels: null });

  const save = buttonByText(tree, 'Salvar variante');
  expect(save.props.disabled).toBe(true);

  await act(async () => {
    save.props.onClick();
    await new Promise(resolve => setTimeout(resolve, 20));
  });

  expect(calls.some(entry => entry.path.endsWith('/variants'))).toBe(false);
});

it('um lado acima do teto com +0,50 ms é recusado antes de salvar', async () => {
  // O caso obrigatório (d): a base já diala 19,80 ms à direita; +0,50 ms levaria o lado a 20,30 ms, acima do teto de
  // 20 ms. O controle recusa o valor e nada é enviado.
  const channels = baseChannels();
  channels[2] = { ...channels[2], delayMs: 19.8 };
  stubApi();
  const tree = await mount({ baseChannels: channels });

  await act(async () => {
    tree.root.findByProps({ id: 'finetune-delay-range' }).props.onChange({ target: { value: '50' } });
    await new Promise(resolve => setTimeout(resolve, 160));
  });

  const error = tree.root.findAll(node => node.type === 'p' && node.props.role === 'alert');
  expect(JSON.stringify(error.map(node => node.children))).toContain('teto');
});
it('o clique na folha abre o ajuste fino com a versão que a exportação gravou', async () => {
  // O caso do item 6: a folha é exportada como v1 e o ajuste fino recebe ESSA versão, o preset, o candidato, a rodada e o
  // ponto — não o que o projeto reporta como versão atual. Verificar só o texto do botão não provaria nada.
  stubApi();
  const sheet = {
    context: { roundId: 'r0', pointId: 'p5', candidateId: '2', metrics: [] },
    rows: []
  } as never;

  let tree!: Tree;
  await act(async () => {
    tree = create(createElement(SheetStep, {
      driver: sheet, both: null, driverLoss: null, applied: null, busy: false,
      onOpenFineTune: (context: FineTuneContext) => received.push(context)
    }));
  });

  const received: FineTuneContext[] = [];
  const button = buttonByText(tree, 'Ajuste fino da junção');
  // Antes da exportação o botão está bloqueado: sem versão gravada o ajuste fino abriria na configuração errada.
  expect(button.props.disabled).toBe(true);

  await act(async () => {
    buttonByText(tree, 'Exportar a folha').props.onClick();
    await new Promise(resolve => setTimeout(resolve, 20));
  });

  await act(async () => {
    buttonByText(tree, 'Ajuste fino da junção').props.onClick();
  });

  expect(received).toHaveLength(1);
  expect(received[0]).toEqual({
    configVersionId: 'v1',
    presetKind: 'Driver',
    candidateId: '2',
    roundId: 'r0',
    pointId: 'p5'
  });
});

it('sem v0, o clique em importar leva à declaração e a importação retoma identificada', async () => {
  // O caso do item 8: sem rodada o cartão não pode só dizer "volte aqui". O clique leva ao assistente, e quando a v0 é
  // gravada o cartão volta a abrir com canal e ponto válidos — o upload e a releitura do veredito são os mesmos.
  const declared: string[] = [];
  vi.stubGlobal('fetch', vi.fn(async (url: string) => {
    const path = new URL(url).pathname;
    if (path.endsWith('/project/wizard-setup')) {
      return Response.json(declared.length === 0 ? { ...emptySetup } : { ...emptySetup, ...declaredSetup });
    }
    return Response.json({});
  }));

  let tree!: Tree;
  await act(async () => {
    tree = create(createElement(RewImportCard, { onDeclareBaseline: () => declared.push('wizard') }));
    await new Promise(resolve => setTimeout(resolve, 40));
  });

  // O cartão abre recolhido: o usuário o expande para ver o que há dentro.
  await act(async () => {
    tree.root.findAll(node => node.type === 'button' && node.props.className === 'ui-card-toggle')[0].props.onClick();
  });

  // Sem rodada: nenhum input de arquivo, e o botão que leva à declaração existe e leva mesmo.
  expect(tree.root.findAll(node => node.type === 'input' && node.props.type === 'file')).toHaveLength(0);
  const goToDeclaration = buttonByText(tree, 'Declarar a v0');
  expect(goToDeclaration).toBeDefined();
  await act(async () => {
    goToDeclaration.props.onClick();
  });
  expect(declared).toEqual(['wizard']);

  // Depois de gravar a v0, o mesmo cartão abre identificado no canal e no ponto do protocolo.
  declared.push('declared');
  await act(async () => {
    tree = create(createElement(RewImportCard, {}));
    await new Promise(resolve => setTimeout(resolve, 40));
  });
  await act(async () => {
    tree.root.findAll(node => node.type === 'button' && node.props.className === 'ui-card-toggle')[0].props.onClick();
  });
  const fileInputs = tree.root.findAll(node => node.type === 'input' && node.props.type === 'file');
  expect(fileInputs).toHaveLength(1);
  const button = tree.root.findAll(node => node.type === 'button' && node.props.className?.includes('primary'))[0];
  expect(JSON.stringify(button.children)).toContain('Importar para Sub · p1');
});

it('mudar só a polaridade do sub preserva a rotação de 90° que a base diala', async () => {
  // O bloqueante 1: a v1 diala 90° no subwoofer (o perfil tem a lei verificada). O usuário abre o ajuste fino e mexe SÓ
  // na polaridade. A variante tem de continuar com 90° — o `rotationDegrees: null` fixo apagava a rotação do carro no
  // primeiro salvamento, e o `setup.currentChannels` lia o sub de outra versão.
  const channels = baseChannels();
  channels[0] = { ...channels[0], rotationDegrees: 90 };
  stubApi(evaluation({ rotationOffered: true }), { setup: setupFixture(channels) });

  let tree!: Tree;
  await act(async () => {
    tree = create(createElement(FineTuneArea, { context: null }));
    await new Promise(resolve => setTimeout(resolve, 60));
  });

  await act(async () => {
    tree.root.findByProps({ id: 'finetune-polarity' }).props.onChange({ target: { value: '180' } });
    await new Promise(resolve => setTimeout(resolve, 160));
  });
  await act(async () => {
    buttonByText(tree, 'Salvar variante').props.onClick();
    await new Promise(resolve => setTimeout(resolve, 20));
  });

  const body = sentVariant();
  const sub = channelOf(body, 'sub');
  expect(sub.invert).toBe(true);
  expect(sub.rotationDegrees).toBe(90);
});

it('o alinhamento no cursor recusa um deslocamento acima do que resta do teto', async () => {
  // O bloqueante 2(a): a base diala 2,00 ms à esquerda e 19,80 ms à direita, então só restam 0,20 ms de deslocamento
  // adicional. O cursor lê 3,00 ms TOTAIS — 1,00 ms de adicional, acima do teto. O controle não pode se mover, e a
  // variante não pode gravar 20,80 ms à direita.
  const channels = baseChannels();
  channels[2] = { ...channels[2], delayMs: 19.8 };
  stubApi(evaluation(), { setup: setupFixture(channels), alignTicks: 300 });

  let tree!: Tree;
  await act(async () => {
    tree = create(createElement(FineTuneArea, { context: null }));
    await new Promise(resolve => setTimeout(resolve, 60));
  });

  await act(async () => {
    buttonByText(tree, 'Alinhar no cursor').props.onClick();
    await new Promise(resolve => setTimeout(resolve, 40));
  });

  // O controle continua em zero e a recusa aparece no campo do delay.
  expect(tree.root.findByProps({ id: 'finetune-delay-range' }).props.value).toBe(0);
  const alerts = tree.root.findAll(node => node.type === 'p' && node.props.role === 'alert');
  expect(JSON.stringify(alerts.map(node => node.children))).toContain('teto');

  // E a variante que o usuário salvasse continua com 19,80 ms à direita, nunca acima do teto.
  await act(async () => {
    buttonByText(tree, 'Salvar variante').props.onClick();
    await new Promise(resolve => setTimeout(resolve, 20));
  });
  expect(channelOf(sentVariant(), 'mb-r').delayMs).toBe(19.8);
});

it('o alinhamento no cursor desconta o delay do sub da base, não só o do lado', async () => {
  // O bloqueante 2(b): o sub diala 1,00 ms e a esquerda 3,00 ms, então a diferença é 2,00 ms. O cursor lê 2,00 ms
  // TOTAIS — exatamente a diferença — e o controle tem de receber ZERO tick adicional. Subtraindo só o delay do lado
  // (3,00 ms) o resultado seria −1,00 ms, e o controle recusaria um alinhamento que está certo.
  const channels = baseChannels();
  channels[0] = { ...channels[0], delayMs: 1.0 };
  channels[1] = { ...channels[1], delayMs: 3.0 };
  stubApi(evaluation(), { setup: setupFixture(channels), alignTicks: 200 });

  let tree!: Tree;
  await act(async () => {
    tree = create(createElement(FineTuneArea, { context: null }));
    await new Promise(resolve => setTimeout(resolve, 60));
  });

  await act(async () => {
    buttonByText(tree, 'Alinhar no cursor').props.onClick();
    await new Promise(resolve => setTimeout(resolve, 40));
  });

  expect(tree.root.findByProps({ id: 'finetune-delay-range' }).props.value).toBe(0);
  const alerts = tree.root.findAll(node => node.type === 'p' && node.props.role === 'alert');
  expect(alerts).toHaveLength(0);

  await act(async () => {
    buttonByText(tree, 'Salvar variante').props.onClick();
    await new Promise(resolve => setTimeout(resolve, 20));
  });
  const body = sentVariant();
  expect(channelOf(body, 'mb-l').delayMs).toBe(3.0);
  expect(channelOf(body, 'mb-r').delayMs).toBe(3.0);

  // A leitura que DISCRIMINA: 2,50 ms totais contra a mesma base são 0,50 ms de deslocamento adicional. Subtraindo só o
  // delay do lado o resultado seria −0,50 ms, que o controle antigo encaixava em zero em silêncio — o usuário pedia
  // 0,50 ms e o carro ficava parado.
  stubApi(evaluation(), { setup: setupFixture(channels), alignTicks: 250 });
  await act(async () => {
    tree = create(createElement(FineTuneArea, { context: null }));
    await new Promise(resolve => setTimeout(resolve, 60));
  });
  await act(async () => {
    buttonByText(tree, 'Alinhar no cursor').props.onClick();
    await new Promise(resolve => setTimeout(resolve, 40));
  });
  expect(tree.root.findByProps({ id: 'finetune-delay-range' }).props.value).toBe(50);
});

it('o ajuste fino aberto pela folha repassa a rodada, o ponto e o candidato nas chamadas reais', async () => {
  // O bloqueante 3: a folha é da rodada r0, do ponto p5 e do candidato 2. O cabeçalho tem de mostrar a rodada e a versão
  // EFETIVAS, e as chamadas reais têm de levar esses ids — sem eles a API lê o primeiro ponto comum e o candidato que
  // ela quiser, e o usuário vê os números de outro ponto.
  stubApi(evaluation(), { setup: setupFixture() });

  let tree!: Tree;
  await act(async () => {
    tree = create(createElement(FineTuneArea, {
      context: { configVersionId: 'v1', presetKind: 'Driver', candidateId: '2', roundId: 'r0', pointId: 'p5' }
    }));
    await new Promise(resolve => setTimeout(resolve, 200));
  });

  const header = tree.root.findAll(node => node.props.className === 'finetune-context')[0];
  expect(textOf(header.children)).toContain('r0');
  expect(textOf(header.children)).toContain('v1');
  expect(textOf(header.children)).toContain('p5');

  const evaluate = calls.filter(entry => entry.path.endsWith('/wizard/junction/evaluate')).at(-1)!.body as {
    roundId: string; pointId: string; candidateId: string;
  };
  expect(evaluate.roundId).toBe('r0');
  expect(evaluate.pointId).toBe('p5');
  expect(evaluate.candidateId).toBe('2');

  await act(async () => {
    buttonByText(tree, 'Alinhar no cursor').props.onClick();
    await new Promise(resolve => setTimeout(resolve, 40));
  });
  const align = calls.filter(entry => entry.path.endsWith('/wizard/junction/align-at-cursor')).at(-1)!.body as {
    roundId: string; pointId: string;
  };
  expect(align.roundId).toBe('r0');
  expect(align.pointId).toBe('p5');

  await act(async () => {
    buttonByText(tree, 'Salvar variante').props.onClick();
    await new Promise(resolve => setTimeout(resolve, 20));
  });
  expect(sentVariant().baseConfigVersionId).toBe('v1');
});

it('mover o nível do sub preserva a diferença de ganho entre os dois midbasses', async () => {
  // O item 5: a base está balanceada em −2,5 dB à esquerda e −4,0 dB à direita. O usuário move o nível do sub e o motor
  // devolve um ganho frontal de −0,5 dB. Escrever esse valor nos dois canais deixava os dois em −0,5 dB — um carro cujos
  // lados ninguém equilibrou. O delta tem de ser aplicado a cada ganho, e a diferença de 1,5 dB tem de sobreviver.
  stubApi(evaluation({ subGainDb: -2.0, frontGainDb: -0.5 }), { setup: setupFixture() });

  let tree!: Tree;
  await act(async () => {
    tree = create(createElement(FineTuneArea, { context: null }));
    await new Promise(resolve => setTimeout(resolve, 60));
  });

  await act(async () => {
    tree.root.findByProps({ id: 'finetune-gain' }).props.onChange({ target: { value: '-2' } });
    await new Promise(resolve => setTimeout(resolve, 160));
  });
  await act(async () => {
    buttonByText(tree, 'Salvar variante').props.onClick();
    await new Promise(resolve => setTimeout(resolve, 20));
  });

  const body = sentVariant();
  const left = channelOf(body, 'mb-l').gainDb;
  const right = channelOf(body, 'mb-r').gainDb;
  expect(left).toBe(-3.0);
  expect(right).toBe(-4.5);
  expect(left - right).toBe(1.5);
  expect(channelOf(body, 'sub').gainDb).toBe(-2.0);
});

/** A project with nothing declared yet: the state the REW import refuses to import into. */const emptySetup = {
  projectId: null,
  car: { channels: [{ channelId: 'sub', displayName: 'Sub', role: 'Subwoofer', side: 'Mono', dspOutput: 1, tapeDistanceCm: null }],
    listeningPosition: 'Driver', steering: 'Lhd' },
  baseline: null, round: null, currentVersion: null, currentChannels: null, captures: [], target: null,
  profile: { facts: [], grid: { maxDelayMs: 20, delayStepMs: 0.01 }, id: 'steg', displayName: 'STEG' }
};

/** The same project after the declaration: v0, a round and the channels of the baseline. */
const declaredSetup = {
  baseline: { id: 'v0', kind: 'Raw', note: null,
    channels: [{ channelId: 'sub', delayMs: 0, gainDb: 0, invert: false, highPass: null, lowPass: null,
      rotationDegrees: null, allPass: null, filtersDeclared: true, peqBank: { state: 'ConfirmedEmpty', slots: [] } }] },
  round: { id: 'r0', configVersionId: 'v0', sampleRateHz: 48000 },
  currentVersion: 'v0',
  currentChannels: [{ channelId: 'sub', delayMs: 0, gainDb: 0, invert: false, highPass: null, lowPass: null,
    rotationDegrees: null, allPass: null, filtersDeclared: true, peqBank: { state: 'ConfirmedEmpty', slots: [] } }]
};
