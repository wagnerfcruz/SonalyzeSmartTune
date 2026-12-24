import type { AbDto, AbVariantDto, CauseDto, SumComparisonDto, VerifyDto } from '../../api/types';

/**
 * The text the verification and the A/B panels show (Req. 23.1–23.4).
 *
 * Pure functions only: they take the DTO and return labels, so the wording is testable without a DOM and the components
 * stay a layout. Every number goes through a Portuguese formatter — never `toFixed` alone — because the panel is read in
 * Brazilian Portuguese whatever the machine's locale is.
 */

/** A number with a decimal comma and the given decimals. */
export function formatNumber(value: number, decimals = 1): string {
  return value.toFixed(decimals).replace('.', ',');
}

/** A signed number in dB, e.g. "−1,5 dB". */
export function formatDb(value: number | null, decimals = 1): string {
  if (value === null || !Number.isFinite(value)) {
    return '—';
  }

  return `${formatNumber(value, decimals)} dB`;
}

/** A signed cut in dB, e.g. "−3,0 dB"; zero reads as "sem corte". */
export function formatTrim(trimDb: number): string {
  return Math.abs(trimDb) < 1e-9 ? 'sem corte' : `${formatNumber(trimDb, 1)} dB`;
}

/** The four predefined sums and any group, as the user reads them. */
const SUM_LABELS: Record<string, string> = {
  SubMidbassLeft: 'Sub + MB esquerdo',
  SubMidbassRight: 'Sub + MB direito',
  FrontLeftRight: 'Frente L + R',
  System: 'Sistema'
};

/** The junction ids, as the user reads them. */
const JUNCTION_LABELS: Record<string, string> = {
  'sub-midbass': 'Sub × midbass',
  'midbass-midrange': 'Midbass × midrange',
  'midrange-tweeter': 'Midrange × tweeter',
  Bass: 'Grave',
  MidbassMid: 'Midbass × midrange',
  MidTweeter: 'Midrange × tweeter'
};

/**
 * The cause kinds, as the user reads them, and what to do about each. Every enumerated kind the backend can send has its
 * own Portuguese entry, so no English enum ever reaches the panel (Req. 26.6).
 */
const CAUSE_LABELS: Record<string, { label: string; hint: string }> = {
  TypoDelay: { label: 'Delay digitado errado', hint: 'Confira o valor no DSP: um dígito a mais ou a menos muda a chegada.' },
  TypoGain: { label: 'Ganho digitado errado', hint: 'O ganho de um canal não é o que foi aplicado; confira o valor no DSP.' },
  TypoFrequency: { label: 'Frequência de crossover digitada errada', hint: 'Confira a frequência do filtro no DSP: um dígito a mais ou a menos desloca a junção.' },
  Polarity: { label: 'Polaridade invertida', hint: 'Um canal está com a fase a 180°; inverta a polaridade dele.' },
  DifferentRound: { label: 'Captura de outra rodada', hint: 'As somas e a previsão vêm de rodadas diferentes; refaça as somas nesta rodada.' },
  MicPosition: { label: 'Microfone em outro ponto', hint: 'A captura foi feita em outro ponto; confira o ponto do microfone.' }
};

/** The label of a sum, falling back to its id. */
export function sumLabel(sum: Pick<SumComparisonDto, 'kind' | 'channelOrGroupId'>): string {
  if (sum.kind !== null) {
    return SUM_LABELS[sum.kind] ?? sum.kind;
  }

  return sum.channelOrGroupId === null ? 'Soma' : sum.channelOrGroupId;
}

/** The label of a junction. */
export function junctionLabel(junction: string): string {
  return JUNCTION_LABELS[junction] ?? junction;
}

/** The label and the hint of a cause. */
export function causeLabel(kind: string): { label: string; hint: string } {
  return CAUSE_LABELS[kind] ?? { label: kind, hint: '' };
}

/** One band's line as the panel shows it: the error, and the bar it was judged against. */
export function bandLine(band: SumComparisonDto['bands'][number]): string {
  if (band.rmsErrorDb === null) {
    return 'sem leitura nesta banda';
  }

  return `erro ${formatNumber(band.rmsErrorDb, 2)} dB · ${band.bins} pontos`;
}

/** One of the four sums the guided protocol requires, with its Portuguese name and the order it is captured in. */
export interface RequiredSum {
  kind: string;
  label: string;
}

/**
 * What a compared sum's own verdict is, read from the backend's `passed` and from which reason made it fail. A band with no
 * reading never counts as a level failure (it is "nothing to compare there", not 0 dB and not a bar overrun), so "level" only
 * ever means a reading above the bar.
 */
export type SumOutcome = 'passed' | 'level' | 'arrival' | 'unreadable' | 'incomplete';

/** The outcome of one comparison, consistent with the backend's own verdict. */
export function sumOutcome(sum: SumComparisonDto): SumOutcome {
  const readable = sum.bands.filter((band) => band.rmsErrorDb !== null);
  if (readable.length === 0) {
    return 'unreadable';
  }

  if (readable.some((band) => (band.rmsErrorDb as number) > 1)) {
    return 'level';
  }

  if (sum.passed) {
    return 'passed';
  }

  // Every readable band agrees in level, and the sum still did not pass. Either one of the junctions it claims to cover
  // carried no reading at all — missing data, which no cause search can explain — or the refusal came from the arrival.
  if (sum.coverageComplete === false || sum.unreadableBands.length > 0) {
    return 'incomplete';
  }

  return 'arrival';
}

