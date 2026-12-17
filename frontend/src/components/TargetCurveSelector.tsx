import { useRef, useState } from 'react';
import {
  BUILTIN_TARGET_PRESETS,
  parseRewTargetText
} from '../measurement/targetCurves';
import type { SessionTargetCurve } from '../measurement/targetCurves';

export interface TargetCurveSelectorProps {
  value: SessionTargetCurve;
  onChange: (next: SessionTargetCurve) => void;
  showCurve?: boolean;
  onToggleShowCurve?: (show: boolean) => void;
}

/**
 * Compact toolbar selector for the session's target curve:
 * supports the 7 car-audio presets (Flat, EMMA/AYA, Harman, Audiofrog, RAW-Cat, ResoNix 2026, Socket),
 * custom Parametric shelf+tilt editing, and client-side REW `.txt` target import.
 */
export function TargetCurveSelector({
  value,
  onChange,
  showCurve,
  onToggleShowCurve
}: TargetCurveSelectorProps) {
  const fileRef = useRef<HTMLInputElement | null>(null);
  const [importError, setImportError] = useState<string | null>(null);

  const selectedSelectId =
    value.id === 'parametric' || value.id === 'imported' || BUILTIN_TARGET_PRESETS.some((p) => p.id === value.id)
      ? value.id
      : 'imported';

  const handleSelectChange = (nextId: string) => {
    setImportError(null);
    if (nextId === 'parametric') {
      onChange({
        id: 'parametric',
        name: 'Paramétrica personalizada',
        kind: 'parametric',
        parametric: value.parametric ?? { lfBoostDb: 6.0, lfCornerHz: 100, tiltDbPerDecade: -0.8 }
      });
      return;
    }
    const preset = BUILTIN_TARGET_PRESETS.find((p) => p.id === nextId);
    if (preset) {
      onChange(preset);
    }
  };

  const handleImportFile = async (file: File) => {
    setImportError(null);
    try {
      const text = await file.text();
      const parsed = parseRewTargetText(text, file.name);
      onChange(parsed);
      if (onToggleShowCurve) onToggleShowCurve(true);
    } catch (err: unknown) {
      setImportError(err instanceof Error ? err.message : 'Falha ao importar curva-alvo.');
    }
  };

  return (
    <div className="target-selector-bar">
      {showCurve !== undefined && onToggleShowCurve && (
        <label className="inline-toggle" title="Desenhar a curva-alvo sobre o gráfico SPL.">
          <input
            type="checkbox"
            checked={showCurve}
            onChange={(e) => onToggleShowCurve(e.target.checked)}
          />
          Curva-alvo
        </label>
      )}

      <label className="field-inline" title="Curva-alvo da sessão (0 dB em 1 kHz).">
        <span>Alvo:</span>
        <select
          className="dark-select"
          aria-label="Preset de curva-alvo"
          value={selectedSelectId}
          onChange={(e) => handleSelectChange(e.target.value)}
        >
          {BUILTIN_TARGET_PRESETS.map((preset) => (
            <option key={preset.id} value={preset.id}>
              {preset.name}
            </option>
          ))}
          <option value="parametric">Paramétrica personalizada</option>
          {value.id === 'imported' && <option value="imported">Importada: {value.name}</option>}
        </select>
      </label>

      {value.id === 'parametric' && value.parametric && (
        <div className="target-param-inline">
          <label className="field-inline" title="Reforço de graves (0 a 20 dB)">
            <span>Grave</span>
            <input
              type="number"
              className="dark-input"
              style={{ width: 64 }}
              step={0.5}
              min={0}
              max={20}
              value={value.parametric.lfBoostDb}
              onChange={(e) =>
                onChange({
                  ...value,
                  parametric: { ...value.parametric!, lfBoostDb: Number(e.target.value) || 0 }
                })
              }
            />
            <span>dB</span>
          </label>
          <label className="field-inline" title="Frequência de transição (40 a 300 Hz)">
            <span>Fc</span>
            <input
              type="number"
              className="dark-input"
              style={{ width: 68 }}
              step={5}
              min={40}
              max={300}
              value={value.parametric.lfCornerHz}
              onChange={(e) =>
                onChange({
                  ...value,
                  parametric: { ...value.parametric!, lfCornerHz: Math.max(20, Number(e.target.value) || 100) }
                })
              }
            />
            <span>Hz</span>
          </label>
          <label className="field-inline" title="Inclinação (-12 a +12 dB/década)">
            <span>Tilt</span>
            <input
              type="number"
              className="dark-input"
              style={{ width: 64 }}
              step={0.2}
              min={-12}
              max={12}
              value={value.parametric.tiltDbPerDecade}
              onChange={(e) =>
                onChange({
                  ...value,
                  parametric: { ...value.parametric!, tiltDbPerDecade: Number(e.target.value) || 0 }
                })
              }
            />
            <span>dB/dec</span>
          </label>
        </div>
      )}

      <input
        ref={fileRef}
        type="file"
        accept=".txt,text/plain"
        style={{ display: 'none' }}
        onChange={(e) => {
          const picked = e.target.files?.[0];
          e.target.value = '';
          if (picked) void handleImportFile(picked);
        }}
      />
      <button
        type="button"
        className="ui-button ui-button-ghost"
        style={{ padding: '4px 10px', fontSize: 12 }}
        onClick={() => fileRef.current?.click()}
        title="Importar curva-alvo em formato .txt do REW ou Nono Tuning Tool."
      >
        Importar .txt
      </button>

      {importError && (
        <span style={{ color: '#fda4af', fontSize: 11 }} role="alert">
          {importError}
        </span>
      )}
    </div>
  );
}
