import {
  keepPreviousData,
  useMutation,
  useQuery,
  useQueryClient,
} from '@tanstack/react-query';
import { useState, type ReactElement, type ReactNode } from 'react';
import { WorkCalendar } from '../../components/ui/WorkCalendar';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { isoDay, weekdayName } from '../../lib/dates';
import type { TranslationKey } from '../../lib/i18n/en';
import { RollStatusBadge } from '../production/RollStatusBadge';
import { formatDate, formatMoment } from '../shifts/shiftFormat';
import {
  reportsApi,
  type ReportStocktakeDto,
  type StocktakeAmountDto,
  type StocktakePart,
  type StocktakeReportDto,
  type StocktakeReportFilter,
  type StocktakeReportRollDto,
  type StocktakeReportSectionDto,
} from './api';
import { matches, type DeportedFilter } from './deportedFilter';
import { ReportHeader } from './ReportHeader';
import { ReportList } from './ReportList';

const parts: Record<StocktakePart, { label: TranslationKey; none: TranslationKey }> = {
  TakenOut: { label: 'stocktakeRpt.takenOut', none: 'stocktakeRpt.noneTakenOut' },
  Stayed: { label: 'stocktakeRpt.stayed', none: 'stocktakeRpt.noneStayed' },
  NotInStock: { label: 'stocktakeRpt.notInStock', none: 'stocktakeRpt.noneNotInStock' },
};

const results: Record<
  StocktakeReportRollDto['result'],
  { label: TranslationKey; style: string }
> = {
  Counted: { label: 'stocktakeRpt.result.counted', style: 'bg-ok-soft text-ok' },
  PutBack: { label: 'stocktakeRpt.putBack', style: 'bg-brand-50 text-brand-700' },
  NotCounted: {
    label: 'stocktakeRpt.result.notCounted',
    style: 'bg-warn-soft text-warn',
  },
  TakenOut: { label: 'stocktakeRpt.result.takenOut', style: 'bg-bad-soft text-bad' },
  NotInStock: {
    label: 'stocktakeRpt.result.notInStock',
    style: 'bg-line text-ink-muted',
  },
};

const places: Record<
  Exclude<StocktakeReportRollDto['was'], 'InStock' | 'PartUsed'>,
  TranslationKey
> = {
  InThermo: 'status.roll.inThermo',
  Formed: 'status.roll.processed',
  WrittenOff: 'status.roll.writtenOff',
  Scrapped: 'status.roll.scrapped',
  Cancelled: 'status.roll.cancelled',
};

/**
 * What a stocktake did to the rolls (specification section 19.84): the ones it took out of the
 * inventory, the ones that stayed, and what they weigh.
 *
 * The stocktakes are picked on a calendar and in a list as the shifts are, each with its
 * Deported mark, and the mark is the whole stocktake's whatever the filters are set to. They
 * are filtered on the server, so the Excel file is the screen's own figures.
 */
