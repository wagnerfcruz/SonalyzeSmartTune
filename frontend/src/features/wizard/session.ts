import type { DspSheetDto, SolveDto } from '../../api/types';

/**
 * What the wizard must not lose when the user leaves the area and comes back: the step it was on, the solution it solved,
 * the sheets the candidates produced and the candidate the user applied (Req. 21.3, 22.7).
 *
 * The state lives at module scope because the wizard is unmounted the moment the user opens another area — the shell
 * switches the whole area, not a tab inside it — and re-solving on every return would throw away the candidate the user
 * applied and the sheet they were reading.
 *
 * The key is the project's identity, and a project that was never saved HAS one: a draft. `projectId` is null until the
 * user saves, so keying on it alone lost the whole session of the ordinary case — a user who reaches the sheet without
 * saving and comes back found the wizard starting over. The draft's identity is stable for the session and is dropped the
 * moment a project is opened or saved, so the next draft starts clean.
 */
export interface WizardSession {
  /** The step index the wizard was on. */
  step: number;
  /** The solution the results screen solved, or null before it ran. */
  solution: SolveDto | null;
  /** The driver's sheet, as the applied candidate produced it. */
  driverSheet: DspSheetDto | null;
  /** The "Ambos" preset's sheet, when the solution has one. */
  bothSheet: DspSheetDto | null;
  /** The candidate the user applied and the confirmation they gave it. */
  applied: { rank: number; confirmed: boolean } | null;
}

const sessions = new Map<string, WizardSession>();

/** The key a project that was never saved is stored under: a draft, stable for the app session. */
export const DraftSessionKey = 'draft';

let draftGeneration = 0;

/**
 * The identity a project's session is stored under: its own id when it has one, the draft's key otherwise. A saved project
 * that is later reopened keeps its own key, so two projects never share a session.
 */
export function sessionKeyOf(projectId: string | null): string {
  return projectId ?? DraftSessionKey;
}

/** The session the project had, or null when the wizard has not run on it in this app session. */
export function readWizardSession(projectId: string | null): WizardSession | null {
  return sessions.get(sessionKeyOf(projectId)) ?? null;
}

/** Records the project's session, so the next mount of the wizard starts where the user left it. */
export function writeWizardSession(projectId: string | null, session: WizardSession): void {
  sessions.set(sessionKeyOf(projectId), session);
}

/**
 * Forgets the project's session. Opening another project calls this for the draft, so a project opened over an unsaved
 * draft never inherits that draft's candidate or sheet.
 */
export function clearWizardSession(projectId: string | null): void {
  sessions.delete(sessionKeyOf(projectId));
}

/**
 * Starts a fresh draft: the next unsaved project gets its own session instead of inheriting the previous draft's solution.
 * Called when a project is opened or saved, which is exactly when the draft it came from stops existing.
 */
export function rotateDraftSession(): void {
  sessions.delete(DraftSessionKey);
  draftGeneration += 1;
}

/**
 * Hands the draft's session to the project it was just saved as, and drops the draft.
 *
 * Saving is the moment the draft stops being a draft: the user who reached the sheet without saving and then saved the
 * project must find the same candidate and the same sheet when they come back. Rotating the draft instead — which is what
 * saving used to do — threw that work away, and the wizard started over on the project that had just been written.
 */
export function promoteDraftSession(projectId: string): void {
  const draft = sessions.get(DraftSessionKey);
  if (draft !== undefined) {
    sessions.set(projectId, draft);
  }
  sessions.delete(DraftSessionKey);
  draftGeneration += 1;
}

/** The draft's generation, so a test can prove the rotation really happened. */
export function draftSessionGeneration(): number {
  return draftGeneration;
}

/** A test's own reset: the store outlives a render, which is the point, so a test clears it explicitly. */
export function resetWizardSessions(): void {
  sessions.clear();
  draftGeneration = 0;
}
