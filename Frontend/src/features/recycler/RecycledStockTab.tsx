import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { LoadMore } from '../../components/ui/LoadMore';
import { useAuth } from '../../hooks/useAuth';
import { useDebouncedValue } from '../../hooks/useDebouncedValue';
import { usePagedList } from '../../hooks/usePagedList';
import { useTranslation } from '../../hooks/useTranslation';
import { RoleNames } from '../../lib/roles';
import { LabelPrintScreen } from '../labels/LabelPrintScreen';
import { recyclerApi, type RecycledContainerDto, type RecyclerPage } from './api';
import { ContainerEditDialog } from './ContainerEditDialog';
import { ContainerTable } from './ContainerTable';

/**
 * The recycled material in the store, colour by colour, and the containers it is in
 * (specification section 19.48).
 *
 * The ledger holds white, black and all the rest as three materials (19.72); this says what
 * colour it is and which containers hold it, so the storekeeper can find the black for a
 * black mix. A colour pressed narrows the list to its containers.
 */
export function RecycledStockTab({
  colour = null,
}: {
  /** The colour to open on: pressed on a white or black recycle in Inventory. */
  colour?: number | null;
}): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const { hasRole } = useAuth();
  const canCorrect = hasRole(
    RoleNames.Administrator,
    RoleNames.Supervisor,
    RoleNames.RecyclerOperator,
  );

  const [colorId, setColorId] = useState<number | null>(colour);
  const [showEmpty, setShowEmpty] = useState(false);
  const [search, setSearch] = useState('');
  const searched = useDebouncedValue(search);
  const [printing, setPrinting] = useState<string | null>(null);
  const [correcting, setCorrecting] = useState<RecycledContainerDto | null>(null);

  const stock = useQuery({
    queryKey: ['recycled-stock'],
    queryFn: () => recyclerApi.stock(),
  });

  // Searched and filtered on the server, a page at a time (section 19.41).
  const containers = usePagedList<RecycledContainerDto, RecyclerPage>(
    ['recycled-containers', colorId, showEmpty, searched],
    (after) =>
      recyclerApi.containers(
        { inStoreOnly: !showEmpty, colorId, search: searched },
        after,
      ),
  );

  function refresh(): void {
    void queryClient.invalidateQueries({ queryKey: ['recycled-stock'] });
    void queryClient.invalidateQueries({ queryKey: ['recycled-containers'] });
    void queryClient.invalidateQueries({ queryKey: ['recycler'] });
    void queryClient.invalidateQueries({ queryKey: ['inventory'] });
    void queryClient.invalidateQueries({ queryKey: ['inventory-movements'] });
  }

  const colours = stock.data?.byColour ?? [];

  return (
    <>
      <section className="mb-6">
        <div className="mb-3 flex items-baseline justify-between gap-3">
          <h2 className="text-lg font-bold text-ink">{t('recycler.recycledMaterial')}</h2>
          <p className="text-sm text-ink-muted">
            {t('recycler.inStore')}:{' '}
            <strong className="text-ink tabular-nums">
              {(stock.data?.total ?? 0).toFixed(1)} kg
            </strong>
          </p>
        </div>

        {colours.length === 0 && !stock.isPending && (
          <p className="rounded-control border border-line bg-canvas px-4 py-3 text-sm text-ink-soft">
            {t('recycler.noneInStore')}
          </p>
        )}

        <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-5">
          {colours.map((colour) => (
            <button
              key={colour.colorId}
              type="button"
              onClick={() => {
                setColorId((current) =>
                  current === colour.colorId ? null : colour.colorId,
                );
              }}
              className={[
                'card p-4 text-start transition-colors',
                colorId === colour.colorId
                  ? 'border-brand-600 bg-brand-50'
                  : 'hover:border-brand-200 hover:bg-brand-50',
              ].join(' ')}
            >
              <p className="text-sm font-semibold text-ink-soft">{colour.colorName}</p>
              <p className="text-2xl font-bold text-ink tabular-nums">
                {colour.weight.toFixed(1)}{' '}
                <span className="text-sm text-ink-muted">kg</span>
              </p>
              <p className="text-xs text-ink-muted">
                {colour.containers}{' '}
                {colour.containers === 1
                  ? t('recycler.containerOne')
                  : t('recycler.containersCount')}
              </p>
              {colour.materialName !== null && (
                <p className="text-xs text-ink-muted">{colour.materialName}</p>
              )}
            </button>
          ))}
        </div>
      </section>

      <section className="mb-4 flex flex-wrap items-center gap-3">
        <input
          type="search"
          className="field-input max-w-xs"
          placeholder={t('recycler.searchContainers')}
          aria-label={t('recycler.searchContainers')}
          value={search}
          onChange={(event) => {
            setSearch(event.target.value);
          }}
        />
        <label className="flex items-center gap-2 text-sm text-ink-soft">
          <input
            type="checkbox"
            className="h-4 w-4"
            checked={showEmpty}
            onChange={(event) => {
              setShowEmpty(event.target.checked);
            }}
          />
          {t('recycler.showEmpty')}
        </label>
        {colorId !== null && (
          <button
            type="button"
            className="text-sm font-medium text-brand-700 hover:underline"
            onClick={() => {
              setColorId(null);
            }}
          >
            {t('recycler.everyColour')}
          </button>
        )}
      </section>

      {containers.isPending && (
        <p className="p-6 text-ink-muted">{t('common.loading')}</p>
      )}

      {!containers.isPending && containers.items.length === 0 && (
        <p className="card p-8 text-center text-ink-muted">
          {t('recycler.noContainersMatch')}
        </p>
      )}

      {containers.items.length > 0 && (
        <div className="card overflow-x-auto">
          <ContainerTable
            containers={containers.items}
            canCorrect={canCorrect}
            showShift
            onPrint={(c) => {
              setPrinting(c.barcode);
            }}
            onCorrect={setCorrecting}
          />
        </div>
      )}
      <LoadMore
        hasMore={containers.hasMore}
        isLoadingMore={containers.isLoadingMore}
        onLoadMore={containers.loadMore}
        shown={containers.items.length}
        total={containers.total}
      />

      {correcting !== null && (
        <ContainerEditDialog
          container={correcting}
          onClose={() => {
            setCorrecting(null);
          }}
          onSaved={refresh}
        />
      )}

      {printing !== null && (
        <LabelPrintScreen
          barcodes={[printing]}
          headline={printing}
          onClose={() => {
            setPrinting(null);
          }}
        />
      )}
    </>
  );
}
