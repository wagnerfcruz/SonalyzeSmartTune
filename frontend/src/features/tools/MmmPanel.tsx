import { useEffect, useMemo, useRef, useState } from 'react';
import { mmmApi } from '../../api/tools';
import type { MmmObservation } from '../../api/tools';
import type { AcousticChartSpec } from '../../charts/option';
import { seriesPalette } from '../../charts/option';
import { AcousticChart } from '../../components/charts/AcousticChart';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { useWizardRequest } from '../wizard/useWizardRequest';
import { readWav, recordMicrophone, toFloat32Base64 } from './audio';
import type { MonoAudio } from './audio';
import { ChannelSelect, Field, NeedsBase, Problem, appliedRoundId, channelName, num, parseNum, useSetup } from './common';

/** Why the curve has gaps: silence that was heard, or bands no valid window ever reached. Empty when it has none. */
export function gapNote({ meanDb, validFrameCountsByBand: counts }: Pick<MmmObservation, 'meanDb' | 'validFrameCountsByBand'>) {
  const ranges = (isGap: (band: number) => boolean) => {
    const found: [number, number][] = [];
    meanDb.forEach(([hz, db], band) => {
      if (db !== null || !isGap(band)) return;
      const last = found[found.length - 1];
      if (last && band > 0 && last[1] === meanDb[band - 1][0]) last[1] = hz;
      else found.push([hz, hz]);
    });
    return found.map(([low, high]) => low === high ? `${num(low, 0)} Hz` : `${num(low, 0)} a ${num(high, 0)} Hz`).join(', ');
  };
  if (!counts) return ranges(() => true) && 'Há falhas na curva. Esta medição é antiga e não registra se foi silêncio ou falta de medição.';
  const silent = ranges(band => counts[band] > 0);
  const unmeasured = ranges(band => !counts[band]);
  return [silent && `Silêncio medido: ${silent}.`, unmeasured && `Sem medição: ${unmeasured}.`].filter(Boolean).join(' ');
}

/** The MMM meter: pink noise plays, the microphone moves around the head, and the average becomes the channel's tonal curve. */
export function MmmPanel() {
  const { setup, setupError } = useSetup();
  const [channelId, setChannelId] = useState('');
  const [region, setRegion] = useState('Cabeça do motorista');
  const [base, setBase] = useState('');
  const [items, setItems] = useState<MmmObservation[]>([]);
  const [shownId, setShownId] = useState<string | null>(null);
  const [level, setLevel] = useState<number | null>(null);
  const [recording, setRecording] = useState(false);
  const recorder = useRef<Awaited<ReturnType<typeof recordMicrophone>> | null>(null);
  const { run, busy, error } = useWizardRequest();

  useEffect(() => { void run(async signal => setItems(await mmmApi.list(signal))); }, [run]);
  useEffect(() => () => { void recorder.current?.stop(); recorder.current = null; }, []);

  const channel = channelId || setup?.car.channels[0]?.channelId || '';
  const roundId = appliedRoundId(setup);
  const baseDb = parseNum(base);
  const shown = items.find(item => item.id === shownId) ?? items[items.length - 1] ?? null;

  const send = async (audio: MonoAudio, signal: AbortSignal) => {
    const observation = await mmmApi.observe({
      roundId: roundId!, channelId: channel, region: region.trim(), sampleRateHz: audio.sampleRate,
      samplesFloat32Base64: toFloat32Base64(audio.samples),
      baseSplDb: baseDb, baseOrigin: baseDb === null ? 'Unknown' : 'Measured'
    }, signal);
    setItems(await mmmApi.list(signal));
    setShownId(observation.id);
  };

  const toggle = () => void run(async signal => {
    if (recorder.current) {
      const active = recorder.current;
      recorder.current = null;
      setRecording(false);
      await send(await active.stop(), signal);
      return;
    }
    recorder.current = await recordMicrophone(setLevel);
    setRecording(true);
  });

  const spec = useMemo<AcousticChartSpec | null>(() => shown && {
    kind: 'magnitude', yLabel: shown.calibrationState === 'None' ? 'dB relativo' : shown.unit,
    series: [{ id: shown.id, name: shown.region, color: seriesPalette[0], data: shown.meanDb }]
  }, [shown]);

  const display = level === null ? null : baseDb === null ? level : level + baseDb;
  const canRecord = typeof navigator !== 'undefined' && navigator.mediaDevices !== undefined;

  return (
    <div className="tool">
      <Card title="Medidor MMM (microfone em movimento)">
        <p>
          Toque ruído rosa só no canal escolhido e mova o microfone devagar em volta da cabeça por cerca de 30 segundos. A média
          mostra a resposta tonal e é a medição que o Auto-EQ usa. Ela não serve para fase nem tempo.
        </p>
        <Problem>{setupError}</Problem>
        {setup && !roundId && <NeedsBase />}
        {setup && roundId && (
          <>
            <div className="tool-row">
              <ChannelSelect setup={setup} value={channel} onChange={setChannelId} />
              <Field label="Região"><input value={region} onChange={event => setRegion(event.target.value)} /></Field>
              <Field label="Calibração (dB SPL em 0 dBFS)">
                <input value={base} onChange={event => setBase(event.target.value)} placeholder="opcional" inputMode="decimal" />
              </Field>
            </div>
            <div className="tool-meter" aria-live="off">
              {display === null ? '--' : num(display, 1)}<small>{baseDb === null ? 'dBFS, sem calibração' : 'dB SPL'}</small>
            </div>
            <div className="tool-row">
              <Button variant="primary" disabled={!canRecord || (busy && !recording) || !region.trim()} onClick={toggle}>
                {recording ? 'Parar e calcular' : 'Gravar pelo microfone'}
              </Button>
              <Field label="Ou use uma gravação WAV">
                <input type="file" accept=".wav,audio/wav" disabled={busy || recording || !region.trim()} onChange={event => {
                  const file = event.target.files?.[0];
                  event.target.value = '';
                  if (file) void run(async signal => send(await readWav(file), signal));
                }} />
              </Field>
              {busy && !recording && <span role="status">Calculando…</span>}
            </div>
            {!canRecord && <p className="field-hint">Este aplicativo não tem acesso ao microfone aqui. Use a gravação WAV.</p>}
          </>
        )}
        <Problem>{error}</Problem>
      </Card>
      <Card title={`Medições MMM (${items.length})`}>
        {items.length === 0 ? <p className="field-hint">Nenhuma medição MMM no projeto.</p> : (
          <Field label="Mostrar">
            <select className="dark-select" value={shown?.id ?? ''} onChange={event => setShownId(event.target.value)}>
              {items.map(item => (
                <option key={item.id} value={item.id}>
                  {channelName(setup, item.channelId)} · {item.region} · {new Date(item.createdUtc).toLocaleTimeString('pt-BR')}
                </option>
              ))}
            </select>
          </Field>
        )}
        {spec && shown && (
          <>
            <div className="tool-chart"><AcousticChart spec={spec} /></div>
            <p className="field-hint">
              {shown.acceptedFrames} janelas usadas, {shown.excludedFrames} descartadas por falha ou silêncio. {gapNote(shown)}
            </p>
          </>
        )}
      </Card>
    </div>
  );
}
