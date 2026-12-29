import { useEffect, useState, type ReactElement, type ReactNode } from 'react';
import { useDebouncedValue } from '../../hooks/useDebouncedValue';
import { useTranslation } from '../../hooks/useTranslation';
import type { FilterOption } from './filterOption';
import { Icon } from './Icon';

/** A filter that is on: what to call it, and how to take off that one alone. */
export interface AppliedFilter {
  label: string;
  onRemove: () => void;
}

/**
 * The top of a list's panel (specification sections 19.78 and 19.79): the search box, the
 * choices, and what is filtering now.
 *
 * Joined to the list, so it is plain what it filters. Where the panel is narrow the choices
 * are behind a button, or six boxes push the list itself off a phone; what is on is then
 * said under it, each with a cross, since the boxes that would say so are out of sight.
 */
export function FilterBar({
  search,
  children,
  few = false,
  order,
  applied,
  onClear,
}: {
  search: ReactNode;
  children?: ReactNode;
  /** One to three choices, which fit beside the search box instead of under it. */
  few?: boolean;
  /** What puts the list in order. It leaves nothing out, so it is not among the filters. */
  order?: ReactNode;
  applied: AppliedFilter[];
  onClear: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);

  const choices = children !== undefined && (
    <div
      className={`${open ? 'grid' : 'hidden'} order-last w-full grid-cols-2 gap-2 ${
        few
          ? '@2xl:order-none @2xl:flex @2xl:w-auto [&>*]:@2xl:w-36'
          : '@2xl:grid @2xl:grid-cols-[repeat(auto-fit,minmax(7.5rem,1fr))]'
      }`}
    >
      {children}
    </div>
  );

  return (
    <div className="flex flex-col gap-2 border-b border-line p-3">
      <div className="flex flex-wrap items-center gap-2">
        <div className="min-w-0 grow basis-full @2xl:basis-56">{search}</div>
        {few && choices}
        {children !== undefined && (
          <button
            type="button"
            aria-expanded={open}
            className="inline-flex min-h-touch grow items-center justify-center gap-2 rounded-control border border-line px-3 text-sm font-semibold text-ink-soft @2xl:hidden"
            onClick={() => {
              setOpen((now) => !now);
            }}
          >
            <Icon name="filter" className="size-4" />
            {applied.length === 0
              ? t('filter.filters')
              : `${t('filter.filters')} (${String(applied.length)})`}
          </button>
        )}
        {order !== undefined && <div className="grow @2xl:grow-0">{order}</div>}
        {applied.length > 0 && (
          <button
            type="button"
            className="hidden min-h-touch px-2 text-sm font-semibold text-brand-700 hover:underline @2xl:block"
            onClick={onClear}
          >
            {t('filter.clear')}
          </button>
        )}
        {!few && choices}
      </div>

      {applied.length > 0 && (
        <ul aria-label={t('filter.applied')} className="flex flex-wrap gap-2 @2xl:hidden">
          {applied.map((filter) => (
            <li key={filter.label}>
              <button
                type="button"
                aria-label={`${t('filter.remove')}: ${filter.label}`}
                className="inline-flex min-h-9 items-center gap-1.5 rounded-full bg-brand-100 px-3 text-sm font-medium text-brand-800"
                onClick={filter.onRemove}
              >
                {filter.label}
                <Icon name="close" className="size-3.5" />
              </button>
            </li>
          ))}
          {/* The same as the one beside the boxes, which has no room there on a phone. */}
          <li>
            <button
              type="button"
              className="min-h-9 px-2 text-sm font-semibold text-brand-700 hover:underline"
              onClick={onClear}
            >
              {t('filter.clear')}
            </button>
          </li>
        </ul>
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
    <div className="relative">
      <span className="pointer-events-none absolute inset-y-0 start-3 grid place-items-center text-ink-soft">
        <Icon name="search" className="size-4" />
      </span>
      <input
        type="search"
        className="min-h-touch w-full rounded-control border border-line bg-surface ps-9 pe-3 text-base text-ink placeholder:text-ink-soft"
        placeholder={placeholder}
        aria-label={placeholder}
        autoComplete="off"
        value={text}
        onChange={(event) => {
          setText(event.target.value);
        }}
      />
    </div>
  );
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
      className={`min-h-touch w-full min-w-0 rounded-control border px-3 text-sm font-medium ${value === '' ? 'border-line bg-surface text-ink-soft' : 'border-brand-600 bg-brand-50 text-brand-700'}`}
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
