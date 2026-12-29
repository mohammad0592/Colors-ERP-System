/**
 * A quantity for the screen: "12,480.5". In thousands, because a table of totals is read by
 * the length of its numbers, and in 0–9 in Arabic too, as everywhere else in the system.
 */
export function figure(value: number, decimals = 3): string {
  return value.toLocaleString('en-GB', { maximumFractionDigits: decimals });
}
