import { useEffect, useMemo, useState } from 'react';
import { wizardApi } from '../../api/client';
import type { Channel, Setup } from '../../api/types';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { JunctionFineTune } from '../finetune/JunctionFineTune';
import type { DelayGrid } from '../finetune/deviceGridInput';
import { useWizardRequest } from '../wizard/useWizardRequest';
import type { FineTuneContext } from './context';
import { baseChannel } from './variant';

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
 * The tool is a separate screen from the wizard's steps, so the user can leave it and come back without losing the round,
 * the candidate or the sheet: everything it needs is read from the project each time it mounts.
 */
export function FineTuneArea({
  context = null,
  onVariantSaved
}: {
  /** The sheet's own context, when the tool was opened from it; null when it was opened from the area's button. */
  context?: FineTuneContext | null;
  onVariantSaved?: (name: string) => void;
}) {
  const [setup, setSetup] = useState<Setup | null>(null);
  const { run, busy, error } = useWizardRequest();

  useEffect(() => {
    void run(async signal => {
      const loaded = await wizardApi.setup(signal);
      if (!signal.aborted) setSetup(loaded);
    });
  }, [run]);

  const channels = useMemo(() => (setup ? junctionChannels(setup) : null), [setup]);
  // The version the variant derives from: the sheet's exported version when the tool was opened from the sheet, the
  // project's current one otherwise. Opening on the project's current version was the defect — a sheet exported as v1
  // while the project still reported v0 based the variant on v0.
  const baseVersionId = context?.configVersionId ?? setup?.currentVersion ?? null;
  // The channels of the version the variant derives from. The setup reports the CURRENT version's channels, so they are
  // the base's only while the version named is the current one — which it is right after an export. When the sheet names a
  // version the project no longer reports, the base is unknown and the tool refuses to save instead of fabricating one.
  const baseChannels = useMemo(() => {
    if (!setup) return null;
    return baseVersionId !== null && baseVersionId === setup.currentVersion ? setup.currentChannels : null;
  }, [setup, baseVersionId]);
  // The subwoofer of the BASE version: the polarity, the level and the rotation the tool opens on are the ones the
  // version under test actually dials, not another version's.
  const baseSub = useMemo(
    () => (channels ? baseChannel(baseChannels, channels.sub) : null),
    [baseChannels, channels]
  );
  const grid = useMemo<DelayGrid & { gainMinDb: number; gainMaxDb: number; gainStepDb: number } | null>(() => {
    if (!setup) return null;
    return { delayStepMs: setup.profile.grid.delayStepMs, maxDelayMs: setup.profile.grid.maxDelayMs, ...gainGrid(setup) };
  }, [setup]);

  if (!setup || !grid) {
    return <Card title="Ajuste fino da junção">
      {error ? <p role="alert">{error}</p> : <p role="status">Carregando o projeto…</p>}
    </Card>;
  }

  if (!channels) {
    return <Card title="Ajuste fino da junção">
      <p className="field-hint">
        O ajuste fino precisa do subwoofer e dos dois midbasses no projeto. Volte à área <strong>Ajustar</strong> e
        declare a topologia no assistente.
      </p>
    </Card>;
  }

  if (!setup.round) {
    return <Card title="Ajuste fino da junção">
      <p className="field-hint">
        O projeto ainda não tem uma rodada de medição. Grave a configuração v0 no assistente e capture as vias antes de
        ajustar a junção.
      </p>
    </Card>;
  }

  return <div className="finetune-area">
    <div className="area-toolbar">
      <span className="finetune-context">
        Rodada {context?.roundId ?? setup.round.id} · versão {baseVersionId ?? '—'}
        {context?.pointId ? ` · ponto ${context.pointId}` : ''}
      </span>
      <Button variant="ghost" disabled={busy} onClick={() => void run(async signal => {
        const loaded = await wizardApi.setup(signal);
        if (!signal.aborted) setSetup(loaded);
      })}>Atualizar projeto</Button>
    </div>
    {error && <p role="alert">{error}</p>}
    <JunctionFineTune
      grid={grid}
      roundId={context?.roundId ?? setup.round.id}
      baseConfigVersionId={baseVersionId}
      channelIds={channels}
      baseChannels={baseChannels}
      pointId={context?.pointId ?? null}
      candidateId={context?.candidateId ?? null}
      // The controls start where the version under test actually is: the subwoofer's polarity, level and rotation come
      // from the BASE version's own channel — the one the variant derives from — and the shift starts at zero, which
      // means "keep the delays the base dials" (Req. 22.1, 22.7). Reading them from `setup.currentChannels` opened the
      // tool on a different version's subwoofer whenever the sheet named a version the project no longer reported, and
      // the hardcoded `rotationDegrees: null` erased a 90° the car actually dials on the first save.
      initial={{
        frontShiftTicks: 0,
        subInvert: baseSub?.invert ?? false,
        subLevelDb: baseSub?.gainDb ?? 0,
        rotationDegrees: baseSub?.rotationDegrees ?? null
      }}
      onVariantSaved={variant => onVariantSaved?.(variant.name)}
    />
  </div>;
}

/** The channel list the tool shows, so a test can assert the junction's three channels are the project's own. */
export function fineTuneChannels(setup: Setup): Channel[] {
  const ids = junctionChannels(setup);
  return ids ? setup.car.channels.filter(channel => Object.values(ids).includes(channel.channelId)) : [];
}
