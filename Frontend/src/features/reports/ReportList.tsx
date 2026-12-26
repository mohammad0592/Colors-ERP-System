import { Fragment, useEffect, useRef, useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import type { TranslationKey } from '../../lib/i18n/en';
import { formatMoment } from '../shifts/shiftFormat';
import type { DeportedMark } from './api';
import type { DeportedFilter } from './deportedFilter';

const filters: { value: DeportedFilter; label: TranslationKey }[] = [
  { value: 'all', label: 'monthlyRpt.all' },
  { value: 'notDeported', label: 'reports.notDeported' },
  { value: 'deported', label: 'reports.deported' },
];

/** Rows drawn at a time: years of shifts at once would make the screen slow to answer. */
const STEP = 60;

/**
 * The reports there are to read, each with the tick that says it has been deported to the
 * accounting system (specification section 19.73). Pressing a row reads it; the tick is
 * beside it, so a week's reports are marked without opening each one.
 */
export function ReportList({
  rows,
  filter,
  onFilter,
  chosen,
  onChoose,
  onDeport,
  saving,
  error,
}: {
  /** Already filtered, newest first. */
  rows: ({ key: string; name: string } & DeportedMark)[];
  filter: DeportedFilter;
  onFilter: (filter: DeportedFilter) => void;
  chosen: string | null;
  onChoose: (key: string) => void;
  onDeport: (key: string, deported: boolean) => void;
  /** The row whose tick is on its way to the server. */
  saving: string | null;
  error: string | null;
}): ReactElement {
  const { t } = useTranslation();
  const list = useRef<HTMLUListElement | null>(null);
  const [limit, setLimit] = useState(STEP);
  const chosenAt = rows.findIndex((row) => row.key === chosen);
  // A day picked on the calendar may be far down the list; it is drawn all the same.
  const shown = Math.max(limit, chosenAt + 1);

  // Brings it into view inside the list only. The browser's own scrollIntoView would move
  // the whole page with it.
  useEffect(() => {
    const box = list.current;
    const row = box?.querySelector<HTMLElement>('[data-chosen]');
    if (box === null || row === null || row === undefined) {
      return;
    }
    if (row.offsetTop < box.scrollTop) {
      box.scrollTop = row.offsetTop;
    } else if (row.offsetTop + row.offsetHeight > box.scrollTop + box.clientHeight) {
      box.scrollTop = row.offsetTop + row.offsetHeight - box.clientHeight;
    }
  }, [chosen]);

  return (
    <div className="min-w-0">
      <div
        role="group"
        aria-label={t('reports.deported')}
        className="mb-3 flex flex-wrap gap-2"
      >
        {filters.map(({ value, label }) => (
          <button
            key={value}
            type="button"
            aria-pressed={filter === value}
            onClick={() => {
              onFilter(value);
            }}
            className={[
              'min-h-9 rounded-full border px-4 text-sm font-medium transition-colors',
              filter === value
                ? 'border-brand-600 bg-brand-50 text-brand-700'
                : 'border-line text-ink-soft hover:border-brand-200 hover:bg-brand-50',
            ].join(' ')}
          >
            {t(label)}
          </button>
        ))}
      </div>

      {error !== null && (
        <p role="alert" className="mb-3 text-sm font-medium text-bad">
          {error}
        </p>
      )}

      {rows.length === 0 ? (
        <p className="py-6 text-sm text-ink-muted">{t('reports.noneMatch')}</p>
      ) : (
        <ul
          ref={list}
          className="relative max-h-80 overflow-y-auto rounded-control border border-line"
        >
          {rows.slice(0, shown).map((row) => (
            <Row
              key={row.key}
              row={row}
              isChosen={row.key === chosen}
              isSaving={row.key === saving}
              onChoose={onChoose}
              onDeport={onDeport}
            />
          ))}
          {rows.length > shown && (
            <li className="p-2 text-center">
              <button
                type="button"
                className="min-h-9 px-4 text-sm font-medium text-brand-700 hover:underline"
                onClick={() => {
                  setLimit(shown + STEP);
                }}
              >
                {t('list.loadMore')}
              </button>
            </li>
          )}
        </ul>
      )}
    </div>
  );
}

function Row({
  row,
  isChosen,
  isSaving,
  onChoose,
  onDeport,
}: {
  row: { key: string; name: string } & DeportedMark;
  isChosen: boolean;
  isSaving: boolean;
  onChoose: (key: string) => void;
  onDeport: (key: string, deported: boolean) => void;
}): ReactElement {
  const { t } = useTranslation();
  const isDeported = row.deportedAt !== null;
  // A mark already there can always be taken back, on a shift since reopened too.
  const cannotYet = !row.isFinished && !isDeported;

  return (
    <li
      data-chosen={isChosen ? true : undefined}
      className={[
        'flex items-center gap-3 border-b border-line pe-4 last:border-0',
        isChosen ? 'bg-brand-50' : 'hover:bg-canvas',
      ].join(' ')}
    >
      <button
        type="button"
        aria-current={isChosen ? 'true' : undefined}
        className={`min-h-touch min-w-0 flex-1 px-4 py-2 text-start text-sm ${isChosen ? 'font-bold text-brand-700' : 'font-medium text-ink'}`}
        onClick={() => {
          onChoose(row.key);
        }}
      >
        {/* Breaks between its parts on a narrow screen, never inside "Shift A". */}
        {row.name.split(' · ').map((part, index) => (
          <Fragment key={part}>
            {index > 0 && ' '}
            <span className="whitespace-nowrap">
              {index > 0 && '· '}
              {part}
            </span>
          </Fragment>
        ))}
        {row.deportedAt !== null && (
          <span className="block text-xs font-normal text-ink-muted">
            {row.deportedByName ?? '—'} · {formatMoment(row.deportedAt)}
          </span>
        )}
      </button>
      <label
        className={`flex min-h-touch shrink-0 items-center gap-2 text-sm ${cannotYet ? 'text-ink-muted' : 'text-ink-soft'}`}
      >
        <input
          type="checkbox"
          className="size-5 accent-brand-600"
          aria-label={`${t('reports.deported')} — ${row.name}`}
          checked={isDeported}
          disabled={cannotYet || isSaving}
          onChange={(event) => {
            onDeport(row.key, event.target.checked);
          }}
        />
        {cannotYet ? t('reports.notFinished') : t('reports.deported')}
      </label>
    </li>
  );
}
