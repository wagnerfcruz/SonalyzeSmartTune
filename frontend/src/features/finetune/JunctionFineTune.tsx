import { useEffect, useMemo, useRef, useState } from 'react';
import './finetune.css';
import { wizardApi } from '../../api/client';
import type { AlignAtCursorDto, ChannelConfig, JunctionEvaluationDto, VariantDto } from '../../api/types';
import { buildFilteredIrChartSpec } from '../../charts/filteredIrSpec';
import type { AcousticChartSpec } from '../../charts/option';
import type { CurvePoint } from '../../charts/transforms';
import { AcousticChart } from '../../components/charts/AcousticChart';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import {
  clampTicks, delayMarks, delayMsOf, formatDelayMs, maxDelayTicks, parseDelayInput
} from './deviceGridInput';
import type { DelayGrid, DelayMark } from './deviceGridInput';

/** The live-sum debounce: the sum is recomputed 80 ms after the last change, not on every drag step (Req. 22.4). */
export const LIVE_SUM_DEBOUNCE_MS = 80;

/** The gains the profile offers, as steps of its own gain grid, from the highest to the lowest. */
function gainSteps(grid: { gainMinDb: number; gainMaxDb: number; gainStepDb: number }): number[] {
  const steps: number[] = [];
  const first = Math.floor(grid.gainMaxDb / grid.gainStepDb + 1e-9);
  const last = Math.ceil(grid.gainMinDb / grid.gainStepDb - 1e-9);
  for (let index = first; index >= last; index -= 1) {
    const value = Number((index * grid.gainStepDb).toFixed(6));
    steps.push(value === 0 ? 0 : value);
  }
  return steps;
}

export interface JunctionFineTuneProps {
  /** The device's own grid, from `Setup.profile.grid` and the profile's gain facts. */
  grid: DelayGrid & { gainMinDb: number; gainMaxDb: number; gainStepDb: number };
  /** The round the junction is read from; null when the project has none. */
  roundId: string | null;
  /** The version the tool's "Salvar variante" derives from (Req. 22.7). */
  baseConfigVersionId: string | null;
  /** The channel ids the variant is recorded with; the subwoofer and the two midbasses. */
  channelIds: { sub: string; left: string; right: string } | null;
  /** The candidate the tool opened on: the front's shift and the subwoofer's polarity, level and rotation. */
  initial: { frontShiftTicks: number; subInvert: boolean; subLevelDb: number; rotationDegrees: number | null };
  /** The engine's candidates for the delay control's marks (Req. 22.2); empty when there are none. */
  candidateMarks?: { ticks: number; label: string }[];
  /** Called with the saved variant, so the owner can show it or hand it to the A/B. */
  onVariantSaved?: (variant: VariantDto) => void;
}

/**
 * The fine-tune tool (Req. 22.1–22.7): the delay in the device's own 0,01 ms steps with the engine's candidates and the
 * cycle-skip positions marked, the gain on the profile's step, the polarity, the rotation only when the profile's law is
 * verified, the live sum with an 80 ms debounce and the previous request cancelled, the filtered IR of both ways at the
 * cursor, and "Salvar variante" preserving the base configuration version.
 *
 * The screen is a function of the configuration it holds: every change schedules one evaluation, and an older response
 * that arrives after a newer request is discarded, so the numbers always belong to the controls on screen.
 */
