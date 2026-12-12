import { useState } from 'react';
import type { MeasurementDto } from '../measurement/mapping';
import { WizardShell } from '../features/wizard/WizardShell';
import type { AudioSelection, SweepSettings } from '../measurement/sweepSettings';
import { Button } from '../components/ui/Button';
import { Card } from '../components/ui/Card';
import { AutomatedAlignmentStudio } from '../components/AutomatedAlignmentStudio';
import { TargetCurveSelector } from '../components/TargetCurveSelector';
import { TimeAlignmentPanel } from '../components/TimeAlignmentPanel';
import { JunctionFineTune } from '../features/finetune/JunctionFineTune';
import type { SessionTargetCurve } from '../measurement/targetCurves';
import type { MeasurementRecord } from '../measurement/types';

/** The adjustment tools of the Ajustar area. */
type AdjustTool = 'wizard' | 'studio' | 'finetune' | 'time-alignment';

export function AdjustArea({
  audio,
  onMeasured,
  settings,
  history,
  simulations,
  targetCurve,
  onTargetCurveChange,
  onApplyDelay,
}: {
  audio: AudioSelection;
  onMeasured: (dto: MeasurementDto) => void;
  settings: SweepSettings;
  history: MeasurementRecord[];
  simulations: Record<number, number>;
  targetCurve?: SessionTargetCurve;
  onTargetCurveChange?: (next: SessionTargetCurve) => void;
  onApplyDelay: (traceId: number, delayMs: number) => void;
}) {
  const [tool, setTool] = useState<AdjustTool>(() => (history.length > 0 ? 'studio' : 'wizard'));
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
          <Button onClick={() => setTool('studio')} disabled={tool === 'studio'}>Estúdio automático</Button>
          <Button
            onClick={() => setTool('finetune')}
            disabled={tool === 'finetune'}
            title="Cockpit visual de 2 colunas com IR Filter, alças arrastáveis, EQ on MAG e delay em ms + cm."
          >
            Ajuste fino de junção
          </Button>
          <Button onClick={() => setTool('wizard')} disabled={tool === 'wizard'}>Assistente de alinhamento</Button>
          <Button
            onClick={() => setTool('time-alignment')}
            disabled={tool === 'time-alignment'}
            title="Alinha um par de vias pela chegada, pelo envelope e pela fase na junção."
          >
            Alinhamento por par
          </Button>
          {targetCurve && onTargetCurveChange && (
            <TargetCurveSelector value={targetCurve} onChange={onTargetCurveChange} />
          )}
        </div>
      </header>

      <div className="area-body">
        {tool === 'wizard' && <WizardShell onMeasured={onMeasured} audio={audio} settings={settings} />}
        {tool === 'finetune' && (
          <div style={{ flex: 1, minWidth: 0 }}>
            <JunctionFineTune history={history} targetCurve={targetCurve} onApplySessionDelay={onApplyDelay} />
          </div>
        )}
        <Card
          title={tool === 'studio' ? 'Estúdio automático (6 fases)' : 'Alinhamento de tempo por par'}
          style={{ flex: 1, minWidth: 0, display: tool === 'wizard' || tool === 'finetune' ? 'none' : undefined }}
        >
          {history.length === 0 ? (
            <p className="field-hint">
              Nenhuma via medida ainda. Volte à área <strong>Medir</strong> para capturar o carro, ou abra a demonstração
              sintética de 10 canais.
            </p>
          ) : (
            <>
              <div style={{ display: tool === 'studio' ? 'block' : 'none' }}>
                <AutomatedAlignmentStudio
                  history={history}
                  onApplyDelay={onApplyDelay}
                  simulations={simulations}
                  isWideMode={isWide}
                  onToggleWideMode={() => setIsWide((value) => !value)}
                />
              </div>
              {tool === 'time-alignment' && (
                <TimeAlignmentPanel history={history} onApplyDelay={onApplyDelay} simulations={simulations} />
              )}
            </>
          )}
        </Card>
      </div>
    </div>
  );
}
