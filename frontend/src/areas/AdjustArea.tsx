import { useEffect, useState } from 'react';
import type { MeasurementDto } from '../measurement/mapping';
import { WizardShell } from '../features/wizard/WizardShell';
import type { AudioSelection, SweepSettings } from '../measurement/sweepSettings';
import { Button } from '../components/ui/Button';
import { Card } from '../components/ui/Card';
import { AutomatedAlignmentStudio } from '../components/AutomatedAlignmentStudio';
import { TargetCurveSelector } from '../components/TargetCurveSelector';
import { TimeAlignmentPanel } from '../components/TimeAlignmentPanel';
import { UnifiedAdjustWorkbench } from '../features/finetune/UnifiedAdjustWorkbench';
import type { FineTuneContext } from '../features/finetune/context';
import type { SessionTargetCurve } from '../measurement/targetCurves';
import type { MeasurementRecord } from '../measurement/types';
import { CopilotPanel } from '../features/tools/CopilotPanel';
import { EqPanel } from '../features/tools/EqPanel';
import { RefinementPanel } from '../features/tools/RefinementPanel';
import { EnvelopePanel } from '../features/tools/EnvelopePanel';
import { ExportPanel } from '../features/tools/ExportPanel';

/** The tools that work on the saved project and need nothing from the session's traces. */
const PROJECT_TOOLS = {
  envelope: { label: 'Falantes e limites', Panel: EnvelopePanel },
  eq: { label: 'Auto-EQ', Panel: EqPanel },
  refinement: { label: 'Refinar preset', Panel: RefinementPanel },
  copilot: { label: 'Copiloto IA', Panel: CopilotPanel },
  export: { label: 'Exportar DSP', Panel: ExportPanel }
};
type ProjectTool = keyof typeof PROJECT_TOOLS;

/** The adjustment tools of the Ajustar area ('workbench' unifies Rack + REW API + FineTune Cockpit). */
export type AdjustTool = 'workbench' | 'wizard' | 'studio' | 'time-alignment' | 'finetune' | ProjectTool;

export function AdjustArea({
  audio,
  onMeasured,
  settings,
  history,
  simulations,
  targetCurve,
  onTargetCurveChange,
  onApplyDelay,
  onImportRewFiles,
  onImportRecords,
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
  onImportRewFiles?: (files: FileList | File[]) => Promise<void> | void;
  onImportRecords?: (records: MeasurementRecord[]) => void;
  /**
   * The tool another area asked this one to open, e.g. the wizard's declaration when the user asked to import a REW IR
   * with no v0 yet (Req. 3.1). A new value switches the tool; the area's own buttons still work as before.
   */
  openTool?: AdjustTool | null;
}) {
  const [tool, setTool] = useState<AdjustTool>('workbench');
  const [fineTuneContext, setFineTuneContext] = useState<FineTuneContext | null>(null);

  useEffect(() => {
    if (openTool !== null) {
      setTool(openTool === 'finetune' ? 'workbench' : openTool);
    }
  }, [openTool]);
  const [isWide, setIsWide] = useState(false);

  const ProjectPanel = tool in PROJECT_TOOLS ? PROJECT_TOOLS[tool as ProjectTool].Panel : null;
  const isWorkbench = tool === 'workbench' || tool === 'finetune';

  return (
    <div className="area">
      <header className="area-header">
        <div>
          <h2 className="area-title">Ajustar</h2>
          <p className="area-purpose">
            Bancada unificada de alinhamento de tempo, fase, crossover e ancoragem do subwoofer no painel.
          </p>
        </div>
        <div className="area-primary">
          <Button
            onClick={() => {
              setFineTuneContext(null);
              setTool('workbench');
            }}
            disabled={isWorkbench}
            title="Bancada única integrando Ponte REW Live API, Rack Multicanal com Sub em 0,00 ms e Cockpit Visual de Junção."
          >
            Bancada Unificada DSP
          </Button>
          <Button onClick={() => setTool('wizard')} disabled={tool === 'wizard'}>
            Assistente (v0 / Folha)
          </Button>
          <Button onClick={() => setTool('studio')} disabled={tool === 'studio'}>
            Estúdio 6 fases
          </Button>
          <Button
            onClick={() => setTool('time-alignment')}
            disabled={tool === 'time-alignment'}
            title="Alinha um par de vias pela chegada, pelo envelope e pela fase na junção."
          >
            Alinhamento por par
          </Button>
          {(Object.keys(PROJECT_TOOLS) as ProjectTool[]).map((id) => (
            <Button key={id} onClick={() => setTool(id)} disabled={tool === id}>
              {PROJECT_TOOLS[id].label}
            </Button>
          ))}
          {targetCurve && onTargetCurveChange && (
            <TargetCurveSelector value={targetCurve} onChange={onTargetCurveChange} />
          )}
        </div>
      </header>

      <div className="area-body">
        {isWorkbench && (
          <UnifiedAdjustWorkbench
            history={history}
            simulations={simulations}
            targetCurve={targetCurve}
            fineTuneContext={fineTuneContext}
            onApplyDelay={onApplyDelay}
            onImportRewFiles={onImportRewFiles}
            onImportRecords={onImportRecords}
          />
        )}
        {tool === 'wizard' && (
          <WizardShell
            onMeasured={onMeasured}
            audio={audio}
            settings={settings}
            onOpenFineTune={(context) => {
              setFineTuneContext(context);
              setTool('workbench');
            }}
          />
        )}
        {ProjectPanel && <ProjectPanel />}
        <Card
          title={tool === 'studio' ? 'Estúdio automático (6 fases)' : 'Alinhamento de tempo por par'}
          style={{ flex: 1, minWidth: 0, display: tool === 'wizard' || isWorkbench || ProjectPanel ? 'none' : undefined }}
        >
          {history.length === 0 ? (
            <p className="field-hint">
              Nenhuma via medida ainda. Volte à área <strong>Medir</strong> para capturar o carro, importe do REW na{' '}
              <strong>Bancada Unificada DSP</strong> ou abra a demonstração sintética de 10 canais.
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