export function StocktakeReport(): ReactElement {
  const { t, language } = useTranslation();
  const queryClient = useQueryClient();
  const [chosenId, setChosenId] = useState<number | null>(null);
  const [deported, setDeported] = useState<DeportedFilter>('all');
  const [filter, setFilter] = useState<StocktakeReportFilter>({
    part: null,
    typeId: null,
    colorId: null,
  });

  const stocktakes = useQuery({
    queryKey: ['report-stocktakes'],
    queryFn: reportsApi.stocktakes,
  });
  const deport = useMutation({
    mutationFn: (change: { id: number; deported: boolean }) =>
      reportsApi.setStocktakeDeported(change.id, change.deported),
    onSuccess: (saved) => {
      queryClient.setQueryData<ReportStocktakeDto[]>(['report-stocktakes'], (current) =>
        current?.map((each) => (each.stocktakeId === saved.stocktakeId ? saved : each)),
      );
    },
    onError: () => queryClient.invalidateQueries({ queryKey: ['report-stocktakes'] }),
  });

  const matching = (stocktakes.data ?? []).filter((each) => matches(each, deported));
  const chosen =
    stocktakes.data?.find((each) => each.stocktakeId === chosenId) ?? matching[0];
  const id = chosen?.stocktakeId ?? null;

  const report = useQuery({
    queryKey: ['report-stocktake', id, filter],
    queryFn: () => reportsApi.stocktake(id ?? 0, filter),
    enabled: id !== null,
    // The lists to choose from come with the report, so they stay while the next loads.
    placeholderData: keepPreviousData,
  });

  if (stocktakes.isPending) {
    return <p className="p-6 text-ink-muted">{t('common.loading')}</p>;
  }
  if (stocktakes.isError) {
    return <p className="p-6 text-bad">{t('msg.reportFailed')}</p>;
  }
  if (stocktakes.data.length === 0) {
    return (
      <p className="card p-6 text-sm text-ink-muted">{t('reports.noStocktakeYet')}</p>
    );
  }

  const dayOf = (each: ReportStocktakeDto): string => isoDay(new Date(each.appliedAt));
  const days = new Map<string, boolean>();
  for (const each of matching) {
    days.set(dayOf(each), (days.get(dayOf(each)) ?? true) && each.deportedAt !== null);
  }

  const change = (part: Partial<StocktakeReportFilter>): void => {
    setFilter((current) => ({ ...current, ...part }));
  };
  const idOf = (value: string): number | null => (value === '' ? null : Number(value));

  return (
    <>
      <section className="card mb-4 grid gap-6 p-4 lg:grid-cols-[20rem_1fr]">
        <WorkCalendar
          days={days}
          chosen={chosen === undefined ? null : dayOf(chosen)}
          onChoose={(day) => {
            const first = matching.find((each) => dayOf(each) === day);
            if (first !== undefined) setChosenId(first.stocktakeId);
          }}
        />
        <ReportList
          rows={matching.map((each) => ({
            ...each,
            key: String(each.stocktakeId),
            name: `${t('stocktake.title')} ${String(each.number)} · ${weekdayName(dayOf(each), language)} · ${formatDate(dayOf(each))}`,
          }))}
          filter={deported}
          onFilter={(next) => {
            setDeported(next);
            setChosenId(null);
          }}
          chosen={id === null ? null : String(id)}
          onChoose={(key) => {
            setChosenId(Number(key));
          }}
          onDeport={(key, mark) => {
            // The one being read stays open though a filter takes its row away.
            setChosenId(id);
            deport.mutate({ id: Number(key), deported: mark });
          }}
          saving={deport.isPending ? String(deport.variables.id) : null}
          error={
            deport.isError
              ? deport.error instanceof ApiError
                ? deport.error.message
                : t('reports.deportFailed')
              : null
          }
        />
      </section>

      <section className="card mb-4 grid gap-4 p-4 sm:grid-cols-3">
        <Choice
          id="stocktake-part"
          label={t('stocktakeRpt.show')}
          value={filter.part ?? ''}
          onChange={(value) => {
            change({ part: value === '' ? null : (value as StocktakePart) });
          }}
          options={(Object.keys(parts) as StocktakePart[]).map((part) => ({
            id: part,
            name: t(parts[part].label),
          }))}
        />
        <Choice
          id="stocktake-type"
          label={t('monthlyRpt.type')}
          value={filter.typeId ?? ''}
          onChange={(value) => {
            change({ typeId: idOf(value) });
          }}
          options={report.data?.types ?? []}
        />
        <Choice
          id="stocktake-colour"
          label={t('term.colour')}
          value={filter.colorId ?? ''}
          onChange={(value) => {
            change({ colorId: idOf(value) });
          }}
          options={report.data?.colours ?? []}
        />
      </section>

      {report.isPending && id !== null && (
        <p className="p-6 text-ink-muted">{t('common.loading')}</p>
      )}
      {report.isError && (
        <p className="p-6 text-bad">
          {report.error instanceof ApiError
            ? report.error.message
            : t('msg.reportFailed')}
        </p>
      )}
      {report.data !== undefined && !report.isError && id !== null && (
        <Report report={report.data} filter={filter} />
      )}
    </>
  );
}

