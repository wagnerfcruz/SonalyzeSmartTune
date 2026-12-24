import { useEffect, useMemo, useState } from 'react';
import { Button } from '../components/ui/Button';
import { Card } from '../components/ui/Card';
import { Badge } from '../components/ui/Badge';
import { AcousticChart } from '../components/charts/AcousticChart';
import { SpectralQualityBar } from '../components/charts/SpectralQualityBar';
import { DistortionView } from '../components/DistortionView';
import { FilteredIrView } from '../components/FilteredIrView';
import { TargetCurveSelector } from '../components/TargetCurveSelector';
import { VerifyArea } from '../features/verify/VerifyArea';
import { MmmPanel } from '../features/tools/MmmPanel';
import { EngineReviewPanel } from '../features/tools/EngineReviewPanel';
import { ListeningPanel } from '../features/tools/ListeningPanel';
import type { SessionTargetCurve } from '../measurement/targetCurves';
import { buildAnalysisChartSpec } from '../charts/analysisSpec';
import type { ChartView, IrSubView } from '../charts/analysisSpec';
import { distortionUnavailableReason } from '../charts/distortionSpec';
import type { DistortionDto, DistortionUnits } from '../charts/distortionSpec';
import {
  buildFilteredIrRequest,
  FILTERED_IR_CENTER_RANGE,
  FILTERED_IR_WIDTHS
} from '../charts/filteredIrSpec';
import type { FilteredIrDto } from '../charts/filteredIrSpec';
import type { MeasurementRecord } from '../measurement/types';
import type { CurvePoint } from '../charts/transforms';
import type { AudioSelection, SweepSettings } from '../measurement/sweepSettings';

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

/**
 * Every view of the area: the four curve families of Req. 6 and the two views the same area carries for Req. 8.3 and
 * 8.5 — the harmonic distortion and the filtered IR. They are views, not separate screens, because they read the same
 * capture the analysis views read.
 */
type AnalyzeView = ChartView | 'spl-phase' | 'distortion' | 'filtered' | 'verify' | 'mmm' | 'engine-review' | 'listening';

