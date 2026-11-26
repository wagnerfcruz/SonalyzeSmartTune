import { useState } from 'react';
import type { MeasurementDto } from '../measurement/mapping';
import { WizardShell } from '../features/wizard/WizardShell';
import type { AudioSelection, SweepSettings } from '../measurement/sweepSettings';
import { Button } from '../components/ui/Button';
import { Card } from '../components/ui/Card';
import { AutomatedAlignmentStudio } from '../components/AutomatedAlignmentStudio';
import { TimeAlignmentPanel } from '../components/TimeAlignmentPanel';
import type { MeasurementRecord } from '../measurement/types';

/** The adjustment tools of the Ajustar area. */
type AdjustTool = 'wizard' | 'studio' | 'time-alignment';

export function AdjustArea({
  audio,
  onMeasured,
  settings,
  history,
  simulations,
  onApplyDelay,
}: {
  audio: AudioSelection;
  onMeasured: (dto: MeasurementDto) => void;
  settings: SweepSettings;
  history: MeasurementRecord[];
  simulations: Record<number, number>;
  onApplyDelay: (traceId: number, delayMs: number) => void;
}) {
  const [tool, setTool] = useState<AdjustTool>('wizard');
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
          <Button onClick={() => setTool('wizard')} disabled={tool === 'wizard'}>Assistente de alinhamento</Button>
          <Button onClick={() => setTool('studio')} disabled={tool === 'studio'}>Estúdio automático</Button>
          <Button
            onClick={() => setTool('time-alignment')}
            title="Alinha um par de vias pela chegada, pelo envelope e pela fase na junção."
          >
            Alinhamento por par
          </Button>
        </div>
      </header>

      <div className="area-body">
        {tool === 'wizard' ? <WizardShell onMeasured={onMeasured} audio={audio} settings={settings} /> : <Card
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
        </Card>}
      </div>
    </div>
  );
}