function Report({
  report,
  filter,
}: {
  report: StocktakeReportDto;
  filter: StocktakeReportFilter;
}): ReactElement {
  const { t } = useTranslation();
  return (
    <>
      <ReportHeader
        title={`${t('reports.stocktake')} · ${t('stocktake.title')} ${String(report.number)}`}
        subtitle={[
          `${t('stocktake.openedBy')} ${report.openedByName}, ${formatMoment(report.openedAt)}`,
          `${t('stocktake.appliedBy')} ${report.appliedByName}, ${formatMoment(report.appliedAt)}`,
        ].join(' · ')}
        onExport={() => reportsApi.stocktakeExcel(report, filter)}
      />

      <section className="mb-6 grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <Figure label={t('stocktakeRpt.before')} amount={report.before} />
        <Figure label={t('stocktakeRpt.takenOut')} amount={report.takenOut} />
        <Figure label={t('stocktakeRpt.putBack')} amount={report.putBack} />
        <Figure label={t('stocktakeRpt.stayed')} amount={report.stayed}>
          {report.notCounted > 0 && (
            <span className="block text-warn">
              {report.notCounted} {t('stocktakeRpt.notCounted')}
            </span>
          )}
        </Figure>
      </section>

      {/* Above the rolls: a full warehouse is a long list to scroll past. */}
      {report.kinds.length > 0 && <Kinds report={report} />}

      {report.sections.map((section) => (
        <Section key={section.part} section={section} />
      ))}
    </>
  );
}

function Section({ section }: { section: StocktakeReportSectionDto }): ReactElement {
  const { t } = useTranslation();
  const { label, none } = parts[section.part];
  return (
    <Block title={`${t(label)} (${String(section.rolls.length)})`}>
      {section.rolls.length === 0 ? (
        <p className="p-6 text-center text-sm text-ink-muted">{t(none)}</p>
      ) : (
        <>
          {section.part === 'NotInStock' && (
            <p className="border-b border-line px-3 py-2.5 text-sm text-ink-muted">
              {t('stocktakeRpt.notInStockNote')}
            </p>
          )}
          <table className="w-full text-start text-sm" aria-label={t(label)}>
            <thead>
              <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                <Th>{t('term.rollCode')}</Th>
                <Th>{t('stock.generalCode')}</Th>
                <Th>{t('term.recipe')}</Th>
                <Th>{t('term.colour')}</Th>
                <Th end>{t('field.weightKg')}</Th>
                <Th end>{t('thermoRpt.length')}</Th>
                <Th>{t('stocktakeRpt.result')}</Th>
                <Th>{t('stocktake.countedBy')}</Th>
                <Th>{t('stocktakeRpt.madeOn')}</Th>
                <Th end>{t('thermoRpt.plateWeight')}</Th>
                <Th end>{t('rolls.avgThickness')}</Th>
                <Th end>{t('rolls.absorbencyShort')}</Th>
                <Th>{t('stocktakeRpt.statusNow')}</Th>
                <Th>{t('field.notes')}</Th>
              </tr>
            </thead>
            <tbody>
              {section.rolls.map((roll) => (
                <RollRow key={roll.rollCode} roll={roll} />
              ))}
              <tr className="bg-canvas font-semibold text-ink">
                <td className="px-3 py-2">{t('thermoRpt.total')}</td>
                <td colSpan={3} className="px-3 py-2 text-ink-soft">
                  {section.total.rolls} {t('extruderRpt.rollsColumn').toLowerCase()}
                  <Unweighed count={section.total.unweighed} />
                </td>
                <Num value={section.total.weight} />
                <Num value={section.total.length} />
                <td colSpan={8} />
              </tr>
            </tbody>
          </table>
        </>
      )}
    </Block>
  );
}

