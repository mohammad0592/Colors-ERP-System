import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { useRef, useState, type ReactElement } from 'react';
import { Link } from 'react-router-dom';
import { Chip } from '../../components/ui/Chip';
import { FilterBar, FilterSelect, SearchBox } from '../../components/ui/Filters';
import { PeriodPicker } from '../../components/ui/PeriodPicker';
import { useAuth } from '../../hooks/useAuth';
import { useTranslation } from '../../hooks/useTranslation';
import { useUrlFilters } from '../../hooks/useUrlFilters';
import type { TranslationKey } from '../../lib/i18n/en';
import { figure } from '../../lib/figures';
import { today } from '../../lib/dates';
import { includes, parsePeriod, periodName, periodText } from '../../lib/period';
import { RoleNames } from '../../lib/roles';
import { AdjustStockDialog } from './AdjustStockDialog';
import { BalanceCells, BalanceHeadings } from './Balance';
import { inventoryApi, type MaterialScope, type MaterialStockDto } from './api';
import { MaterialHistory } from './MaterialHistory';
import {
  isAt,
  LEVELS,
  matching,
  rowsOf,
  type Level,
  type MaterialRow,
} from './materialFilter';
import { StockMovements } from './StockMovements';

const LEVEL_WORDS: Record<Level, TranslationKey> = {
  some: 'field.inStock',
  low: 'inventory.belowMinimum',
  none: 'inventory.noneLeft',
  moved: 'inventory.moved',
  still: 'inventory.didNotMove',
};

