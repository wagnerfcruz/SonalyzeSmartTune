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
  clampTicks, delayMarks, formatDelayMs, maxDelayTicks, parseDelayInput
} from './deviceGridInput';
import type { DelayGrid, DelayMark } from './deviceGridInput';
import {
  additionalCeilingTicks, additionalTicksFromTotal, baseChannel, hasBaseChannels, variantChannels
} from './variant';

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
  /**
   * The channels the base version dials, exactly as the project stores them. The variant starts from these and changes
   * only the controls the tool edits, so the crossover, the PEQ bank and the declared filters survive a polarity flip
   * (Req. 22.7).
   */
  baseChannels?: ChannelConfig[] | null;
  /**
   * The candidate the tool opens on, when the caller has one. Everything it leaves out is read from the base version's
   * own channels, so the controls start where the configuration under test actually is instead of at a hardcoded zero.
   */
  initial?: {
    frontShiftTicks?: number;
    subInvert?: boolean;
    subLevelDb?: number;
    rotationDegrees?: number | null;
  };
  /** The engine's candidates for the delay control's marks (Req. 22.2); empty when there are none. */
  candidateMarks?: { ticks: number; label: string }[];
  /**
   * The microphone point the sheet was read at, when the tool was opened from it. Without it the API reads the first
   * point the sub and the midbass share, which is not necessarily the one the sheet's numbers came from.
   */
  pointId?: string | null;
  /** The candidate the sheet was applied from, so the evaluation reports the configuration it actually scored. */
  candidateId?: string | null;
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
  baseChannels = null,
  initial,
  candidateMarks = [],
  pointId = null,
  candidateId = null,
  onVariantSaved
}: JunctionFineTuneProps) {
  // The base channel of a role: what the version under test already dials. The tool edits only what the user touches, so
  // everything else — the crossover, the PEQ bank, the polarity and the gain of each side — is read from here.
  const baseSub = channelIds ? baseChannel(baseChannels, channelIds.sub) : null;
  const baseReady = hasBaseChannels(baseChannels, channelIds);
  // The additional shift's own ceiling: the device's ceiling less the delay the front block already dials.
  const ceiling = useMemo(
    () => additionalCeilingTicks(baseChannels, channelIds, grid),
    [baseChannels, channelIds, grid]
  );
  // The delay the side being aligned already dials, and the delay the SUBWOOFER already dials: the correlation reads the
  // block's total relative to the sub, so both are taken out — once, for the side the alignment was run on.
  const alignedSide = channelIds?.left ?? null;
  const alignedBaseMs = alignedSide ? baseChannel(baseChannels, alignedSide)?.delayMs ?? 0 : 0;
  const subBaseMs = baseSub?.delayMs ?? 0;

  // `frontShiftTicks` is the ADDITIONAL shift on top of the base version: zero keeps the delays the version dials, and a
  // position is the base's own delay plus this shift. Reading it as the whole delay made the initial position of a
  // version with 2,00 ms on the left and 3,00 ms on the right evaluate at 0,00/0,00.
  const [frontShiftTicks, setFrontShiftTicks] = useState(() => clampTicks(initial?.frontShiftTicks ?? 0, grid));
  const [subInvert, setSubInvert] = useState(initial?.subInvert ?? baseSub?.invert ?? false);
  const [subLevelDb, setSubLevelDb] = useState(initial?.subLevelDb ?? baseSub?.gainDb ?? 0);
  // The rotation starts where the base version's subwoofer actually is: a version that dials 90° must not open the tool at
  // "no rotation", because saving a variant after a polarity flip would then record 0° over the angle the car has.
  const [rotationDegrees, setRotationDegrees] = useState<number | null>(
    initial?.rotationDegrees ?? baseSub?.rotationDegrees ?? null);
  // The gains are the base's until the user moves the level control: the tool's level is the subwoofer's RELATIVE level,
  // and applying it to both sides would overwrite the individual gain each channel dials. An initial level from the
  // caller is a starting position, not an edit — only a change of the control rewrites a gain.
  const [levelEdited, setLevelEdited] = useState(false);
  const [delayText, setDelayText] = useState(() => formatDelayMs(clampTicks(initial?.frontShiftTicks ?? 0, grid), grid));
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
            cursorHz: configuration.cursorHz,
            pointId,
            candidateId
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
  }, [roundId, configuration, pointId, candidateId]);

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

  /** The refusal of a position that would take a side past the device's ceiling, or null when it fits. */
  function ceilingRefusal(ticks: number): string | null {
    if (ticks <= ceiling) {
      return null;
    }
    // The base already dials most of the device's delay: only the difference is left for the additional shift, and a
    // position above it would take a side past the ceiling the engine refuses.
    return `O deslocamento passa do que resta do teto do aparelho: ${formatDelayMs(ceiling, grid)} ms ` +
      `de ${formatDelayMs(maxDelayTicks(grid), grid)} ms, porque a base já diala o resto.`;
  }

  function commitDelay(text: string) {
    setDelayText(text);
    const parsed = parseDelayInput(text, grid);
    if ('reason' in parsed) {
      setDelayError(parsed.reason);
      return;
    }
    const refusal = ceilingRefusal(parsed.ticks);
    if (refusal !== null) {
      setDelayError(refusal);
      return;
    }
    setDelayError(null);
    setFrontShiftTicks(parsed.ticks);
  }

  function stepDelay(ticks: number) {
    const requested = Math.round(ticks);
    const refusal = ceilingRefusal(requested);
    if (refusal !== null) {
      // The control does not move and the reason is shown: the position is not one the device can take.
      setDelayError(refusal);
      return;
    }
    const clamped = clampTicks(requested, grid);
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
      .alignAtCursor({ roundId, cursorHz, midbassChannelId: alignedSide, pointId }, controller.signal)
      .then((result) => {
        if (controller.signal.aborted) return;
        setAlignment(result);
        if (!result.isUsable) {
          return;
        }

        // The correlation reads the block's WHOLE delay RELATIVE TO THE SUBWOOFER, and the control holds the additional
        // shift on top of the base. Both the side's own delay and the subwoofer's are taken out, in ONE conversion: a
        // reading of 2,00 ms for a side that dials 3,00 ms against a sub at 1,00 ms is zero additional ticks. Applying
        // the conversion twice would halve the delay the user asked for.
        const additional = additionalTicksFromTotal(result.ticks, alignedBaseMs - subBaseMs, grid);

        // The reading is validated BEFORE it moves the control. Clamping it to the device's raw ceiling let a position
        // past what the base leaves be dialled and then saved, taking a side above the ceiling the engine refuses; and a
        // negative reading (the front would have to be advanced) is not a position this control can hold at all.
        if (additional < 0) {
          setDelayError(
            `O alinhamento no cursor pede ${formatDelayMs(additional, grid)} ms: o bloco frontal teria de ser ` +
            'adiantado, e este controle só acrescenta delay. Ajuste a base ou o cursor.');
          return;
        }

        const refusal = ceilingRefusal(additional);
        if (refusal !== null) {
          setDelayError(refusal);
          return;
        }

        setFrontShiftTicks(additional);
        setDelayText(formatDelayMs(additional, grid));
        setDelayError(null);
      })
      .catch((cause: unknown) => {
        if (controller.signal.aborted) return;
        setError(cause instanceof Error ? cause.message : 'O alinhamento no cursor falhou.');
      });
  }

  function saveVariant() {
    if (baseConfigVersionId === null || channelIds === null) return;

    // The variant is the base version's chain with ONLY the tool's own controls changed — never a chain rebuilt from
    // nothing. Rebuilding it dropped the subwoofer's low-pass, the declared PEQ bank and the filters' declaration, so a
    // variant saved after a polarity flip described a car with no crossover at all (Req. 22.7).
    const channels = variantChannels({
      base: baseChannels,
      channelIds,
      grid,
      additionalTicks: frontShiftTicks,
      subInvert,
      rotationDegrees,
      subGainDb: evaluation?.subGainDb ?? null,
      frontGainDb: evaluation?.frontGainDb ?? null,
      levelEdited
    });

    // A base the project did not hand over is a refusal, not an empty configuration: saving one would record a car with
    // no crossover, no PEQ and 0 ms on both sides.
    if (channels === null) {
      setError('Os canais da versão base não estão disponíveis; atualize o projeto antes de salvar a variante.');
      return;
    }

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
                id="finetune-delay-range"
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
              onChange={(event) => {
                setLevelEdited(true);
                setSubLevelDb(Number(event.target.value));
              }}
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
              disabled={baseConfigVersionId === null || channelIds === null || !baseReady}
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