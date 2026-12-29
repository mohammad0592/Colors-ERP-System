import { formatDate, isoDay, monthName } from './dates';

/**
 * The days a list is narrowed to (specification section 19.78): one day, a week, a month, a
 * year, any two days, or no limit.
 *
 * It is kept in the page's address as text ("month.2026-12"), so opening a label's history
 * and coming back finds the same month, and a link to it can be sent to somebody.
 */
export type Grain = 'all' | 'day' | 'week' | 'month' | 'year' | 'range';

export interface Period {
  grain: Grain;
  /** The first and last day, both included. Null is no limit at that end. */
  from: string | null;
  to: string | null;
}

export const ALL_TIME: Period = { grain: 'all', from: null, to: null };

const DAY = /^\d{4}-\d{2}-\d{2}$/;

function parts(day: string): [year: number, monthIndex: number, date: number] {
  return [Number(day.slice(0, 4)), Number(day.slice(5, 7)) - 1, Number(day.slice(8, 10))];
}

/** A day that exists: "2026-02-31" is one a person can type into an address, not a day. */
function isDay(text: string | undefined): text is string {
  return (
    text !== undefined && DAY.test(text) && isoDay(new Date(...parts(text))) === text
  );
}

/** The whole day, week, month or year that a day falls in. A week starts on Sunday. */
export function periodAround(grain: Grain, day: string): Period {
  const [year, month, date] = parts(day);
  switch (grain) {
    case 'all':
      return ALL_TIME;
    case 'day':
      return { grain, from: day, to: day };
    case 'week': {
      const sunday = date - new Date(year, month, date).getDay();
      return {
        grain,
        from: isoDay(new Date(year, month, sunday)),
        to: isoDay(new Date(year, month, sunday + 6)),
      };
    }
    case 'month':
      return {
        grain,
        from: isoDay(new Date(year, month, 1)),
        to: isoDay(new Date(year, month + 1, 0)),
      };
    case 'year':
      return {
        grain,
        from: isoDay(new Date(year, 0, 1)),
        to: isoDay(new Date(year, 11, 31)),
      };
    case 'range':
      return { grain, from: day, to: day };
  }
}

/** Two days in either order. Typed the wrong way round they still mean the days between. */
export function rangeOf(from: string | null, to: string | null): Period {
  return from !== null && to !== null && from > to
    ? { grain: 'range', from: to, to: from }
    : { grain: 'range', from, to };
}

export function periodText(period: Period): string {
  const { grain, from, to } = period;
  switch (grain) {
    case 'all':
      return '';
    case 'range':
      return `range.${from ?? ''}.${to ?? ''}`;
    case 'month':
      return `month.${(from ?? '').slice(0, 7)}`;
    case 'year':
      return `year.${(from ?? '').slice(0, 4)}`;
    default:
      return `${grain}.${from ?? ''}`;
  }
}

/** Read back from an address. Anything that is not a period is no limit, never an error. */
export function parsePeriod(text: string): Period {
  const [grain, first, second] = text.split('.');
  switch (grain) {
    case 'day':
    case 'week':
      return isDay(first) ? periodAround(grain, first) : ALL_TIME;
    case 'month':
      return isDay(`${first ?? ''}-01`)
        ? periodAround('month', `${first ?? ''}-01`)
        : ALL_TIME;
    case 'year':
      return isDay(`${first ?? ''}-01-01`)
        ? periodAround('year', `${first ?? ''}-01-01`)
        : ALL_TIME;
    case 'range':
      return rangeOf(isDay(first) ? first : null, isDay(second) ? second : null);
    default:
      return ALL_TIME;
  }
}

/** The period before (-1) or after (1). There is none beside "all time" or two chosen days. */
export function stepPeriod(period: Period, by: 1 | -1): Period {
  const { grain, from } = period;
  if (from === null || grain === 'all' || grain === 'range') {
    return period;
  }
  const [year, month, date] = parts(from);
  const beside = {
    day: new Date(year, month, date + by),
    week: new Date(year, month, date + 7 * by),
    month: new Date(year, month + by, 1),
    year: new Date(year + by, 0, 1),
  }[grain];
  return periodAround(grain, isoDay(beside));
}

/** Whether a day is in it. */
export function includes(period: Period, day: string): boolean {
  return (
    (period.from === null || period.from <= day) &&
    (period.to === null || day <= period.to)
  );
}

/** "December 2026", "2026", "29/12/2026" or "27/12/2026 – 02/01/2027". Empty for all time. */
export function periodName(period: Period, language: 'en' | 'ar'): string {
  const { grain, from, to } = period;
  if (grain === 'month' && from !== null) return monthName(from, language);
  if (grain === 'year' && from !== null) return from.slice(0, 4);
  if (from === null && to === null) return '';
  if (from === to && from !== null) return formatDate(from);
  return `${from === null ? '…' : formatDate(from)} – ${to === null ? '…' : formatDate(to)}`;
}
