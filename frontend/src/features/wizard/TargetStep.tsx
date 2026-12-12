import { useMemo, useState } from 'react';
import type { Target } from '../../api/types';
import { wizardApi } from '../../api/client';
import type { AcousticChartSpec } from '../../charts/option';
import { chartTokens } from '../../charts/option';
import { AcousticChart } from '../../components/charts/AcousticChart';
import { Button } from '../../components/ui/Button';
import {
  BUILTIN_TARGET_PRESETS,
  sampleTargetCurve,
  toWizardTarget
} from '../../measurement/targetCurves';
import type { SessionTargetCurve } from '../../measurement/targetCurves';
import { flat } from './setup';
import { useWizardRequest } from './useWizardRequest';

export function TargetStep({ value, change, next }: { value: Target; change: (t: Target) => void; next: () => void }) {
  const [mode, setMode] = useState(value.kind);
  const [file, setFile] = useState<File | null>(null);
  const { run, busy, error } = useWizardRequest();

  const spec = useMemo<AcousticChartSpec>(() => {
    if (value.kind === 'Imported') {
      return {
        kind: 'magnitude',
        yLabel: 'Nível (dB)',
        series: [
          {
            id: 'target',
            color: chartTokens.accent,
            name: value.name,
            data: value.points.map((p) => [p.frequencyHz, p.levelDb])
          }
        ]
      };
    }

    const asSession: SessionTargetCurve = {
      id: 'parametric',
      name: value.name || 'Paramétrica',
      kind: 'parametric',
      parametric: value.parametric
    };
    return {
      kind: 'magnitude',
      yLabel: 'Nível (dB)',
      series: [
        {
          id: 'target-parametric',
          color: '#e879f9',
          name: asSession.name,
          data: sampleTargetCurve(asSession, 0)
        }
      ]
    };
  }, [value]);

  const applyPreset = (preset: SessionTargetCurve) => {
    setFile(null);
    const converted = toWizardTarget(preset);
    setMode(converted.kind);
    change(converted);
  };

  return (
    <form onSubmit={(e) => { e.preventDefault(); next(); }}>
      <div className="wizard-target-presets" role="group" aria-label="Presets de curva-alvo">
        <span className="field-hint" style={{ marginRight: 6 }}>Presets rápidos:</span>
        {BUILTIN_TARGET_PRESETS.map((preset) => (
          <Button
            key={preset.id}
            variant={value.name === preset.name ? 'primary' : 'ghost'}
            onClick={() => applyPreset(preset)}
            disabled={busy}
          >
            {preset.name}
          </Button>
        ))}
      </div>

      <fieldset disabled={busy}>
        <legend>Origem da curva-alvo</legend>
        <select
          aria-label="Origem da curva-alvo"
          value={mode}
          onChange={(e) => {
            const kind = e.target.value as Target['kind'];
            setMode(kind);
            setFile(null);
            if (kind === 'Parametric' && value.kind !== kind) change(flat);
          }}
        >
          <option value="Parametric">Paramétrica</option>
          <option value="Imported">Arquivo do REW</option>
        </select>

        {mode === 'Parametric' && value.kind === 'Parametric' && (
          <div className="wizard-fields">
            {(
              [
                ['lfBoostDb', 'Reforço de graves (dB)'],
                ['lfCornerHz', 'Frequência de transição (Hz)'],
                ['tiltDbPerDecade', 'Inclinação (dB/década)']
              ] as const
            ).map(([key, label]) => (
              <label key={key}>
                {label}
                <input
                  type="number"
                  step="any"
                  min={key === 'lfCornerHz' ? 0.01 : undefined}
                  required
                  value={Number.isFinite(value.parametric[key]) ? value.parametric[key] : ''}
                  onChange={(e) =>
                    change({ ...value, parametric: { ...value.parametric, [key]: e.target.valueAsNumber } })
                  }
                />
              </label>
            ))}
          </div>
        )}

        {mode === 'Imported' && (
          <>
            <label>
              Resposta em frequência (.txt)
              <input
                type="file"
                accept=".txt,text/plain"
                onChange={(e) => setFile(e.target.files?.[0] ?? null)}
              />
            </label>
            <Button
              disabled={!file}
              onClick={() =>
                void run(async (signal) => {
                  const imported = await wizardApi.importTarget(file!, signal);
                  if (!signal.aborted) {
                    change(imported);
                    setFile(null);
                  }
                })
              }
            >
              Ler curva do REW
            </Button>
          </>
        )}

        <div style={{ marginTop: 12 }}>
          <AcousticChart spec={spec} height="15rem" />
        </div>
      </fieldset>

      {error && <p role="alert">{error}</p>}
      <Button type="submit" variant="primary" disabled={busy || !!file || value.kind !== mode}>
        Continuar
      </Button>
    </form>
  );
}
