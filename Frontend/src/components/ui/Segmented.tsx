import type { ReactElement } from 'react';

/** A few choices joined in one control, one of them always chosen. */
export function Segmented<T extends string>({
  label,
  value,
  options,
  onChange,
}: {
  label: string;
  value: T;
  options: { value: T; label: string }[];
  onChange: (value: T) => void;
}): ReactElement {
  return (
    <div
      role="group"
      aria-label={label}
      className="no-scrollbar flex max-w-full overflow-x-auto rounded-control border border-line bg-surface p-1"
    >
      {options.map((option) => (
        <button
          key={option.value}
          type="button"
          aria-pressed={option.value === value}
          className={[
            'min-h-9 grow rounded-[7px] px-2 text-xs font-semibold whitespace-nowrap transition-colors sm:px-3.5 sm:text-sm',
            option.value === value
              ? 'bg-brand-600 text-white'
              : 'text-ink-soft hover:bg-canvas hover:text-ink',
          ].join(' ')}
          onClick={() => {
            onChange(option.value);
          }}
        >
          {option.label}
        </button>
      ))}
    </div>
  );
}
