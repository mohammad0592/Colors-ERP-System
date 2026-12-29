import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { EmptyState, TableSkeleton } from '../../components/ui/DataTable';
import { FilterBar, FilterSelect, SearchBox } from '../../components/ui/Filters';
import { chosenLabel } from '../../components/ui/filterOption';
import { LoadMore } from '../../components/ui/LoadMore';
import { PeriodPicker } from '../../components/ui/PeriodPicker';
import { StatCard, StatRow } from '../../components/ui/StatCard';
import { useAuth } from '../../hooks/useAuth';
import { usePagedList } from '../../hooks/usePagedList';
import { useTranslation } from '../../hooks/useTranslation';
import { useUrlFilters } from '../../hooks/useUrlFilters';
import { figure } from '../../lib/figures';
import { parsePeriod, periodText } from '../../lib/period';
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
 * black mix. A colour pressed narrows the list to its containers, and so do the filters above
 * the list (section 19.78).
 */
export function RecycledStockTab(): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const { hasRole } = useAuth();
  const canCorrect = hasRole(
    RoleNames.Administrator,
    RoleNames.Supervisor,
    RoleNames.RecyclerOperator,
  );

  const { values, set, clear, cleared } = useUrlFilters([
    'period',
    'q',
    'colour',
    'empty',
  ]);
  const period = parsePeriod(values.period);
  const showEmpty = values.empty === 'yes';
  const [printing, setPrinting] = useState<string | null>(null);
  const [correcting, setCorrecting] = useState<RecycledContainerDto | null>(null);

  const stock = useQuery({
    queryKey: ['recycled-stock'],
    queryFn: () => recyclerApi.stock(),
  });

  // Searched and filtered on the server, a page at a time (section 19.41).
  const containers = usePagedList<RecycledContainerDto, RecyclerPage>(
    ['recycled-containers', values.colour, showEmpty, values.q, period.from, period.to],
    (after) =>
      recyclerApi.containers(
        {
          inStoreOnly: !showEmpty,
          colorId: values.colour,
          search: values.q,
          from: period.from,
          to: period.to,
        },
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

  const colourOptions = colours.map((colour) => ({
    value: String(colour.colorId),
    label: colour.colorName,
  }));
  const applied = [
    ...(values.q === ''
      ? []
      : [
          {
            label: `“${values.q}”`,
            onRemove: () => {
              clear(['q']);
            },
          },
        ]),
    ...(values.colour === ''
      ? []
      : [
          {
            label: chosenLabel(colourOptions, values.colour),
            onRemove: () => {
              clear(['colour']);
            },
          },
        ]),
    ...(showEmpty
      ? [
          {
            label: t('recycler.showEmpty'),
            onRemove: () => {
              clear(['empty']);
            },
          },
        ]
      : []),
  ];
  const clearAll = (): void => {
    clear(['q', 'colour', 'empty']);
  };

  return (
    <>
      <div className="mb-3 flex items-baseline justify-between gap-3">
        <h2 className="text-lg font-bold text-ink">{t('recycler.inStore')}</h2>
        <p className="text-lg font-bold text-ink tabular-nums">
          {figure(stock.data?.total ?? 0, 1)}{' '}
          <span className="text-sm text-ink-soft">kg</span>
        </p>
      </div>

      {colours.length === 0 && !stock.isPending && (
        <p className="card mb-4 px-4 py-3 text-sm text-ink-soft">
          {t('recycler.noneInStore')}
        </p>
      )}

      {colours.length > 0 && (
        <StatRow label={t('recycler.inStore')}>
          {colours.map((colour) => {
            const id = String(colour.colorId);
            return (
              <StatCard
                key={id}
                label={colour.colorName}
                value={figure(colour.weight, 1)}
                unit="kg"
                hint={`${String(colour.containers)} ${t(
                  colour.containers === 1
                    ? 'recycler.containerOne'
                    : 'recycler.containersCount',
                )}${colour.materialName === null ? '' : ` · ${colour.materialName}`}`}
                active={values.colour === id}
                onPress={() => {
                  set({ colour: values.colour === id ? '' : id });
                }}
              />
            );
          })}
        </StatRow>
      )}

      <h2 className="mt-6 mb-3 text-lg font-bold text-ink">{t('recycler.containers')}</h2>
      {/* The days they were filled. The figures above are what is in the store now. */}
      <PeriodPicker
        period={period}
        onChange={(next) => {
          set({ period: periodText(next) });
        }}
      />

      <section className="card @container" aria-label={t('recycler.containers')}>
        <FilterBar
          few
          applied={applied}
          onClear={clearAll}
          search={
            <SearchBox
              key={cleared}
              value={values.q}
              placeholder={t('recycler.searchContainers')}
              onChange={(q) => {
                set({ q });
              }}
            />
          }
        >
          <FilterSelect
            label={t('term.colour')}
            every={t('recycler.everyColour')}
            value={values.colour}
            options={colourOptions}
            onChange={(colour) => {
              set({ colour });
            }}
          />
          <FilterSelect
            label={t('field.status')}
            every={t('recycler.onlyFull')}
            value={values.empty}
            options={[{ value: 'yes', label: t('recycler.showEmpty') }]}
            onChange={(empty) => {
              set({ empty });
            }}
          />
        </FilterBar>

        {containers.isPending ? (
          <TableSkeleton label={t('common.loading')} />
        ) : containers.isError ? (
          <EmptyState failed text={t('recycler.loadFailed')} />
        ) : containers.items.length === 0 ? (
          <EmptyState
            text={t('recycler.noContainersMatch')}
            action={
              applied.length === 0
                ? undefined
                : { label: t('filter.clear'), onPress: clearAll }
            }
          />
        ) : (
          <>
            {containers.firstPage !== null && (
              <p className="border-b border-line px-4 py-2 text-sm text-ink-soft">
                <strong className="text-ink tabular-nums">
                  {figure(containers.firstPage.total)}
                </strong>{' '}
                {t(
                  containers.firstPage.total === 1
                    ? 'recycler.containerOne'
                    : 'recycler.containersCount',
                )}
                {' · '}
                <bdi>
                  <strong className="text-ink tabular-nums">
                    {figure(containers.firstPage.totalWeight, 1)} kg
                  </strong>{' '}
                  {t('recycler.whenFilled')}
                </bdi>
              </p>
            )}
            <ContainerTable
              containers={containers.items}
              canCorrect={canCorrect}
              showShift
              onPrint={(c) => {
                setPrinting(c.barcode);
              }}
              onCorrect={setCorrecting}
            />
            <LoadMore
              hasMore={containers.hasMore}
              isLoadingMore={containers.isLoadingMore}
              onLoadMore={containers.loadMore}
              shown={containers.items.length}
              total={containers.total}
            />
          </>
        )}
      </section>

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
