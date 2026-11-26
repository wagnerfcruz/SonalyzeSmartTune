import { useState } from 'react';
import { Button } from '../components/ui/Button';
import { Card } from '../components/ui/Card';
import { AutomatedAlignmentStudio } from '../components/AutomatedAlignmentStudio';
import { TimeAlignmentPanel } from '../components/TimeAlignmentPanel';
import type { MeasurementRecord } from '../measurement/types';

/** The adjustment tools of the Ajustar area. */
type AdjustTool = 'studio' | 'time-alignment';

/**
 * The Ajustar area (Req. 7.1, 7.2): the assistant is the primary action; the studio and the pair alignment are the
 * tools a user reaches for when they want to do one step by hand.
 *
 * The wizard itself arrives in task 15; until then the primary action opens the studio's guided pipeline, so the area
 * never shows a button that does nothing.
 */
export function AdjustArea({
  history,
  simulations,
  onApplyDelay,
}: {
  history: MeasurementRecord[];
  simulations: Record<number, number>;
  onApplyDelay: (traceId: number, delayMs: number) => void;
}) {
  const [tool, setTool] = useState<AdjustTool>('studio');
  const [isWide, setIsWide] = useState(false);

  return (
    <div className="area">
      <header className="area-header">
        <div>
          <h2 className="area-title">Ajustar</h2>
          <p className="area-purpose">
            Alinhe tempo, fase, crossover e nível, com o sub do porta-malas à frente.
          </p>
        </div>
        <div className="area-primary">
          {history.length === 0 ? (
            <Button variant="primary" disabled title="Meça pelo menos uma via na área Medir antes de ajustar.">
              ▶ Rodar o assistente
            </Button>
          ) : (
            <Button
              variant="primary"
              onClick={() => {
                setTool('studio');
                setIsWide(true);
              }}
              title="Roda crossovers, frente, sub e traseiros e entrega a folha do STEG."
            >
              ▶ Rodar o assistente
            </Button>
          )}
          <Button
            onClick={() => setTool('time-alignment')}
            title="Alinha um par de vias pela chegada, pelo envelope e pela fase na junção."
          >
            Alinhamento por par
          </Button>
        </div>
      </header>

      <div className="area-body">
        <Card
          title={tool === 'studio' ? 'Estúdio automático (6 fases)' : 'Alinhamento de tempo por par'}
          style={{ flex: 1, minWidth: 0 }}
        >
          {history.length === 0 ? (
            <p className="field-hint">
              Nenhuma via medida ainda. Volte à área <strong>Medir</strong> para capturar o carro, ou abra a demonstração
              sintética de 10 canais.
            </p>
          ) : tool === 'studio' ? (
            <AutomatedAlignmentStudio
              history={history}
              onApplyDelay={onApplyDelay}
              simulations={simulations}
              isWideMode={isWide}
              onToggleWideMode={() => setIsWide((value) => !value)}
            />
          ) : (
            <TimeAlignmentPanel history={history} onApplyDelay={onApplyDelay} simulations={simulations} />
          )}
        </Card>
      </div>
    </div>
  );
}
