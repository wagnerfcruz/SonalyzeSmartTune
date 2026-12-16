import { useMemo } from 'react';
import type { Car, ChannelConfig, DeclaredPeqSlot, Filter, Profile } from '../../api/types';
import { Card } from '../../components/ui/Card';
import { emptyPeqSlot, peqBankOf } from './setup';

type Family = { family: string; slopes: number[] };
function FilterField({ label, filter, families, step, change }: {
  label: string; filter: Filter | null; families: Family[]; step: number; change: (filter: Filter | null) => void;
}) {
  return <fieldset><legend>{label}</legend><div className="wizard-fields">
    <label>Família<select value={filter?.family ?? ''} onChange={e => {
      const family = families.find(f => f.family === e.target.value);
      change(family ? { family: family.family, slopeDbPerOctave: family.slopes[0], frequencyHz: filter?.frequencyHz ?? step } : null);
    }}><option value="">Sem filtro</option>{families.map(f => <option key={f.family}>{f.family}</option>)}</select></label>
    {filter && <>
      <label>Inclinação (dB/oct)<select value={filter.slopeDbPerOctave} onChange={e => change({ ...filter, slopeDbPerOctave: Number(e.target.value) })}>
        {families.find(f => f.family === filter.family)?.slopes.map(s => <option key={s}>{s}</option>)}
      </select></label>
      <label>Frequência (Hz)<input type="number" min={step} step={step} required value={filter.frequencyHz || ''}
        onChange={e => change({ ...filter, frequencyHz: Number(e.target.value) })} /></label>
    </>}
  </div></fieldset>;
}

/**
 * The channel's PEQ bank (Req. 11.11). The three states are distinct and the user picks one: an unknown bank is never
 * turned into a confirmed-empty one by the screen, because a prediction that assumes a transparent bank the DSP does not
 * have would blame the cabin for the equalizer's own response.
 */
function PeqField({ bank, change }: {
  bank: ChannelConfig['peqBank']; change: (bank: ChannelConfig['peqBank']) => void;
}) {
  const state = bank?.state ?? 'Unknown';
  const slots: DeclaredPeqSlot[] = bank?.state === 'Known' ? bank.slots : [];
  const setSlot = (index: number, patch: Partial<DeclaredPeqSlot>) =>
    change(peqBankOf('Known', slots.map((slot, i) => (i === index ? { ...slot, ...patch } : slot))));
  return <fieldset><legend>Banco PEQ</legend>
    <div className="wizard-fields">
      <label>Estado<select value={state} onChange={e => {
        const next = e.target.value as 'Unknown' | 'ConfirmedEmpty' | 'Known';
        change(next === 'Unknown' ? null : peqBankOf(next, next === 'Known' ? [emptyPeqSlot(1)] : []));
      }}>
        <option value="Unknown">Não declarei</option>
        <option value="ConfirmedEmpty">Confirmo que está vazio</option>
        <option value="Known">Informo as bandas</option>
      </select></label>
    </div>
    {state === 'Known' && <>
      {slots.map((slot, index) => <div className="wizard-fields" key={slot.slot}>
        <label>Slot<input type="number" min={1} step={1} value={slot.slot}
          onChange={e => setSlot(index, { slot: e.target.valueAsNumber })} /></label>
        <label>Tipo<select value={slot.type} onChange={e => setSlot(index, { type: e.target.value })}>
          <option>Peaking</option><option>LowShelf</option><option>HighShelf</option>
        </select></label>
        <label>Frequência (Hz)<input type="number" min={1} step="any" value={slot.frequencyHz}
          onChange={e => setSlot(index, { frequencyHz: e.target.valueAsNumber })} /></label>
        <label>Ganho (dB)<input type="number" step="any" value={slot.gainDb}
          onChange={e => setSlot(index, { gainDb: e.target.valueAsNumber })} /></label>
        <label>Q<input type="number" min={0.01} step="any" value={slot.q}
          onChange={e => setSlot(index, { q: e.target.valueAsNumber })} /></label>
        <label>Convenção<select value={slot.convention} onChange={e => setSlot(index, { convention: e.target.value })}>
          <option>Rbj</option><option>Symmetric</option><option>Classic</option>
        </select></label>
        <label><input type="checkbox" checked={slot.bypassed}
          onChange={e => setSlot(index, { bypassed: e.target.checked })} /> Bypass</label>
      </div>)}
      <button type="button" onClick={() => change(peqBankOf('Known', [...slots, emptyPeqSlot(slots.length + 1)]))}>
        Adicionar banda
      </button>
    </>}
  </fieldset>;
}

