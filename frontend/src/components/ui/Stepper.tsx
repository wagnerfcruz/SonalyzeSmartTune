import './ui.css';

/** One step of a guided flow: a stable id and its label in Portuguese. */
export interface StepperStep {
  id: string;
  label: string;
}

/**
 * The progress of a guided flow. A completed step is marked, the current one is highlighted; clicking a step moves to
 * it when `onSelect` is given.
 */
export function Stepper({
  steps,
  currentId,
  completedIds = [],
  onSelect,
}: {
  steps: StepperStep[];
  currentId: string;
  completedIds?: string[];
  onSelect?: (id: string) => void;
}) {
  return (
    <ol className="ui-stepper">
      {steps.map((step, index) => {
        const current = step.id === currentId;
        const done = completedIds.includes(step.id);
        const state = current ? 'current' : done ? 'done' : 'pending';
        return (
          <li key={step.id} className={`ui-step ui-step-${state}`}>
            <button
              type="button"
              className="ui-step-button"
              onClick={onSelect ? () => onSelect(step.id) : undefined}
              disabled={onSelect === undefined}
            >
              <span className="ui-step-index">{done ? '✓' : index + 1}</span>
              <span className="ui-step-label">{step.label}</span>
            </button>
          </li>
        );
      })}
    </ol>
  );
}
