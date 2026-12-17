import { useEffect, useState } from 'react';
import type { MeasurementDto } from '../measurement/mapping';
import { WizardShell } from '../features/wizard/WizardShell';
import type { AudioSelection, SweepSettings } from '../measurement/sweepSettings';
import { Button } from '../components/ui/Button';
import { Card } from '../components/ui/Card';
import { AutomatedAlignmentStudio } from '../components/AutomatedAlignmentStudio';
import { TargetCurveSelector } from '../components/TargetCurveSelector';
import { TimeAlignmentPanel } from '../components/TimeAlignmentPanel';
import { FineTuneArea } from '../features/finetune/FineTuneArea';
import type { FineTuneContext } from '../features/finetune/context';
import type { SessionTargetCurve } from '../measurement/targetCurves';
import type { MeasurementRecord } from '../measurement/types';

/** The adjustment tools of the Ajustar area. */
type AdjustTool = 'wizard' | 'studio' | 'time-alignment' | 'finetune';

export function AdjustArea({
  audio,
  onMeasured,
  settings,
  history,
  simulations,
  targetCurve,
  onTargetCurveChange,
  onApplyDelay,
  openTool = null,
}: {
  audio: AudioSelection;
  onMeasured: (dto: MeasurementDto) => void;
  settings: SweepSettings;
  history: MeasurementRecord[];
  simulations: Record<number, number>;
  targetCurve?: SessionTargetCurve;
  onTargetCurveChange?: (next: SessionTargetCurve) => void;
  onApplyDelay: (traceId: number, delayMs: number) => void;
  /**
   * The tool another area asked this one to open, e.g. the wizard's declaration when the user asked to import a REW IR
   * with no v0 yet (Req. 3.1). A new value switches the tool; the area's own buttons still work as before.
   */
  openTool?: AdjustTool | null;
}) {
  const [tool, setTool] = useState<AdjustTool>('wizard');
  // The sheet's own context, when the fine tune is opened from it: the exported version, the preset and candidate, the
  // round and the point. Opening the tool from the area's button leaves it null and the tool reads the project.
  const [fineTuneContext, setFineTuneContext] = useState<FineTuneContext | null>(null);

  // Another area's request to open one of this area's tools. The effect runs on the value, so the same request arriving
  // twice does not fight the user's own choice of tool.
  useEffect(() => {
    if (openTool !== null) {
      setTool(openTool);
    }
  }, [openTool]);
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
          <Button onClick={() => setTool('wizard')} disabled={tool === 'wizard'}>Assistente de alinhamento</Button>
          <Button
            onClick={() => setTool('time-alignment')}
            disabled={tool === 'time-alignment'}
            title="Alinha um par de vias pela chegada, pelo envelope e pela fase na junção."
          >
            Alinhamento por par
          </Button>
          <Button
            onClick={() => {
              setFineTuneContext(null);
              setTool('finetune');
            }}
            disabled={tool === 'finetune'}
            title="Ajusta a junção do grave no passo de delay do aparelho e grava a variante a partir da versão aplicada."
          >
            Ajuste fino da junção
          </Button>
          {targetCurve && onTargetCurveChange && (
            <TargetCurveSelector value={targetCurve} onChange={onTargetCurveChange} />
          )}
        </div>
      </header>

      <div className="area-body">
        {tool === 'finetune' && (
          <FineTuneArea
            context={fineTuneContext}
            history={history}
            targetCurve={targetCurve}
            onApplySessionDelay={onApplyDelay}
          />
        )}
        {tool === 'wizard' && (
          <WizardShell
            onMeasured={onMeasured}
            audio={audio}
            settings={settings}
            onOpenFineTune={(context) => {
              setFineTuneContext(context);
              setTool('finetune');
            }}
          />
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