function RollRow({ roll }: { roll: StocktakeReportRollDto }): ReactElement {
  const { t } = useTranslation();
  const result = results[roll.result];
  return (
    <tr className="border-b border-line last:border-0">
      <td className="px-3 py-2 font-mono text-xs font-semibold whitespace-nowrap text-ink">
        {roll.rollCode}
      </td>
      <td className="px-3 py-2 font-mono text-xs whitespace-nowrap text-ink-soft">
        {roll.generalCode ?? '—'}
      </td>
      <td className="px-3 py-2 whitespace-nowrap text-ink-soft">
        {roll.recipeNumber}
        <span className="ms-1 text-xs text-ink-muted">{roll.typeName}</span>
      </td>
      <td className="px-3 py-2 text-ink-soft">{roll.colorName}</td>
      <Num value={roll.weight} />
      <Num value={roll.length} />
      <td className="px-3 py-2 whitespace-nowrap">
        <span
          className={`rounded-full px-2.5 py-0.5 text-xs font-semibold ${result.style}`}
        >
          {t(result.label)}
        </span>
        {roll.was !== 'InStock' && (
          <span className="ms-1.5 text-xs text-ink-muted">
            {roll.was === 'PartUsed'
              ? t('stocktakeRpt.partUsed')
              : `${t('stocktakeRpt.was')} ${t(places[roll.was])}`}
          </span>
        )}
      </td>
      <td className="px-3 py-2 whitespace-nowrap text-ink-soft">
        {roll.countedByName ?? '—'}
        {roll.countedAt !== null && (
          <span className="block text-xs text-ink-muted">
            {formatMoment(roll.countedAt)}
          </span>
        )}
      </td>
      <td className="px-3 py-2 whitespace-nowrap text-ink-soft">
        {formatDate(roll.productionDate)} · {roll.shiftName}
      </td>
      <Num value={roll.plateWeight} />
      <Num value={roll.averageThickness} />
      <td className="px-3 py-2 text-end whitespace-nowrap text-ink-soft tabular-nums">
        {roll.absorbencyPercentage === null
          ? '—'
          : `${String(roll.absorbencyPercentage)}%`}
      </td>
      <td className="px-3 py-2">
        <RollStatusBadge status={roll.statusNow} />
      </td>
      <td className="min-w-40 px-3 py-2 text-xs text-ink-soft">{roll.notes ?? '—'}</td>
    </tr>
  );
}

/** Each kind of roll through the stocktake: how many, and under it their weight. */
function Kinds({ report }: { report: StocktakeReportDto }): ReactElement {
  const { t } = useTranslation();
  const columns: ['before' | 'takenOut' | 'putBack' | 'stayed', TranslationKey][] = [
    ['before', 'stocktakeRpt.beforeShort'],
    ['takenOut', 'stocktakeRpt.takenOut'],
    ['putBack', 'stocktakeRpt.putBack'],
    ['stayed', 'stocktakeRpt.stayedShort'],
  ];
  return (
    <Block title={t('stocktakeRpt.byKind')}>
      <table className="w-full text-start text-sm" aria-label={t('stocktakeRpt.byKind')}>
        <thead>
          <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
            <Th>{t('stock.generalCode')}</Th>
            <Th>{t('monthlyRpt.type')}</Th>
            <Th>{t('term.colour')}</Th>
            {columns.map(([key, label]) => (
              <Th key={key} end>
                {t(label)}
              </Th>
            ))}
          </tr>
        </thead>
        <tbody>
          {report.kinds.map((kind) => (
            <tr
              key={`${kind.code ?? ''}-${kind.typeName}-${kind.colorName}`}
              className="border-b border-line last:border-0"
            >
              <td className="px-3 py-2 font-mono font-semibold text-ink">
                {kind.code ?? (
                  <span className="font-sans font-normal text-ink-muted">
                    {t('monthlyRpt.noCode')}
                  </span>
                )}
              </td>
              <td className="px-3 py-2 text-ink-soft">{kind.typeName}</td>
              <td className="px-3 py-2 text-ink-soft">{kind.colorName}</td>
              {columns.map(([key]) => (
                <Amount key={key} amount={kind[key]} />
              ))}
            </tr>
          ))}
          <tr className="bg-canvas font-semibold text-ink">
            <td colSpan={3} className="px-3 py-2">
              {t('thermoRpt.total')}
            </td>
            {columns.map(([key]) => (
              <Amount key={key} amount={report[key]} />
            ))}
          </tr>
        </tbody>
      </table>
    </Block>
  );
}

