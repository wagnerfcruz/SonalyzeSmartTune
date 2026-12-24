import { useCallback, useEffect, useMemo, useState } from 'react';
import { wizardApi } from '../../api/client';
import { envelopeApi } from '../../api/tools';
import type { Channel, Setup } from '../../api/types';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import type { SessionTargetCurve } from '../../measurement/targetCurves';
import type { MeasurementRecord } from '../../measurement/types';
import { JunctionFineTune } from '../finetune/JunctionFineTune';
import type { DelayGrid } from '../finetune/deviceGridInput';
import { useWizardRequest } from '../wizard/useWizardRequest';
import type { FineTuneContext } from './context';
import { baseChannel } from './variant';

/** The lowest safe high-pass by way ("Midbass:Left"), from the driver data the project declares. */
export type SafeFloors = Record<string, number>;

export function safeFloorsOf(
  setup: Pick<Setup, 'car'>,
  junctions: readonly { minSafeHighPassHzByChannel: Record<string, number> }[]
): SafeFloors {
  const floors: SafeFloors = {};
  for (const channel of setup.car.channels) {
    const values = junctions.map(item => item.minSafeHighPassHzByChannel[channel.channelId]).filter(value => value > 0);
    if (values.length > 0) floors[`${channel.role}:${channel.side}`] = Math.max(...values);
  }
  return floors;
}

/** The gain grid the profile declares, as the fine tune's gain control reads it. */
function gainGrid(setup: Setup): { gainMinDb: number; gainMaxDb: number; gainStepDb: number } {
  const fact = setup.profile.facts.find(entry => entry.key === 'gainRange');
  const value = fact?.value as { minDb?: number; maxDb?: number; stepDb?: number } | undefined;
  return { gainMinDb: value?.minDb ?? -12, gainMaxDb: value?.maxDb ?? 0, gainStepDb: value?.stepDb ?? 0.5 };
}

/** The subwoofer and the two midbasses of the project, in the roles the junction needs. */
function junctionChannels(setup: Setup): { sub: string; left: string; right: string } | null {
  const sub = setup.car.channels.find(channel => channel.role === 'Subwoofer');
  const left = setup.car.channels.find(channel => channel.role === 'Midbass' && channel.side === 'Left');
  const right = setup.car.channels.find(channel => channel.role === 'Midbass' && channel.side === 'Right');
  return sub && left && right ? { sub: sub.channelId, left: left.channelId, right: right.channelId } : null;
}

/**
 * The fine-tune tool of the Ajustar area (Req. 22.1–22.7), mounted on the project the wizard left open: the round the
 * captures belong to, the channels of the junction, the version the variant derives from and the profile's own grid.
 *
 * When the project does not yet have a declared topology or measurement round (or when the backend is offline), the
 * cockpit still renders immediately in interactive session/simulation mode (using imported REW traces when available),
 * while keeping project variant saving disabled until a valid base version and round exist.
 */
