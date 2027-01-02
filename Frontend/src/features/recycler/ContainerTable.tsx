import type { ReactElement } from 'react';
import { Cell, DataTable, Row } from '../../components/ui/DataTable';
import { RowButton, RowMenu } from '../../components/ui/RowMenu';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { useTranslation } from '../../hooks/useTranslation';
import { formatDate, formatMoment } from '../shifts/shiftFormat';
import type { RecycledContainerDto } from './api';
import { whereItIs } from './whereItIs';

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
    <DataTable
      label={t('recycler.containers')}
      columns={[
        { label: t('recycler.container') },
        { label: t('term.colour') },
        { label: t('field.weight'), end: true },
        { label: t('recycler.left'), end: true },
        { label: showShift ? t('term.shift') : t('field.when') },
        { label: t('field.recordedBy') },
        { label: t('inventory.actions'), hidden: true },
      ]}
      footer={footer}
    >
      {containers.map((c) => (
        <Row key={c.id}>
          <Cell wide className="font-mono whitespace-nowrap">
            {c.barcode === null ? (
              <span className="font-sans text-xs">{t('recycler.beforeContainers')}</span>
            ) : (
              <span className="font-semibold text-ink">{c.barcode}</span>
            )}
            {c.isLeftover && (
              <span className="mt-1 block font-sans">
                <StatusBadge tone="neutral">
                  {t('recycler.leftoverOf')} {c.ticketNumber}
                </StatusBadge>
              </span>
            )}
            {c.cameFrom !== null && (
              <span className="block text-xs text-ink-muted">
                <span className="font-sans">{t('recycler.was')}</span> {c.cameFrom}
              </span>
            )}
          </Cell>
          <Cell label={t('term.colour')}>{c.colorName ?? '—'}</Cell>
          <Cell end label={t('field.weight')}>
            <span className="font-semibold text-ink">{c.weight}</span> kg
          </Cell>
          <Cell end label={t('recycler.left')}>
            {c.barcode === null ? (
              '—'
            ) : c.isEmpty ? (
              <span className="inline-block max-w-32 whitespace-normal">
                {whereItIs(c, t)}
              </span>
            ) : (
              `${String(c.remainingWeight)} kg`
            )}
          </Cell>
          <Cell
            label={showShift ? t('term.shift') : t('field.when')}
            className="whitespace-nowrap"
          >
            {showShift
              ? `${
                  c.stocktakeNumber === null
                    ? c.shiftName
                    : `${t('stocktake.title')} ${String(c.stocktakeNumber)}`
                } · ${formatDate(c.productionDate)}`
              : formatMoment(c.recordedAt)}
          </Cell>
          <Cell label={t('field.recordedBy')}>
            {c.recordedByName}
            {c.notes !== null && (
              <span className="block text-xs text-ink-soft">{c.notes}</span>
            )}
            {c.stocktakeChange !== 0 && (
              <span className="block text-xs text-ink-soft">
                {t('recycler.stocktakeChange')} {c.stocktakeChange > 0 ? '+' : '−'}
                {Math.abs(c.stocktakeChange)} kg
              </span>
            )}
            {c.editedByName !== null && c.editedAt !== null && (
              <span className="block text-xs text-ink-soft">
                {t('recycler.correctedBy')} {c.editedByName}, {formatMoment(c.editedAt)}
              </span>
            )}
          </Cell>
          <Cell wide>
            {c.barcode !== null && (
              <span className="flex items-center justify-end gap-1">
                {/* A used-up container's label, or one that has been replaced, is not
                    wanted on anything again (section 19.82). */}
                {(!c.isEmpty || c.outOnTicket !== null) && (
                  <RowButton
                    icon="print"
                    label={t('recycler.label')}
                    name={`${t('recycler.label')} — ${c.barcode}`}
                    onClick={() => {
                      onPrint(c);
                    }}
                  />
                )}
                <RowMenu
                  label={`${t('inventory.actions')} — ${c.barcode}`}
                  actions={
                    canCorrect && c.outOnTicket === null && c.relabelledAs === null
                      ? [
                          {
                            label: t('recycler.correct'),
                            onSelect: () => {
                              onCorrect(c);
                            },
                          },
                        ]
                      : []
                  }
                />
              </span>
            )}
          </Cell>
        </Row>
      ))}
    </DataTable>
  );
}
