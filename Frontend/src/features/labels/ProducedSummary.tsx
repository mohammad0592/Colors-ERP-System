import { keepPreviousData, useQuery } from '@tanstack/react-query';
import type { ReactElement, ReactNode } from 'react';
import { Chip } from '../../components/ui/Chip';
import { useTranslation } from '../../hooks/useTranslation';
import { monthName } from '../../lib/dates';
import { figure } from '../../lib/figures';
import type { TranslationKey } from '../../lib/i18n/en';
import {
  producedStockApi,
  type ProducedGroupDto,
  type ProducedGrouping,
  type ProducedKind,
  type ProducedStockFilter,
  type ProducedTotalsDto,
} from './api';

const SPLITS: { by: ProducedGrouping; label: TranslationKey }[] = [
  { by: 'Type', label: 'stock.byType' },
  { by: 'Colour', label: 'term.colour' },
  { by: 'Month', label: 'period.month' },
  { by: 'Year', label: 'period.year' },
  { by: 'Shift', label: 'term.shift' },
  { by: 'Status', label: 'field.status' },
  { by: 'Age', label: 'stock.age' },
];

/** What each kind is measured in, after how many there are. */
const FIGURES: Record<
  ProducedKind,
  { of: 'weight' | 'length' | 'pieces' | 'bags'; label: TranslationKey; unit: string }[]
> = {
  Roll: [
    { of: 'weight', label: 'field.weight', unit: 'kg' },
    { of: 'length', label: 'field.length', unit: 'm' },
  ],
  Bag: [
    { of: 'pieces', label: 'field.pieces', unit: '' },
    { of: 'weight', label: 'field.weight', unit: 'kg' },
  ],
  Pallet: [
    { of: 'bags', label: 'stock.bagsOnThem', unit: '' },
    { of: 'pieces', label: 'field.pieces', unit: '' },
    { of: 'weight', label: 'field.weight', unit: 'kg' },
  ],
};

const COUNTED: Record<ProducedKind, TranslationKey> = {
  Roll: 'term.rolls',
  Bag: 'term.bags',
  Pallet: 'term.pallets',
};

/** What pressing a group sets, so the list then shows what it counted. */
function opening(by: ProducedGrouping, key: string): Record<string, string> {
  switch (by) {
    case 'Type':
      return { type: key, view: '' };
    case 'Colour':
      return { colour: key, view: '' };
    case 'Shift':
      return { shift: key, view: '' };
    case 'Status':
      return { status: key, view: '' };
    case 'Age':
      return { age: key, view: '' };
    case 'Month':
      return { period: `month.${key}`, view: '' };
    // A year opens on its months: a year's list is too long to be an answer.
    case 'Year':
      return { period: `year.${key}`, split: 'Month' };
  }
}

/**
 * How much there is of what the filters match (specification section 19.78): one line over
 * the list, and when asked for, a table of it split by type, colour, month and so on.
 */
