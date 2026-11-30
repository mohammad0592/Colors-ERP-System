import { useQuery } from '@tanstack/react-query';
import type { ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { PageHeader } from '../../components/ui/PageHeader';
import { formatDate } from '../shifts/shiftFormat';
import { describeMeasure } from '../material-issue/measure';
import { packagingApi, type PackingIssuedDto } from './api';

/**
 * The packing the thermo has this shift (specification sections 10 and 19.38).
 *
 * Read only. Packing leaves the store on a packing ticket from Inventory Manager - P —
 * bags, wooden pallets, shrink, tape — and what the line did not use goes back on the same
 * ticket. So this screen only shows the running shift's packing line: what it was given,
 * what came back, and what it used. Nothing is typed here; a wrong figure is the store's
 * to put right on its ticket.
 *
 * Each figure is shown as its count and its weight, "7 pcs · 2 kg" (section 19.39).
 */
export function PackagingPage(): ReactElement {
  const { t } = useTranslation();

  const current = useQuery({
    queryKey: ['packaging', 'current'],
    queryFn: () => packagingApi.current(),
    // The store issues while the line works, so the screen keeps up on its own.
    refetchInterval: 60_000,
  });

  if (current.isPending) {
    return <p className="p-6 text-ink-muted">{t('common.loading')}</p>;
  }

  if (current.isError) {
    return <p className="p-6 text-bad">{t('packaging.loadFailed')}</p>;
  }

  return (
    <>
      <PageHeader
        title={t('page.packaging.title')}
        subtitle={t('page.packaging.subtitle')}
      />

      {current.data.length === 0 ? (
        <p className="card p-6 text-sm text-ink-muted">{t('packaging.noShift')}</p>
      ) : (
        current.data.map((line) => <LineCard key={line.shiftLineId} line={line} />)
      )}
    </>
  );
}

function LineCard({ line }: { line: PackingIssuedDto }): ReactElement {
  const { t } = useTranslation();

  /**
   * The count and the weight side by side. A material kept in kilograms — the bags —
   * counts in pieces; anything else counts in its own unit. A ticket from before both
   * figures were kept has neither, so it shows the plain quantity.
   */
  function shown(
    count: number | null,
    weight: number | null,
    quantity: number,
    unitSymbol: string,
  ): string {
    if (count === null && weight === null) {
      return `${String(quantity)} ${unitSymbol}`;
    }
    return describeMeasure(
      count,
      weight,
      unitSymbol === 'kg' ? t('issue.pieces') : unitSymbol,
    );
  }

  return (
    <section className="card mb-6 overflow-x-auto">
      <header className="flex flex-wrap items-baseline justify-between gap-2 border-b border-line px-4 py-3">
        <h2 className="text-base font-bold text-ink">
          {line.productionLineName}
          <span className="ms-2 font-normal text-ink-muted">
            {t('term.shift')} {line.shiftName} · {formatDate(line.productionDate)}
          </span>
        </h2>
        <span className="text-xs text-ink-muted">{t('packaging.issuedByStore')}</span>
      </header>

      {line.materials.length === 0 ? (
        <p className="px-4 py-6 text-sm text-ink-muted">{t('packaging.nothingIssued')}</p>
      ) : (
        <table className="w-full text-start text-sm">
          <thead>
            <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
              <th className="px-4 py-3 text-start font-semibold">{t('term.material')}</th>
              <th className="px-4 py-3 text-end font-semibold">{t('field.out')}</th>
              <th className="px-4 py-3 text-end font-semibold">{t('action.back')}</th>
              <th className="px-4 py-3 text-end font-semibold">{t('field.used')}</th>
            </tr>
          </thead>
          <tbody>
            {line.materials.map((material) => (
              <tr
                key={material.materialId}
                className="border-b border-line last:border-0"
              >
                <td className="px-4 py-3 font-medium text-ink">
                  {material.materialName}
                  <span className="ms-2 text-xs text-ink-muted">
                    {material.materialCode}
                  </span>
                </td>
                <td className="px-4 py-3 text-end tabular-nums text-ink-soft">
                  {shown(
                    material.issuedCount,
                    material.issuedWeight,
                    material.issued,
                    material.unitSymbol,
                  )}
                </td>
                <td className="px-4 py-3 text-end tabular-nums text-ink-soft">
                  {shown(
                    material.returnedCount,
                    material.returnedWeight,
                    material.returned,
                    material.unitSymbol,
                  )}
                </td>
                <td className="px-4 py-3 text-end font-semibold tabular-nums text-ink">
                  {shown(
                    material.usedCount,
                    material.usedWeight,
                    material.used,
                    material.unitSymbol,
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      {line.tickets.length > 0 && (
        <p className="border-t border-line px-4 py-3 text-xs text-ink-muted">
          {t('packaging.tickets')}{' '}
          {line.tickets
            .map(
              (ticket) =>
                `${String(ticket.ticketNumber)} (${ticket.status}, ${ticket.issuedByName})`,
            )
            .join(' · ')}
        </p>
      )}
    </section>
  );
}
