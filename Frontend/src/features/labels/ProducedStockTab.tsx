import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { Link } from 'react-router-dom';
import {
  Cell,
  DataTable,
  EmptyState,
  Row,
  TableSkeleton,
} from '../../components/ui/DataTable';
import { FilterBar, FilterSelect, SearchBox } from '../../components/ui/Filters';
import { asOption, chosenLabel } from '../../components/ui/filterOption';
import { LoadMore } from '../../components/ui/LoadMore';
import { PeriodPicker } from '../../components/ui/PeriodPicker';
import { ReasonDialog } from '../../components/ui/ReasonDialog';
import { RowButton, RowMenu, type RowAction } from '../../components/ui/RowMenu';
import { Segmented } from '../../components/ui/Segmented';
import { StatusBadge, type Tone } from '../../components/ui/StatusBadge';
import { useAuth } from '../../hooks/useAuth';
import { usePagedList } from '../../hooks/usePagedList';
import { useTranslation } from '../../hooks/useTranslation';
import { useUrlFilters } from '../../hooks/useUrlFilters';
import { figure } from '../../lib/figures';
import { parsePeriod, periodText } from '../../lib/period';
import { RoleNames } from '../../lib/roles';
import { EditRollFiguresDialog } from '../production/EditRollFiguresDialog';
import { formatDate } from '../shifts/shiftFormat';
import { thermoApi } from '../thermo/api';
import {
  producedStockApi,
  STOCK_AGES,
  type ProducedKind,
  type ProducedStockFilter,
  type ProducedStockItemDto,
} from './api';
import { LabelPrintScreen } from './LabelPrintScreen';
import { ProducedFigures, ProducedTotals } from './ProducedSummary';
import { canEditRoll } from './rollEdit';

/** The filters that narrow the list, besides the days. */
const NARROWING = ['q', 'type', 'colour', 'shift', 'status', 'age'] as const;

/** Not a status, but the question asked most: what is in the warehouse now. */
const IN_STORE = 'store';

/**
 * The rolls, the bags or the pallets as stock (specification sections 8 to 10 and 19.78).
 *
 * Every status is shown until one is chosen, not only the usable ones. A roll that was
 * scrapped and a bag that is already on a pallet are exactly what somebody is looking for
 * when they cannot find something.
 *
 * Read a page at a time as it is scrolled, and searched on the server over everything
 * ever made (section 19.41): a bag from last year is found by its label without
 * scrolling back to last year.
 */
