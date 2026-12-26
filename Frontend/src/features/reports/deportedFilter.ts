import type { DeportedMark } from './api';

/** Which reports to list, by whether they have been deported (specification section 19.73). */
export type DeportedFilter = 'all' | 'notDeported' | 'deported';

export function matches(mark: DeportedMark, filter: DeportedFilter): boolean {
  return filter === 'all' || (mark.deportedAt !== null) === (filter === 'deported');
}
