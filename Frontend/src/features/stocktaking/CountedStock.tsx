import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { colourSwatch } from '../../lib/colourSwatch';
import { formatMoment } from '../shifts/shiftFormat';
import { stocktakeApi, type StocktakeDto, type StocktakeScanDto } from './api';
import {
  choicesOf,
  filterCounted,
  groupCounted,
  kindOf,
  KINDS,
  NO_FILTER,
  weightWords,
  type CountedFilter,
  type CountedGroup,
  type CountedType,
} from './counted';

/** What can be done to a counted line while the stocktake is open. */
export interface CountedActions {
  onDelete: (scan: StocktakeScanDto) => void;
  onWeigh: (scan: StocktakeScanDto) => void;
  onLabel: (scan: StocktakeScanDto) => void;
}

/**
 * Everything a stocktake counted (specification section 19.77): each kind on its own, the
 * same product and colour together, by number, and filtered down to what is looked for.
 *
 * It used to be the last twenty-five scans, newest first, which says that a scan landed but
 * not whether roll 31 has been counted.
 */
export function CountedStock({
  stocktake,
  actions,
}: {
  stocktake: StocktakeDto;
  /** Left out once it is closed: it is then only looked back on. */
  actions?: CountedActions;
}): ReactElement {
  const { t } = useTranslation();
  const [filter, setFilter] = useState<CountedFilter>(NO_FILTER);
  const counting = stocktake.status === 'Counting';
  const total =
    stocktake.rollsScanned +
    stocktake.bagsScanned +
    stocktake.palletsScanned +
    stocktake.containersScanned +
    stocktake.unknownScanned;
  const scans = useQuery({
    // The total is in the key, so a scan made by somebody else is read as soon as the
    // counts show it, without reading the whole list every few seconds.
    queryKey: ['stocktake-scans', stocktake.id, total],
    queryFn: () => stocktakeApi.scans(stocktake.id),
    placeholderData: keepPreviousData,
    // A weight typed on another tablet changes no count.
    refetchInterval: counting ? 30_000 : false,
  });

  const all = scans.data ?? [];
  const matching = filterCounted(all, filter);
  const shown =
    filter.kind === null ? matching : matching.filter((s) => kindOf(s) === filter.kind);
  const filtered = Object.entries(filter).some(
    ([key, value]) => value !== NO_FILTER[key as keyof CountedFilter],
  );
  const counters = choicesOf(all, 'scannedByName');

  function set(change: Partial<CountedFilter>): void {
    setFilter((current) => ({ ...current, ...change }));
  }

  return (
    <section className="card p-5" aria-label={t('stocktake.countedStock')}>
      <div className="mb-4 flex flex-wrap items-baseline justify-between gap-3">
        <h3 className="text-base font-bold text-ink">{t('stocktake.countedStock')}</h3>
        {filtered && (
          <p className="flex items-baseline gap-3 text-sm text-ink-muted">
            <span className="tabular-nums">
              {shown.length} / {all.length} {t('list.shown')}
            </span>
            <button
              type="button"
              className="min-h-9 font-medium text-brand-700 hover:underline"
              onClick={() => {
                setFilter(NO_FILTER);
              }}
            >
              {t('stocktake.clearFilters')}
            </button>
          </p>
        )}
      </div>

      {scans.isPending && <p className="text-ink-muted">{t('common.loading')}</p>}
      {scans.isError && (
        <p role="alert" className="mb-3 text-sm font-medium text-bad">
          {t('stocktake.loadFailed')}
        </p>
      )}
      {scans.isSuccess && all.length === 0 && (
        <p className="text-sm text-ink-muted">{t('stocktake.nothingScanned')}</p>
      )}

      {all.length > 0 && (
        <>
          <div
            role="group"
            aria-label={t('stocktake.kind')}
            className="mb-3 flex flex-wrap gap-2"
          >
            <KindButton
              label={t('stocktake.everything')}
              count={matching.length}
              chosen={filter.kind === null}
              onClick={() => {
                set({ kind: null });
              }}
            />
            {KINDS.filter(({ kind }) => all.some((s) => kindOf(s) === kind)).map(
              ({ kind, label }) => (
                <KindButton
                  key={kind}
                  label={t(label)}
                  count={matching.filter((s) => kindOf(s) === kind).length}
                  chosen={filter.kind === kind}
                  warn={kind === 'Unknown'}
                  onClick={() => {
                    set({ kind });
                  }}
                />
              ),
            )}
          </div>

          <div className="mb-5 grid grid-cols-2 gap-2 lg:flex">
            <input
              type="search"
              className="field-input col-span-2 lg:min-w-56 lg:flex-1"
              placeholder={t('stocktake.search')}
              aria-label={t('stocktake.search')}
              value={filter.search}
              onChange={(event) => {
                set({ search: event.target.value });
              }}
            />
            <Choice
              label={t('stocktake.type')}
              every={t('stocktake.everyType')}
              value={filter.product}
              options={choicesOf(all, 'product')}
              onChange={(product) => {
                set({ product });
              }}
            />
            <Choice
              label={t('term.colour')}
              every={t('pallets.allColours')}
              value={filter.colour}
              options={choicesOf(all, 'colour')}
              onChange={(colour) => {
                set({ colour });
              }}
            />
            {(counters.length > 1 || filter.countedBy !== '') && (
              <Choice
                label={t('stocktake.countedBy')}
                every={t('stocktake.everyCounter')}
                value={filter.countedBy}
                options={counters}
                onChange={(countedBy) => {
                  set({ countedBy });
                }}
              />
            )}
          </div>

          {shown.length === 0 ? (
            <p className="py-4 text-center text-sm text-ink-muted">
              {t('stocktake.noneMatch')}
            </p>
          ) : (
            <div className="space-y-6">
              {groupCounted(shown).map((group) => (
                <KindSection key={group.kind} group={group} actions={actions} />
              ))}
            </div>
          )}
        </>
      )}
    </section>
  );
}

