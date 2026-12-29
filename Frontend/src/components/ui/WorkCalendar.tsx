import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { isoDay, monthName, weekdayName } from '../../lib/dates';
import { Icon } from './Icon';

/**
 * A month to pick a day from, with only some of its days there to pick (specification
 * section 19.73).
 *
 * Not the browser's own date box: that offers every day of the year alike, and a day the
 * factory stood still opens an empty report. Here a day with nothing behind it cannot be
 * pressed, and the arrows step over a month with none.
 */
export function WorkCalendar({
  days,
  chosen,
  onChoose,
}: {
  /** The days that can be picked, "yyyy-mm-dd", each true once nothing on it is left to do. */
  days: Map<string, boolean>;
  chosen: string | null;
  onChoose: (day: string) => void;
}): ReactElement {
  const { t, language } = useTranslation();
  // A month turned to stays until another day is picked; then the calendar goes to that day.
  const [turned, setTurned] = useState<{ from: string | null; month: string } | null>(
    null,
  );

  const months = [...new Set([...days.keys()].map((day) => day.slice(0, 7)))]
    .sort()
    .reverse();
  const wanted = turned?.from === chosen ? turned.month : chosen?.slice(0, 7);
  const month =
    wanted !== undefined && months.includes(wanted) ? wanted : (months[0] ?? wanted);
  if (month === undefined) {
    return <></>;
  }

  const at = months.indexOf(month);
  const older = at === -1 ? undefined : months[at + 1];
  const newer = months[at - 1];
  const turnTo = (to: string | undefined): void => {
    if (to !== undefined) setTurned({ from: chosen, month: to });
  };

  const year = Number(month.slice(0, 4));
  const monthIndex = Number(month.slice(5, 7)) - 1;
  const before = new Date(year, monthIndex, 1).getDay();
  const length = new Date(year, monthIndex + 1, 0).getDate();
  const cells = Array.from({ length }, (_, index) =>
    isoDay(new Date(year, monthIndex, index + 1)),
  );

  return (
    <div>
      <div className="mb-2 flex items-center gap-2">
        <Turn
          label={t('calendar.older')}
          icon="chevronLeft"
          disabled={older === undefined}
          onClick={() => {
            turnTo(older);
          }}
        />
        <select
          aria-label={t('monthlyRpt.month')}
          className="min-h-touch min-w-0 flex-1 rounded-control border border-line bg-surface px-2 text-center text-sm font-semibold text-ink"
          value={month}
          onChange={(event) => {
            turnTo(event.target.value);
          }}
        >
          {(months.length === 0 ? [month] : months).map((each) => (
            <option key={each} value={each}>
              {monthName(each, language)}
            </option>
          ))}
        </select>
        <Turn
          label={t('calendar.newer')}
          icon="chevronRight"
          disabled={newer === undefined}
          onClick={() => {
            turnTo(newer);
          }}
        />
      </div>

      <div className="grid grid-cols-7 gap-1 text-center">
        {[0, 1, 2, 3, 4, 5, 6].map((weekday) => (
          <span key={weekday} className="py-1 text-xs font-semibold text-ink-muted">
            {/* The second of August 2026 was a Sunday. */}
            {weekdayName(`2026-08-0${String(weekday + 2)}`, language, 'short')}
          </span>
        ))}
        {cells.map((day, index) => {
          const done = days.get(day);
          const isChosen = day === chosen;
          return (
            <button
              key={day}
              type="button"
              disabled={done === undefined}
              aria-label={`${weekdayName(day, language)} ${day.slice(8)}/${day.slice(5, 7)}/${day.slice(0, 4)}`}
              aria-pressed={isChosen}
              style={index === 0 ? { gridColumnStart: before + 1 } : undefined}
              className={[
                'flex h-10 flex-col items-center justify-center rounded-control text-sm tabular-nums',
                isChosen
                  ? 'bg-brand-600 font-bold text-white'
                  : done === undefined
                    ? 'text-ink-muted opacity-60'
                    : 'bg-brand-50 font-semibold text-brand-700 hover:bg-brand-100',
              ].join(' ')}
              onClick={() => {
                onChoose(day);
              }}
            >
              {Number(day.slice(8))}
              {done !== undefined && (
                <span
                  aria-hidden="true"
                  className={`size-1.5 rounded-full ${done ? 'bg-ok' : 'bg-warn'}`}
                />
              )}
            </button>
          );
        })}
      </div>
    </div>
  );
}

export function Turn({
  label,
  icon,
  disabled,
  onClick,
}: {
  label: string;
  icon: string;
  disabled: boolean;
  onClick: () => void;
}): ReactElement {
  return (
    <button
      type="button"
      aria-label={label}
      disabled={disabled}
      onClick={onClick}
      className="flex size-touch shrink-0 items-center justify-center rounded-control border border-line text-ink-soft hover:bg-canvas disabled:opacity-40"
    >
      <Icon name={icon} className="size-5 rtl:-scale-x-100" />
    </button>
  );
}
