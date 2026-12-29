import type { ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { monthName, today as todayIso } from '../../lib/dates';
import type { TranslationKey } from '../../lib/i18n/en';
import {
  includes,
  periodAround,
  periodName,
  rangeOf,
  stepPeriod,
  type Grain,
  type Period,
} from '../../lib/period';
import { Chip } from './Chip';
import { Turn } from './WorkCalendar';

const GRAINS: { grain: Grain; label: TranslationKey }[] = [
  { grain: 'all', label: 'period.all' },
  { grain: 'day', label: 'period.day' },
  { grain: 'week', label: 'period.week' },
  { grain: 'month', label: 'period.month' },
  { grain: 'year', label: 'period.year' },
  { grain: 'range', label: 'period.range' },
];

/**
 * Which days to show (specification section 19.78): how long, then which one, with arrows to
 * the one before and after. Nothing after today can be reached, since nothing is there.
 */
export function PeriodPicker({
  period,
  firstYear,
  onChange,
}: {
  period: Period;
  /** The year the records begin, so no empty year before it is offered. */
  firstYear?: number | null | undefined;
  onChange: (period: Period) => void;
}): ReactElement {
  const { t, language } = useTranslation();
  const today = todayIso();
  const { grain, from, to } = period;
  const steps = grain !== 'all' && grain !== 'range';
  const next = stepPeriod(period, 1);

  const thisYear = Number(today.slice(0, 4));
  const chosenYear = from === null ? thisYear : Number(from.slice(0, 4));
  const oldest = Math.min(firstYear ?? thisYear, chosenYear);
  const newest = Math.max(thisYear, chosenYear);
  const years = Array.from({ length: newest - oldest + 1 }, (_, i) => String(newest - i));

  function choose(next: Grain): void {
    // From a month long past to its year, but from this month to this year. The one already
    // chosen, pressed again, comes back to today.
    const day = from === null || next === grain || includes(period, today) ? today : from;
    onChange(periodAround(next, day));
  }

  /** The month of a year, or the latest there is of it. */
  function goTo(year: string, month: string): void {
    const day = `${year}-${month}-01`;
    onChange(periodAround(grain, day > today ? today : day));
  }

  const box =
    'min-h-touch min-w-0 rounded-control border border-line bg-surface px-2 text-sm font-semibold text-ink';

  return (
    <section
      aria-label={t('period.title')}
      className="mb-4 flex flex-wrap items-center gap-x-4 gap-y-3"
    >
      <div className="flex flex-wrap gap-2">
        {GRAINS.map((each) => (
          <Chip
            key={each.grain}
            label={t(each.label)}
            active={grain === each.grain}
            onClick={() => {
              choose(each.grain);
            }}
          />
        ))}
      </div>

      {steps && (
        <div className="flex items-center gap-2">
          <Turn
            label={t('period.before')}
            icon="chevronLeft"
            disabled={false}
            onClick={() => {
              onChange(stepPeriod(period, -1));
            }}
          />
          {grain === 'month' && (
            <select
              aria-label={t('period.month')}
              className={box}
              value={(from ?? today).slice(5, 7)}
              onChange={(event) => {
                goTo(String(chosenYear), event.target.value);
              }}
            >
              {Array.from({ length: 12 }, (_, i) => String(i + 1).padStart(2, '0')).map(
                (month) => (
                  <option
                    key={month}
                    value={month}
                    disabled={`${String(chosenYear)}-${month}-01` > today}
                  >
                    {/* The month's name without its year, which has a box of its own. */}
                    {monthName(`2026-${month}`, language).replace(/\s*2026\s*/, '')}
                  </option>
                ),
              )}
            </select>
          )}
          {(grain === 'month' || grain === 'year') && (
            <select
              aria-label={t('period.year')}
              className={box}
              value={String(chosenYear)}
              onChange={(event) => {
                goTo(
                  event.target.value,
                  grain === 'month' ? (from ?? today).slice(5, 7) : '01',
                );
              }}
            >
              {years.map((year) => (
                <option key={year} value={year}>
                  {year}
                </option>
              ))}
            </select>
          )}
          {grain === 'day' && (
            <input
              type="date"
              aria-label={t('period.day')}
              className={box}
              max={today}
              value={from ?? ''}
              onChange={(event) => {
                if (event.target.value !== '') {
                  onChange(periodAround('day', event.target.value));
                }
              }}
            />
          )}
          {grain === 'week' && (
            <span className="text-sm font-semibold text-ink tabular-nums" dir="ltr">
              {periodName(period, language)}
            </span>
          )}
          <Turn
            label={t('period.after')}
            icon="chevronRight"
            disabled={next.from === null || next.from > today}
            onClick={() => {
              onChange(next);
            }}
          />
        </div>
      )}

      {grain === 'range' && (
        <div className="flex flex-wrap items-center gap-2 text-sm text-ink-muted">
          <label className="flex items-center gap-2">
            {t('period.from')}
            <input
              type="date"
              className={box}
              max={to ?? today}
              value={from ?? ''}
              onChange={(event) => {
                onChange(
                  rangeOf(event.target.value === '' ? null : event.target.value, to),
                );
              }}
            />
          </label>
          <label className="flex items-center gap-2">
            {t('period.to')}
            <input
              type="date"
              className={box}
              max={today}
              value={to ?? ''}
              onChange={(event) => {
                onChange(
                  rangeOf(from, event.target.value === '' ? null : event.target.value),
                );
              }}
            />
          </label>
        </div>
      )}
    </section>
  );
}
