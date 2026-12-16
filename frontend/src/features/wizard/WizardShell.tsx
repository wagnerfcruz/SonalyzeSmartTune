import { useEffect, useMemo, useState } from 'react';
import type { MeasurementDto } from '../../measurement/mapping';
import { wizardApi } from '../../api/client';
import type { ChannelConfig, DspSheetDto, Profile, ProfileSelection, Setup, SolveDto } from '../../api/types';
import { Stepper } from '../../components/ui/Stepper';
import { Button } from '../../components/ui/Button';
import type { AudioSelection, SweepSettings } from '../../measurement/sweepSettings';
import { BaselineStep } from './BaselineStep';
import { CaptureStep } from './CaptureStep';
import { ListeningStep } from './ListeningStep';
import { ProfileStep } from './ProfileStep';
import { ResultsStep } from './ResultsStep';
import { SheetStep } from './SheetStep';
import type { FineTuneContext } from '../finetune/context';
import { toResultsInput } from './results';
import { TargetStep } from './TargetStep';
import { TopologyStep } from './TopologyStep';
import { protocolProgress } from './protocolProgress';
import { readWizardSession, writeWizardSession } from './session';
import { canCapture, declared, emptyConfig, flat, steps } from './setup';
import { useWizardRequest } from './useWizardRequest';
import './wizard.css';

type AudioProps = {
  audio: AudioSelection;
  settings: SweepSettings;
  onMeasured: (dto: MeasurementDto) => void;
  /**
   * Opens the junction fine tune from the sheet screen (Req. 22.1, 22.7), carrying the sheet's own context: the exported
   * version, the preset and candidate, the round and the point.
   */
  onOpenFineTune?: (context: FineTuneContext) => void;
};

export function WizardShell(props: AudioProps) {
  const [initial, setInitial] = useState<{ setup: Setup; catalog: Profile[] } | null>(null);
  const { run, busy, error } = useWizardRequest();
  useEffect(() => { void load(); }, [run]);
  function load() {
    return run(async signal => {
      const [setup, catalog] = await Promise.all([wizardApi.setup(signal), wizardApi.profiles(signal)]);
      if (!signal.aborted) setInitial({ setup, catalog });
    });
  }
  if (!initial) return <div className="wizard">{error ? <><p role="alert">{error}</p>
    <Button onClick={load} disabled={busy}>Tentar novamente</Button></> : <p role="status">Carregando o projeto…</p>}</div>;
  return <Wizard {...props} initial={initial.setup} catalog={initial.catalog} />;
}

