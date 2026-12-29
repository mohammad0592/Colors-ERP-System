import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';

export interface UrlFilters<K extends string> {
  /** What each filter is set to; empty when it is not. */
  values: Record<K, string>;
  /** Changes some and leaves the rest. Empty takes one off. */
  set: (change: Partial<Record<K, string>>) => void;
  /** Takes these off — and tells the search box, which keeps its own text while typed in. */
  clear: (keys: readonly K[]) => void;
  /** Goes up at each clear. As a search box's `key` it starts the box again, empty. */
  cleared: number;
}

/**
 * Filters kept in the page's address (specification section 19.78).
 *
 * Kept in the page alone they are lost the moment somebody opens a roll's history and comes
 * back, and he sets all of them again. Each change replaces the address rather than adding
 * to the browser's history, so Back leaves the page instead of undoing filters one by one.
 */
export function useUrlFilters<K extends string>(keys: readonly K[]): UrlFilters<K> {
  const [params, setParams] = useSearchParams();
  const [cleared, setCleared] = useState(0);

  const values = Object.fromEntries(
    keys.map((key) => [key, params.get(key) ?? '']),
  ) as Record<K, string>;

  function set(change: Partial<Record<K, string>>): void {
    setParams(
      (now) => {
        const next = new URLSearchParams(now);
        for (const [key, value] of Object.entries<string | undefined>(change)) {
          if (value === undefined || value === '') {
            next.delete(key);
          } else {
            next.set(key, value);
          }
        }
        return next;
      },
      { replace: true },
    );
  }

  return {
    values,
    set,
    clear: (off) => {
      setCleared((times) => times + 1);
      set(Object.fromEntries(off.map((key) => [key, ''])) as Partial<Record<K, string>>);
    },
    cleared,
  };
}
