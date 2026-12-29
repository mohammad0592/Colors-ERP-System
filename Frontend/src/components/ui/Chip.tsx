import type { ReactElement } from 'react';

/** One of a few choices side by side, with how many there are of it when that is known. */
export function Chip({
  label,
  count,
  active,
  tone = 'normal',
  onClick,
}: {
  label: string;
  count?: number | undefined;
  active: boolean;
  tone?: 'normal' | 'warn';
  onClick: () => void;
}): ReactElement {
  return (
    <button
      type="button"
      aria-pressed={active}
      onClick={onClick}
      className={[
        'min-h-9 rounded-full border px-4 text-sm font-medium whitespace-nowrap transition-colors',
        active
          ? 'border-brand-600 bg-brand-50 text-brand-700'
          : tone === 'warn'
            ? 'border-warn/40 bg-warn-soft text-warn'
            : 'border-line text-ink-soft hover:border-brand-200 hover:bg-brand-50',
      ].join(' ')}
    >
      {count === undefined ? label : `${label} (${String(count)})`}
    </button>
  );
}
