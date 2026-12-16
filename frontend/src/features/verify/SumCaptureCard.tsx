import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { wizardApi } from '../../api/client';
import type { Channel, Round, Setup } from '../../api/types';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import type { AudioSelection, SweepSettings } from '../../measurement/sweepSettings';
import { REQUIRED_SUMS } from './labels';

/** A point the sums are measured at: the one the junction was adjusted at. */
const POINTS = ['p1', 'p2', 'p3', 'p4', 'p5', 'p6', 'p7', 'p8', 'p9'];

/** The channels each of the four sums plays together, read from the project's own topology (Req. 23.1). */
export function sumMembers(setup: Setup): Record<string, string[]> {
  const sub = setup.car.channels.find(channel => channel.role === 'Subwoofer')?.channelId;
  const left = setup.car.channels.find(channel => channel.role === 'Midbass' && channel.side === 'Left')?.channelId;
  const right = setup.car.channels.find(channel => channel.role === 'Midbass' && channel.side === 'Right')?.channelId;
  const front = setup.car.channels
    .filter(channel => channel.role !== 'Subwoofer' && channel.role !== 'Rear')
    .map(channel => channel.channelId);
  // The rear fill belongs to no verification sum: it is ambience, not part of the stage the user compares (Req. 17).
  const all = setup.car.channels
    .filter(channel => channel.role !== 'Rear')
    .map(channel => channel.channelId);

  return {
    SubMidbassLeft: sub && left ? [sub, left] : [],
    SubMidbassRight: sub && right ? [sub, right] : [],
    FrontLeftRight: front,
    System: all
  };
}

/**
 * The round a verification sum may be recorded in: the one chosen, or the open one, but ONLY when it belongs to the
 * applied version named. Null when there is no such round — the capture is blocked instead of falling back to a round of
 * another version, which is how a v1 sum ended up in the raw v0 round (Req. 23.1).
 */
export function sumRound(
  setup: Setup, roundId: string | null, requireAppliedRound: string | null = null
): Round | null {
  const chosen = setup.rounds?.find(candidate => candidate.id === roundId) ?? setup.round ?? null;
  if (requireAppliedRound === null) {
    return chosen;
  }
  return chosen !== null && chosen.configVersionId === requireAppliedRound ? chosen : null;
}

/** The channel whose role names the sum, for the API's role/side metadata of the import. */
function carrierOf(setup: Setup, members: string[]): Channel | undefined {
  return setup.car.channels.find(channel => members.includes(channel.channelId));
}

/**
 * The four verification sums of the protocol (Req. 23.1), captured natively or imported from the REW, in the round of the
 * applied version.
 *
 * The sums are what the verification compares against: a sum is stored as `VerificationSum` with the channels that played
 * together, so the report knows which junctions to read and the capture cannot be mistaken for another channel's acoustic
 * measurement.
 */
export function SumCaptureCard({
  setup,
  roundId,
  requireAppliedRound = null,
  audio,
  settings,
  onCaptured
}: {
  setup: Setup;
  roundId: string | null;
  /**
   * The applied version the sums must belong to. When given, the round is only used if it carries that version: a sum
   * recorded in another round describes a car the verification will not compare, so the capture stays blocked instead of
   * silently falling back to the raw round (Req. 23.1).
   */
  requireAppliedRound?: string | null;
  audio: AudioSelection;
  settings: SweepSettings;
  onCaptured?: () => void;
}) {
  const [pointId, setPointId] = useState('p5');
  const [source, setSource] = useState<'native' | 'rew'>('native');
  const [files, setFiles] = useState<Record<string, File | null>>({});
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState<string[]>([]);
  const active = useRef<AbortController | null>(null);

  useEffect(() => () => active.current?.abort(), []);

  const members = useMemo(() => sumMembers(setup), [setup]);
  const round: Round | null = useMemo(
    () => sumRound(setup, roundId, requireAppliedRound),
    [setup, roundId, requireAppliedRound]
  );

  const capture = useCallback(
    async (kind: string) => {
      const memberIds = members[kind] ?? [];
      const carrier = carrierOf(setup, memberIds);
      if (!round || !carrier || memberIds.length < 2) return;

      active.current?.abort();
      const controller = new AbortController();
      active.current = controller;
      setBusy(kind);
      setError(null);
      try {
        if (source === 'rew') {
          const file = files[kind];
          if (!file) throw new Error('Escolha a IR exportada em texto antes de importar a soma.');
          await wizardApi.importRewSum({ kind, members: memberIds }, carrier, pointId, round, file, controller.signal);
        } else {
          await wizardApi.measureSum({ kind, members: memberIds }, carrier, pointId, round, audio, settings, controller.signal);
        }

        if (controller.signal.aborted) return;
        setDone(previous => (previous.includes(kind) ? previous : [...previous, kind]));
        setFiles(previous => ({ ...previous, [kind]: null }));
        onCaptured?.();
      } catch (cause) {
        if (!controller.signal.aborted) {
          setError(cause instanceof Error ? cause.message : 'A soma não pôde ser capturada.');
        }
      } finally {
        if (!controller.signal.aborted) setBusy(null);
      }
    },
    [audio, files, members, onCaptured, pointId, round, settings, setup, source]
  );

  return (
    <Card title="Somas de verificação" collapsible defaultCollapsed>
      <p className="field-hint">
        Meça as quatro somas nesta rodada, com todas as vias da soma tocando juntas no mesmo volume do ajuste. É contra elas
        que a verificação compara a previsão.
      </p>

      <div className="inline-row">
        <label className="field">
          <span className="field-label">Ponto do microfone</span>
          <select className="dark-select" value={pointId} onChange={event => setPointId(event.target.value)}>
            {POINTS.map(point => <option key={point} value={point}>{point}</option>)}
          </select>
        </label>
        <label className="field">
          <span className="field-label">Origem</span>
          <select className="dark-select" value={source}
            onChange={event => setSource(event.target.value as 'native' | 'rew')}>
            <option value="native">Captura nativa</option>
            <option value="rew">Importação REW</option>
          </select>
        </label>
      </div>

      {round === null && (
        <p role="alert">
          {requireAppliedRound === null
            ? 'O projeto não tem rodada para receber as somas.'
            : `A versão aplicada ${requireAppliedRound} ainda não tem rodada de verificação. Abra a rodada dela antes de medir as somas.`}
        </p>
      )}

      <ul className="verify-required">
        {REQUIRED_SUMS.map(entry => {
          const memberIds = members[entry.kind] ?? [];
          const ready = round !== null && memberIds.length >= 2 && (source === 'native' || files[entry.kind]);
          return (
            <li key={entry.kind} className="verify-required-row">
              <span className="verify-required-name">{entry.label}</span>
              <span className="field-hint">
                {memberIds.length >= 2
                  ? `Toca(m) ${memberIds.join(' + ')}`
                  : 'O projeto não tem os canais desta soma.'}
              </span>
              {done.includes(entry.kind) && <Badge tone="ok">capturada</Badge>}
              {source === 'rew' && (
                <input
                  type="file"
                  accept=".txt,text/plain"
                  onChange={event => setFiles(previous => ({ ...previous, [entry.kind]: event.target.files?.[0] ?? null }))}
                />
              )}
              <Button
                disabled={!ready || busy !== null}
                onClick={() => void capture(entry.kind)}
                title={`Mede ${entry.label} no ponto ${pointId}.`}
              >
                {busy === entry.kind ? 'Capturando…' : `Medir ${entry.label}`}
              </Button>
            </li>
          );
        })}
      </ul>

      {error && <p role="alert">{error}</p>}
    </Card>
  );
}
