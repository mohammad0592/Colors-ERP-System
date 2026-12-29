import { useState, type ReactElement } from 'react';
import { FilterSelect } from '../../components/ui/Filters';
import { LoadMore } from '../../components/ui/LoadMore';
import { ReasonDialog } from '../../components/ui/ReasonDialog';
import { usePagedList } from '../../hooks/usePagedList';
import { useTranslation } from '../../hooks/useTranslation';
import { figure } from '../../lib/figures';
import { formatMoment } from '../shifts/shiftFormat';
import {
  inventoryApi,
  type InventoryMovementDto,
  type MaterialStockDto,
  type MovementChoicesDto,
  type MovementFilter,
} from './api';

/**
 * What moved the stock, newest first, a page at a time as it is scrolled (sections 19.41 and
 * 19.78): of one material or all of them, by the days chosen, the movement and the person.
 */
export function StockMovements({
  filter,
  choices,
  material,
  canReverse,
  onType,
  onUser,
  onEveryMaterial,
  onChanged,
}: {
  filter: MovementFilter;
  choices: MovementChoicesDto | undefined;
  material: MaterialStockDto | null;
  canReverse: boolean;
  onType: (typeId: string) => void;
  onUser: (userId: string) => void;
  onEveryMaterial: () => void;
  onChanged: () => void;
}): ReactElement {
  const { t } = useTranslation();
  // A delivery booked by mistake, taken back out (section 19.27).
  const [reversing, setReversing] = useState<{ id: number; label: string } | null>(null);
  const movements = usePagedList<InventoryMovementDto>(
    ['inventory-movements', filter],
    (after) => inventoryApi.movements(filter, after),
  );
  const isFiltered = Object.entries(filter).some(
    ([key, value]) => key !== 'scope' && value !== null && value !== '',
  );

  return (
    <section className="mt-8">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-3">
        <h2 className="text-lg font-bold text-ink">
          {material === null
            ? t('inventory.movements')
            : `${t('inventory.movements')} — ${material.name}`}
          {movements.total !== null && (
            <span className="ms-2 text-sm font-medium text-ink-muted tabular-nums">
              ({movements.total.toLocaleString('en-GB')})
            </span>
          )}
        </h2>
        <div className="flex flex-wrap items-center gap-2">
          {material !== null && (
            <button
              type="button"
              className="min-h-9 px-2 text-sm font-medium text-brand-700 hover:underline"
              onClick={onEveryMaterial}
            >
              {t('inventory.showEvery')}
            </button>
          )}
          <FilterSelect
            label={t('inventory.movement')}
            every={t('inventory.everyMovement')}
            value={filter.movementTypeId}
            options={(choices?.types ?? []).map(asOption)}
            onChange={onType}
          />
          <FilterSelect
            label={t('inventory.movedBy')}
            every={t('inventory.byAnyone')}
            value={filter.userId}
            options={(choices?.users ?? []).map(asOption)}
            onChange={onUser}
          />
        </div>
      </div>

      <div className="card overflow-x-auto">
        <table
          className="w-full text-start text-sm"
          aria-label={t('inventory.movements')}
        >
          <thead>
            <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
              <th className="px-4 py-3 text-start font-semibold">{t('field.when')}</th>
              <th className="px-4 py-3 text-start font-semibold">{t('term.material')}</th>
              <th className="px-4 py-3 text-start font-semibold">
                {t('inventory.movement')}
              </th>
              <th className="px-4 py-3 text-end font-semibold">
                {t('inventory.quantity')}
              </th>
              <th className="px-4 py-3 text-start font-semibold">
                {t('inventory.movedBy')}
              </th>
              <th className="px-4 py-3 text-start font-semibold">{t('field.note')}</th>
              <th className="px-4 py-3" />
            </tr>
          </thead>
          <tbody>
            {movements.items.length === 0 && (
              <tr>
                <td
                  colSpan={7}
                  className={`px-4 py-8 text-center ${movements.isError ? 'text-bad' : 'text-ink-muted'}`}
                >
                  {movements.isError
                    ? t('inventory.movementsFailed')
                    : movements.isPending
                      ? t('common.loading')
                      : isFiltered
                        ? t('filter.nothingMatches')
                        : t('inventory.nothingMoved')}
                </td>
              </tr>
            )}
            {movements.items.map((move) => (
              <tr key={move.id} className="border-b border-line last:border-0">
                <td className="px-4 py-3 whitespace-nowrap text-ink-muted">
                  {formatMoment(move.movementDate)}
                </td>
                <td className="px-4 py-3 text-ink-soft">{move.materialName}</td>
                <td className="px-4 py-3 text-ink-soft">{move.movementTypeName}</td>
                {/* The sign is shown, never stored — it comes from the movement type. */}
                <td
                  className={[
                    'px-4 py-3 text-end font-semibold whitespace-nowrap tabular-nums',
                    move.direction > 0 ? 'text-ok' : 'text-bad',
                  ].join(' ')}
                >
                  <bdi dir="ltr">
                    {move.direction > 0 ? '+' : '−'}
                    {figure(move.quantity)}
                  </bdi>{' '}
                  <span className="text-ink-muted">{move.baseUnitSymbol}</span>
                </td>
                <td className="px-4 py-3 text-ink-soft">{move.userName}</td>
                <td className="max-w-md px-4 py-3 text-ink-muted">{move.notes ?? '—'}</td>
                <td className="px-4 py-3 text-end">
                  {move.isReversed ? (
                    <span className="rounded-full bg-line px-2.5 py-0.5 text-xs font-semibold whitespace-nowrap text-ink-muted">
                      {t('correct.reversed')}
                    </span>
                  ) : (
                    canReverse &&
                    move.movementTypeName === 'Receive' && (
                      <button
                        type="button"
                        className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-bad/40 hover:bg-bad-soft hover:text-bad"
                        onClick={() => {
                          setReversing({
                            id: move.id,
                            label: `${String(move.quantity)} ${move.baseUnitSymbol} ${move.materialName}`,
                          });
                        }}
                      >
                        {t('correct.reverse')}
                      </button>
                    )
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <LoadMore
        hasMore={movements.hasMore}
        isLoadingMore={movements.isLoadingMore}
        onLoadMore={movements.loadMore}
        shown={movements.items.length}
        total={movements.total}
      />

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
    </section>
  );
}

function asOption({ id, name }: { id: number; name: string }): {
  value: string;
  label: string;
} {
  return { value: String(id), label: name };
}
