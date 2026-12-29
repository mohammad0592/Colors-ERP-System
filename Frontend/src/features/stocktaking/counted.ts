import type { TranslationKey } from '../../lib/i18n/en';
import type { StocktakeScanDto } from './api';

/**
 * How counted stock is put in order (specification section 19.77): rolls with rolls and bags
 * with bags, in each the same product and colour together, and in those by number.
 */

/** What a label can name, in the order the kinds are listed. */
export type CountedKind = 'Roll' | 'Bag' | 'Pallet' | 'Container' | 'Unknown';

export const KINDS: { kind: CountedKind; label: TranslationKey }[] = [
  { kind: 'Roll', label: 'term.rolls' },
  { kind: 'Bag', label: 'term.bags' },
  { kind: 'Pallet', label: 'stocktake.pallets' },
  { kind: 'Container', label: 'stocktake.containers' },
  { kind: 'Unknown', label: 'stocktake.unknown' },
];

const ONE: Record<string, TranslationKey> = {
  Roll: 'term.roll',
  Bag: 'term.bag',
  Pallet: 'term.pallet',
  Container: 'recycler.container',
  Material: 'term.material',
  Label: 'recycler.label',
};

export function kindWord(kind: string, t: (key: TranslationKey) => string): string {
  const key = ONE[kind];
  return key === undefined ? kind : t(key);
}

export function kindOf(scan: StocktakeScanDto): CountedKind {
  return scan.kind ?? 'Unknown';
}

/** What a container was counted as: "30 kg", or "25 → 24.5 kg" once weighed. */
export function weightWords(scan: StocktakeScanDto): string {
  const { systemWeight, countedWeight } = scan;
  if (countedWeight === null) {
    // A closed stocktake does not say what the system had on the day.
    return systemWeight === null ? '' : `${String(systemWeight)} kg`;
  }
  return systemWeight === null || systemWeight === countedWeight
    ? `${String(countedWeight)} kg`
    : `${String(systemWeight)} → ${String(countedWeight)} kg`;
}

// Every code starts with the thing's number — 04N2309260844-White, B0050111261758 — so
// reading digits as numbers puts 9 before 10 and roll 99 before roll 100.
const collator = new Intl.Collator('en', { numeric: true, sensitivity: 'base' });

export function byNumber(a: { code: string }, b: { code: string }): number {
  return collator.compare(a.code, b.code);
}

/** Lines of a review or of what was changed: by kind, then by number. */
export function inOrder<T extends { kind: string; code: string }>(lines: T[]): T[] {
  const place = (kind: string): number => {
    const at = KINDS.findIndex((k) => k.kind === kind);
    return at === -1 ? KINDS.length : at;
  };
  return [...lines].sort((a, b) => place(a.kind) - place(b.kind) || byNumber(a, b));
}

/** One product in one colour. Null where nobody said — an empty pallet, an unknown label. */
export interface CountedType {
  key: string;
  product: string | null;
  colour: string | null;
  scans: StocktakeScanDto[];
}

export interface CountedGroup {
  kind: CountedKind;
  label: TranslationKey;
  count: number;
  types: CountedType[];
}

export function groupCounted(scans: StocktakeScanDto[]): CountedGroup[] {
  return KINDS.flatMap(({ kind, label }) => {
    const ofKind = scans.filter((scan) => kindOf(scan) === kind);
    if (ofKind.length === 0) {
      return [];
    }

    const types = new Map<string, CountedType>();
    for (const scan of ofKind) {
      const key = JSON.stringify([scan.product, scan.colour]);
      const type = types.get(key);
      if (type === undefined) {
        types.set(key, {
          key,
          product: scan.product,
          colour: scan.colour,
          scans: [scan],
        });
      } else {
        type.scans.push(scan);
      }
    }

    const ordered = [...types.values()].sort(
      (a, b) =>
        // What has no product goes last, not first as an empty name would.
        Number(a.product === null) - Number(b.product === null) ||
        collator.compare(a.product ?? '', b.product ?? '') ||
        collator.compare(a.colour ?? '', b.colour ?? ''),
    );
    ordered.forEach((type) => type.scans.sort(byNumber));
    return [{ kind, label, count: ofKind.length, types: ordered }];
  });
}

export interface CountedFilter {
  kind: CountedKind | null;
  search: string;
  product: string;
  colour: string;
  countedBy: string;
}

export const NO_FILTER: CountedFilter = {
  kind: null,
  search: '',
  product: '',
  colour: '',
  countedBy: '',
};

/** What the filters leave, other than the kind: the numbers on the kinds say what is behind each. */
export function filterCounted(
  scans: StocktakeScanDto[],
  filter: CountedFilter,
): StocktakeScanDto[] {
  const wanted = filter.search.trim().toLowerCase();
  return scans.filter(
    (scan) =>
      (filter.product === '' || scan.product === filter.product) &&
      (filter.colour === '' || scan.colour === filter.colour) &&
      (filter.countedBy === '' || scan.scannedByName === filter.countedBy) &&
      (wanted === '' ||
        [scan.code, scan.product, scan.colour, scan.recountOfPallet].some(
          (text) => text?.toLowerCase().includes(wanted) === true,
        )),
  );
}

/** The different values of one field, in order, to choose from. */
export function choicesOf(
  scans: StocktakeScanDto[],
  field: 'product' | 'colour' | 'scannedByName',
): string[] {
  const values = new Set<string>();
  for (const scan of scans) {
    const value = scan[field];
    if (value !== null) {
      values.add(value);
    }
  }
  return [...values].sort((a, b) => collator.compare(a, b));
}
