import type { ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { formatDate, formatMoment } from '../shifts/shiftFormat';
import type { RecycledContainerDto } from './api';

/**
 * Containers as a table: code, colour, what went in and what is left, and the actions —
 * its label again, and putting its weight or colour right.
 */
export function ContainerTable({
  containers,
  canCorrect,
  showShift = false,
  onPrint,
  onCorrect,
  footer,
}: {
  containers: RecycledContainerDto[];
  canCorrect: boolean;
  showShift?: boolean;
  onPrint: (container: RecycledContainerDto) => void;
  onCorrect: (container: RecycledContainerDto) => void;
  footer?: ReactElement | undefined;
}): ReactElement {
  const { t } = useTranslation();

  return (
    <table className="w-full text-start text-sm">
      <thead>
        <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
          <th className="px-4 py-3 font-semibold">{t('recycler.container')}</th>
          <th className="px-4 py-3 font-semibold">{t('term.colour')}</th>
          <th className="px-4 py-3 text-end font-semibold">{t('field.weight')}</th>
          <th className="px-4 py-3 text-end font-semibold">{t('recycler.left')}</th>
          <th className="px-4 py-3 font-semibold">
            {showShift ? t('term.shift') : t('field.when')}
          </th>
          <th className="px-4 py-3 font-semibold">{t('field.recordedBy')}</th>
          <th className="px-4 py-3" />
        </tr>
      </thead>
      <tbody>
        {containers.map((c) => (
          <tr key={c.id} className="border-b border-line last:border-0">
            <td className="px-4 py-3 font-mono font-semibold whitespace-nowrap text-ink">
              {c.barcode ?? (
                <span className="font-sans text-xs font-normal text-ink-muted">
                  {t('recycler.beforeContainers')}
                </span>
              )}
              {c.isLeftover && (
                <span className="ms-2 rounded-full bg-canvas px-2 py-0.5 font-sans text-xs font-medium text-ink-soft">
                  {t('recycler.leftoverOf')} {c.ticketNumber}
                </span>
              )}
            </td>
            <td className="px-4 py-3 text-ink-soft">{c.colorName ?? '—'}</td>
            <td className="px-4 py-3 text-end font-semibold tabular-nums text-ink">
              {c.weight} kg
            </td>
            <td
              className={[
                'px-4 py-3 text-end tabular-nums',
                c.isEmpty ? 'text-ink-muted' : 'text-ink-soft',
              ].join(' ')}
            >
              {c.barcode === null
                ? '—'
                : c.isEmpty
                  ? t('recycler.empty')
                  : `${String(c.remainingWeight)} kg`}
            </td>
            <td className="px-4 py-3 whitespace-nowrap text-ink-soft">
              {showShift
                ? `${
                    c.stocktakeNumber === null
                      ? c.shiftName
                      : `${t('stocktake.title')} ${String(c.stocktakeNumber)}`
                  } · ${formatDate(c.productionDate)}`
                : formatMoment(c.recordedAt)}
            </td>
            <td className="px-4 py-3 text-ink-soft">
              {c.recordedByName}
              {c.notes !== null && (
                <span className="block text-xs text-ink-muted">{c.notes}</span>
              )}
              {c.stocktakeChange !== 0 && (
                <span className="block text-xs text-ink-muted">
                  {t('recycler.stocktakeChange')} {c.stocktakeChange > 0 ? '+' : '−'}
                  {Math.abs(c.stocktakeChange)} kg
                </span>
              )}
              {c.editedByName !== null && c.editedAt !== null && (
                <span className="block text-xs text-ink-muted">
                  {t('recycler.correctedBy')} {c.editedByName}, {formatMoment(c.editedAt)}
                </span>
              )}
            </td>
            <td className="px-4 py-3">
              {c.barcode !== null && (
                <div className="flex justify-end gap-2">
                  <button
                    type="button"
                    className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                    onClick={() => {
                      onPrint(c);
                    }}
                  >
                    {t('recycler.label')}
                  </button>
                  {canCorrect && (
                    <button
                      type="button"
                      className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                      onClick={() => {
                        onCorrect(c);
                      }}
                    >
                      {t('recycler.correct')}
                    </button>
                  )}
                </div>
              )}
            </td>
          </tr>
        ))}
      </tbody>
      {footer !== undefined && <tfoot>{footer}</tfoot>}
    </table>
  );
}
