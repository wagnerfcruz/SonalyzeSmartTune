import './verify.css';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import type { AbDto } from '../../api/types';
import { abEmptyMessage, abRows, formatDb } from './labels';

/**
 * The A/B panel (Req. 23.4, 25.6): the best three variants, each at the level the leveller cut it to, so a listener hears
 * them at the same loudness.
 *
 * Presentational only. The empty state is not an error (Req. 25.6): a project without variants answers with a sentence
 * saying how to create one, and the panel shows it as a hint rather than a failure.
 */
export function AbPanel({
  ab,
  errorMessage,
  isLoading,
  canLevel,
  onLevel
}: {
  ab: AbDto | null;
  /** Refusal from the backend, in Portuguese; null when the last request succeeded. */
  errorMessage: string | null;
  isLoading: boolean;
  /** False while the session has no round or no applied version to level against. */
  canLevel: boolean;
  onLevel: () => void;
}) {
  const rows = ab === null ? [] : abRows(ab);

  return (
    <div className="ab-panel">
      <div className="area-toolbar">
        <Button variant="primary" onClick={onLevel} disabled={!canLevel || isLoading}
          title="Nivela as variantes salvas no passo de ganho do perfil para comparar no ouvido.">
          {isLoading ? 'Nivelando…' : 'Nivelar variantes'}
        </Button>
        {ab !== null && rows.length > 0 && (
          <Badge tone="info" title="Quantas variantes o painel mostra.">
            {rows.length} variante{rows.length === 1 ? '' : 's'}
          </Badge>
        )}
      </div>

      {!canLevel && (
        <p className="field-hint">
          Escolha uma rodada com capturas e a versão aplicada no DSP para nivelar as variantes.
        </p>
      )}

      {errorMessage !== null && (
        <div className="verify-problem" role="alert">
          {errorMessage}
        </div>
      )}

      {ab === null ? (
        <div className="chart-empty">
          <span className="chart-empty-icon">A/B</span>
          <strong>Nada nivelado ainda</strong>
          <span>Clique em Nivelar variantes depois de salvar variantes no ajuste fino.</span>
        </div>
      ) : rows.length === 0 ? (
        <div className="chart-empty">
          <span className="chart-empty-icon">A/B</span>
          <strong>Sem variantes para comparar</strong>
          <span>{abEmptyMessage(ab)}</span>
        </div>
      ) : (
        <ul className="ab-variants">
          {rows.map(({ variant, detail }) => (
            <li key={variant.variantId}>
              <Card
                title={variant.name}
                actions={
                  <Badge tone={variant.clamped ? 'warn' : 'ok'} title="Corte aplicado sobre o ganho da variante.">
                    {variant.trimDb === 0 ? 'referência' : formatDb(variant.trimDb, 1)}
                  </Badge>
                }
              >
                <p className="ab-level">
                  nível {formatDb(variant.levelDb, 2)}
                  {variant.clamped ? ' · sem alcance de ganho para empatar' : ''}
                </p>
                <p className="field-hint">{detail}</p>
                <p className="ab-base">base {variant.baseConfigVersionId}</p>
              </Card>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}