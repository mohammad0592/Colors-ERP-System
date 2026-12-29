import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import {
  Cell,
  DataTable,
  EmptyState,
  Row,
  TableSkeleton,
  type Column,
} from '../../components/ui/DataTable';
import { Drawer } from '../../components/ui/Drawer';
import { FilterBar, FilterSelect, SearchBox } from '../../components/ui/Filters';
import { asOption, chosenLabel } from '../../components/ui/filterOption';
import { PeriodPicker } from '../../components/ui/PeriodPicker';
import { RowButton, RowMenu, type RowAction } from '../../components/ui/RowMenu';
import { Segmented } from '../../components/ui/Segmented';
import { StatCard, StatRow } from '../../components/ui/StatCard';
import { useAuth } from '../../hooks/useAuth';
import { useTranslation } from '../../hooks/useTranslation';
import { useUrlFilters } from '../../hooks/useUrlFilters';
import { today } from '../../lib/dates';
import { figure } from '../../lib/figures';
import type { TranslationKey } from '../../lib/i18n/en';
import { includes, parsePeriod, periodName, periodText } from '../../lib/period';
import { RoleNames } from '../../lib/roles';
import { AdjustStockDialog } from './AdjustStockDialog';
import { inventoryApi, type MaterialScope, type MaterialStockDto } from './api';
import { BalanceCells } from './Balance';
import { MaterialHistory } from './MaterialHistory';
import {
  isAt,
  LEVELS,
  matching,
  nextSort,
  parseSort,
  rowsOf,
  sorted,
  type Level,
  type MaterialRow,
  type SortKey,
} from './materialFilter';
import { LowBadge, StockLevel } from './StockLevel';
import { StockMovements } from './StockMovements';

const LEVEL_WORDS: Record<Level, TranslationKey> = {
  some: 'field.inStock',
  low: 'inventory.belowMinimum',
  none: 'inventory.noneLeft',
};

/**
 * The raw material or the packing in the store, and what moved it (specification sections 6,
 * 19.78 and 19.79).
 *
 * Every active material is listed, including those never received — a material at zero is
 * exactly what the storekeeper needs to see, and a row missing from the list says nothing
 * at all.
 *
 * The days, the search and the category hold for the stock and for the movements alike. One
 * material opens in a panel at the side, with its months and its own movements.
 */
