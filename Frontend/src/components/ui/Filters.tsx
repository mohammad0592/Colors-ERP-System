import { useEffect, useState, type ReactElement, type ReactNode } from 'react';
import { useDebouncedValue } from '../../hooks/useDebouncedValue';
import { useTranslation } from '../../hooks/useTranslation';

/**
 * The filters above a list (specification section 19.78): the search box, the choices, and
 * one way to take them all off.
 *
 * On a phone the choices are behind a button, which says how many are on. Six boxes would
 * otherwise push the list itself off the screen.
 */
export function FilterBar({
  search,
  children,
  active,
  onClear,
}: {
  search: ReactNode;
  children?: ReactNode;
  /** How many filters are on, the search box among them. */
  active: number;
  onClear: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);

  return (
    <div className="mb-4 grid grid-cols-2 gap-2 lg:flex lg:flex-wrap lg:items-center">
      <div className="col-span-2 lg:min-w-64 lg:flex-1">{search}</div>
      {children !== undefined && (
        <button
          type="button"
          aria-expanded={open}
          className="min-h-touch rounded-control border border-line px-4 text-sm font-semibold text-ink-soft lg:hidden"
          onClick={() => {
            setOpen((now) => !now);
          }}
        >
          {active === 0
            ? t('filter.filters')
            : `${t('filter.filters')} (${String(active)})`}
        </button>
      )}
      {active > 0 && (
        <button
          type="button"
          className="min-h-touch px-2 text-sm font-medium text-brand-700 hover:underline lg:order-last"
          onClick={onClear}
        >
          {t('filter.clear')}
        </button>
      )}
      {children !== undefined && (
        <div className={open ? 'contents' : 'hidden lg:contents'}>{children}</div>
      )}
    </div>
  );
}

/**
 * A search box that asks once the typing stops.
 *
 * It keeps its own text while it is typed in: put into the address letter by letter, the box
 * would show each letter only after the page had caught up with it.
 */
export function SearchBox({
  value,
  placeholder,
  onChange,
}: {
  value: string;
  placeholder: string;
  onChange: (value: string) => void;
}): ReactElement {
  const [text, setText] = useState(value);
  const settled = useDebouncedValue(text).trim();

  useEffect(() => {
    if (settled !== value) {
      onChange(settled);
    }
  }, [settled, value, onChange]);

  return (
    <input
      type="search"
      className="min-h-touch w-full rounded-control border border-line bg-surface px-3 text-base text-ink placeholder:text-ink-muted"
      placeholder={placeholder}
      aria-label={placeholder}
      autoComplete="off"
      value={text}
      onChange={(event) => {
        setText(event.target.value);
      }}
    />
  );
}

export interface FilterOption {
  value: string;
  label: string;
}

/** One choice, its first option being no filter. It is marked while it is filtering. */
export function FilterSelect({
  label,
  every,
  value,
  options,
  onChange,
}: {
  label: string;
  every: string;
  value: string;
  options: FilterOption[];
  onChange: (value: string) => void;
}): ReactElement {
  // What is chosen stays on the list while the choices load or when it is no longer one of
  // them, or the box would say "every" while still filtering.
  const listed =
    value === '' || options.some((option) => option.value === value)
      ? options
      : [{ value, label: '…' }, ...options];

  return (
    <select
      aria-label={label}
      className={`min-h-touch w-full min-w-0 rounded-control border px-3 text-sm font-medium lg:w-auto lg:max-w-56 ${value === '' ? 'border-line bg-surface text-ink-soft' : 'border-brand-600 bg-brand-50 text-brand-700'}`}
      value={value}
      onChange={(event) => {
        onChange(event.target.value);
      }}
    >
      <option value="">{every}</option>
      {listed.map((option) => (
        <option key={option.value} value={option.value}>
          {option.label}
        </option>
      ))}
    </select>
  );
}
