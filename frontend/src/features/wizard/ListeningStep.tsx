import type { Listening } from '../../api/types';

export function ListeningStep({ value, change }: { value: Listening; change: (value: Listening) => void }) {
  return <fieldset><legend>Bancos para o ajuste</legend>
    <label><input type="radio" checked={value === 'Driver'} onChange={() => change('Driver')} /> Motorista</label>
    <label><input type="radio" checked={value === 'Both'} onChange={() => change('Both')} /> Ambos</label>
    {value === 'Both' && <p>Os pontos pa1 a pa3 do passageiro são opcionais para cada canal.</p>}
  </fieldset>;
}
