import type { Car, Channel, Role, Side } from '../../api/types';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';

export const roleLabels: Record<Role, string> = { Tweeter: 'Tweeter', Midrange: 'Médio', Midbass: 'Midbass', Subwoofer: 'Subwoofer', Rear: 'Porta traseira' };
export function TopologyStep({ car, change }: { car: Car; change: (car: Car) => void }) {
  const replace = (channel: Channel, patch: Partial<Channel>) =>
    change({ ...car, channels: car.channels.map(ch => ch === channel ? { ...ch, ...patch } : ch) });
  const add = () => {
    const dspOutput = Math.max(0, ...car.channels.map(ch => ch.dspOutput)) + 1;
    change({ ...car, channels: [...car.channels, {
      channelId: crypto.randomUUID(), dspOutput, displayName: 'Canal ' + dspOutput,
      role: 'Midbass', side: 'Left', tapeDistanceCm: null,
    }] });
  };
  return <>
    {car.channels.map(ch => <Card key={ch.channelId} title={ch.displayName || 'Canal'}>
      <div className="wizard-fields">
        <label>Nome do canal<input required value={ch.displayName} onChange={e => replace(ch, { displayName: e.target.value })} /></label>
        <label>Saída do DSP<input type="number" required min="1" value={ch.dspOutput || ''} onChange={e => replace(ch, { dspOutput: Number(e.target.value) })} /></label>
        <label>Via<select value={ch.role} onChange={e => replace(ch, { role: e.target.value as Role })}>
          {Object.entries(roleLabels).map(([id, label]) => <option value={id} key={id}>{label}</option>)}
        </select></label>
        <label>Lado<select value={ch.side} onChange={e => replace(ch, { side: e.target.value as Side })}>
          <option value="Left">Esquerdo</option><option value="Right">Direito</option><option value="Mono">Mono</option>
        </select></label>
        <label>Distância de trena (cm)<input type="number" step="any" min="0.01" value={ch.tapeDistanceCm ?? ''}
          onChange={e => replace(ch, { tapeDistanceCm: e.target.value === '' ? null : Number(e.target.value) })} /></label>
        <Button variant="ghost" onClick={() => change({ ...car, channels: car.channels.filter(c => c !== ch) })}>Remover canal</Button>
      </div>
    </Card>)}
    <Button onClick={add}>Adicionar canal</Button>
  </>;
}