/** The junctions a sum could not be read in, in Portuguese, for the line the panel shows. */
export function unreadableLine(sum: SumComparisonDto): string {
  const names = sum.unreadableBands.map(junctionLabel);
  return names.length === 0
    ? 'A soma não cobre todas as junções que ela nomeia.'
    : `Sem leitura em ${names.join(', ')}: a captura não cobre essa(s) junção(ões). Meça a soma novamente com as vias tocando juntas.`;
}

/**
 * The four sums the verification's guided protocol requires (Req. 23.1), in the order they are captured. The panel compares
 * against these regardless of which happened to be measured, so a missing one is named rather than silently absent.
 */
export const REQUIRED_SUMS: readonly RequiredSum[] = [
  { kind: 'SubMidbassLeft', label: 'Sub + MB esquerdo' },
  { kind: 'SubMidbassRight', label: 'Sub + MB direito' },
  { kind: 'FrontLeftRight', label: 'Frente L + R' },
  { kind: 'System', label: 'Sistema' }
];

/** One required sum's state: captured (with its comparison and outcome) or still pending. */
export interface RequiredSumState {
  kind: string;
  label: string;
  captured: boolean;
  outcome: SumOutcome | null;
  sum: SumComparisonDto | null;
  /** Why the backend refused to compare it; null when it was compared or never captured. */
  refusal: string | null;
}

/**
 * The four required sums and what the report holds for each: captured and compared, or still pending. A sum the report
 * carries without `kind` (a channel or group by id) is not one of the four and never fills their place.
 */
export function requiredSumStates(report: VerifyDto | null): RequiredSumState[] {
  return REQUIRED_SUMS.map((entry) => {
    const sum = report === null
      ? null
      : report.sums.find((candidate) => candidate.kind === entry.kind) ?? null;
    const refusal = sum === null
      ? report?.refusals?.find((candidate) => candidate.key === entry.kind)?.message ?? null
      : null;
    return {
      ...entry,
      captured: sum !== null || refusal !== null,
      outcome: sum === null ? null : sumOutcome(sum),
      sum,
      refusal
    };
  });
}

/**
 * The verdict line of the whole verification: what passed, and, when something did not, which sum.
 */
export function verdictLine(report: VerifyDto): string {
  // A refused sum was never compared: naming it first keeps it from reading as a level or arrival failure.
  const refused = report.refusals?.length ?? 0;
  if (refused > 0) {
    return refused === 1
      ? 'Não aprovado: 1 soma não pôde ser comparada.'
      : `Não aprovado: ${refused} somas não puderam ser comparadas.`;
  }

  if (report.sums.length === 0) {
    return 'Nenhuma soma foi comparada.';
  }

  if (report.passed) {
    return `Aprovado: as ${report.sums.length} somas batem com a previsão.`;
  }

  // A sum fails for either reason the verdict has — a band over the bar, or a band displaced past the arrival tolerance —
  // and this reads the backend's own verdict rather than re-deriving half of it. The two are named separately because the
  // user's next move differs: fixing a level, or re-taking the sums.
  const overBar = report.sums.filter((sum) => sumOutcome(sum) === 'level').map(sumLabel);
  if (overBar.length > 0) {
    return `Reprovado em ${overBar.join(', ')}.`;
  }

  // A sum whose coverage is incomplete is missing data, not a measured failure: it is named as such, because the user's
  // next move is to measure it again, not to correct a level.
  const incomplete = report.sums.filter((sum) => sumOutcome(sum) === 'incomplete').map(sumLabel);
  if (incomplete.length > 0) {
    return `Sem cobertura suficiente em ${incomplete.join(', ')}: a captura não cobre todas as junções da soma.`;
  }

  return 'Reprovado: uma soma chega em outro instante que a previsão.';
}

/**
 * The cause list, best first, with the part of the difference each explains. A cause explaining nothing is dropped: the
 * panel exists to point at what is wrong, not to list every guess.
 */
export function rankedCauses(causes: CauseDto[]): CauseDto[] {
  return causes
    .filter((cause) => cause.explainedFraction > 0)
    .slice()
    .sort((left, right) =>
      right.explainedFraction - left.explainedFraction ||
      left.errorAfterDb - right.errorAfterDb ||
      left.kind.localeCompare(right.kind, 'pt-BR')
    );
}

/**
 * The A/B rows as the panel shows them, or a message when there is nothing to hear.
 *
 * The leveller already cut each variant towards the quietest; the row says what the cut was and what it left behind, and
 * flags the one case where the profile's gain range could not reach the quietest.
 */
export function abRows(ab: AbDto): Array<{ variant: AbVariantDto; detail: string }> {
  return ab.variants.map((variant) => ({
    variant,
    detail: variant.clamped
      ? `corte de ${formatTrim(variant.trimDb)} · o alcance de ganho do perfil não chega ao mais baixo: sobram ${formatNumber(variant.residualDb, 1)} dB`
      : `${variant.trimDb === 0 ? 'sem corte' : `corte de ${formatTrim(variant.trimDb)}`} · sobra ${formatNumber(variant.residualDb, 1)} dB`
  }));
}

/** What the A/B panel says when the project has no variant to compare. */
export function abEmptyMessage(ab: AbDto): string {
  return ab.messages.length > 0
    ? ab.messages[0]
    : 'O projeto ainda não tem variantes. Salve uma variante no ajuste fino para comparar no ouvido.';
}