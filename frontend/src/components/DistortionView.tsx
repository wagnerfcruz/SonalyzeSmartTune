import { AcousticChart } from './charts/AcousticChart';
import { Button } from './ui/Button';
import { Badge } from './ui/Badge';
import { buildDistortionChartSpec } from '../charts/distortionSpec';
import type { DistortionDto, DistortionUnits } from '../charts/distortionSpec';

/**
 * The distortion view of the Analisar area (Req. 8.3): fundamental, HD2, HD3, THD and the noise floor, with everything
 * under the floor faded. Presentational only — the payload is fetched by the area, and this component decides nothing
 * about it.
 */
export function DistortionView({
  distortion,
  units,
  unavailableReason,
  isLoading,
  onUnitsChange
}: {
  distortion: DistortionDto | null;
  units: DistortionUnits;
  /** Set when the capture cannot carry a distortion analysis (Req. 8.4). */
  unavailableReason: string | null;
  isLoading: boolean;
  onUnitsChange: (units: DistortionUnits) => void;
}) {
  if (unavailableReason !== null) {
    return (
      <div className="chart-empty">
        <span className="chart-empty-icon">⚠</span>
        <strong>Distorção indisponível</strong>
        <span>{unavailableReason}</span>
      </div>
    );
  }

  if (distortion === null) {
    return (
      <div className="chart-empty">
        <span className="chart-empty-icon">∿</span>
        <strong>{isLoading ? 'Lendo a distorção…' : 'Sem distorção nesta captura'}</strong>
        <span>
          {isLoading
            ? 'Consultando a análise gravada com a captura.'
            : 'Escolha uma captura nativa na lista ao lado para ver a distorção.'}
        </span>
      </div>
    );
  }

  const spec = buildDistortionChartSpec({ distortion, units });
  const hd2 = distortion.harmonics['2'];
  const hd3 = distortion.harmonics['3'];

  return (
    <div className="distortion-view">
      <div className="area-toolbar">
        <div className="segmented">
          <Button variant={units === 'percent' ? 'primary' : 'ghost'} onClick={() => onUnitsChange('percent')}>
            %
          </Button>
          <Button variant={units === 'db' ? 'primary' : 'ghost'} onClick={() => onUnitsChange('db')}>
            dB
          </Button>
        </div>
        <div className="inline-row">
          {hd2 !== undefined && <Badge tone="info">HD2</Badge>}
          {hd3 !== undefined && <Badge tone="info">HD3</Badge>}
          {distortion.unreliableOrders.length > 0 && (
            <Badge tone="warn" title="Ordens que a análise não conseguiu isolar; elas não são desenhadas.">
              HD{distortion.unreliableOrders.join('/HD')} não isolada(s)
            </Badge>
          )}
        </div>
      </div>

      <div className="area-chart">
        <AcousticChart spec={spec} />
      </div>

      {distortion.warnings.length > 0 && (
        <ul className="trace-warnings">
          {distortion.warnings.map((warning, index) => (
            <li key={index}>⚠️ {warning}</li>
          ))}
        </ul>
      )}
    </div>
  );
}
