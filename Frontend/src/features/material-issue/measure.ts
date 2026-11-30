/**
 * Packing's two figures, the count and the weight (specification section 19.39).
 *
 * The store moves by the required one, but the screens show both side by side —
 * "7 pcs · 2 kg" — because that is how the storekeeper reads them off the ticket.
 */

/** Out less back, or null when nothing went out by that figure. As the server works it. */
export function usedOf(issued: number | null, returned: number | null): number | null {
  return issued === null ? null : round(issued - (returned ?? 0));
}

/**
 * "7 pcs · 2 kg", leaving out a figure that was never given, or "—" when neither was.
 * `countUnit` names a piece: the material's own unit when it is counted, "pcs" when it is
 * kept in kilograms and the count is the extra figure.
 */
export function describeMeasure(
  count: number | null,
  weight: number | null,
  countUnit: string,
): string {
  const parts = measureParts(count, weight, countUnit);
  return parts.length === 0 ? '—' : parts.join(' · ');
}

/** The same figures apart — "7 pcs", "2 kg" — for a cell that stacks them. */
export function measureParts(
  count: number | null,
  weight: number | null,
  countUnit: string,
): string[] {
  const parts: string[] = [];
  if (count !== null) {
    parts.push(`${String(round(count))} ${countUnit}`);
  }
  if (weight !== null) {
    parts.push(`${String(round(weight))} kg`);
  }
  return parts;
}

// Subtracting decimals in floating point leaves 4.799999…; the server keeps three places.
function round(value: number): number {
  return Math.round(value * 1000) / 1000;
}

/** A figure typed in, or null when the box is empty or holds nothing above zero. */
export function figure(text: string | undefined): number | null {
  if (text === undefined || text.trim() === '') {
    return null;
  }
  const value = Number(text);
  return Number.isFinite(value) && value > 0 ? value : null;
}
