import type { Verdict } from '../../api/types';
import type { BadgeTone } from '../../components/ui/Badge';

const badges = {
  Passed: { tone: 'ok', label: 'Aprovada' },
  Warning: { tone: 'warn', label: 'Aprovada com aviso' },
  Failed: { tone: 'fail', label: 'Reprovada' },
  NotEvaluated: { tone: 'neutral', label: 'Não avaliada' },
} satisfies Record<Verdict['overall'], { tone: BadgeTone; label: string }>;

export function verdictBadge(quality: Verdict | null) {
  return badges[quality?.overall ?? 'NotEvaluated'];
}
export function captureAction(quality: Verdict | null | undefined, importing: boolean) {
  if (quality?.overall === 'Failed') return 'Refazer';
  return importing ? 'Importar IR do REW' : 'Medir canal';
}
