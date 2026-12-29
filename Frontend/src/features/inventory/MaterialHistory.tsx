import { useQuery } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import {
  Cell,
  DataTable,
  EmptyState,
  Row,
  TableSkeleton,
} from '../../components/ui/DataTable';
import { Segmented } from '../../components/ui/Segmented';
import { useTranslation } from '../../hooks/useTranslation';
import { monthName } from '../../lib/dates';
import { ALL_TIME, periodAround, periodText, type Period } from '../../lib/period';
import { inventoryApi, type MaterialStockDto } from './api';
import { BalanceCells } from './Balance';

/**
 * One material month by month, or year by year (specification section 19.78): what it began
 * with, what came in, what went out, and what was left. A month pressed shows its movements,
 * and pressed again shows them all.
 */
export function MaterialHistory({
  material,
  period,
  onChoose,
}: {
  material: MaterialStockDto;
  period: Period;
  onChoose: (period: Period) => void;
}): ReactElement {
  const { t, language } = useTranslation();
  const [byYear, setByYear] = useState(false);

  // With a day or a month chosen, the months of its whole year: one row says nothing about
  // whether it is more or less than usual.
  const around =
    byYear || period.from === null || period.grain === 'range'
      ? period
      : periodAround('year', period.from);
  const days = byYear ? ALL_TIME : around;
  const history = useQuery({
    queryKey: ['inventory', 'history', material.materialId, byYear, days.from, days.to],
    queryFn: () => inventoryApi.history(material.materialId, byYear, days.from, days.to),
  });
  const rows = history.data ?? [];

  return (
    <section aria-label={t('inventory.balanceHistory')}>
      <div className="mb-3 flex flex-wrap items-center justify-between gap-3">
        <h3 className="text-base font-bold text-ink">
          {t('inventory.balance')} ({material.baseUnitSymbol})
        </h3>
        <Segmented
          label={t('inventory.balanceHistory')}
          value={byYear ? 'year' : 'month'}
          options={[
            { value: 'month', label: t('inventory.byMonth') },
            { value: 'year', label: t('inventory.byYear') },
          ]}
          onChange={(by) => {
            setByYear(by === 'year');
          }}
        />
      </div>

      <div className="card @container overflow-hidden">
        {history.isPending ? (
          <TableSkeleton label={t('common.loading')} />
        ) : history.isError ? (
          <EmptyState failed text={t('inventory.periodFailed')} />
        ) : rows.length === 0 ? (
          <EmptyState icon="calendar" text={t('inventory.noneMoved')} />
        ) : (
          <DataTable
            label={t('inventory.balanceHistory')}
            stacks={false}
            columns={[
              { label: t(byYear ? 'period.year' : 'period.month') },
              { label: t('inventory.opening'), end: true },
              { label: t('inventory.cameIn'), end: true },
              { label: t('inventory.wentOut'), end: true },
              { label: t('inventory.closing'), end: true },
            ]}
          >
            {rows.map((row) => {
              const its = byYear
                ? periodAround('year', `${row.period}-01-01`)
                : periodAround('month', `${row.period}-01`);
              const isChosen = periodText(its) === periodText(period);
              return (
                <Row key={row.period} chosen={isChosen}>
                  <Cell>
                    <button
                      type="button"
                      aria-pressed={isChosen}
                      className="min-h-9 font-semibold whitespace-nowrap text-brand-700 hover:underline"
                      onClick={() => {
                        onChoose(isChosen ? ALL_TIME : its);
                      }}
                    >
                      {byYear ? row.period : monthName(row.period, language)}
                    </button>
                  </Cell>
                  <BalanceCells balance={row.balance} />
                </Row>
              );
            })}
          </DataTable>
        )}
      </div>
    </section>
  );
}