export function MaterialsTab({
  scope,
  onOpenColour,
}: {
  scope: MaterialScope;
  /** Opens the containers of a recycled material, by its colour. */
  onOpenColour: (colour: number | null) => void;
}): ReactElement {
  const { t, language } = useTranslation();
  const queryClient = useQueryClient();
  const { hasRole } = useAuth();
  const canAdjust = hasRole(RoleNames.Administrator, RoleNames.Supervisor);
  const canCount = hasRole(RoleNames.Administrator, RoleNames.Stocktaker);
  const [adjusting, setAdjusting] = useState<MaterialStockDto | null>(null);

  const { values, set, clear, cleared } = useUrlFilters([
    'period',
    'view',
    'q',
    'category',
    'moved',
    'level',
    'sort',
    'material',
    'type',
    'by',
  ]);
  const period = parsePeriod(values.period);
  const inPeriod = period.from !== null || period.to !== null;
  const showsMovements = values.view === 'movements';
  const level = LEVELS.find((each) => each === values.level) ?? null;
  const sort = parseSort(values.sort);

  const stock = useQuery({
    queryKey: ['inventory'],
    queryFn: () => inventoryApi.stock(),
  });
  // Starts with 'inventory', so whatever moves the stock has this read again with it.
  const balances = useQuery({
    queryKey: ['inventory', 'period', scope, period.from, period.to],
    queryFn: () => inventoryApi.period(scope, period.from, period.to),
    enabled: inPeriod && !showsMovements,
    placeholderData: keepPreviousData,
  });
  const choices = useQuery({
    queryKey: ['inventory', 'movement-choices', scope],
    queryFn: () => inventoryApi.movementChoices(scope),
  });

  function invalidate(): void {
    void queryClient.invalidateQueries({ queryKey: ['inventory'] });
    void queryClient.invalidateQueries({ queryKey: ['inventory-movements'] });
  }

  const section = (stock.data ?? []).filter(
    (row) => row.issuedOnTickets === (scope === 'RawOnly'),
  );
  // "Did not move" is about the days, so without any it does not filter.
  const moved = inPeriod ? values.moved : '';
  const found = matching(
    rowsOf(section, inPeriod ? balances.data : undefined),
    values.q,
    values.category,
    moved,
  );
  const rows = sorted(
    level === null ? found : found.filter((row) => isAt(level, row)),
    sort,
  );
  const chosen =
    section.find((row) => String(row.materialId) === values.material) ?? null;

  const categories = [
    ...new Map(section.map((row) => [String(row.categoryId), row.categoryName])),
  ].map(([value, label]) => ({ value, label }));
  const movedOptions = [
    { value: 'yes', label: t('inventory.moved') },
    { value: 'no', label: t('inventory.didNotMove') },
  ];
  const types = (choices.data?.types ?? []).map(asOption);
  const people = (choices.data?.users ?? []).map(asOption);

  /** The filters shown now, and for each that is on, its name. */
  const shown = (
    showsMovements
      ? ([
          ['q', ''],
          ['category', chosenLabel(categories, values.category)],
          ['type', chosenLabel(types, values.type)],
          ['by', chosenLabel(people, values.by)],
        ] as const)
      : ([
          ['q', ''],
          ['category', chosenLabel(categories, values.category)],
          ['moved', chosenLabel(movedOptions, moved)],
          ['level', level === null ? '' : t(LEVEL_WORDS[level])],
        ] as const)
  ).filter(([key]) => (key === 'moved' ? moved : values[key]) !== '');
  const clearAll = (): void => {
    clear(shown.map(([key]) => key));
  };

  const heading = (by: SortKey, label: TranslationKey): Column => ({
    label: t(label),
    end: by !== 'name',
    sort: {
      order: sort?.by === by ? sort.order : null,
      onSort: () => {
        const next = nextSort(sort, by);
        set({ sort: next === null ? '' : `${next.by}.${next.order}` });
      },
    },
  });
  const columns: Column[] = [
    heading('name', 'term.material'),
    ...(inPeriod
      ? [
          heading('opening', 'inventory.opening'),
          heading('in', 'inventory.cameIn'),
          heading('out', 'inventory.wentOut'),
          heading('closing', 'inventory.closing'),
        ]
      : [
          { label: t('field.category') },
          heading('stock', 'field.inStock'),
          { label: t('inventory.level') },
        ]),
    { label: t('inventory.actions'), hidden: true },
  ];

  const filters = [
    ...(categories.length > 1 || values.category !== ''
      ? [
          <FilterSelect
            key="category"
            label={t('field.category')}
            every={t('inventory.everyCategory')}
            value={values.category}
            options={categories}
            onChange={(category) => {
              set({ category });
            }}
          />,
        ]
      : []),
    ...(showsMovements
      ? [
          <FilterSelect
            key="type"
            label={t('inventory.movement')}
            every={t('inventory.everyMovement')}
            value={values.type}
            options={types}
            onChange={(type) => {
              set({ type });
            }}
          />,
          <FilterSelect
            key="by"
            label={t('inventory.movedBy')}
            every={t('inventory.byAnyone')}
            value={values.by}
            options={people}
            onChange={(by) => {
              set({ by });
            }}
          />,
        ]
      : inPeriod
        ? [
            <FilterSelect
              key="moved"
              label={t('inventory.movedOrNot')}
              every={t('inventory.movedOrNot')}
              value={values.moved}
              options={movedOptions}
              onChange={(next) => {
                set({ moved: next });
              }}
            />,
          ]
        : []),
  ];

  const bar = (
    <FilterBar
      few
      applied={shown.map(([key, label]) => ({
        label: key === 'q' ? `“${values.q}”` : label,
        onRemove: () => {
          clear([key]);
        },
      }))}
      onClear={clearAll}
      search={
        <SearchBox
          key={cleared}
          value={values.q}
          placeholder={t('inventory.searchMaterials')}
          onChange={(q) => {
            set({ q });
          }}
        />
      }
    >
      {filters.length === 0 ? undefined : filters}
    </FilterBar>
  );

  return (
    <>
      <PeriodPicker
        period={period}
        firstYear={choices.data?.firstYear}
        onChange={(next) => {
          set({ period: periodText(next) });
        }}
      >
        <Segmented
          label={t('stock.view')}
          value={showsMovements ? 'movements' : 'stock'}
          options={[
            { value: 'stock', label: t('inventory.stock') },
            { value: 'movements', label: t('inventory.movements') },
          ]}
          onChange={(view) => {
            set({ view: view === 'stock' ? '' : view });
          }}
        />
      </PeriodPicker>

      {showsMovements ? (
        <StockMovements
          filter={{
            scope,
            materialId: null,
            categoryId: values.category,
            search: values.q,
            movementTypeId: values.type,
            userId: values.by,
            from: period.from,
            to: period.to,
          }}
          canReverse={canAdjust}
          onChanged={invalidate}
          onClear={shown.length === 0 ? undefined : clearAll}
        >
          {bar}
        </StockMovements>
      ) : (
        <>
          <StatRow label={t('inventory.stock')}>
            <StatCard
              label={t('inventory.allMaterials')}
              value={stock.isSuccess ? figure(found.length) : '…'}
              icon="inventory"
              active={level === null}
              onPress={() => {
                set({ level: '' });
              }}
            />
            {LEVELS.map((each) => {
              const count = found.filter((row) => isAt(each, row)).length;
              const isBad = each !== 'some' && count > 0;
              return (
                <StatCard
                  key={each}
                  label={t(LEVEL_WORDS[each])}
                  value={stock.isSuccess ? figure(count) : '…'}
                  icon={each === 'some' ? 'check' : 'warning'}
                  tone={!isBad ? 'normal' : each === 'low' ? 'warn' : 'bad'}
                  active={level === each}
                  onPress={() => {
                    set({ level: level === each ? '' : each });
                  }}
                />
              );
            })}
          </StatRow>

          <section className="card @container" aria-label={t('inventory.stock')}>
            {bar}
            {inPeriod && (
              <p className="border-b border-line px-4 py-2 text-sm font-semibold text-ink">
                {periodName(period, language)}
              </p>
            )}
            {stock.isPending ? (
              <TableSkeleton label={t('common.loading')} />
            ) : stock.isError || (inPeriod && balances.isError) ? (
              <EmptyState
                failed
                text={t(
                  stock.isError ? 'inventory.loadFailed' : 'inventory.periodFailed',
                )}
                action={{
                  label: t('common.tryAgain'),
                  onPress: () => {
                    void stock.refetch();
                    if (inPeriod) void balances.refetch();
                  },
                }}
              />
            ) : rows.length === 0 ? (
              <EmptyState
                icon={section.length === 0 ? 'inventory' : 'search'}
                text={t(
                  section.length === 0
                    ? 'inventory.noMaterials'
                    : 'filter.nothingMatches',
                )}
                action={
                  shown.length === 0
                    ? undefined
                    : { label: t('filter.clear'), onPress: clearAll }
                }
              />
            ) : (
              <DataTable label={t('term.materials')} columns={columns}>
                {rows.map((row) => (
                  <MaterialLine
                    key={row.stock.materialId}
                    row={row}
                    inPeriod={inPeriod}
                    // Days that reach today close on what is there now: one figure for both.
                    endsBefore={!includes(period, today())}
                    chosen={chosen?.materialId === row.stock.materialId}
                    onOpenColour={onOpenColour}
                    onOpen={() => {
                      set({ material: String(row.stock.materialId) });
                    }}
                    actions={
                      // Recycled material is counted by its containers, in a stocktake
                      // (section 19.75).
                      row.stock.isRecycled
                        ? canCount
                          ? [{ label: t('nav.stocktaking'), to: '/stocktaking' }]
                          : []
                        : canAdjust
                          ? [
                              {
                                label: t('inventory.stockCount'),
                                onSelect: () => {
                                  setAdjusting(row.stock);
                                },
                              },
                            ]
                          : []
                    }
                  />
                ))}
              </DataTable>
            )}
          </section>
        </>
      )}

      {chosen !== null && (
        <Drawer
          title={chosen.name}
          subtitle={
            <span className="flex flex-wrap items-center gap-x-3 gap-y-1">
              <span className="font-mono text-xs">{chosen.code}</span>
              <span>
                {t('field.inStock')}{' '}
                <strong className="text-ink tabular-nums">
                  {figure(chosen.currentQuantity)} {chosen.baseUnitSymbol}
                </strong>
              </span>
              <LowBadge material={chosen} />
            </span>
          }
          onClose={() => {
            set({ material: '' });
          }}
        >
          <MaterialHistory
            material={chosen}
            period={period}
            onChoose={(next) => {
              set({ period: periodText(next) });
            }}
          />
          <h3 className="mt-8 mb-3 text-base font-bold text-ink">
            {t('inventory.movements')}
            {inPeriod && ` — ${periodName(period, language)}`}
          </h3>
          <StockMovements
            filter={{
              scope,
              materialId: chosen.materialId,
              categoryId: '',
              search: '',
              movementTypeId: '',
              userId: '',
              from: period.from,
              to: period.to,
            }}
            ofOne
            canReverse={canAdjust}
            onChanged={invalidate}
          />
        </Drawer>
      )}

      {adjusting !== null && (
        <AdjustStockDialog
          material={adjusting}
          onClose={() => {
            setAdjusting(null);
          }}
          onAdjusted={invalidate}
        />
      )}
    </>
  );
}

