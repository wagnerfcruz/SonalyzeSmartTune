import { useState } from 'react';
import type { CSSProperties, ReactNode } from 'react';
import './ui.css';

/**
 * A section of a screen. `collapsible` folds it away, which is where secondary options belong (Req. 7.2): the primary
 * path stays visible and the rest is one click away.
 */
export function Card({
  title,
  children,
  collapsible = false,
  defaultCollapsed = false,
  actions,
  style,
}: {
  title: string;
  children: ReactNode;
  collapsible?: boolean;
  defaultCollapsed?: boolean;
  /** Controls shown beside the title, e.g. a status badge. */
  actions?: ReactNode;
  style?: CSSProperties;
}) {
  const [collapsed, setCollapsed] = useState(defaultCollapsed);
  const folded = collapsible && collapsed;

  return (
    <section className="ui-card" style={style}>
      <header className="ui-card-header">
        <h3 className="ui-card-title">
          {collapsible ? (
            <button
              type="button"
              className="ui-card-toggle"
              onClick={() => setCollapsed((value) => !value)}
              aria-expanded={!folded}
              title={folded ? `Expandir ${title}` : `Recolher ${title}`}
            >
              <span className="ui-card-chevron">{folded ? '▸' : '▾'}</span>
              {title}
            </button>
          ) : (
            title
          )}
        </h3>
        {actions !== undefined && <div className="ui-card-actions">{actions}</div>}
      </header>
      {!folded && <div className="ui-card-body">{children}</div>}
    </section>
  );
}