export function ProducedSummary({
  filter,
  showsGroups,
  split,
  onSplit,
  onOpen,
  children,
}: {
  filter: ProducedStockFilter;
  showsGroups: boolean;
  /** What it is split by, as the address says it. */
  split: string;
  onSplit: (by: ProducedGrouping) => void;
  onOpen: (filters: Record<string, string>) => void;
  /** The switch between the list and the totals, at the end of the line. */
  children: ReactNode;
}): ReactElement {
  const { t, language } = useTranslation();
  const by = SPLITS.find((each) => each.by === split)?.by ?? 'Type';
  const { kind } = filter;
  const summary = useQuery({
    // Starts as the list's does, so a bag marked defective is read again in both.
    queryKey: ['produced-stock', 'summary', filter, by],
    queryFn: () => producedStockApi.summary(filter, by),
    placeholderData: keepPreviousData,
  });
  const { totals, groups } = summary.data ?? { totals: null, groups: [] };

  function nameOf(group: ProducedGroupDto): string {
    if (group.key === '') return t('stock.nothingOnIt');
    if (by === 'Month') return monthName(group.key, language);
    if (by === 'Shift') return `${t('term.shift')} ${group.name}`;
    if (by === 'Age') return `${group.name} ${t('stock.days')}`;
    return group.name;
  }

  return (
    <>
      <div className="mb-3 flex flex-wrap items-center justify-between gap-3">
        <TotalsLine kind={kind} totals={totals} failed={summary.isError} />
        {children}
      </div>

      {showsGroups && (
        <>
          <div
            className="mb-3 flex flex-wrap items-center gap-2"
            role="group"
            aria-label={t('stock.splitBy')}
          >
            <span className="text-sm font-semibold text-ink-soft">
              {t('stock.splitBy')}
            </span>
            {SPLITS.map((each) => (
              <Chip
                key={each.by}
                label={
                  each.by === 'Type'
                    ? t(kind === 'Roll' ? 'term.recipe' : 'term.product')
                    : t(each.label)
                }
                active={by === each.by}
                onClick={() => {
                  onSplit(each.by);
                }}
              />
            ))}
          </div>

          {summary.isPending && <p className="text-ink-muted">{t('common.loading')}</p>}
          {summary.isSuccess && groups.length === 0 && (
            <p className="card p-8 text-center text-ink-muted">
              {t('filter.nothingMatches')}
            </p>
          )}
          {groups.length > 0 && totals !== null && (
            <div className="card overflow-x-auto">
              <table className="w-full text-start text-sm" aria-label={t('stock.totals')}>
                <thead>
                  <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                    <th className="px-4 py-3 text-start font-semibold">
                      {t(
                        by === 'Type'
                          ? kind === 'Roll'
                            ? 'term.recipe'
                            : 'term.product'
                          : (SPLITS.find((each) => each.by === by)?.label ??
                              'stock.byType'),
                      )}
                    </th>
                    <th className="px-4 py-3 text-end font-semibold">
                      {t(COUNTED[kind])}
                    </th>
                    <th className="px-4 py-3 text-end font-semibold">%</th>
                    {FIGURES[kind].map(({ of, label, unit }) => (
                      <th key={of} className="px-4 py-3 text-end font-semibold">
                        {t(label)}
                        {unit !== '' && ` (${unit})`}
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {groups.map((group) => (
                    <tr key={group.key} className="border-b border-line">
                      <td className="px-4 py-3">
                        {group.key === '' ? (
                          <span className="text-ink-muted">{nameOf(group)}</span>
                        ) : (
                          <button
                            type="button"
                            className="min-h-9 text-start font-medium text-brand-700 hover:underline"
                            onClick={() => {
                              onOpen(opening(by, group.key));
                            }}
                          >
                            {nameOf(group)}
                          </button>
                        )}
                      </td>
                      <Figures kind={kind} totals={group.totals} of={totals.count} />
                    </tr>
                  ))}
                </tbody>
                <tfoot>
                  <tr className="font-bold">
                    <th className="px-4 py-3 text-start">{t('stock.altogether')}</th>
                    <Figures kind={kind} totals={totals} of={totals.count} />
                  </tr>
                </tfoot>
              </table>
            </div>
          )}
          {kind === 'Pallet' && groups.length > 0 && (
            <p className="mt-3 text-xs text-ink-muted">{t('stock.palletNote')}</p>
          )}
        </>
      )}
    </>
  );
}

function Figures({
  kind,
  totals,
  of,
}: {
  kind: ProducedKind;
  totals: ProducedTotalsDto;
  /** How many there are altogether, for this one's share of them. */
  of: number;
}): ReactElement {
  const cell = 'px-4 py-3 text-end tabular-nums whitespace-nowrap';
  return (
    <>
      <td className={`${cell} font-semibold text-ink`}>{figure(totals.count)}</td>
      <td className={`${cell} font-normal text-ink-muted`}>
        {of === 0 ? '—' : figure((totals.count / of) * 100, 1)}
      </td>
      {FIGURES[kind].map((each) => (
        <td key={each.of} className={`${cell} text-ink-soft`}>
          {figure(totals[each.of], 1)}
        </td>
      ))}
    </>
  );
}

function TotalsLine({
  kind,
  totals,
  failed,
}: {
  kind: ProducedKind;
  totals: ProducedTotalsDto | null;
  failed: boolean;
}): ReactElement {
  const { t } = useTranslation();
  if (failed) {
    return (
      <p role="alert" className="text-sm font-medium text-bad">
        {t('stock.totalsFailed')}
      </p>
    );
  }
  const strong = 'font-bold text-ink tabular-nums';
  return (
    <p className="text-sm text-ink-soft" aria-live="polite">
      {totals !== null && (
        <>
          <strong className={strong}>{figure(totals.count)}</strong> {t(COUNTED[kind])}
          {FIGURES[kind].map(({ of, label, unit }) => (
            <span key={of}>
              {' · '}
              {/* Each by itself, or Arabic puts one figure's unit beside the next figure. */}
              <bdi>
                <strong className={strong}>{figure(totals[of], 1)}</strong>{' '}
                {unit === '' ? t(label) : unit}
              </bdi>
            </span>
          ))}
          {totals.unweighed > 0 && (
            <span className="text-warn">
              {' · '}
              <bdi>
                {totals.unweighed} {t('monthlyRpt.unweighed')}
              </bdi>
            </span>
          )}
        </>
      )}
    </p>
  );
}
