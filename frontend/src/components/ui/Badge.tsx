import type { ReactNode } from 'react';
import './ui.css';

/** Badge tones: `ok`/`warn`/`fail` carry a verdict, `info`/`neutral` carry none. */
export type BadgeTone = 'ok' | 'warn' | 'fail' | 'info' | 'neutral';

/** A short status chip, e.g. the status of a device fact or a quality verdict. */
export function Badge({
  children,
  tone = 'neutral',
  title,
}: {
  children: ReactNode;
  tone?: BadgeTone;
  /** Explanation in Portuguese, shown on hover. */
  title?: string;
}) {
  return (
    <span className={`ui-badge ui-badge-${tone}`} title={title}>
      {children}
    </span>
  );
}