export function BaselineStep({ car, profile, configs, change, confirmed, confirm }: {
  car: Car; profile: Profile; configs: ChannelConfig[]; change: (c: ChannelConfig) => void;
  confirmed: boolean; confirm: (value: boolean) => void;
}) {
  const facts = useMemo(() => Object.fromEntries(profile.facts.map(f => [f.key, f.value])), [profile]);
  const gain = facts.gainRange as { minDb: number; maxDb: number; stepDb: number };
  const allPassLaw = facts.allPassLaw as { order: number; qDefault: number } | null;
  return <>
    <p>Declare os ajustes que estão ativos no DSP durante esta rodada.</p>
    {car.channels.map((ch, i) => {
      const c = configs[i];
      const update = (patch: Partial<ChannelConfig>) => change({ ...c, filtersDeclared: false, ...patch });
      return <Card title={ch.displayName} key={ch.channelId}>
        <div className="wizard-fields">
          <label>Delay (ms)<input type="number" required min={0} max={profile.grid.maxDelayMs} step={profile.grid.delayStepMs}
            value={Number.isFinite(c.delayMs) ? c.delayMs : ''} onChange={e => update({ delayMs: e.target.valueAsNumber })} /></label>
          <label>Ganho (dB)<input type="number" required min={gain.minDb} max={gain.maxDb} step={gain.stepDb}
            value={Number.isFinite(c.gainDb) ? c.gainDb : ''} onChange={e => update({ gainDb: e.target.valueAsNumber })} /></label>
          {facts.polarity === true && <label><input type="checkbox" checked={c.invert} onChange={e => update({ invert: e.target.checked })} /> Polaridade invertida</label>}
          {facts.phaseRotation === true && <label>Rotação de fase (°)<input type="number" min={0} max={360} step={Number(facts.rotationStepDegrees)}
            value={c.rotationDegrees ?? ''} onChange={e => update({ rotationDegrees: e.target.value === '' ? null : e.target.valueAsNumber })} /></label>}
        </div>
        {(['highPass', 'lowPass'] as const).map(key => <FilterField key={key} label={key === 'highPass' ? 'Passa-altas' : 'Passa-baixas'}
          filter={c[key]} families={facts.filterGrid as Family[]} step={Number(facts.crossoverFrequencyStepHz)} change={f => update({ [key]: f })} />)}
        {facts.allPass === true && <>
          <label><input type="checkbox" checked={!!c.allPass} onChange={e => update({ allPass: e.target.checked ? { order: allPassLaw?.order ?? 1, q: allPassLaw?.qDefault ?? 1, frequencyHz: 100 } : null })} /> All-pass ativo</label>
          {c.allPass && <div className="wizard-fields">
            <label>Ordem<select disabled={!!allPassLaw} value={c.allPass.order} onChange={e => update({ allPass: { ...c.allPass!, order: Number(e.target.value) } })}><option>1</option><option>2</option></select></label>
            {(['frequencyHz', 'q'] as const).map(key => <label key={key}>{key === 'q' ? 'Q' : 'Frequência do all-pass (Hz)'}
              <input required type="number" step="any" min="0.000001" value={c.allPass![key] || ''}
                onChange={e => update({ allPass: { ...c.allPass!, [key]: Number(e.target.value) } })} /></label>)}
          </div>}
        </>}
        <label><input type="checkbox" checked={c.filtersDeclared} onChange={e => update({ filtersDeclared: e.target.checked })} />
          {c.highPass || c.lowPass || c.allPass ? 'Confirmo os filtros declarados deste canal' : 'Declaro que este canal está sem filtros ativos'}
        </label>
        <PeqField bank={c.peqBank ?? null} change={bank => update({ peqBank: bank })} />
      </Card>;
    })}
    {car.channels.some((ch, i) => ch.role === 'Subwoofer' && !configs[i].highPass) &&
      <label><input type="checkbox" checked={confirmed} onChange={e => confirm(e.target.checked)} /> Confirmo que nenhum subsônico está ativo no DSP</label>}
  </>;
}
