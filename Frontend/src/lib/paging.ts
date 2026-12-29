/**
 * Lists that are read a page at a time (specification section 19.41), mirroring
 * `Page<T>` and `PageRequest` in Colors.Application.Common.Models.
 */

/** Rows the screens ask for at once: a screen's worth, with a little to spare. */
export const PAGE_SIZE = 30;

/**
 * One page. `next` is the cursor for the page after it, or null when this page ends the
 * list. `total` counts every row the filters match, not just the ones loaded — so a count
 * on screen never depends on how far somebody has scrolled.
 */
export interface Page<T> {
  items: T[];
  next: string | null;
  total: number;
}

type QueryValue = string | number | boolean | null | undefined;

/**
 * A list's filters as a query string. A filter that is empty, null or undefined is left out
 * rather than sent blank, so "no filter" is never read as "filter on nothing".
 */
export function query(filters: Record<string, QueryValue>): string {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(filters)) {
    if (value !== null && value !== undefined && value !== '') {
      params.set(key, String(value));
    }
  }
  return params.toString();
}

/** The query string for one page: the filters, then where to start and how many. */
export function pageQuery(
  filters: Record<string, QueryValue>,
  after: string | null,
  size: number = PAGE_SIZE,
): string {
  return query({ ...filters, after, size });
}
