import { AcousticChart } from './charts/AcousticChart';
import { Badge } from './ui/Badge';
import { buildFilteredIrChartSpec, formatFrequency, formatWidth, FILTERED_IR_WIDTHS, FILTERED_IR_CENTER_RANGE } from '../charts/filteredIrSpec';
import type { FilteredIrDto } from '../charts/filteredIrSpec';

/**
 * The filtered IR view of the Analisar area (Req. 8.5): the capture's impulse band-passed around a chosen frequency,
 * with the width chosen among 1/1, 1/2 and 1/3 octave.
 *
 * Presentational only: the area owns the frequency and the width and fetches the curve, this component draws it.
 */
export function FilteredIrView({
  filtered,
  centerHz,
  widthOctaves,
  isLoading,
  errorMessage,
  onCenterChange,
  onWidthChange
}: {
  filtered: FilteredIrDto | null;
  centerHz: number;
  widthOctaves: number;
  isLoading: boolean;
  /** Refusal from the backend, in Portuguese; null when the last request succeeded. */
  errorMessage: string | null;
  onCenterChange: (hz: number) => void;
  onWidthChange: (widthOctaves: number) => void;
}) {
  return (
    <div className="filtered-ir-view">
      <div className="area-toolbar">
        <label className="field-inline" title="Frequência central da banda que a IR mostra.">
          <span>Frequência</span>
          <input
            type="number"
            className="dark-input"
            min={FILTERED_IR_CENTER_RANGE[0]}
            max={FILTERED_IR_CENTER_RANGE[1]}
            step={10}
            value={Math.round(centerHz)}
            onChange={(event) => onCenterChange(Number(event.target.value))}
          />
          <span>Hz</span>
        </label>

        <label className="field-inline" title="Largura do passa-banda em torno da frequência central.">
          <span>Largura</span>
          <select
            className="dark-select"
            value={String(widthOctaves)}
            onChange={(event) => onWidthChange(Number(event.target.value))}
          >
            {FILTERED_IR_WIDTHS.map((choice) => (
              <option key={choice.value} value={String(choice.value)}>
                {choice.label}
              </option>
            ))}
          </select>
        </label>

        {filtered !== null && (
          <div className="inline-row">
            <Badge tone="info">{formatFrequency(filtered.centerHz)}</Badge>
            <Badge tone="neutral">{formatWidth(filtered.widthOctaves)}</Badge>
            <Badge tone="ok" title="Onde o impulso filtrado chega, em ms a partir do loopback (t = 0).">
              Pico {filtered.peakMs.toFixed(3)} ms
            </Badge>
          </div>
        )}
      </div>

      <div className="area-chart">
        {errorMessage !== null ? (
          <div className="chart-empty">
            <span className="chart-empty-icon">⚠</span>
            <strong>Não foi possível filtrar a IR</strong>
            <span>{errorMessage}</span>
          </div>
        ) : filtered === null ? (
          <div className="chart-empty">
            <span className="chart-empty-icon">∿</span>
            <strong>{isLoading ? 'Filtrando a IR…' : 'Sem IR filtrada'}</strong>
            <span>Escolha uma captura para ver o impulso numa banda.</span>
          </div>
        ) : (
          <AcousticChart spec={buildFilteredIrChartSpec({ filtered })} />
        )}
      </div>
    </div>
  );
}