const VIEWS: Array<{ id: AnalyzeView; label: string }> = [
  { id: 'spl-phase', label: 'SPL + Fase' },
  { id: 'spl', label: 'SPL + coerência' },
  { id: 'phase', label: 'Fase' },
  { id: 'gd', label: 'Group delay' },
  { id: 'ir', label: 'Impulso' },
  { id: 'distortion', label: 'Distorção' },
  { id: 'filtered', label: 'IR filtrada' },
  { id: 'verify', label: 'Verificação' },
  { id: 'mmm', label: 'Medidor MMM' },
  { id: 'engine-review', label: 'Conferir motor' },
  { id: 'listening', label: 'Audição às cegas' }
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
  targetCurve,
  onTargetCurveChange,
  showTargetCurve = true,
  onToggleTargetCurve,
  apiBase,
  onChartViewChange,
  onIrSubViewChange,
  onToggleWrapPhase,
  onToggleMinPhase,
  onToggleExcessPhase,
  onToggleCoherence,
  onSmoothingChange,
  audio,
  settings,
}: {
  history: MeasurementRecord[];
  chartView: ChartView;
  irSubView: IrSubView;
  wrapPhase: boolean;
  showMinPhase: boolean;
  showExcessPhase: boolean;
  showCoherence: boolean;
  smoothingCode: number;
  targetCurve?: SessionTargetCurve;
  onTargetCurveChange?: (next: SessionTargetCurve) => void;
  showTargetCurve?: boolean;
  onToggleTargetCurve?: (show: boolean) => void;
  /** Base URL of the API; the area fetches its own distortion and filtered IR. */
  apiBase: string;
  onChartViewChange: (view: ChartView) => void;
  onIrSubViewChange: (view: IrSubView) => void;
  onToggleWrapPhase: (enabled: boolean) => void;
  onToggleMinPhase: (enabled: boolean) => void;
  onToggleExcessPhase: (enabled: boolean) => void;
  onToggleCoherence: (enabled: boolean) => void;
  onSmoothingChange: (code: number) => void;
  /** The audio selection the verification sums are captured with (Req. 23.1). */
  audio?: AudioSelection;
  /** The sweep settings the verification sums are captured with. */
  settings?: SweepSettings;
}) {
  // The new views are local state: they belong to this area's reading, not to the session the whole app shares.
  const [analyzeView, setAnalyzeView] = useState<AnalyzeView>(chartView);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [selectedTraceNumId, setSelectedTraceNumId] = useState<number | null>(null);
  const [distortion, setDistortion] = useState<DistortionDto | null>(null);
  const [distortionProblem, setDistortionProblem] = useState<{ code?: string } | null>(null);
  const [distortionUnits, setDistortionUnits] = useState<DistortionUnits>('spl');
  const [distortionLoading, setDistortionLoading] = useState(false);
  const [filtered, setFiltered] = useState<FilteredIrDto | null>(null);
  const [filteredProblem, setFilteredProblem] = useState<string | null>(null);
  const [filteredLoading, setFilteredLoading] = useState(false);
  const [centerHz, setCenterHz] = useState<number>(1_000);
  const [widthOctaves, setWidthOctaves] = useState<number>(FILTERED_IR_WIDTHS[2].value);

  // The captures that carry an id the backend knows: only those can be asked for a distortion or a filtered IR.
  const captured = useMemo(
    () =>
      history
        .map((trace) => ({ trace, measurementId: trace.measurementId }))
        .filter((entry): entry is { trace: MeasurementRecord; measurementId: string } =>
          typeof entry.measurementId === 'string' && entry.measurementId.length > 0
        ),
    [history]
  );

  const selectedTrace = useMemo(() => {
    if (selectedTraceNumId !== null) {
      const found = history.find((h) => h.id === selectedTraceNumId);
      if (found) return found;
    }
    if (selectedId !== null) {
      const byMeas = history.find((h) => h.measurementId === selectedId);
      if (byMeas) return byMeas;
    }
    // Prefer a Subwoofer or Midbass first (where demo distortion lives), else first trace in history.
    return (
      history.find((h) => h.measurementId && (h.suggestedRole === 'Subwoofer' || h.suggestedRole === 'Midbass')) ??
      history[0] ??
      null
    );
  }, [history, selectedTraceNumId, selectedId]);

  const activeId =
    selectedTrace?.measurementId ??
    (captured.some((entry) => entry.measurementId === selectedId) ? selectedId : (captured[0]?.measurementId ?? null));

  // A smoothing or view change that keeps the old curves on screen while the new ones arrive.
  const hasTraces = history.some((h) => h.visible);

  const spec = useMemo(
    () =>
      buildAnalysisChartSpec({
        history,
        chartView,
        irSubView,
        simulations: {},
        wrapPhase,
        showMinPhase,
        showExcessPhase,
        showCoherence,
        targetCurve,
        showTargetCurve
      }),
    [history, chartView, irSubView, wrapPhase, showMinPhase, showExcessPhase, showCoherence, targetCurve, showTargetCurve]
  );

  // The distortion is stored with the capture, so opening the view is one GET; a REW capture answers with a refusal,
  // which is exactly the message the view shows (Req. 8.4).
  useEffect(() => {
    if (analyzeView !== 'distortion') {
      return;
    }
    if (activeId === null) {
      setDistortion(null);
      setDistortionProblem(null);
      setDistortionLoading(false);
      return;
    }

    const controller = new AbortController();
    setDistortionLoading(true);
    setDistortionProblem(null);

    fetch(`${apiBase}/api/analysis/distortion/${encodeURIComponent(activeId)}`, { signal: controller.signal })
      .then(async (response) => {
        if (!response.ok) {
          let code: string | undefined;
          try {
            const body = (await response.json()) as { codigo?: string };
            code = body.codigo;
          } catch {
            code = undefined;
          }

          throw { code };
        }

        return (await response.json()) as DistortionDto;
      })
      .then((payload) => {
        setDistortion(normalizeDistortion(payload));
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) {
          return;
        }

        setDistortion(null);
        setDistortionProblem(typeof error === 'object' && error !== null ? (error as { code?: string }) : {});
      })
      .finally(() => {
        if (!controller.signal.aborted) {
          setDistortionLoading(false);
        }
      });

    return () => controller.abort();
  }, [analyzeView, activeId, apiBase]);

  // The filtered IR is computed per request, so every frequency or width change aborts the previous one.
  useEffect(() => {
    if (analyzeView !== 'filtered') {
      return;
    }
    if (activeId === null) {
      setFiltered(null);
      setFilteredProblem(null);
      setFilteredLoading(false);
      return;
    }

    const controller = new AbortController();
    setFilteredLoading(true);
    setFilteredProblem(null);

    fetch(`${apiBase}/api/analysis/filtered-ir`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(buildFilteredIrRequest(activeId, centerHz, widthOctaves)),
      signal: controller.signal
    })
      .then(async (response) => {
        if (!response.ok) {
          let message = `HTTP ${response.status}`;
          try {
            const body = (await response.json()) as { mensagem?: string };
            message = body.mensagem ?? message;
          } catch {
            // Keep the status code when the body is not the problem contract.
          }

          throw new Error(message);
        }

        return (await response.json()) as FilteredIrDto;
      })
      .then((payload) => setFiltered(normalizeFilteredIr(payload)))
      .catch((error: unknown) => {
        if (controller.signal.aborted) {
          return;
        }

        setFiltered(null);
        setFilteredProblem(error instanceof Error ? error.message : 'Falha ao filtrar a IR.');
      })
      .finally(() => {
        if (!controller.signal.aborted) {
          setFilteredLoading(false);
        }
      });

    return () => controller.abort();
  }, [analyzeView, activeId, apiBase, centerHz, widthOctaves]);

  const changeView = (view: AnalyzeView) => {
    setAnalyzeView(view);
    if (view === 'spl' || view === 'phase' || view === 'gd' || view === 'ir') {
      onChartViewChange(view);
    }
  };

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
              variant={analyzeView === view.id ? 'primary' : 'ghost'}
              onClick={() => changeView(view.id)}
            >
              {view.label}
            </Button>
          ))}
        </div>

        {analyzeView === 'ir' && (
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

        {analyzeView === 'distortion' && history.length > 0 && (
          <label className="field-inline" title="Escolha qual alto-falante avaliar na distorção.">
            <span>Alto-falante</span>
            <select
              className="dark-select"
              value={selectedTrace?.id ?? ''}
              onChange={(e) => {
                const nextNum = Number(e.target.value);
                setSelectedTraceNumId(nextNum);
                const match = history.find((h) => h.id === nextNum);
                setSelectedId(match?.measurementId ?? null);
              }}
            >
              {history.map((trace) => (
                <option key={trace.id} value={trace.id}>
                  {trace.name}
                </option>
              ))}
            </select>
          </label>
        )}

        {analyzeView === 'filtered' && captured.length > 0 && (
          <label className="field-inline" title="Captura que a vista lê.">
            <span>Captura</span>
            <select
              className="dark-select"
              value={activeId ?? ''}
              onChange={(e) => setSelectedId(e.target.value)}
            >
              {captured.map(({ trace, measurementId }) => (
                <option key={measurementId} value={measurementId}>
                  {trace.name}
                </option>
              ))}
            </select>
          </label>
        )}

        <div className="segmented">
          {(analyzeView === 'spl' || analyzeView === 'spl-phase') && (
            <>
              <label className="inline-toggle">
                <input
                  type="checkbox"
                  checked={showCoherence}
                  onChange={(e) => onToggleCoherence(e.target.checked)}
                />
                Coerência γ²
              </label>
              {targetCurve && onTargetCurveChange && (
                <TargetCurveSelector
                  value={targetCurve}
                  onChange={onTargetCurveChange}
                  showCurve={showTargetCurve}
                  onToggleShowCurve={onToggleTargetCurve}
                />
              )}
            </>
          )}
          {(analyzeView === 'phase' || analyzeView === 'spl-phase') && (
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
          {analyzeView === 'gd' && (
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
          {analyzeView === 'distortion' && (
            <Badge tone="neutral" title="Escala ativa no gráfico de distorção.">
              {distortionUnits === 'spl' ? 'SPL (dB · REW)' : distortionUnits === 'percent' ? 'Percentual (%)' : 'dBr'}
            </Badge>
          )}
        </div>
      </div>

      {analyzeView === 'verify' ? (
        <VerifyArea audio={audio} settings={settings} />
      ) : analyzeView === 'mmm' ? (
        <MmmPanel />
      ) : analyzeView === 'engine-review' ? (
        <EngineReviewPanel />
      ) : analyzeView === 'listening' ? (
        <ListeningPanel />
      ) : analyzeView === 'distortion' ? (
        <DistortionView
          distortion={distortion}
          units={distortionUnits}
          unavailableReason={distortionProblem === null ? null : distortionUnavailableReason(distortionProblem)}
          isLoading={distortionLoading}
          onUnitsChange={setDistortionUnits}
          speakerName={selectedTrace?.name}
          fallbackMagnitude={selectedTrace?.magnitude}
        />
      ) : analyzeView === 'filtered' ? (
        <FilteredIrView
          filtered={filtered}
          centerHz={Math.min(Math.max(centerHz, FILTERED_IR_CENTER_RANGE[0]), FILTERED_IR_CENTER_RANGE[1])}
          widthOctaves={widthOctaves}
          isLoading={filteredLoading}
          errorMessage={filteredProblem}
          onCenterChange={setCenterHz}
          onWidthChange={setWidthOctaves}
        />
      ) : analyzeView === 'spl-phase' ? (
        hasTraces ? (
          <div className="analyze-stacked">
            <div className="analyze-stacked-pane">
              <AcousticChart
                spec={buildAnalysisChartSpec({
                  history,
                  chartView: 'spl',
                  irSubView,
                  simulations: {},
                  wrapPhase,
                  showMinPhase,
                  showExcessPhase,
                  showCoherence,
                  targetCurve,
                  showTargetCurve
                })}
              />
            </div>
            <SpectralQualityBar
              points={
                history.find((h) => h.visible && (h.coherence?.length ?? 0) > 0)?.coherence ??
                history.find((h) => h.visible)?.magnitude
              }
            />
            <div className="analyze-stacked-pane">
              <AcousticChart
                spec={buildAnalysisChartSpec({
                  history,
                  chartView: 'phase',
                  irSubView,
                  simulations: {},
                  wrapPhase,
                  showMinPhase,
                  showExcessPhase,
                  showCoherence,
                  targetCurve,
                  showTargetCurve
                })}
              />
            </div>
          </div>
        ) : (
          <div className="area-chart">
            <div className="chart-empty">
              <span className="chart-empty-icon">🚗 ∿</span>
              <strong>Nada medido ainda</strong>
              <span>
                Meça as vias na área <strong>Medir</strong> para ver as curvas aqui.
              </span>
            </div>
          </div>
        )
      ) : (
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
      )}

      <Card title="Opções de exibição" collapsible defaultCollapsed>
        <p className="field-hint">
          Aviso de legenda: a lista de séries da legenda do gráfico liga e desliga cada curva. O zoom fica na barra de
          ferramentas do próprio gráfico, com o botão de restaurar ao lado.
        </p>
        <p className="field-hint">
          Na vista de distorção, os trechos de cada harmônica abaixo do piso de ruído são desenhados esmaecidos: ali a
          leitura é do ambiente, não do alto-falante.
        </p>
      </Card>
    </div>
  );
}

/**
 * The payload as the view holds it: every point keeps its null, so a band the analysis could not read stays a gap and
 * never becomes a zero.
 */
function normalizeDistortion(payload: DistortionDto): DistortionDto {
  const asCurve = (points: CurvePoint[] | undefined): CurvePoint[] =>
    Array.isArray(points) ? points.map(([x, y]) => [x, y ?? null] as CurvePoint) : [];

  const harmonics: Record<string, { percent: CurvePoint[]; db: CurvePoint[] }> = {};
  for (const [order, curve] of Object.entries(payload.harmonics ?? {})) {
    harmonics[order] = { percent: asCurve(curve.percent), db: asCurve(curve.db) };
  }

  return {
    measurementId: payload.measurementId,
    frequenciesHz: payload.frequenciesHz ?? [],
    fundamentalDb: asCurve(payload.fundamentalDb),
    harmonics,
    thd: { percent: asCurve(payload.thd?.percent), db: asCurve(payload.thd?.db) },
    noiseFloor: { percent: asCurve(payload.noiseFloor?.percent), db: asCurve(payload.noiseFloor?.db) },
    unreliableOrders: payload.unreliableOrders ?? [],
    warnings: payload.warnings ?? []
  };
}

/** The filtered IR as the view holds it: the same pair shape, with a null where the filter had no value. */
function normalizeFilteredIr(payload: FilteredIrDto): FilteredIrDto {
  const impulse: CurvePoint[] = Array.isArray(payload.impulse)
    ? payload.impulse.map(([x, y]) => [x, y ?? null] as CurvePoint)
    : [];

  return {
    measurementId: payload.measurementId,
    centerHz: payload.centerHz,
    widthOctaves: payload.widthOctaves,
    sampleRate: payload.sampleRate,
    peakMs: payload.peakMs,
    impulse
  };
}
