import { useQuery } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { Chip } from '../../components/ui/Chip';
import { useTranslation } from '../../hooks/useTranslation';
import { monthName } from '../../lib/dates';
import { periodAround, periodText, type Period } from '../../lib/period';
import { inventoryApi, type MaterialStockDto } from './api';
import { BalanceCells, BalanceHeadings } from './Balance';

/**
 * One material month by month, or year by year (specification section 19.78): what it began
 * with, what came in, what went out, and what was left. A month pressed shows its movements.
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
  const days = byYear ? { from: null, to: null } : around;
  const history = useQuery({
    queryKey: ['inventory', 'history', material.materialId, byYear, days.from, days.to],
    queryFn: () => inventoryApi.history(material.materialId, byYear, days.from, days.to),
  });
  const rows = history.data ?? [];

  return (
    <section className="mt-8" aria-label={t('inventory.balanceHistory')}>
      <div className="mb-3 flex flex-wrap items-center justify-between gap-3">
        <h2 className="text-lg font-bold text-ink">
          {material.name}{' '}
          <span className="text-sm font-medium text-ink-muted">
            ({material.baseUnitSymbol})
          </span>
        </h2>
        <div className="flex gap-2">
          <Chip
            label={t('inventory.byMonth')}
            active={!byYear}
            onClick={() => {
              setByYear(false);
            }}
          />
          <Chip
            label={t('inventory.byYear')}
            active={byYear}
            onClick={() => {
              setByYear(true);
            }}
          />
        </div>
      </div>

      {history.isPending && <p className="text-ink-muted">{t('common.loading')}</p>}
      {history.isError && <p className="text-bad">{t('inventory.periodFailed')}</p>}
      {history.isSuccess && rows.length === 0 && (
        <p className="card p-6 text-center text-ink-muted">{t('inventory.noneMoved')}</p>
      )}
      {rows.length > 0 && (
        <div className="card overflow-x-auto">
          <table
            className="w-full text-start text-sm"
            aria-label={t('inventory.balanceHistory')}
          >
            <thead>
              <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                <th className="px-4 py-3 text-start font-semibold">
                  {t(byYear ? 'period.year' : 'period.month')}
                </th>
                <BalanceHeadings />
                <th className="px-4 py-3 text-end font-semibold">
                  {t('inventory.movements')}
                </th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => {
                const its = byYear
                  ? periodAround('year', `${row.period}-01-01`)
                  : periodAround('month', `${row.period}-01`);
                const isChosen = periodText(its) === periodText(period);
                return (
                  <tr
                    key={row.period}
                    className={`border-b border-line last:border-0 ${isChosen ? 'bg-brand-50' : ''}`}
                  >
                    <td className="px-4 py-3">
                      <button
                        type="button"
                        aria-pressed={isChosen}
                        className="min-h-9 font-medium whitespace-nowrap text-brand-700 hover:underline"
                        onClick={() => {
                          onChoose(its);
                        }}
                      >
                        {byYear ? row.period : monthName(row.period, language)}
                      </button>
                    </td>
                    <BalanceCells balance={row.balance} />
                    <td className="px-4 py-3 text-end text-ink-muted tabular-nums">
                      {row.balance.movements}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
