import { useEffect, useState } from 'react';

/**
 * A value that follows another once it has stopped changing for `delay` milliseconds.
 *
 * For search boxes over lists searched on the server (specification section 19.41):
 * typing "P0101" would otherwise ask the server five times, once per key, and a slower
 * early answer could land after the last one and show the wrong rows.
 */
export function useDebouncedValue<T>(value: T, delay = 300): T {
  const [settled, setSettled] = useState(value);

  useEffect(() => {
    const timer = setTimeout(() => {
      setSettled(value);
    }, delay);
    return () => {
      clearTimeout(timer);
    };
  }, [value, delay]);

  return settled;
}