/**
 * The raw material or the packing in the store, and what moved it (specification sections 6
 * and 19.78).
 *
 * Every active material is listed, including those never received — a material at zero is
 * exactly what the storekeeper needs to see, and a row missing from the list says nothing
 * at all.
 *
 * The days chosen, the search and the category hold for the whole page: the table then says
 * what each material did in those days, and the movements under it are the ones that did it.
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
  const below = useRef<HTMLDivElement>(null);

  const { values, set, clear, cleared } = useUrlFilters([
    'period',
    'q',
    'category',
    'level',
    'material',
    'type',
    'by',
  ]);
  const period = parsePeriod(values.period);
  const inPeriod = period.from !== null || period.to !== null;
  // Days that reach today close on what is there now, and one figure is enough for both.
  const showsNow = !includes(period, today()) || !inPeriod;
  const level = LEVELS.find((each) => each === values.level) ?? null;

  const stock = useQuery({
    queryKey: ['inventory'],
    queryFn: () => inventoryApi.stock(),
  });
  // Starts with 'inventory', so whatever moves the stock has this read again with it.
  const balances = useQuery({
    queryKey: ['inventory', 'period', scope, period.from, period.to],
    queryFn: () => inventoryApi.period(scope, period.from, period.to),
    enabled: inPeriod,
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

  if (stock.isPending) {
    return <p className="p-6 text-ink-muted">{t('common.loading')}</p>;
  }

  if (stock.isError) {
    return <p className="p-6 text-bad">{t('inventory.loadFailed')}</p>;
  }

  const section = stock.data.filter(
    (row) => row.issuedOnTickets === (scope === 'RawOnly'),
  );
  const found = matching(
    rowsOf(section, inPeriod ? balances.data : undefined),
    values.q,
    values.category,
  );
  const rows = level === null ? found : found.filter((row) => isAt(level, row));
  const chosen =
    section.find((row) => String(row.materialId) === values.material) ?? null;
  const categories = [
    ...new Map(section.map((row) => [String(row.categoryId), row.categoryName])),
  ].map(([value, label]) => ({ value, label }));

  return (
    <>
      <PeriodPicker
        period={period}
        firstYear={choices.data?.firstYear}
        onChange={(next) => {
          const none = next.from === null && next.to === null;
          set({
            period: periodText(next),
            // "Did not move" is about the days; without any it would empty the table.
            ...(none && (level === 'moved' || level === 'still') ? { level: '' } : {}),
          });
        }}
      />

      <FilterBar
        active={[values.q, values.category].filter((value) => value !== '').length}
        onClear={() => {
          clear(['q', 'category']);
        }}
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
        {categories.length > 1 || values.category !== '' ? (
          <FilterSelect
            label={t('field.category')}
            every={t('inventory.everyCategory')}
            value={values.category}
            options={categories}
            onChange={(category) => {
              set({ category });
            }}
          />
        ) : undefined}
      </FilterBar>

      <section className="mb-4 flex flex-wrap gap-2">
        <Chip
          label={t('inventory.allMaterials')}
          count={found.length}
          active={level === null}
          onClick={() => {
            set({ level: '' });
          }}
        />
        {LEVELS.filter((each) => inPeriod || (each !== 'moved' && each !== 'still')).map(
          (each) => {
            const count = found.filter((row) => isAt(each, row)).length;
            return (
              <Chip
                key={each}
                label={t(LEVEL_WORDS[each])}
                count={count}
                active={level === each}
                tone={each === 'low' && count > 0 ? 'warn' : 'normal'}
                onClick={() => {
                  set({ level: each });
                }}
              />
            );
          },
        )}
      </section>

      {balances.isError && inPeriod && (
        <p role="alert" className="mb-3 text-sm font-medium text-bad">
          {t('inventory.periodFailed')}
        </p>
      )}

      <div className="card overflow-x-auto">
        <table className="w-full text-start text-sm" aria-label={t('term.materials')}>
          {inPeriod && (
            <caption className="px-4 pt-3 text-start text-sm font-semibold text-ink-soft">
              {periodName(period, language)}
            </caption>
          )}
          <thead>
            <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
              <th className="px-4 py-3 text-start font-semibold">{t('field.code')}</th>
              <th className="px-4 py-3 text-start font-semibold">{t('term.material')}</th>
              {inPeriod ? (
                <BalanceHeadings />
              ) : (
                <th className="px-4 py-3 text-start font-semibold">
                  {t('field.category')}
                </th>
              )}
              {showsNow && (
                <th className="px-4 py-3 text-end font-semibold">
                  {t(inPeriod ? 'inventory.inStockNow' : 'field.inStock')}
                </th>
              )}
              {!inPeriod && (
                <th className="px-4 py-3 text-end font-semibold">{t('field.minimum')}</th>
              )}
              <th className="px-4 py-3" />
            </tr>
          </thead>
          <tbody>
            {rows.length === 0 && (
              <tr>
                <td colSpan={8} className="px-4 py-8 text-center text-ink-muted">
                  {section.length === 0
                    ? t('inventory.noMaterials')
                    : t('filter.nothingMatches')}
                </td>
              </tr>
            )}
            {rows.map((row) => (
              <Row
                key={row.stock.materialId}
                row={row}
                inPeriod={inPeriod}
                showsNow={showsNow}
                canCount={canCount}
                canAdjust={canAdjust}
                isChosen={chosen?.materialId === row.stock.materialId}
                onOpenColour={onOpenColour}
                onHistory={() => {
                  const open = chosen?.materialId !== row.stock.materialId;
                  set({ material: open ? String(row.stock.materialId) : '' });
                  // It opens under the table, which can be longer than the screen.
                  if (open) below.current?.scrollIntoView({ behavior: 'smooth' });
                }}
                onAdjust={() => {
                  setAdjusting(row.stock);
                }}
              />
            ))}
          </tbody>
        </table>
      </div>

      <div ref={below} className="scroll-mt-20">
        {chosen !== null && (
          <MaterialHistory
            material={chosen}
            period={period}
            onChoose={(next) => {
              set({ period: periodText(next) });
            }}
          />
        )}
        <StockMovements
          filter={{
            scope,
            materialId: chosen?.materialId ?? null,
            // The search and the category choose materials, so one already chosen is enough.
            categoryId: chosen === null ? values.category : '',
            search: chosen === null ? values.q : '',
            movementTypeId: values.type,
            userId: values.by,
            from: period.from,
            to: period.to,
          }}
          choices={choices.data}
          material={chosen}
          canReverse={canAdjust}
          onType={(type) => {
            set({ type });
          }}
          onUser={(by) => {
            set({ by });
          }}
          onEveryMaterial={() => {
            set({ material: '' });
          }}
          onChanged={invalidate}
        />
      </div>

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

function Row({
  row: { stock: row, balance },
  inPeriod,
  showsNow,
  canCount,
  canAdjust,
  isChosen,
  onOpenColour,
  onHistory,
  onAdjust,
}: {
  row: MaterialRow;
  inPeriod: boolean;
  showsNow: boolean;
  canCount: boolean;
  canAdjust: boolean;
  isChosen: boolean;
  onOpenColour: (colour: number | null) => void;
  onHistory: () => void;
  onAdjust: () => void;
}): ReactElement {
  const { t } = useTranslation();
  return (
    <tr className={`border-b border-line last:border-0 ${isChosen ? 'bg-brand-50' : ''}`}>
      <td className="px-4 py-3 font-mono text-xs text-ink-muted">{row.code}</td>
      <td className="px-4 py-3 font-medium text-ink">
        {row.name}
        {row.isBelowMinimum && (
          <span className="ms-2 rounded-full bg-warn-soft px-2 py-0.5 text-xs font-semibold text-warn">
            {t('inventory.low')}
          </span>
        )}
        {row.isRecycled && (
          <RecycledIn
            row={row}
            onOpen={() => {
              onOpenColour(row.recycledColorId);
            }}
          />
        )}
      </td>
      {inPeriod ? (
        <BalanceCells balance={balance} unit={row.baseUnitSymbol} />
      ) : (
        <td className="px-4 py-3 text-ink-soft">{row.categoryName}</td>
      )}
      {showsNow && (
        <td className="px-4 py-3 text-end font-semibold whitespace-nowrap text-ink tabular-nums">
          {figure(row.currentQuantity)}{' '}
          <span className="text-ink-muted">{row.baseUnitSymbol}</span>
        </td>
      )}
      {!inPeriod && (
        <td className="px-4 py-3 text-end text-ink-muted tabular-nums">
          {figure(row.minQuantity)}
        </td>
      )}
      <td className="px-4 py-3">
        <div className="flex justify-end gap-2">
          <Action
            label={t('inventory.history')}
            pressed={isChosen}
            name={`${t('inventory.history')} — ${row.name}`}
            onClick={onHistory}
          />
          {/* Recycled material is counted by its containers, in a stocktake
              (section 19.75). */}
          {row.isRecycled && canCount && (
            <Link
              to="/stocktaking"
              className="flex min-h-9 items-center rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
            >
              {t('nav.stocktaking')}
            </Link>
          )}
          {canAdjust && !row.isRecycled && (
            <Action label={t('inventory.stockCount')} onClick={onAdjust} />
          )}
        </div>
      </td>
    </tr>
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
    <span className="mt-0.5 block text-xs font-medium">
      <button type="button" className="text-brand-700 hover:underline" onClick={onOpen}>
        {t('inventory.inContainers')} {row.containers ?? 0}{' '}
        {row.containers === 1
          ? t('recycler.containerOne')
          : t('recycler.containersCount')}
      </button>
      {loose > 0 && (
        <span className="mt-1 block w-fit rounded-control bg-warn-soft px-2 py-0.5 text-warn">
          {loose} {row.baseUnitSymbol} {t('inventory.inNoContainer')}
        </span>
      )}
    </span>
  );
}

function Action({
  label,
  name,
  pressed,
  onClick,
}: {
  label: string;
  name?: string;
  pressed?: boolean;
  onClick: () => void;
}): ReactElement {
  return (
    <button
      type="button"
      aria-label={name}
      aria-pressed={pressed}
      onClick={onClick}
      className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
    >
      {label}
    </button>
  );
}
