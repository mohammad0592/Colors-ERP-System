import type { ReactElement, ReactNode } from 'react';
import { Icon } from './Icon';

/** The figures over a list: two across on a phone, as many as fit elsewhere. */
export function StatRow({
  label,
  children,
}: {
  label: string;
  children: ReactNode;
}): ReactElement {
  return (
    <section
      aria-label={label}
      className="mb-4 grid grid-cols-2 gap-3 sm:grid-cols-[repeat(auto-fit,minmax(10rem,1fr))]"
    >
      {children}
    </section>
  );
}

/**
 * One figure and what it is (specification section 19.79). Where it counts some of the list
 * under it, pressing it shows those — a number somebody wants to see behind is a button.
 */
export function StatCard({
  label,
  value,
  unit,
  hint,
  icon,
  tone = 'normal',
  active,
  onPress,
}: {
  label: string;
  /** Already written as it should be read. */
  value: string;
  unit?: string;
  hint?: string;
  icon?: string;
  /** Something to act on. Always with its icon, never told by the colour alone. */
  tone?: 'normal' | 'warn' | 'bad';
  /** For one that filters: whether it is filtering now. */
  active?: boolean;
  onPress?: () => void;
}): ReactElement {
  const inside = (
    <>
      <span className="flex items-start justify-between gap-2">
        <span className="text-sm font-medium text-ink-soft">{label}</span>
        {icon !== undefined && (
          <span
            className={
              {
                normal: 'text-ink-muted',
                warn: 'text-warn-ink',
                bad: 'text-bad-ink',
              }[tone]
            }
          >
            <Icon name={icon} className="size-5" />
          </span>
        )}
      </span>
      <span className="mt-1 block text-2xl font-bold text-ink">
        {value}
        {unit !== undefined && (
          <span className="text-sm font-semibold text-ink-soft"> {unit}</span>
        )}
        {hint !== undefined && (
          <span className="mt-0.5 block text-xs font-normal text-ink-soft">{hint}</span>
        )}
      </span>
    </>
  );

  if (onPress === undefined) {
    return <div className="card flex flex-col justify-between px-4 py-3">{inside}</div>;
  }
  return (
    <button
      type="button"
      aria-pressed={active}
      // Read as one thing, "Below minimum: 2", rather than word by word.
      aria-label={`${label}: ${value}${unit === undefined ? '' : ` ${unit}`}`}
      className={`card flex flex-col justify-between px-4 py-3 text-start transition-colors ${
        active === true
          ? 'border-brand-600 bg-brand-50 ring-1 ring-brand-600'
          : 'hover:border-brand-400'
      }`}
      onClick={onPress}
    >
      {inside}
    </button>
  );
}
