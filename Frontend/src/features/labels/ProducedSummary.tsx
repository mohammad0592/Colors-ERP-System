import { keepPreviousData, useQuery, type UseQueryResult } from '@tanstack/react-query';
import type { ReactElement } from 'react';
import {
  Cell,
  DataTable,
  EmptyState,
  Row,
  TableSkeleton,
} from '../../components/ui/DataTable';
import { Segmented } from '../../components/ui/Segmented';
import { StatCard, StatRow } from '../../components/ui/StatCard';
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
  type ProducedSummaryDto,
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
  {
    of: 'weight' | 'length' | 'pieces' | 'bags';
    label: TranslationKey;
    unit: string;
    icon: string;
  }[]
> = {
  Roll: [
    { of: 'weight', label: 'field.weight', unit: 'kg', icon: 'weight' },
    { of: 'length', label: 'field.length', unit: 'm', icon: 'length' },
  ],
  Bag: [
    { of: 'pieces', label: 'field.pieces', unit: '', icon: 'packaging' },
    { of: 'weight', label: 'field.weight', unit: 'kg', icon: 'weight' },
  ],
  Pallet: [
    { of: 'bags', label: 'stock.bagsOnThem', unit: '', icon: 'bag' },
    { of: 'pieces', label: 'field.pieces', unit: '', icon: 'packaging' },
    { of: 'weight', label: 'field.weight', unit: 'kg', icon: 'weight' },
  ],
};

const COUNTED: Record<ProducedKind, TranslationKey> = {
  Roll: 'term.rolls',
  Bag: 'term.bags',
  Pallet: 'term.pallets',
};

