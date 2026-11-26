import { useState } from 'react';
import type { Profile, ProfileSelection } from '../../api/types';
import { wizardApi } from '../../api/client';
import { Badge } from '../../components/ui/Badge';
import { Button } from '../../components/ui/Button';
import { useWizardRequest } from './useWizardRequest';

export function ProfileStep({ catalog, profile, selection, next }: {
  catalog: Profile[]; profile: Profile; selection: ProfileSelection;
  next: (profile: Profile, selection: ProfileSelection) => void;
}) {
  const [preset, setPreset] = useState(profile);
  const [edits, setEdits] = useState<Record<string, string>>({});
  const { run, busy, error } = useWizardRequest();
  function save(signal: AbortSignal) {
    const values = preset.id === selection.presetId ? { ...selection.edits } : {};
    for (const [key, text] of Object.entries(edits)) {
      try { values[key] = JSON.parse(text); }
      catch { throw new Error('Revise o valor de ' + preset.facts.find(f => f.key === key)?.label + '. Use um valor JSON válido.'); }
    }
    const draft = { presetId: preset.id, edits: values };
    return wizardApi.previewProfile(draft, signal).then(result => { if (!signal.aborted) next(result, draft); });
  }
  return <form onSubmit={e => { e.preventDefault(); void run(save); }}>
    <fieldset disabled={busy}><legend>Processador e fatos do aparelho</legend>
      <label>Processador<select value={preset.id} onChange={e => {
        setPreset(e.target.value === profile.id ? profile : catalog.find(p => p.id === e.target.value)!);
        setEdits({});
      }}>{catalog.map(p => <option key={p.id} value={p.id}>{p.displayName}</option>)}</select></label>
      {preset.facts.map(f => <label key={f.key} className="wizard-fact">
        <span>{f.label} {f.unit && '(' + f.unit + ')'}</span>
        <input value={edits[f.key] ?? JSON.stringify(f.value)} onChange={e => setEdits({ ...edits, [f.key]: e.target.value })} />
        {f.key in edits ? <Badge tone="info">Edição pendente</Badge> :
          <Badge tone={f.status === 'Verified' ? 'ok' : f.status === 'UserProvided' ? 'info' : 'warn'}>{f.statusLabel}</Badge>}
      </label>)}
    </fieldset>
    {error && <p role="alert">{error}</p>}
    <Button variant="primary" type="submit" disabled={busy}>Confirmar perfil e continuar</Button>
  </form>;
}