function KindSection({
  group,
  actions,
}: {
  group: CountedGroup;
  actions: CountedActions | undefined;
}): ReactElement {
  const { t } = useTranslation();
  return (
    <section>
      <h4 className="mb-2 text-sm font-bold text-ink">
        {t(group.label)}{' '}
        <span className="font-medium text-ink-muted tabular-nums">({group.count})</span>
      </h4>
      <div className="overflow-x-auto rounded-control border border-line">
        <table className="w-full text-start text-sm" aria-label={t(group.label)}>
          {group.types.map((type) => (
            <tbody key={type.key} className="border-b border-line last:border-0">
              {group.kind !== 'Unknown' && <TypeRow type={type} />}
              {type.scans.map((scan) => (
                <ScanRow key={scan.id} scan={scan} actions={actions} />
              ))}
            </tbody>
          ))}
        </table>
      </div>
    </section>
  );
}

/** "Absorbent Big Plate · Black — 12", over the ones of that type. */
function TypeRow({ type }: { type: CountedType }): ReactElement {
  const { t } = useTranslation();
  const paint = colourSwatch(type.colour);
  const name = [type.product, type.colour].filter((part) => part !== null).join(' · ');
  return (
    <tr className="bg-canvas">
      <th scope="rowgroup" colSpan={3} className="px-3 py-2 text-start font-semibold">
        <span className="flex items-center gap-2 text-ink-soft">
          {paint !== null && (
            <span
              aria-hidden="true"
              className="size-3.5 shrink-0 rounded-full border border-ink/20"
              style={{ background: paint }}
            />
          )}
          {name === '' ? t('stocktake.noType') : name}
          <span className="ms-auto font-medium text-ink-muted tabular-nums">
            {type.scans.length}
          </span>
        </span>
      </th>
    </tr>
  );
}

