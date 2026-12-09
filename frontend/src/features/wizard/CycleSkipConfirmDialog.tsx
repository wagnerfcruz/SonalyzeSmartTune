import { Button } from '../../components/ui/Button';
import { cycleSkipExplanation } from './results';
import type { SubCandidateView } from './results';

/**
 * The confirmation a Salto_de_Ciclo candidate needs before it is applied (Req. 21.3). It explains the skip — how many
 * cycles, and whether the sub ends up late or early — and only the explicit "Aplicar mesmo assim" applies it; the
 * default action is to go back to the better-classified candidates.
 */
export function CycleSkipConfirmDialog({
  candidate,
  busy,
  confirm,
  cancel
}: {
  candidate: SubCandidateView;
  busy: boolean;
  /** The user accepted the skip; the candidate is applied with the confirmation. */
  confirm: () => void;
  /** The user backed out; nothing is applied. */
  cancel: () => void;
}) {
  return (
    <div className="wizard-dialog-backdrop" role="presentation">
      <div className="wizard-dialog" role="dialog" aria-modal="true" aria-labelledby="cycle-skip-title"
        aria-describedby="cycle-skip-body">
        <h3 id="cycle-skip-title">Salto de ciclo no sub</h3>
        <p id="cycle-skip-body">{cycleSkipExplanation(candidate)}</p>
        {candidate.skipMessages.length > 0 && (
          <ul className="wizard-dialog-notes">
            {candidate.skipMessages.map((message, index) => <li key={index}>{message}</li>)}
          </ul>
        )}
        <div className="wizard-dialog-actions">
          <Button variant="primary" disabled={busy} onClick={confirm}>Aplicar mesmo assim</Button>
          <Button variant="ghost" disabled={busy} onClick={cancel}>Voltar aos candidatos</Button>
        </div>
      </div>
    </div>
  );
}