export function ProducedStockTab({ kind }: { kind: ProducedKind }): ReactElement {
  const { t } = useTranslation();
  const { values, set, clear, cleared } = useUrlFilters([
    ...NARROWING,
    'period',
    'sort',
    'view',
    'split',
  ]);
  const period = parsePeriod(values.period);
  const filter: ProducedStockFilter = {
    kind,
    search: values.q,
    status: values.status === IN_STORE ? '' : values.status,
    inStoreOnly: values.status === IN_STORE,
    typeId: values.type,
    colorId: values.colour,
    shiftId: values.shift,
    from: period.from,
    to: period.to,
    age: values.age,
  };
  const showsTotals = values.view === 'totals';
  const oldestFirst = values.sort === 'oldest';

  const [labelFor, setLabelFor] = useState<string | null>(null);
  const queryClient = useQueryClient();
  const { hasRole } = useAuth();
  // Whoever packs the bags finds the bad ones (section 19.27).
  const canMarkDefective = hasRole(
    RoleNames.Administrator,
    RoleNames.Supervisor,
    RoleNames.ThermoOperator,
  );
  const [defective, setDefective] = useState<{ id: number; barcode: string } | null>(
    null,
  );
  // The administrator puts a roll's figures right from here — its weight and length, and
  // its roll test (sections 19.62 and 19.63) — until it goes into the thermo, whose run
  // was made from them.
  const canMeasure = hasRole(RoleNames.Administrator);
  const [measuring, setMeasuring] = useState<ProducedStockItemDto | null>(null);

  const items = usePagedList<ProducedStockItemDto>(
    ['produced-stock', filter, oldestFirst],
    (after) => producedStockApi.list(filter, oldestFirst, after),
    { enabled: !showsTotals },
  );
  // From the server rather than from the rows loaded so far, which are one page and would
  // leave out a colour further back.
  const choices = useQuery({
    queryKey: ['produced-stock', 'choices', kind],
    queryFn: () => producedStockApi.choices(kind),
  });
  const types = (choices.data?.types ?? []).map(asOption);
  const colours = (choices.data?.colours ?? []).map(asOption);
  const statuses = [
    { value: IN_STORE, label: t('stock.inStoreNow') },
    ...(choices.data?.statuses ?? []).map((status) => ({ value: status, label: status })),
  ];
  const shifts = (choices.data?.shifts ?? []).map(({ id, name }) => ({
    value: String(id),
    label: `${t('term.shift')} ${name}`,
  }));
  const ages = STOCK_AGES.map((age) => ({
    value: age,
    label: `${age} ${t('stock.days')}`,
  }));
  const named = {
    q: `“${values.q}”`,
    type: chosenLabel(types, values.type),
    colour: chosenLabel(colours, values.colour),
    shift: chosenLabel(shifts, values.shift),
    status: chosenLabel(statuses, values.status),
    age: chosenLabel(ages, values.age),
  };
  const applied = NARROWING.filter((key) => values[key] !== '').map((key) => ({
    label: named[key],
    onRemove: () => {
      clear([key]);
    },
  }));
  const clearAll = (): void => {
    clear(NARROWING);
  };

  function actionsOf(item: ProducedStockItemDto): RowAction[] {
    return [
      ...(item.barcode === ''
        ? []
        : [
            {
              label: t('stock.trace'),
              to: `/trace?code=${encodeURIComponent(item.barcode)}`,
            },
          ]),
      ...(item.kind === 'Roll' && canMeasure && canEditRoll(item.status)
        ? [
            {
              label: t('stock.edit'),
              onSelect: () => {
                setMeasuring(item);
              },
            },
          ]
        : []),
      // A bag waiting for a pallet. One on a pallet is taken off first.
      ...(item.kind === 'Bag' && item.isAvailable && canMarkDefective
        ? [
            {
              label: t('correct.defective'),
              danger: true,
              onSelect: () => {
                setDefective({ id: item.id, barcode: item.barcode });
              },
            },
          ]
        : []),
    ];
  }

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
          value={showsTotals ? 'totals' : 'list'}
          options={[
            { value: 'list', label: t('stock.list') },
            { value: 'totals', label: t('stock.totals') },
          ]}
          onChange={(view) => {
            set({ view: view === 'list' ? '' : view });
          }}
        />
      </PeriodPicker>

      <ProducedFigures filter={filter} split={values.split} />

      <section className="card @container" aria-label={t(HEADINGS[kind])}>
        <FilterBar
          applied={applied}
          onClear={clearAll}
          order={
            showsTotals ? undefined : (
              <FilterSelect
                label={t('stock.order')}
                every={t('stock.newestFirst')}
                value={values.sort}
                options={[{ value: 'oldest', label: t('stock.oldestFirst') }]}
                onChange={(sort) => {
                  set({ sort });
                }}
              />
            )
          }
          search={
            <SearchBox
              key={cleared}
              value={values.q}
              placeholder={t(SEARCH[kind])}
              onChange={(q) => {
                set({ q });
              }}
            />
          }
        >
          <FilterSelect
            label={t(kind === 'Roll' ? 'term.recipe' : 'term.product')}
            every={t(kind === 'Roll' ? 'stock.everyRecipe' : 'stock.everyProduct')}
            value={values.type}
            options={types}
            onChange={(type) => {
              set({ type });
            }}
          />
          <FilterSelect
            label={t('term.colour')}
            every={t('pallets.allColours')}
            value={values.colour}
            options={colours}
            onChange={(colour) => {
              set({ colour });
            }}
          />
          <FilterSelect
            label={t('field.status')}
            every={t('stock.anyStatus')}
            value={values.status}
            options={statuses}
            onChange={(status) => {
              set({ status });
            }}
          />
          <FilterSelect
            label={t('term.shift')}
            every={t('stock.everyShift')}
            value={values.shift}
            options={shifts}
            onChange={(shift) => {
              set({ shift });
            }}
          />
          <FilterSelect
            label={t('stock.age')}
            every={t('stock.anyAge')}
            value={values.age}
            options={ages}
            onChange={(age) => {
              // Age is asked of what is still here. A roll formed long ago is not old stock.
              set({
                age,
                ...(age !== '' && values.status === '' ? { status: IN_STORE } : {}),
              });
            }}
          />
        </FilterBar>

        {showsTotals ? (
          <ProducedTotals
            filter={filter}
            split={values.split}
            onSplit={(split) => {
              set({
                split,
                ...(split === 'Age' && values.status === '' ? { status: IN_STORE } : {}),
              });
            }}
            onOpen={set}
          />
        ) : items.isPending ? (
          <TableSkeleton label={t('common.loading')} />
        ) : items.isError ? (
          <EmptyState failed text={t('stock.loadFailed')} />
        ) : items.items.length === 0 ? (
          <EmptyState
            icon={applied.length === 0 && values.period === '' ? 'packaging' : 'search'}
            text={t(
              applied.length === 0 && values.period === ''
                ? 'stock.nothingMade'
                : 'filter.nothingMatches',
            )}
            action={
              applied.length === 0
                ? undefined
                : { label: t('filter.clear'), onPress: clearAll }
            }
          />
        ) : (
          <>
            <DataTable
              label={t(HEADINGS[kind])}
              columns={[
                { label: t('term.barcode') },
                { label: t('stock.whatItIs') },
                { label: t('field.status') },
                { label: t('field.weight'), end: true },
                {
                  label: t(kind === 'Roll' ? 'field.length' : 'field.pieces'),
                  end: true,
                },
                { label: t('field.made') },
                { label: t('inventory.actions'), hidden: true },
              ]}
            >
              {items.items.map((item) => (
                <Row key={`${item.kind}-${String(item.id)}`}>
                  <Cell wide>
                    {item.barcode !== '' && (
                      <Link
                        to={`/trace?code=${encodeURIComponent(item.barcode)}`}
                        className="font-mono font-semibold text-brand-700 hover:underline"
                      >
                        {item.barcode}
                      </Link>
                    )}
                    {/* The roll's code and the general code of its kind (section 19.55). */}
                    <span className="mt-0.5 block font-mono text-xs" dir="ltr">
                      {item.code}
                      {item.generalCode !== null && ` · ${item.generalCode}`}
                    </span>
                  </Cell>
                  <Cell label={t('stock.whatItIs')}>
                    <span className="block font-medium text-ink">{item.description}</span>
                    {/* The shift that made it, the pallet it is on, or the line. */}
                    <span className="block text-xs">{item.whereabouts}</span>
                  </Cell>
                  <Cell label={t('field.status')}>
                    <StatusBadge tone={toneOf(item)}>{item.status}</StatusBadge>
                  </Cell>
                  <Cell end label={t('field.weight')} none={item.weight === null}>
                    <Measure value={item.weight} unit="kg" />
                  </Cell>
                  {kind === 'Roll' ? (
                    <Cell end label={t('field.length')} none={item.length === null}>
                      <Measure value={item.length} unit="m" />
                    </Cell>
                  ) : (
                    <Cell end label={t('field.pieces')} none={item.pieceCount === null}>
                      <Measure value={item.pieceCount} />
                    </Cell>
                  )}
                  <Cell label={t('field.made')} className="whitespace-nowrap">
                    {formatDate(item.productionDate)}
                  </Cell>
                  <Cell wide>
                    <span className="flex items-center justify-end gap-1">
                      {item.barcode !== '' && (
                        <RowButton
                          icon="print"
                          label={t('stock.label')}
                          name={`${t('stock.label')} — ${item.barcode}`}
                          onClick={() => {
                            setLabelFor(item.barcode);
                          }}
                        />
                      )}
                      <RowMenu
                        label={`${t('inventory.actions')} — ${item.barcode}`}
                        actions={actionsOf(item)}
                      />
                    </span>
                  </Cell>
                </Row>
              ))}
            </DataTable>
            <LoadMore
              hasMore={items.hasMore}
              isLoadingMore={items.isLoadingMore}
              onLoadMore={items.loadMore}
              shown={items.items.length}
              total={items.total}
            />
          </>
        )}
      </section>

      {measuring !== null && (
        <EditRollFiguresDialog
          rollId={measuring.id}
          rollCode={measuring.code}
          onClose={() => {
            setMeasuring(null);
          }}
        />
      )}

      {labelFor !== null && (
        <LabelPrintScreen
          barcodes={[labelFor]}
          onClose={() => {
            setLabelFor(null);
          }}
        />
      )}

      {defective !== null && (
        <ReasonDialog
          title={`${t('correct.defective')} — ${defective.barcode}`}
          explanation={t('correct.defectiveExplain')}
          question={t('correct.whyDefective')}
          confirmLabel={t('correct.markDefective')}
          onConfirm={async (reason) => {
            await thermoApi.markBagDefective(defective.id, reason);
            void queryClient.invalidateQueries({ queryKey: ['produced-stock'] });
            void queryClient.invalidateQueries({ queryKey: ['available-bags'] });
          }}
          onClose={() => {
            setDefective(null);
          }}
        />
      )}
    </>
  );
}

const HEADINGS = {
  Roll: 'term.rolls',
  Bag: 'term.bags',
  Pallet: 'term.pallets',
} as const;

/**
 * Green for what can be used, amber for what somebody has to do something about, red for
 * what is lost. The rest have gone on their way and are left grey, so they do not call.
 */
function toneOf(item: ProducedStockItemDto): Tone {
  if (item.isAvailable) return 'ok';
  switch (item.status) {
    case 'Needs test':
    case 'Not completed':
      return 'warn';
    case 'Defective':
    case 'Scrapped':
      return 'bad';
    case 'In thermo':
    case 'Assigned':
    case 'Opened':
    case 'Completed':
      return 'info';
    default:
      return 'neutral';
  }
}

function Measure({
  value,
  unit,
}: {
  value: number | null;
  unit?: string;
}): ReactElement | null {
  return value === null ? null : (
    <>
      <span className="font-semibold text-ink">{figure(value)}</span>
      {unit !== undefined && ` ${unit}`}
    </>
  );
}

const SEARCH = {
  Roll: 'stock.searchRolls',
  Bag: 'stock.searchBags',
  Pallet: 'stock.searchPallets',
} as const;
