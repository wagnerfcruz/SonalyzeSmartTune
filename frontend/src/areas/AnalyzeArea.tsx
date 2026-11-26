import { Button } from '../components/ui/Button';
import { Card } from '../components/ui/Card';
import { AcousticChart } from '../components/charts/AcousticChart';
import { buildAnalysisChartSpec } from '../charts/analysisSpec';
import type { ChartView, IrSubView } from '../charts/analysisSpec';
import type { MeasurementRecord } from '../measurement/types';

/** The display smoothing codes the backend accepts (Req. 5.9); the area is their only selector (Req. 7.6). */
const SMOOTHING_CHOICES: Array<{ code: number; label: string }> = [
  { code: 0, label: 'Sem suavização' },
  { code: 48, label: '1/48 de oitava' },
  { code: 24, label: '1/24 de oitava' },
  { code: 12, label: '1/12 de oitava' },
  { code: 6, label: '1/6 de oitava (padrão)' },
  { code: 3, label: '1/3 de oitava' },
  { code: 1, label: '1/1 oitava' },
  { code: -6, label: 'Psicoacústica' }
];

const VIEWS: Array<{ id: ChartView; label: string }> = [
  { id: 'spl', label: 'SPL + coerência' },
  { id: 'phase', label: 'Fase' },
  { id: 'gd', label: 'Group delay' },
  { id: 'ir', label: 'Impulso' }
];

const IR_VIEWS: Array<{ id: IrSubView; label: string }> = [
  { id: 'impulse', label: 'Impulso (%)' },
  { id: 'etc', label: 'Envelope (dB)' },
  { id: 'step', label: 'Step' }
];

/**
 * The Analisar area (Req. 7.1, 7.6): the curves, with the display-smoothing selector that lives here and nowhere else.
 *
 * The smoothing is display-only. It changes what is drawn and never what the engine decided, which is the whole reason
 * the selector is allowed to exist (Req. 5.10).
 */
export function AnalyzeArea({
  history,
  chartView,
  irSubView,
  wrapPhase,
  showMinPhase,
  showExcessPhase,
  showCoherence,
  smoothingCode,
  onChartViewChange,
  onIrSubViewChange,
  onToggleWrapPhase,
  onToggleMinPhase,
  onToggleExcessPhase,
  onToggleCoherence,
  onSmoothingChange,
}: {
  history: MeasurementRecord[];
  chartView: ChartView;
  irSubView: IrSubView;
  wrapPhase: boolean;
  showMinPhase: boolean;
  showExcessPhase: boolean;
  showCoherence: boolean;
  smoothingCode: number;
  onChartViewChange: (view: ChartView) => void;
  onIrSubViewChange: (view: IrSubView) => void;
  onToggleWrapPhase: (enabled: boolean) => void;
  onToggleMinPhase: (enabled: boolean) => void;
  onToggleExcessPhase: (enabled: boolean) => void;
  onToggleCoherence: (enabled: boolean) => void;
  onSmoothingChange: (code: number) => void;
}) {
  const hasTraces = history.some((h) => h.visible);

  const spec = buildAnalysisChartSpec({
    history,
    chartView,
    irSubView,
    simulations: {},
    wrapPhase,
    showMinPhase,
    showExcessPhase,
    showCoherence
  });

  return (
    <div className="area">
      <header className="area-header">
        <div>
          <h2 className="area-title">Analisar</h2>
          <p className="area-purpose">
            Leia as curvas com a suavização escolhida, compare vias e julgue o resultado.
          </p>
        </div>
        <div className="area-filters">
          <label className="field-inline" title="Suavização aplicada só à exibição. O motor decide sem ela.">
            <span>Suavização</span>
            <select
              className="dark-select"
              value={smoothingCode}
              onChange={(e) => onSmoothingChange(Number(e.target.value))}
            >
              {SMOOTHING_CHOICES.map((choice) => (
                <option key={choice.code} value={choice.code}>
                  {choice.label}
                </option>
              ))}
            </select>
          </label>
        </div>
      </header>

      <div className="area-toolbar">
        <div className="segmented">
          {VIEWS.map((view) => (
            <Button
              key={view.id}
              variant={chartView === view.id ? 'primary' : 'ghost'}
              onClick={() => onChartViewChange(view.id)}
            >
              {view.label}
            </Button>
          ))}
        </div>

        {chartView === 'ir' && (
          <div className="segmented">
            {IR_VIEWS.map((view) => (
              <Button
                key={view.id}
                variant={irSubView === view.id ? 'primary' : 'ghost'}
                onClick={() => onIrSubViewChange(view.id)}
              >
                {view.label}
              </Button>
            ))}
          </div>
        )}

        <div className="segmented">
          {chartView === 'spl' && (
            <label className="inline-toggle">
              <input
                type="checkbox"
                checked={showCoherence}
                onChange={(e) => onToggleCoherence(e.target.checked)}
              />
              Coerência γ²
            </label>
          )}
          {chartView === 'phase' && (
            <>
              <label className="inline-toggle">
                <input type="checkbox" checked={wrapPhase} onChange={(e) => onToggleWrapPhase(e.target.checked)} />
                Embrulhada
              </label>
              <label className="inline-toggle">
                <input type="checkbox" checked={showMinPhase} onChange={(e) => onToggleMinPhase(e.target.checked)} />
                Fase mínima
              </label>
              <label className="inline-toggle">
                <input
                  type="checkbox"
                  checked={showExcessPhase}
                  onChange={(e) => onToggleExcessPhase(e.target.checked)}
                />
                Excesso de fase
              </label>
            </>
          )}
          {chartView === 'gd' && (
            <>
              <label className="inline-toggle">
                <input type="checkbox" checked={showMinPhase} onChange={(e) => onToggleMinPhase(e.target.checked)} />
                GD mínima
              </label>
              <label className="inline-toggle">
                <input
                  type="checkbox"
                  checked={showExcessPhase}
                  onChange={(e) => onToggleExcessPhase(e.target.checked)}
                />
                GD de excesso
              </label>
            </>
          )}
        </div>
      </div>

      <div className="area-chart">
        {hasTraces ? (
          <AcousticChart spec={spec} />
        ) : (
          <div className="chart-empty">
            <span className="chart-empty-icon">🚗 ∿</span>
            <strong>Nada medido ainda</strong>
            <span>
              Meça as vias na área <strong>Medir</strong> para ver as curvas aqui.
            </span>
          </div>
        )}
      </div>

      <Card title="Opções de exibição" collapsible defaultCollapsed>
        <p className="field-hint">
          Aviso de legenda: a lista de séries da legenda do gráfico liga e desliga cada curva. O zoom fica na barra de
          ferramentas do próprio gráfico, com o botão de restaurar ao lado.
        </p>
      </Card>
    </div>
  );
}
