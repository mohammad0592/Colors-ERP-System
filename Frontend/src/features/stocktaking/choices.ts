import type { TranslationKey } from '../../lib/i18n/en';
import type { StocktakeCounts } from './api';

/** The three things a stocktake can count (specification section 19.76), in order. */
export const CHOICES: { key: keyof StocktakeCounts; label: TranslationKey }[] = [
  { key: 'countsRolls', label: 'term.rolls' },
  { key: 'countsBagsAndPallets', label: 'stocktake.bagsAndPallets' },
  { key: 'countsRecycle', label: 'stocktake.recycle' },
];

/** "Rolls · Recycle" — those a stocktake counts, or with false those it leaves alone. */
export function choiceWords(
  counts: StocktakeCounts,
  t: (key: TranslationKey) => string,
  counted = true,
): string {
  return CHOICES.filter(({ key }) => counts[key] === counted)
    .map(({ label }) => t(label))
    .join(' · ');
}