const ICONS: Record<ProducedKind, string> = {
  Roll: 'roll',
  Bag: 'bag',
  Pallet: 'pallet',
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

function splitOf(split: string): ProducedGrouping {
  return SPLITS.find((each) => each.by === split)?.by ?? 'Type';
}

/** Both the figures and the table come in one answer, so whichever asks first reads it. */
function useSummary(
  filter: ProducedStockFilter,
  by: ProducedGrouping,
): UseQueryResult<ProducedSummaryDto> {
  return useQuery({
    // Starts as the list's does, so a bag marked defective is read again in both.
    queryKey: ['produced-stock', 'summary', filter, by],
    queryFn: () => producedStockApi.summary(filter, by),
    placeholderData: keepPreviousData,
  });
}

/**
 * How much there is of what the filters match (specification section 19.78): of all of it,
 * and not only of the rows loaded so far.
 */
export function ProducedFigures({
  filter,
  split,
}: {
  filter: ProducedStockFilter;
  /** What the totals are split by, as the address says it. */
  split: string;
}): ReactElement {
  const { t } = useTranslation();
  const { kind } = filter;
  const summary = useSummary(filter, splitOf(split));
  const totals = summary.data?.totals;
  const unweighed = totals?.unweighed ?? 0;

  if (summary.isError) {
    return (
      <p role="alert" className="mb-4 text-sm font-medium text-bad-ink">
        {t('stock.totalsFailed')}
      </p>
    );
  }
  return (
    <StatRow label={t('stock.altogether')}>
      <StatCard
        label={t(COUNTED[kind])}
        value={totals === undefined ? '…' : figure(totals.count)}
        icon={ICONS[kind]}
      />
      {FIGURES[kind].map(({ of, label, unit, icon }) => (
        <StatCard
          key={of}
          label={t(label)}
          value={totals === undefined ? '…' : figure(totals[of], 1)}
          {...(unit === '' ? {} : { unit })}
          icon={icon}
        />
      ))}
      {/* Counted, but with no weight, so the weight beside it is less than the truth. */}
      {kind === 'Roll' && (
        <StatCard
          label={t('stock.notWeighed')}
          value={totals === undefined ? '…' : figure(unweighed)}
          icon={unweighed > 0 ? 'warning' : 'check'}
          tone={unweighed > 0 ? 'warn' : 'normal'}
        />
      )}
    </StatRow>
  );
}

/** What the filters match, split by type, colour, month and so on, with each one's share. */
export function ProducedTotals({
  filter,
  split,
  onSplit,
  onOpen,
}: {
  filter: ProducedStockFilter;
  split: string;
  onSplit: (by: ProducedGrouping) => void;
  onOpen: (filters: Record<string, string>) => void;
}): ReactElement {
  const { t, language } = useTranslation();
  const { kind } = filter;
  const by = splitOf(split);
  const summary = useSummary(filter, by);
  const { totals, groups } = summary.data ?? { totals: null, groups: [] };

  const splits = SPLITS.map((each) => ({
    value: each.by,
    label:
      each.by === 'Type'
        ? t(kind === 'Roll' ? 'term.recipe' : 'term.product')
        : t(each.label),
  }));

  function nameOf(group: ProducedGroupDto): string {
    if (group.key === '') return t('stock.nothingOnIt');
    if (by === 'Month') return monthName(group.key, language);
    if (by === 'Shift') return `${t('term.shift')} ${group.name}`;
    if (by === 'Age') return `${group.name} ${t('stock.days')}`;
    return group.name;
  }

  return (
    <>
      <div className="flex flex-wrap items-center gap-x-3 gap-y-2 border-b border-line p-3">
        <span className="text-sm font-semibold text-ink-soft">{t('stock.splitBy')}</span>
        <Segmented
          label={t('stock.splitBy')}
          value={by}
          options={splits}
          onChange={onSplit}
        />
      </div>

      {summary.isPending ? (
        <TableSkeleton label={t('common.loading')} />
      ) : summary.isError ? (
        <EmptyState failed text={t('stock.totalsFailed')} />
      ) : groups.length === 0 || totals === null ? (
        <EmptyState text={t('filter.nothingMatches')} />
      ) : (
        <DataTable
          label={t('stock.totals')}
          columns={[
            { label: splits.find((each) => each.value === by)?.label ?? '' },
            { label: t('stock.share') },
            { label: t(COUNTED[kind]), end: true },
            ...FIGURES[kind].map(({ label, unit }) => ({
              label: unit === '' ? t(label) : `${t(label)} (${unit})`,
              end: true,
            })),
          ]}
          footer={
            <tr role="row">
              <th
                role="rowheader"
                scope="row"
                colSpan={2}
                className="cell-wide text-start"
              >
                {t('stock.altogether')}
              </th>
              <FigureCells kind={kind} totals={totals} />
            </tr>
          }
        >
          {groups.map((group) => (
            <Row key={group.key}>
              <Cell wide>
                {group.key === '' ? (
                  nameOf(group)
                ) : (
                  <button
                    type="button"
                    className="min-h-9 text-start font-semibold text-brand-700 hover:underline"
                    onClick={() => {
                      onOpen(opening(by, group.key));
                    }}
                  >
                    {nameOf(group)}
                  </button>
                )}
              </Cell>
              <Cell wide>
                <Share of={totals.count === 0 ? 0 : group.totals.count / totals.count} />
              </Cell>
              <FigureCells kind={kind} totals={group.totals} />
            </Row>
          ))}
        </DataTable>
      )}
      {kind === 'Pallet' && groups.length > 0 && (
        <p className="border-t border-line px-4 py-3 text-xs text-ink-soft">
          {t('stock.palletNote')}
        </p>
      )}
    </>
  );
}

function FigureCells({
  kind,
  totals,
}: {
  kind: ProducedKind;
  totals: ProducedTotalsDto;
}): ReactElement {
  const { t } = useTranslation();
  return (
    <>
      <Cell end label={t(COUNTED[kind])} className="font-bold text-ink">
        {figure(totals.count)}
      </Cell>
      {FIGURES[kind].map(({ of, label, unit }) => (
        <Cell key={of} end label={unit === '' ? t(label) : `${t(label)} (${unit})`}>
          {figure(totals[of], 1)}
        </Cell>
      ))}
    </>
  );
}

/** Its share of how many there are. One colour: the bar is how much, the name says of what. */
function Share({ of }: { of: number }): ReactElement {
  const percent = of * 100;
  return (
    <span className="flex items-center gap-3">
      <span
        aria-hidden="true"
        className="block h-2 min-w-20 grow overflow-hidden rounded-full bg-line"
      >
        <span
          className="block h-full rounded-e-full bg-brand-600"
          style={{ width: `${String(percent)}%` }}
        />
      </span>
      <span className="w-12 text-end text-xs font-medium tabular-nums">
        {figure(percent, 1)}%
      </span>
    </span>
  );
}