function MaterialLine({
  row: { stock, balance },
  inPeriod,
  endsBefore,
  chosen,
  actions,
  onOpen,
  onOpenColour,
}: {
  row: MaterialRow;
  inPeriod: boolean;
  endsBefore: boolean;
  chosen: boolean;
  actions: RowAction[];
  onOpen: () => void;
  onOpenColour: (colour: number | null) => void;
}): ReactElement {
  const { t } = useTranslation();
  return (
    <Row chosen={chosen}>
      <Cell wide>
        <span className="flex flex-wrap items-center gap-x-2 gap-y-1">
          <span className="font-semibold text-ink">{stock.name}</span>
          <LowBadge material={stock} />
        </span>
        <span className="mt-0.5 block font-mono text-xs">{stock.code}</span>
        {stock.isRecycled && (
          <RecycledIn
            row={stock}
            onOpen={() => {
              onOpenColour(stock.recycledColorId);
            }}
          />
        )}
      </Cell>
      {inPeriod ? (
        <BalanceCells
          balance={balance}
          unit={stock.baseUnitSymbol}
          now={endsBefore ? stock.currentQuantity : undefined}
        />
      ) : (
        <>
          <Cell label={t('field.category')}>{stock.categoryName}</Cell>
          <Cell end label={t('field.inStock')}>
            <span className="text-base font-bold text-ink">
              {figure(stock.currentQuantity)}
            </span>{' '}
            {stock.baseUnitSymbol}
          </Cell>
          <Cell wide>
            <StockLevel material={stock} />
          </Cell>
        </>
      )}
      <Cell wide>
        <span className="flex items-center justify-end gap-1">
          <RowButton
            label={t('inventory.history')}
            name={`${t('inventory.history')} — ${stock.name}`}
            onClick={onOpen}
          />
          <RowMenu
            label={`${t('inventory.actions')} — ${stock.name}`}
            actions={actions}
          />
        </span>
      </Cell>
    </Row>
  );
}

/**
 * What a recycled material's figure is made of: its containers (section 19.75). Stock in no
 * container cannot be issued, so it is said beside the figure that includes it.
 */
function RecycledIn({
  row,
  onOpen,
}: {
  row: MaterialStockDto;
  onOpen: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const loose = Math.round((row.currentQuantity - (row.inContainers ?? 0)) * 1000) / 1000;

  return (
    <span className="mt-1 block text-xs font-medium">
      <button
        type="button"
        className="text-start text-brand-700 hover:underline"
        onClick={onOpen}
      >
        {t('inventory.inContainers')} {row.containers ?? 0}{' '}
        {row.containers === 1
          ? t('recycler.containerOne')
          : t('recycler.containersCount')}
      </button>
      {loose > 0 && (
        <span className="mt-1 block w-fit rounded-control bg-warn-soft px-2 py-0.5 text-warn-ink">
          {figure(loose)} {row.baseUnitSymbol} {t('inventory.inNoContainer')}
        </span>
      )}
    </span>
  );
}