function Amount({ amount }: { amount: StocktakeAmountDto }): ReactElement {
  return (
    <td className="px-3 py-2 text-end whitespace-nowrap tabular-nums">
      {amount.rolls === 0 ? (
        <span className="text-ink-muted">—</span>
      ) : (
        <>
          <span className="font-semibold text-ink">{num(amount.rolls)}</span>
          <span className="block text-xs text-ink-soft">{num(amount.weight)} kg</span>
        </>
      )}
    </td>
  );
}

function Figure({
  label,
  amount,
  children,
}: {
  label: string;
  amount: StocktakeAmountDto;
  children?: ReactNode;
}): ReactElement {
  const { t } = useTranslation();
  return (
    <div className="card p-4" role="group" aria-label={label}>
      <p className="text-xs font-semibold tracking-wider text-ink-muted uppercase">
        {label}
      </p>
      <p className="mt-1 text-xl font-bold text-ink">{num(amount.weight)} kg</p>
      <p className="mt-1 text-xs text-ink-muted">
        {num(amount.rolls)} {t('extruderRpt.rollsColumn').toLowerCase()} ·{' '}
        {num(amount.length)} {t('thermoRpt.length').toLowerCase()}
        <Unweighed count={amount.unweighed} />
        {children}
      </p>
    </div>
  );
}

function Unweighed({ count }: { count: number }): ReactElement | null {
  const { t } = useTranslation();
  return count === 0 ? null : (
    <span className="block text-xs font-normal text-warn">
      {count} {t('monthlyRpt.unweighed')}
    </span>
  );
}

function Choice({
  id,
  label,
  value,
  options,
  onChange,
}: {
  id: string;
  label: string;
  value: string | number;
  options: { id: string | number; name: string }[];
  onChange: (value: string) => void;
}): ReactElement {
  const { t } = useTranslation();
  return (
    <div>
      <label className="field-label" htmlFor={id}>
        {label}
      </label>
      <select
        id={id}
        className="field-input"
        value={value}
        onChange={(event) => {
          onChange(event.target.value);
        }}
      >
        <option value="">{t('monthlyRpt.all')}</option>
        {options.map((option) => (
          <option key={option.id} value={option.id}>
            {option.name}
          </option>
        ))}
      </select>
    </div>
  );
}

function Block({
  title,
  children,
}: {
  title: string;
  children: ReactNode;
}): ReactElement {
  return (
    <section className="mb-6">
      <h3 className="mb-2 text-sm font-bold tracking-wider text-ink-muted uppercase">
        {title}
      </h3>
      <div className="card overflow-x-auto">{children}</div>
    </section>
  );
}

function Th({
  children,
  end = false,
}: {
  children: ReactNode;
  end?: boolean;
}): ReactElement {
  return (
    <th
      className={`px-3 py-2.5 font-semibold whitespace-nowrap ${end ? 'text-end' : 'text-start'}`}
    >
      {children}
    </th>
  );
}

function Num({ value }: { value: number | null }): ReactElement {
  return (
    <td className="px-3 py-2 text-end whitespace-nowrap text-ink-soft tabular-nums">
      {value === null ? '—' : num(value)}
    </td>
  );
}

function num(value: number): string {
  return value.toLocaleString('en-GB');
}
