import type { CSSProperties, ReactNode } from 'react';
import './ui.css';

/** Button variants. `primary` is the one main action of a screen (Req. 7.2); use it at most once per screen. */
export type ButtonVariant = 'primary' | 'secondary' | 'ghost';

/**
 * The app's button. It carries no layout of its own beyond the padding the variant implies, so a screen can place it
 * where it needs. `title` is the place for the explanation in Portuguese, not the label.
 */
export function Button({
  children,
  onClick,
  variant = 'secondary',
  disabled = false,
  title,
  type = 'button',
  style,
}: {
  children: ReactNode;
  onClick?: () => void;
  variant?: ButtonVariant;
  disabled?: boolean;
  /** Explanation in Portuguese, shown on hover. */
  title?: string;
  type?: 'button' | 'submit';
  style?: CSSProperties;
}) {
  return (
    <button
      type={type}
      className={`ui-button ui-button-${variant}`}
      onClick={onClick}
      disabled={disabled}
      title={title}
      style={style}
    >
      {children}
    </button>
  );
}
