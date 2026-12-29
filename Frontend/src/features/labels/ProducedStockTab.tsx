import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { Link } from 'react-router-dom';
import { Chip } from '../../components/ui/Chip';
import { FilterBar, FilterSelect, SearchBox } from '../../components/ui/Filters';
import { LoadMore } from '../../components/ui/LoadMore';
import { PeriodPicker } from '../../components/ui/PeriodPicker';
import { ReasonDialog } from '../../components/ui/ReasonDialog';
import { useAuth } from '../../hooks/useAuth';
import { usePagedList } from '../../hooks/usePagedList';
import { useTranslation } from '../../hooks/useTranslation';
import { useUrlFilters } from '../../hooks/useUrlFilters';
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
import { ProducedSummary } from './ProducedSummary';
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
  const active = NARROWING.filter((key) => values[key] !== '').length;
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
  const columns = kind === 'Roll' ? 11 : 10;

  return (
    <>
      <PeriodPicker
        period={period}
        firstYear={choices.data?.firstYear}
        onChange={(next) => {
          set({ period: periodText(next) });
        }}
      />

      <FilterBar
        active={active}
        onClear={() => {
          clear(NARROWING);
        }}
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
          options={(choices.data?.types ?? []).map(asOption)}
          onChange={(type) => {
            set({ type });
          }}
        />
        <FilterSelect
          label={t('term.colour')}
          every={t('pallets.allColours')}
          value={values.colour}
          options={(choices.data?.colours ?? []).map(asOption)}
          onChange={(colour) => {
            set({ colour });
          }}
        />
        <FilterSelect
          label={t('field.status')}
          every={t('stock.anyStatus')}
          value={values.status}
          options={[
            { value: IN_STORE, label: t('stock.inStoreNow') },
            ...(choices.data?.statuses ?? []).map((status) => ({
              value: status,
              label: status,
            })),
          ]}
          onChange={(status) => {
            set({ status });
          }}
        />
        <FilterSelect
          label={t('term.shift')}
          every={t('stock.everyShift')}
          value={values.shift}
          options={(choices.data?.shifts ?? []).map(({ id, name }) => ({
            value: String(id),
            label: `${t('term.shift')} ${name}`,
          }))}
          onChange={(shift) => {
            set({ shift });
          }}
        />
        <FilterSelect
          label={t('stock.age')}
          every={t('stock.anyAge')}
          value={values.age}
          options={STOCK_AGES.map((age) => ({
            value: age,
            label: `${age} ${t('stock.days')}`,
          }))}
          onChange={(age) => {
            // Age is asked of what is still here. A roll formed long ago is not old stock.
            set({
              age,
              ...(age !== '' && values.status === '' ? { status: IN_STORE } : {}),
            });
          }}
        />
        {!showsTotals && (
          <FilterSelect
            label={t('stock.order')}
            every={t('stock.newestFirst')}
            value={values.sort}
            options={[{ value: 'oldest', label: t('stock.oldestFirst') }]}
            onChange={(sort) => {
              set({ sort });
            }}
          />
        )}
      </FilterBar>

      <ProducedSummary
        filter={filter}
        showsGroups={showsTotals}
        split={values.split}
        onSplit={(split) => {
          set({
            split,
            ...(split === 'Age' && values.status === '' ? { status: IN_STORE } : {}),
          });
        }}
        onOpen={set}
      >
        <div className="flex gap-2" role="group" aria-label={t('stock.view')}>
          <Chip
            label={t('stock.list')}
            active={!showsTotals}
            onClick={() => {
              set({ view: '' });
            }}
          />
          <Chip
            label={t('stock.totals')}
            active={showsTotals}
            onClick={() => {
              set({ view: 'totals' });
            }}
          />
        </div>
      </ProducedSummary>

      {!showsTotals && items.isPending && (
        <p className="p-6 text-ink-muted">{t('common.loading')}</p>
      )}
      {!showsTotals && items.isError && (
        <p className="p-6 text-bad">{t('stock.loadFailed')}</p>
      )}

      {!showsTotals && !items.isPending && !items.isError && (
        <div className="card overflow-x-auto">
          <table className="w-full text-start text-sm">
            <thead>
              <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                <th className="px-4 py-3 text-start font-semibold">
                  {t('term.barcode')}
                </th>
                <th className="px-4 py-3 text-start font-semibold">{t('field.code')}</th>
                {/* Rolls only: the general code of its kind (section 19.55). */}
                {kind === 'Roll' && (
                  <th className="px-4 py-3 text-start font-semibold">
                    {t('stock.generalCode')}
                  </th>
                )}
                <th className="px-4 py-3 text-start font-semibold">
                  {t('stock.whatItIs')}
                </th>
                <th className="px-4 py-3 text-start font-semibold">
                  {t('field.status')}
                </th>
                <th className="px-4 py-3 text-start font-semibold">{t('stock.where')}</th>
                <th className="px-4 py-3 text-end font-semibold">{t('field.weight')}</th>
                <th className="px-4 py-3 text-end font-semibold">{t('field.length')}</th>
                <th className="px-4 py-3 text-end font-semibold">{t('field.pieces')}</th>
                <th className="px-4 py-3 text-start font-semibold">{t('field.made')}</th>
                <th className="px-4 py-3" />
              </tr>
            </thead>
            <tbody>
              {items.items.length === 0 && (
                <tr>
                  <td colSpan={columns} className="px-4 py-8 text-center text-ink-muted">
                    {active === 0 && values.period === ''
                      ? t('stock.nothingMade')
                      : t('filter.nothingMatches')}
                  </td>
                </tr>
              )}
              {items.items.map((item) => (
                <tr
                  key={`${item.kind}-${String(item.id)}`}
                  className="border-b border-line last:border-0"
                >
                  <td className="px-4 py-3 font-mono font-semibold text-ink">
                    {item.barcode}
                  </td>
                  <td className="px-4 py-3 font-mono text-xs text-ink-soft">
                    {item.code}
                  </td>
                  {kind === 'Roll' && (
                    <td className="px-4 py-3 font-mono text-xs whitespace-nowrap text-ink-soft">
                      {item.generalCode ?? '—'}
                    </td>
                  )}
                  <td className="px-4 py-3 text-ink-soft">{item.description}</td>
                  <td className="px-4 py-3">
                    <span
                      className={[
                        'rounded-full px-2.5 py-0.5 text-xs font-semibold whitespace-nowrap',
                        item.isAvailable
                          ? 'bg-ok-soft text-ok'
                          : 'bg-line text-ink-muted',
                      ].join(' ')}
                    >
                      {item.status}
                    </span>
                  </td>
                  <td className="px-4 py-3 text-ink-soft">{item.whereabouts}</td>
                  <td className="px-4 py-3 text-end tabular-nums text-ink-soft">
                    {item.weight ?? '—'}
                  </td>
                  <td className="px-4 py-3 text-end tabular-nums text-ink-soft">
                    {item.length ?? '—'}
                  </td>
                  <td className="px-4 py-3 text-end tabular-nums text-ink-soft">
                    {item.pieceCount?.toLocaleString('en-GB') ?? '—'}
                  </td>
                  <td className="px-4 py-3 whitespace-nowrap text-ink-muted">
                    {formatDate(item.productionDate)}
                  </td>
                  <td className="px-4 py-3">
                    <div className="flex justify-end gap-2">
                      {item.kind === 'Roll' && canMeasure && canEditRoll(item.status) && (
                        <button
                          type="button"
                          className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                          onClick={() => {
                            setMeasuring(item);
                          }}
                        >
                          {t('stock.edit')}
                        </button>
                      )}
                      {/* A bag waiting for a pallet. One on a pallet is taken off first. */}
                      {item.kind === 'Bag' && item.isAvailable && canMarkDefective && (
                        <button
                          type="button"
                          className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-bad/40 hover:bg-bad-soft hover:text-bad"
                          onClick={() => {
                            setDefective({ id: item.id, barcode: item.barcode });
                          }}
                        >
                          {t('correct.defective')}
                        </button>
                      )}
                      {item.barcode !== '' && (
                        <Link
                          to={`/trace?code=${encodeURIComponent(item.barcode)}`}
                          className="grid min-h-9 place-items-center rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                        >
                          {t('stock.trace')}
                        </Link>
                      )}
                      {item.barcode !== '' && (
                        <button
                          type="button"
                          className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                          onClick={() => {
                            setLabelFor(item.barcode);
                          }}
                        >
                          {t('stock.label')}
                        </button>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {!showsTotals && (
        <LoadMore
          hasMore={items.hasMore}
          isLoadingMore={items.isLoadingMore}
          onLoadMore={items.loadMore}
          shown={items.items.length}
          total={items.total}
        />
      )}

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

const SEARCH = {
  Roll: 'stock.searchRolls',
  Bag: 'stock.searchBags',
  Pallet: 'stock.searchPallets',
} as const;

function asOption({ id, name }: { id: number; name: string }): {
  value: string;
  label: string;
} {
  return { value: String(id), label: name };
}
