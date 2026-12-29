import { useState, type ReactElement, type ReactNode } from 'react';
import {
  Cell,
  DataTable,
  EmptyState,
  Row,
  TableSkeleton,
} from '../../components/ui/DataTable';
import { Icon } from '../../components/ui/Icon';
import { LoadMore } from '../../components/ui/LoadMore';
import { ReasonDialog } from '../../components/ui/ReasonDialog';
import { RowMenu } from '../../components/ui/RowMenu';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { usePagedList } from '../../hooks/usePagedList';
import { useTranslation } from '../../hooks/useTranslation';
import { figure } from '../../lib/figures';
import { formatMoment } from '../shifts/shiftFormat';
import { inventoryApi, type InventoryMovementDto, type MovementFilter } from './api';

/**
 * What moved the stock, newest first, a page at a time as it is scrolled (sections 19.41 and
 * 19.78): of every material in a tab of its own, or of one beside its months.
 */
export function StockMovements({
  filter,
  ofOne = false,
  canReverse,
  onChanged,
  onClear,
  children,
}: {
  filter: MovementFilter;
  /** One material's, whose name is already over the list. */
  ofOne?: boolean;
  canReverse: boolean;
  onChanged: () => void;
  onClear?: (() => void) | undefined;
  /** The filters, at the top of the same panel. */
  children?: ReactNode;
}): ReactElement {
  const { t } = useTranslation();
  // A delivery booked by mistake, taken back out (section 19.27).
  const [reversing, setReversing] = useState<{ id: number; label: string } | null>(null);
  const movements = usePagedList<InventoryMovementDto>(
    ['inventory-movements', filter],
    (after) => inventoryApi.movements(filter, after),
  );
  const isFiltered = Object.entries(filter).some(
    ([key, value]) =>
      key !== 'scope' && key !== 'materialId' && value !== null && value !== '',
  );

  return (
    <>
      <section className="card @container" aria-label={t('inventory.movements')}>
        {children}
        {movements.isPending ? (
          <TableSkeleton label={t('common.loading')} />
        ) : movements.isError ? (
          <EmptyState failed text={t('inventory.movementsFailed')} />
        ) : movements.items.length === 0 ? (
          <EmptyState
            icon={isFiltered ? 'search' : 'inventory'}
            text={t(isFiltered ? 'filter.nothingMatches' : 'inventory.nothingMoved')}
            action={
              onClear === undefined
                ? undefined
                : { label: t('filter.clear'), onPress: onClear }
            }
          />
        ) : (
          <DataTable
            label={t('inventory.movements')}
            columns={[
              { label: t('inventory.movement') },
              ...(ofOne ? [] : [{ label: t('term.material') }]),
              { label: t('inventory.quantity'), end: true },
              { label: t('field.when') },
              { label: t('inventory.movedBy') },
              { label: t('field.note') },
              { label: t('inventory.actions'), hidden: true },
            ]}
          >
            {movements.items.map((move) => {
              const isIn = move.direction > 0;
              const canUndo =
                canReverse && !move.isReversed && move.movementTypeName === 'Receive';
              return (
                <Row key={move.id}>
                  <Cell>
                    <span className="flex items-center gap-2 font-medium text-ink">
                      <span
                        className={`grid size-7 shrink-0 place-items-center rounded-full ${isIn ? 'bg-ok-soft text-ok-ink' : 'bg-bad-soft text-bad-ink'}`}
                      >
                        <Icon name={isIn ? 'arrowDown' : 'arrowUp'} className="size-4" />
                      </span>
                      {move.movementTypeName}
                      {move.isReversed && (
                        <StatusBadge tone="neutral">{t('correct.reversed')}</StatusBadge>
                      )}
                    </span>
                  </Cell>
                  {!ofOne && <Cell label={t('term.material')}>{move.materialName}</Cell>}
                  <Cell end label={t('inventory.quantity')}>
                    {/* The sign is shown, never stored — it comes from the movement type. */}
                    <bdi
                      dir="ltr"
                      className={`font-bold ${isIn ? 'text-ok-ink' : 'text-bad-ink'}`}
                    >
                      {isIn ? '+' : '−'}
                      {figure(move.quantity)}
                    </bdi>{' '}
                    {move.baseUnitSymbol}
                  </Cell>
                  <Cell label={t('field.when')} className="whitespace-nowrap">
                    {formatMoment(move.movementDate)}
                  </Cell>
                  <Cell label={t('inventory.movedBy')}>{move.userName}</Cell>
                  <Cell
                    label={t('field.note')}
                    none={move.notes === null}
                    className="max-w-64"
                  >
                    {move.notes}
                  </Cell>
                  <Cell wide className="empty:hidden">
                    {canUndo && (
                      <span className="flex justify-end">
                        <RowMenu
                          label={`${t('inventory.actions')} — ${move.materialName}, ${formatMoment(move.movementDate)}`}
                          actions={[
                            {
                              label: t('correct.reverse'),
                              danger: true,
                              onSelect: () => {
                                setReversing({
                                  id: move.id,
                                  label: `${String(move.quantity)} ${move.baseUnitSymbol} ${move.materialName}`,
                                });
                              },
                            },
                          ]}
                        />
                      </span>
                    )}
                  </Cell>
                </Row>
              );
            })}
          </DataTable>
        )}
        <LoadMore
          hasMore={movements.hasMore}
          isLoadingMore={movements.isLoadingMore}
          onLoadMore={movements.loadMore}
          shown={movements.items.length}
          total={movements.total}
        />
      </section>

      {reversing !== null && (
        <ReasonDialog
          title={`${t('correct.reverseDelivery')} — ${reversing.label}`}
          explanation={t('correct.reverseDeliveryExplain')}
          question={t('correct.why')}
          confirmLabel={t('correct.reverseDelivery')}
          onConfirm={async (reason) => {
            await inventoryApi.reverseDelivery(reversing.id, reason);
            onChanged();
          }}
          onClose={() => {
            setReversing(null);
          }}
        />
      )}
    </>
  );
}