function Wizard({ initial, catalog, audio, settings, onMeasured, onOpenFineTune }: AudioProps & { initial: Setup; catalog: Profile[] }) {
  // The step, the solution, the sheets and the applied candidate survive leaving the area and coming back: re-solving on
  // every return would throw away the candidate the user applied and the sheet they were reading (Req. 21.3, 22.7).
  const remembered = useMemo(() => readWizardSession(initial.projectId), [initial.projectId]);
  const [setup, setSetup] = useState(initial);
  const [step, setStep] = useState(remembered?.step ?? (initial.baseline ? 5 : 0));
  const [car, setCar] = useState(initial.car);
  const [profile, setProfile] = useState(initial.profile);
  const [selection, setSelection] = useState<ProfileSelection>({ presetId: profile.id, edits: {} });
  const [target, setTarget] = useState(initial.target ?? flat);
  const [values, setValues] = useState<Record<string, ChannelConfig>>({});
  const [confirmed, confirm] = useState(initial.baseline?.note === 'Ausência de subsônico confirmada.');
  const [solution, setSolution] = useState<SolveDto | null>(remembered?.solution ?? null);
  const [driverSheet, setDriverSheet] = useState<DspSheetDto | null>(remembered?.driverSheet ?? null);
  const [bothSheet, setBothSheet] = useState<DspSheetDto | null>(remembered?.bothSheet ?? null);
  const [applied, setApplied] = useState<{ rank: number; confirmed: boolean } | null>(remembered?.applied ?? null);
  const { run, busy, error } = useWizardRequest();

  // Every change of the wizard's own state is recorded for the project, so the next mount resumes exactly here.
  useEffect(() => {
    writeWizardSession(initial.projectId, { step, solution, driverSheet, bothSheet, applied });
  }, [initial.projectId, step, solution, driverSheet, bothSheet, applied]);
  const configs = useMemo(() => car.channels.map(ch => values[ch.channelId] ?? emptyConfig(ch.channelId)), [values, car.channels]);
  const progress = useMemo(() => protocolProgress(setup.baseline ? setup.car : car, setup.captures), [setup, car]);
  const next = () => setStep(n => n + 1);
  const current = steps[step];
  const duplicateOutput = new Set(car.channels.map(ch => ch.dspOutput)).size !== car.channels.length;

  // The "Ambos" preset's sheet comes from the same candidate, applied to the two-seat preset; it records no version.
  async function applyBoth(rank: number, confirmed: boolean, signal: AbortSignal) {
    if (!solution?.presets.some(preset => preset.kind === 'Both')) return;
    const both = await wizardApi.applyCandidate(
      { candidateId: String(rank), confirmCycleSkip: confirmed, presetKind: 'Both' }, signal);
    if (!signal.aborted) setBothSheet(both.sheet);
  }

  // The results screen solves the project once; the sheet screen shows the candidate the user applied.
  function solveResults(signal: AbortSignal) {
    return wizardApi.solve({ roundId: setup.round?.id, includeRearFill: true }, signal).then(dto => {
      if (!signal.aborted) { setSolution(dto); setStep(6); }
    });
  }

  async function save(signal: AbortSignal) {
    if (!declared(car, configs, confirmed)) return;
    const updated = await wizardApi.baseline({ projectId: setup.projectId, car, profile: selection,
      target, channels: configs, sampleRateHz: audio.sampleRate, noSubsonicConfirmed: confirmed }, signal);
    if (!signal.aborted) { setSetup(updated); setStep(5); }
  }
  return <section className="wizard" aria-label="Assistente de alinhamento">
    <Stepper steps={[...steps]} currentId={current.id} completedIds={steps.slice(0, step).map(s => s.id)} />
    <p aria-live="polite">Etapa {step + 1} de {steps.length} · {progress.done} de {progress.required} capturas obrigatórias aprovadas</p>
    <h3>{current.label}</h3>
    {step === 1 ? <ProfileStep catalog={catalog} profile={profile} selection={selection} next={(p, s) => {
      if (profile !== p && (p.id !== profile.id || JSON.stringify(profile.facts) !== JSON.stringify(p.facts))) {
        setValues({}); confirm(false);
      }
      setProfile(p); setSelection(s); next();
    }} /> : step === 3 ? <TargetStep value={target} change={setTarget} next={next} /> :
    step === 6 ? (solution
      ? <ResultsStep solution={toResultsInput(solution)} roundId={setup.round?.id ?? null} busy={busy}
          onApplied={(sheet, rank, confirmed) => {
            setDriverSheet(sheet); setBothSheet(null); setApplied({ rank, confirmed });
            void run(signal => applyBoth(rank, confirmed, signal));
          }} next={() => setStep(7)} />
      : <p role="status">Resolvendo a solução…</p>) :
    step === 7 ? (driverSheet
      ? <SheetStep driver={driverSheet} both={bothSheet} driverLoss={solution?.presets[0]?.driverLoss ?? null}
          applied={applied} busy={busy} onOpenFineTune={onOpenFineTune} />
      : <p role="alert">Aplique um candidato na etapa de resultados para gerar a folha.</p>) :
    step === 5 ? <>
      {setup.baseline && !canCapture(setup, true) ? <p role="alert">A captura inicial exige uma rodada da v0 com filtros declarados e a v0 ativa.</p> :
        !canCapture(setup, confirmed) ? <label><input type="checkbox" checked={confirmed} onChange={e => confirm(e.target.checked)} />
          Confirmo que nenhum subsônico está ativo no DSP</label> :
        <CaptureStep setup={setup} progress={progress} confirmed={confirmed} refresh={setSetup} onMeasured={onMeasured} audio={audio} settings={settings} />}
      {progress.done === progress.required && progress.required > 0 &&
        <Button variant="primary" disabled={busy} onClick={() => void run(solveResults)}>Ver os resultados</Button>}
    </> : <form onSubmit={e => { e.preventDefault(); if (step === 4) void run(save); else next(); }}>
      <fieldset disabled={busy} className="wizard-step">
        {step === 0 && <><TopologyStep car={car} change={updated => { setCar(updated); confirm(false); }} />
          {duplicateOutput && <p role="alert">Associe cada canal a uma saída diferente.</p>}</>}
        {step === 2 && <ListeningStep value={car.listeningPosition} change={listeningPosition => setCar({ ...car, listeningPosition })} />}
        {step === 4 && <BaselineStep car={car} configs={configs} confirmed={confirmed} confirm={confirm} profile={profile}
          change={c => { setValues(prev => ({ ...prev, [c.channelId]: c })); }} />}
        <Button type="submit" variant="primary" disabled={busy || !car.channels.length || duplicateOutput || (step === 4 && !declared(car, configs, confirmed))}>
          {step === 4 ? 'Gravar v0 e iniciar rodada' : 'Continuar'}
        </Button>
      </fieldset>
    </form>}
    {error && <p role="alert">{error}</p>}
    {step > 0 && !setup.baseline && <Button variant="ghost" disabled={busy} onClick={() => setStep(n => n - 1)}>Voltar</Button>}
    {step > 5 && <Button variant="ghost" disabled={busy} onClick={() => setStep(n => n - 1)}>Voltar</Button>}
  </section>;
}