function ScanRow({
  scan,
  actions,
}: {
  scan: StocktakeScanDto;
  actions: CountedActions | undefined;
}): ReactElement {
  const { t } = useTranslation();
  const facts = [
    scan.kind === 'Container' ? weightWords(scan) : '',
    scan.state ?? '',
    scan.isNewContainer ? t('stocktake.labelledHere') : '',
    scan.isRecount ? t('stocktake.recounted') : '',
    scan.recountOfPallet === null ? '' : `${t('stocktake.on')} ${scan.recountOfPallet}`,
  ].filter((fact) => fact !== '');

  return (
    <tr className="border-t border-line first:border-t-0">
      <td className="px-3 py-2 align-top">
        <span className="font-mono font-semibold break-all text-ink">{scan.code}</span>
        {facts.length > 0 && (
          <span className="block text-xs text-ink-soft">{facts.join(' · ')}</span>
        )}
      </td>
      <td className="px-3 py-2 align-top text-xs text-ink-soft">
        {scan.scannedByName}
        <span className="block text-ink-muted">{formatMoment(scan.scannedAt)}</span>
      </td>
      {actions !== undefined && (
        <td className="px-3 py-2 align-top">
          <div className="flex flex-wrap justify-end gap-2">
            {scan.kind === 'Container' && (
              <>
                <RowButton
                  label={t('stocktake.weigh')}
                  code={scan.code}
                  onClick={() => {
                    actions.onWeigh(scan);
                  }}
                />
                <RowButton
                  label={t('recycler.label')}
                  code={scan.code}
                  onClick={() => {
                    actions.onLabel(scan);
                  }}
                />
              </>
            )}
            <RowButton
              label={t('action.delete')}
              code={scan.code}
              danger
              onClick={() => {
                actions.onDelete(scan);
              }}
            />
          </div>
        </td>
      )}
    </tr>
  );
}

function RowButton({
  label,
  code,
  danger = false,
  onClick,
}: {
  label: string;
  code: string;
  danger?: boolean;
  onClick: () => void;
}): ReactElement {
  return (
    <button
      type="button"
      // Every line has the same buttons; read out, each has to say whose it is.
      aria-label={`${label} ${code}`}
      className={[
        'min-h-9 rounded-control border border-line px-3 text-xs font-medium text-ink-soft transition-colors',
        danger
          ? 'hover:border-bad/40 hover:bg-bad-soft hover:text-bad'
          : 'hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700',
      ].join(' ')}
      onClick={onClick}
    >
      {label}
    </button>
  );
}

/** A kind and how many were counted: the count to read, and the filter to press. */
function KindButton({
  label,
  count,
  chosen,
  warn = false,
  onClick,
}: {
  label: string;
  count: number;
  chosen: boolean;
  warn?: boolean;
  onClick: () => void;
}): ReactElement {
  return (
    <button
      type="button"
      aria-pressed={chosen}
      onClick={onClick}
      className={[
        'min-h-touch rounded-control border px-4 py-2 text-start transition-colors',
        chosen
          ? 'border-brand-600 bg-brand-50'
          : 'border-line hover:border-brand-200 hover:bg-brand-50',
      ].join(' ')}
    >
      <span
        className={`block text-xs font-medium ${chosen ? 'text-brand-700' : 'text-ink-soft'}`}
      >
        {label}
      </span>{' '}
      <span
        className={`text-xl font-bold tabular-nums ${warn ? 'text-warn' : 'text-ink'}`}
      >
        {count}
      </span>
    </button>
  );
}

function Choice({
  label,
  every,
  value,
  options,
  onChange,
}: {
  label: string;
  every: string;
  value: string;
  options: string[];
  onChange: (value: string) => void;
}): ReactElement {
  // What is chosen stays on the list when the last of it is deleted, or the box would say
  // "every" while still filtering.
  const listed = value === '' || options.includes(value) ? options : [value, ...options];
  return (
    <select
      className="field-input lg:w-auto lg:max-w-64"
      aria-label={label}
      value={value}
      onChange={(event) => {
        onChange(event.target.value);
      }}
    >
      <option value="">{every}</option>
      {listed.map((option) => (
        <option key={option} value={option}>
          {option}
        </option>
      ))}
    </select>
  );
}