export function JunctionFineTune({
  grid,
  roundId,
  baseConfigVersionId,
  channelIds,
  initial,
  candidateMarks = [],
  onVariantSaved
}: JunctionFineTuneProps) {
  const [frontShiftTicks, setFrontShiftTicks] = useState(() => clampTicks(initial.frontShiftTicks, grid));
  const [subInvert, setSubInvert] = useState(initial.subInvert);
  const [subLevelDb, setSubLevelDb] = useState(initial.subLevelDb);
  const [rotationDegrees, setRotationDegrees] = useState<number | null>(initial.rotationDegrees);
  const [delayText, setDelayText] = useState(() => formatDelayMs(clampTicks(initial.frontShiftTicks, grid), grid));
  const [delayError, setDelayError] = useState<string | null>(null);
  const [cursorHz, setCursorHz] = useState(70);
  const [evaluation, setEvaluation] = useState<JunctionEvaluationDto | null>(null);
  const [alignment, setAlignment] = useState<AlignAtCursorDto | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [variantName, setVariantName] = useState('Variante do ajuste fino');
  const [savedVariant, setSavedVariant] = useState<VariantDto | null>(null);

  const active = useRef<AbortController | null>(null);
  const gains = useMemo(() => gainSteps(grid), [grid]);
  const ceiling = maxDelayTicks(grid);

  // The configuration the evaluation is asked with. Every control the user moves changes it, so the effect below is the
  // one place a request is made.
  const configuration = useMemo(
    () => ({ frontShiftTicks, subInvert, subLevelDb, rotationDegrees, cursorHz }),
    [frontShiftTicks, subInvert, subLevelDb, rotationDegrees, cursorHz]
  );

  useEffect(() => {
    if (roundId === null) {
      return;
    }

    // The debounce: 80 ms after the last change, the sum is recomputed once. Each change cancels the request it replaced,
    // so a slow answer never overwrites the one the controls now describe (Req. 22.4).
    const timer = setTimeout(() => {
      active.current?.abort();
      const controller = new AbortController();
      active.current = controller;
      setBusy(true);
      setError(null);
      void wizardApi
        .evaluateJunction(
          {
            roundId,
            junctionClass: 'Bass',
            frontShiftTicks: configuration.frontShiftTicks,
            subInvert: configuration.subInvert,
            subLevelDb: configuration.subLevelDb,
            rotationDegrees: configuration.rotationDegrees,
            cursorHz: configuration.cursorHz
          },
          controller.signal
        )
        .then((result) => {
          if (controller.signal.aborted) return;
          setEvaluation(result);
        })
        .catch((cause: unknown) => {
          if (controller.signal.aborted) return;
          setError(cause instanceof Error ? cause.message : 'A avaliação da junção falhou.');
        })
        .finally(() => {
          if (!controller.signal.aborted) setBusy(false);
        });
    }, LIVE_SUM_DEBOUNCE_MS);

    return () => clearTimeout(timer);
  }, [roundId, configuration]);

  // Leaving the screen cancels whatever is still in flight, so no response lands on an unmounted view.
  useEffect(() => () => active.current?.abort(), []);

  const marks: DelayMark[] = useMemo(
    () => delayMarks(candidateMarks, evaluation?.cycleSkipMarks ?? []),
    [candidateMarks, evaluation]
  );

  const chart: AcousticChartSpec | null = useMemo(() => {
    if (evaluation === null || evaluation.lowerFilteredIr.length === 0) return null;
    return buildFilteredIrChartSpec({
      filtered: {
        measurementId: evaluation.context.pointId,
        centerHz: evaluation.cursorHz,
        widthOctaves: 1,
        sampleRate: 0,
        // The reference of the impulse view is the lower way's own peak: the chart marks "Ref" where the sub arrives.
        peakMs: peakMsOf(evaluation.lowerFilteredIr),
        impulse: evaluation.lowerFilteredIr as CurvePoint[]
      },
      comparison: { name: 'Midbass', curve: evaluation.upperFilteredIr as CurvePoint[] }
    });
  }, [evaluation]);

  function commitDelay(text: string) {
    setDelayText(text);
    const parsed = parseDelayInput(text, grid);
    if ('reason' in parsed) {
      setDelayError(parsed.reason);
      return;
    }
    setDelayError(null);
    setFrontShiftTicks(parsed.ticks);
  }

  function stepDelay(ticks: number) {
    const clamped = clampTicks(ticks, grid);
    setFrontShiftTicks(clamped);
    setDelayText(formatDelayMs(clamped, grid));
    setDelayError(null);
  }

  function alignAtCursor() {
    if (roundId === null) return;
    active.current?.abort();
    const controller = new AbortController();
    active.current = controller;
    setError(null);
    void wizardApi
      .alignAtCursor({ roundId, cursorHz }, controller.signal)
      .then((result) => {
        if (controller.signal.aborted) return;
        setAlignment(result);
        if (result.isUsable) {
          setFrontShiftTicks(clampTicks(result.ticks, grid));
          setDelayText(formatDelayMs(clampTicks(result.ticks, grid), grid));
          setDelayError(null);
        }
      })
      .catch((cause: unknown) => {
        if (controller.signal.aborted) return;
        setError(cause instanceof Error ? cause.message : 'O alinhamento no cursor falhou.');
      });
  }

  function saveVariant() {
    if (baseConfigVersionId === null || channelIds === null) return;
    const channels: ChannelConfig[] = [
      {
        channelId: channelIds.sub,
        delayMs: 0,
        gainDb: evaluation?.subGainDb ?? 0,
        invert: subInvert,
        highPass: null,
        lowPass: null,
        rotationDegrees,
        allPass: null,
        filtersDeclared: false
      },
      ...[channelIds.left, channelIds.right].map((channelId) => ({
        channelId,
        delayMs: delayMsOf(frontShiftTicks, grid),
        gainDb: evaluation?.frontGainDb ?? 0,
        invert: false,
        highPass: null,
        lowPass: null,
        rotationDegrees: null,
        allPass: null,
        filtersDeclared: false
      }))
    ];

    const controller = new AbortController();
    setError(null);
    void wizardApi
      .saveVariant({ name: variantName, baseConfigVersionId, channels, origin: 'ajuste fino' }, controller.signal)
      .then((variant) => {
        setSavedVariant(variant);
        onVariantSaved?.(variant);
      })
      .catch((cause: unknown) => {
        setError(cause instanceof Error ? cause.message : 'A variante não pôde ser salva.');
      });
  }

  const rotationOffered = evaluation?.rotationOffered ?? false;
  const rotationChoices = useMemo(() => [0, 90, 180, 270], []);

  return (
    <div className="finetune">
      <div className="area-toolbar">
        <span className="finetune-context">
          Rodada {roundId ?? '—'} · junção do grave · {formatDelayMs(ceiling, grid)} ms de teto
        </span>
        {evaluation !== null && (
          <Badge tone={evaluation.meetsDipLimit ? 'ok' : 'warn'}
            title="O Vale mediano precisa ficar em −3,5 dB ou acima.">
            {evaluation.meetsDipLimit ? 'Vale dentro do limite' : 'Vale abaixo do limite'}
          </Badge>
        )}
        {busy && <span className="finetune-busy">Recalculando a soma…</span>}
      </div>

      <Card title="Controles da junção">
        <div className="finetune-controls">
          <div className="finetune-field">
            <label htmlFor="finetune-delay">Delay do bloco frontal</label>
            <div className="finetune-delay">
              <input
                type="range"
                min={0}
                max={ceiling}
                step={1}
                value={frontShiftTicks}
                onChange={(event) => stepDelay(Number(event.target.value))}
                aria-label="Delay do bloco frontal em passos de 0,01 ms"
              />
              <div className="finetune-marks" aria-hidden={marks.length === 0}>
                {marks.map((mark) => (
                  <span
                    key={`${mark.kind}-${mark.ticks}`}
                    className={`finetune-mark finetune-mark-${mark.kind}`}
                    style={{ left: `${(mark.ticks / ceiling) * 100}%` }}
                    title={`${mark.label} · ${formatDelayMs(mark.ticks, grid)} ms`}
                  >
                    {mark.kind === 'cycle' ? 'n·T' : mark.label}
                  </span>
                ))}
              </div>
            </div>
            <input
              type="text"
              inputMode="decimal"
              value={delayText}
              onChange={(event) => commitDelay(event.target.value)}
              aria-invalid={delayError !== null}
              aria-describedby={delayError === null ? undefined : 'finetune-delay-error'}
            />
            {delayError !== null && (
              <p id="finetune-delay-error" className="finetune-error" role="alert">{delayError}</p>
            )}
          </div>

          <div className="finetune-field">
            <label htmlFor="finetune-gain">Ganho do sub</label>
            <select
              id="finetune-gain"
              value={subLevelDb}
              onChange={(event) => setSubLevelDb(Number(event.target.value))}
            >
              {gains.map((gain) => (
                <option key={gain} value={gain}>{gain.toFixed(1).replace('.', ',')} dB</option>
              ))}
            </select>
          </div>

          <div className="finetune-field">
            <label htmlFor="finetune-polarity">Polaridade do sub</label>
            <select
              id="finetune-polarity"
              value={subInvert ? '180' : '0'}
              onChange={(event) => setSubInvert(event.target.value === '180')}
            >
              <option value="0">0°</option>
              <option value="180">180°</option>
            </select>
          </div>

          {rotationOffered && (
            <div className="finetune-field">
              <label htmlFor="finetune-rotation">Rotação de fase do sub</label>
              <select
                id="finetune-rotation"
                value={rotationDegrees ?? 0}
                onChange={(event) => {
                  const value = Number(event.target.value);
                  setRotationDegrees(value === 0 ? null : value);
                }}
              >
                {rotationChoices.map((degrees) => (
                  <option key={degrees} value={degrees}>{degrees}°</option>
                ))}
              </select>
            </div>
          )}

          <div className="finetune-field">
            <label htmlFor="finetune-cursor">Cursor</label>
            <input
              id="finetune-cursor"
              type="number"
              min={20}
              max={200}
              step={1}
              value={cursorHz}
              onChange={(event) => setCursorHz(Math.max(20, Number(event.target.value) || 20))}
            />
            <Button
              onClick={alignAtCursor}
              disabled={roundId === null}
              title="Calcula o delay por correlação limitada a uma oitava ao redor do cursor e encaixa na grade."
            >
              Alinhar no cursor
            </Button>
          </div>
        </div>
        {alignment !== null && (
          <p className="finetune-context" role="status">
            {alignment.isUsable
              ? `Correlação: ${formatDelayMs(alignment.ticks, grid)} ms (coeficiente ${alignment.coefficient.toFixed(3).replace('.', ',')}).`
              : alignment.reason ?? 'O alinhamento não pôde ser dialado.'}
          </p>
        )}
        {error !== null && <p className="finetune-error" role="alert">{error}</p>}
      </Card>

      <Card title="Soma prevista e métricas">
        <div className="finetune-metrics">
          <Metric label="Margem" value={evaluation?.marginOct} unit="oct" />
          <Metric label="Largura_30" value={evaluation?.width30Oct} unit="oct" />
          <Metric label="Perda" value={evaluation?.lossDb} unit="dB" />
          <Metric label="Vale" value={evaluation?.dipDb} unit="dB" />
          <Metric label="Nulo robusto" value={evaluation?.robustNullDb} unit="dB" />
          <Metric label="Cruzamento" value={evaluation?.crossingHz} unit="Hz" />
        </div>
        {evaluation !== null && evaluation.predictedSum.length > 0 && (
          <div className="finetune-chart">
            <AcousticChart
              height="240px"
              spec={{
                kind: 'sum',
                series: [{
                  id: 'predicted-sum',
                  name: 'Soma prevista',
                  color: '#00bcd4',
                  data: evaluation.predictedSum as CurvePoint[]
                }],
                yLabel: 'dB',
                xRangeHz: [20, 630]
              }}
            />
          </div>
        )}
      </Card>

      <Card title="IR_Filtrada das duas vias">
        {chart === null
          ? <p role="status">A IR filtrada aparece quando as capturas do ponto estiverem disponíveis.</p>
          : <div className="finetune-chart"><AcousticChart spec={chart} height="240px" /></div>}
      </Card>

      <Card title="Salvar variante">
        <div className="finetune-controls">
          <div className="finetune-field">
            <label htmlFor="finetune-variant-name">Nome da variante</label>
            <input
              id="finetune-variant-name"
              type="text"
              value={variantName}
              onChange={(event) => setVariantName(event.target.value)}
            />
          </div>
          <div className="finetune-field">
            <Button
              variant="primary"
              onClick={saveVariant}
              disabled={baseConfigVersionId === null || channelIds === null}
              title="Grava a configuração atual como variante, preservando a versão de configuração de onde ela parte."
            >
              Salvar variante
            </Button>
            <span className="finetune-context">
              Base: {baseConfigVersionId ?? 'sem versão de configuração'}
            </span>
          </div>
        </div>
        {savedVariant !== null && (
          <p role="status">
            Variante “{savedVariant.name}” salva a partir de {savedVariant.baseConfigVersionId}.
          </p>
        )}
      </Card>
    </div>
  );
}

/** The time of the largest magnitude of a filtered IR, in ms; 0 for an empty curve. */
function peakMsOf(curve: readonly [number, number | null][]): number {
  let peak = 0;
  let largest = -1;
  for (const [x, y] of curve) {
    const magnitude = y === null ? 0 : Math.abs(y);
    if (magnitude > largest) {
      largest = magnitude;
      peak = x;
    }
  }
  return peak;
}

/** One metric of the junction: its value with its unit, or "indisponível" — never a zero for a reading that failed. */
function Metric({ label, value, unit }: { label: string; value: number | null | undefined; unit: string }) {
  const text = value === null || value === undefined || !Number.isFinite(value)
    ? 'indisponível'
    : `${value.toFixed(unit === 'Hz' ? 0 : 2).replace('.', ',')} ${unit}`;
  return (
    <div className="finetune-metric">
      <span className="finetune-metric-label">{label}</span>
      <span className="finetune-metric-value">{text}</span>
    </div>
  );
}