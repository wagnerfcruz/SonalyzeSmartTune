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

/** The cause kinds, as the user reads them, and what to do about each. */
const CAUSE_LABELS: Record<string, { label: string; hint: string }> = {
  TypoDelay: { label: 'Delay digitado errado', hint: 'Confira o valor no DSP: um dígito a mais ou a menos muda a chegada.' },
  Polarity: { label: 'Polaridade invertida', hint: 'Um canal está com a fase a 180°; inverta a polaridade dele.' },
  DifferentRound: { label: 'Captura de outra rodada', hint: 'As somas e a previsão vêm de rodadas diferentes; refaça as somas nesta rodada.' },
  MicPosition: { label: 'Microfone em outro ponto', hint: 'A captura foi feita em outro ponto; confira o ponto do microfone.' },
  Gain: { label: 'Ganho diferente', hint: 'O nível de um canal não é o que foi aplicado.' }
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

/**
 * The verdict line of the whole verification: what passed, and, when something did not, which sum.
 */
export function verdictLine(report: VerifyDto): string {
  if (report.sums.length === 0) {
    return 'Nenhuma soma foi comparada.';
  }

  if (report.passed) {
    return `Aprovado: as ${report.sums.length} somas batem com a previsão.`;
  }

  const failing = report.sums
    .filter((sum) => sum.bands.some((band) => band.rmsErrorDb === null || band.rmsErrorDb > 1))
    .map(sumLabel);

  return failing.length === 0
    ? 'Reprovado: uma soma chega em outro instante que a previsão.'
    : `Reprovado em ${failing.join(', ')}.`;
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