export function FineTuneArea({
  context = null,
  onVariantSaved,
  history = [],
  targetCurve,
  onApplySessionDelay,
  selectedScenarioId,
  onScenarioChange,
  preCrossedOver = true,
  lrDeltaMs = null
}: {
  /** The sheet's own context, when the tool was opened from it; null when it was opened from the area's button. */
  context?: FineTuneContext | null;
  onVariantSaved?: (name: string) => void;
  history?: MeasurementRecord[];
  targetCurve?: SessionTargetCurve;
  onApplySessionDelay?: (traceId: number, delayMs: number, extra?: { invert?: boolean; gainDb?: number; crossoverHz?: number }) => void;
  selectedScenarioId?: string;
  onScenarioChange?: (scenarioId: string) => void;
  preCrossedOver?: boolean;
  /** Left minus right arrival of the upper way; null when only one side was measured. */
  lrDeltaMs?: number | null;
}) {
  const [safeFloors, setSafeFloors] = useState<SafeFloors>({});
  const [setup, setSetup] = useState<Setup | null>(null);
  const [loadedOnce, setLoadedOnce] = useState(false);
  const { run, busy, error } = useWizardRequest();

  const load = useCallback(async (signal: AbortSignal) => {
    const loaded = await wizardApi.setup(signal);
    if (!signal.aborted) setSetup(loaded);
    // Without declared drivers there is no floor to show, and the cockpit says so.
    const floors = await envelopeApi.junctions(signal).then(items => safeFloorsOf(loaded, items)).catch(() => ({}));
    if (!signal.aborted) setSafeFloors(floors);
  }, []);

  useEffect(() => {
    void run(async signal => {
      try {
        await load(signal);
      } finally {
        if (!signal.aborted) setLoadedOnce(true);
      }
    });
  }, [run, load]);

  const channels = useMemo(() => (setup ? junctionChannels(setup) : null), [setup]);
  const baseVersionId = context?.configVersionId ?? setup?.currentVersion ?? null;
  const baseChannels = useMemo(() => {
    if (!setup) return null;
    return baseVersionId !== null && baseVersionId === setup.currentVersion ? setup.currentChannels : null;
  }, [setup, baseVersionId]);
  const baseSub = useMemo(
    () => (channels ? baseChannel(baseChannels, channels.sub) : null),
    [baseChannels, channels]
  );
  const grid = useMemo<DelayGrid & { gainMinDb: number; gainMaxDb: number; gainStepDb: number } | null>(() => {
    if (!setup) return null;
    return { delayStepMs: setup.profile.grid.delayStepMs, maxDelayMs: setup.profile.grid.maxDelayMs, ...gainGrid(setup) };
  }, [setup]);
  const junctionLabel = useMemo(() => {
    if (!setup || !channels) return undefined;
    const sub = setup.car.channels.find(channel => channel.channelId === channels.sub);
    const left = setup.car.channels.find(channel => channel.channelId === channels.left);
    return sub && left ? `${sub.displayName} ↔ ${left.displayName}` : undefined;
  }, [setup, channels]);

  if (!loadedOnce && !setup && !error) {
    return (
      <Card title="Ajuste fino da junção">
        <p role="status">Carregando o projeto…</p>
      </Card>
    );
  }

  const hasProjectRound = Boolean(setup && grid && channels && setup.round);

  if (!hasProjectRound) {
    const statusHint = !setup
      ? 'Modo interativo local (sem conexão ativa com projeto na API) — salvamento de variante habilita ao conectar uma rodada.'
      : !channels
        ? 'Modo interativo — declare Subwoofer + Midbass L/R no Assistente para habilitar salvamento de variantes no projeto.'
        : 'Modo interativo — grave a v0 e capture uma rodada no Assistente para vincular variantes ao projeto.';

    return (
      <div className="finetune-area">
        <div className="area-toolbar">
          <span className="finetune-context">{statusHint}</span>
          <Button
            variant="ghost"
            disabled={busy}
            onClick={() => void run(load)}
          >
            Atualizar projeto
          </Button>
        </div>
        <JunctionFineTune
          key="standalone-cockpit"
          grid={grid ?? undefined}
          roundId={null}
          baseConfigVersionId={null}
          channelIds={null}
          baseChannels={null}
          deviceName={setup?.profile.displayName ?? 'DSP Automotivo'}
          history={history}
          targetCurve={targetCurve}
          onApplySessionDelay={onApplySessionDelay}
          selectedScenarioId={selectedScenarioId}
          onScenarioChange={onScenarioChange}
          preCrossedOver={preCrossedOver}
          lrDeltaMs={lrDeltaMs}
          safeFloors={safeFloors}
        />
      </div>
    );
  }

  return (
    <div className="finetune-area">
      <div className="area-toolbar">
        <span className="finetune-context">
          Rodada {context?.roundId ?? setup!.round!.id} · versão {baseVersionId ?? '—'}
          {context?.pointId ? ` · ponto ${context.pointId}` : ''}
        </span>
        <Button
          variant="ghost"
          disabled={busy}
          onClick={() => void run(load)}
        >
          Atualizar projeto
        </Button>
      </div>
      {error && <p role="alert">{error}</p>}
      <JunctionFineTune
        key={`round-${context?.roundId ?? setup!.round!.id}-${baseVersionId ?? 'none'}`}
        grid={grid!}
        roundId={context?.roundId ?? setup!.round!.id}
        baseConfigVersionId={baseVersionId}
        channelIds={channels}
        baseChannels={baseChannels}
        pointId={context?.pointId ?? null}
        candidateId={context?.candidateId ?? null}
        deviceName={setup!.profile.displayName}
        junctionLabel={junctionLabel}
        history={history}
        targetCurve={targetCurve}
        onApplySessionDelay={onApplySessionDelay}
        selectedScenarioId={selectedScenarioId}
        onScenarioChange={onScenarioChange}
        preCrossedOver={preCrossedOver}
        lrDeltaMs={lrDeltaMs}
        safeFloors={safeFloors}
        initial={{
          frontShiftTicks: 0,
          subInvert: baseSub?.invert ?? false,
          subLevelDb: baseSub?.gainDb ?? 0,
          rotationDegrees: baseSub?.rotationDegrees ?? null
        }}
        onVariantSaved={variant => onVariantSaved?.(variant.name)}
      />
    </div>
  );
}

/** The channel list the tool shows, so a test can assert the junction's three channels are the project's own. */
export function fineTuneChannels(setup: Setup): Channel[] {
  const ids = junctionChannels(setup);
  return ids ? setup.car.channels.filter(channel => Object.values(ids).includes(channel.channelId)) : [];
}
