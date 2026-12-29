/**
 * The day, written the way the API writes it.
 *
 * One function, in one place, because the two screens that needed it had each written
 * their own and the two did not agree. The shift screen read the clock on the wall; the
 * reports screen read UTC. In this factory that is a three-hour difference, so between
 * midnight and three in the morning they named different days.
 *
 * That is not a corner case here. It is the night shift.
 */

/**
 * A `Date` as the `yyyy-mm-dd` that date inputs and the API both use.
 *
 * Deliberately built from the local parts rather than `toISOString()`. `toISOString`
 * converts to UTC first, so at 01:00 in a UTC+3 country it reports yesterday — the
 * screen would ask for the wrong day and show a report that looked merely empty.
 */
export function isoDay(date: Date): string {
  const year = String(date.getFullYear());
  const month = String(date.getMonth() + 1).padStart(2, '0');
  const day = String(date.getDate()).padStart(2, '0');
  return `${year}-${month}-${day}`;
}

/** Today, on the clock the worker is looking at. */
export function today(): string {
  return isoDay(new Date());
}

/** "2026-08-03" to "03/08/2026". Never uses the browser's locale: the order matters. */
export function formatDate(isoDate: string): string {
  const parts = isoDate.split('-');
  if (parts.length !== 3) {
    return isoDate;
  }
  return `${parts[2] ?? ''}/${parts[1] ?? ''}/${parts[0] ?? ''}`;
}

/**
 * The names of days and months in the language on the screen. The numbers stay 0–9 in
 * Arabic too, as they are everywhere else in the system.
 */
const locales = { en: 'en-GB', ar: 'ar-u-nu-latn' } as const;

/** "Sunday", for a "2026-12-27". */
export function weekdayName(
  isoDate: string,
  language: keyof typeof locales,
  width: 'long' | 'short' = 'long',
): string {
  // With a time and no zone it is read as this clock's midnight. A bare date is read as
  // UTC, which west of Greenwich is the day before.
  return new Date(`${isoDate}T00:00:00`).toLocaleDateString(locales[language], {
    weekday: width,
  });
}

/** "December 2026", for a "2026-12" or any day in it. */
export function monthName(isoMonth: string, language: keyof typeof locales): string {
  return new Date(`${isoMonth.slice(0, 7)}-01T00:00:00`).toLocaleDateString(
    locales[language],
    { month: 'long', year: 'numeric' },
  );
}
