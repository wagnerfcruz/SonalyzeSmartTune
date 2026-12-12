import { AudioInterfaceGuideCard } from '../../components/AudioInterfaceGuideCard';
import { passengerPoints, pointDescriptions } from './pointDescriptions';
import type { PointId } from './pointDescriptions';

// Top view, with the listener facing the windshield.
const driverMap: PointId[] = ['p2', 'p1', 'p6', 'p3', 'p5', 'p7', 'p4', 'p9', 'p8'];

export function MicrophoneGuide({ point, busy }: { point: PointId; busy: boolean }) {
  const passenger = point.startsWith('pa');
  return <div className="mic-guide">
    <div className="mic-guide-map" aria-hidden="true">
      <span>↑ Para-brisa</span>
      <div className="mic-guide-head">
        {(passenger ? passengerPoints : driverMap).map(id =>
          <span key={id} className="mic-guide-point" data-current={id === point}
            data-highlight={id === point && !busy}>{id}</span>)}
      </div>
      <span>{passenger ? 'Passageiro' : 'Motorista'} · vista de cima</span>
    </div>
    <div className="mic-guide-copy">
      <strong>Posição do microfone</strong>
      <p>{pointDescriptions[point]} Mantenha o microfone parado durante a medição.</p>
      <details><summary>Por que medir aqui?</summary>
        <p>O alto-falante toca uma sequência de frequências e o microfone registra o que chega
          a este ponto. Ao medir cada via nas mesmas posições, o SmartTune pode prever como
          elas vão soar juntas ao redor da cabeça.</p>
      </details>
      <AudioInterfaceGuideCard />
    </div>
  </div>;
}
