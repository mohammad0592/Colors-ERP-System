import {
  keepPreviousData,
  useMutation,
  useQuery,
  useQueryClient,
} from '@tanstack/react-query';
import { useState, type ReactElement, type ReactNode } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { monthName } from '../../lib/dates';
import type { TranslationKey } from '../../lib/i18n/en';
import {
  reportsApi,
  type MonthlyFilter,
  type MonthlyKind,
  type MonthlyReportSectionDto,
  type ReportMonthDto,
} from './api';
import { matches, type DeportedFilter } from './deportedFilter';
import { ReportHeader } from './ReportHeader';
import { ReportList } from './ReportList';

const kinds: Record<MonthlyKind, TranslationKey> = {
  Roll: 'term.rolls',
  Bag: 'term.bags',
  Pallet: 'monthlyRpt.pallets',
};

const numbers: Record<MonthlyKind, TranslationKey> = {
  Roll: 'monthlyRpt.numberOfRolls',
  Bag: 'monthlyRpt.numberOfBags',
  Pallet: 'monthlyRpt.numberOfPallets',
};

/**
 * What was made in a month, by general code and weight (specification section 19.69).
 *
 * Rolls by the code of their kind, bags by their product code, pallets by P and the code of
 * the bags on them — a table each, never added together: the bags are made of the rolls and
 * the pallets of the bags, so one total would count the same plastic three times.
 *
 * The months are the ones the factory worked in, each with its Deported mark (19.73). The mark
 * is the whole month's, whatever the other filters are set to.
 *
 * Filtered on the server rather than here, so the Excel file is the screen's own figures.
 */
export function MonthlyReport(): ReactElement {
  const { t, language } = useTranslation();
  const queryClient = useQueryClient();
  const [chosenMonth, setChosenMonth] = useState<string | null>(null);
  const [deported, setDeported] = useState<DeportedFilter>('all');
  const [parts, setParts] = useState<Omit<MonthlyFilter, 'month'>>({
    kind: null,
    typeId: null,
    colorId: null,
  });

  const months = useQuery({ queryKey: ['report-months'], queryFn: reportsApi.months });
  const deport = useMutation({
    mutationFn: (change: { month: string; deported: boolean }) =>
      reportsApi.setMonthDeported(change.month, change.deported),
    onSuccess: (saved) => {
      queryClient.setQueryData<ReportMonthDto[]>(['report-months'], (current) =>
        current?.map((each) => (each.month === saved.month ? saved : each)),
      );
    },
    onError: () => queryClient.invalidateQueries({ queryKey: ['report-months'] }),
  });

  const matching = (months.data ?? []).filter((each) => matches(each, deported));
  const month = chosenMonth ?? matching[0]?.month.slice(0, 7) ?? '';
  const filter: MonthlyFilter = { ...parts, month };

  const report = useQuery({
    queryKey: ['report-monthly', filter],
    queryFn: () => reportsApi.monthly(filter),
    // No month yet, or none that the Deported filter lets through.
    enabled: filter.month !== '',
    // The lists to choose from come with the report, so they stay while the next loads.
    placeholderData: keepPreviousData,
  });

  const change = (part: Partial<typeof parts>): void => {
    setParts((current) => ({ ...current, ...part }));
  };
  const chosenId = (value: string): number | null =>
    value === '' ? null : Number(value);

  return (
    <>
      {months.isError && <p className="p-6 text-bad">{t('msg.reportFailed')}</p>}
      {months.data?.length === 0 && (
        <p className="card p-6 text-sm text-ink-muted">{t('reports.noShiftYet')}</p>
      )}

      {months.data !== undefined && months.data.length > 0 && (
        <section className="card mb-4 p-4">
          <ReportList
            rows={matching.map((each) => ({
              ...each,
              key: each.month.slice(0, 7),
              name: monthName(each.month, language),
            }))}
            filter={deported}
            onFilter={(next) => {
              setDeported(next);
              setChosenMonth(null);
            }}
            chosen={month === '' ? null : month}
            onChoose={setChosenMonth}
            onDeport={(key, mark) => {
              // The month being read stays open though a filter takes its row away.
              setChosenMonth(month);
              deport.mutate({ month: key, deported: mark });
            }}
            saving={deport.isPending ? deport.variables.month : null}
            error={
              deport.isError
                ? deport.error instanceof ApiError
                  ? deport.error.message
                  : t('reports.deportFailed')
                : null
            }
          />
        </section>
      )}

      <section className="card mb-4 grid gap-4 p-4 sm:grid-cols-3">
        <Field id="month-kind" label={t('field.category')}>
          <select
            id="month-kind"
            className="field-input"
            value={filter.kind ?? ''}
            onChange={(event) => {
              change({
                kind:
                  event.target.value === '' ? null : (event.target.value as MonthlyKind),
              });
            }}
          >
            <option value="">{t('monthlyRpt.all')}</option>
            {(Object.keys(kinds) as MonthlyKind[]).map((kind) => (
              <option key={kind} value={kind}>
                {t(kinds[kind])}
              </option>
            ))}
          </select>
        </Field>
        <Field id="month-type" label={t('monthlyRpt.type')}>
          <select
            id="month-type"
            className="field-input"
            value={filter.typeId ?? ''}
            onChange={(event) => {
              change({ typeId: chosenId(event.target.value) });
            }}
          >
            <option value="">{t('monthlyRpt.all')}</option>
            {(report.data?.types ?? []).map((type) => (
              <option key={type.id} value={type.id}>
                {type.name}
              </option>
            ))}
          </select>
        </Field>
        <Field id="month-colour" label={t('term.colour')}>
          <select
            id="month-colour"
            className="field-input"
            value={filter.colorId ?? ''}
            onChange={(event) => {
              change({ colorId: chosenId(event.target.value) });
            }}
          >
            <option value="">{t('monthlyRpt.all')}</option>
            {(report.data?.colours ?? []).map((colour) => (
              <option key={colour.id} value={colour.id}>
                {colour.name}
              </option>
            ))}
          </select>
        </Field>
      </section>

      {(months.isPending || (report.isPending && month !== '')) && (
        <p className="p-6 text-ink-muted">{t('common.loading')}</p>
      )}
      {report.isError && <p className="p-6 text-bad">{t('msg.reportFailed')}</p>}

      {report.data !== undefined && month !== '' && (
        <>
          <ReportHeader
            title={`${t('reports.monthly')} · ${report.data.month.slice(5, 7)}/${report.data.month.slice(0, 4)}`}
            subtitle={t('monthlyRpt.note')}
            onExport={() => reportsApi.monthlyExcel(filter)}
          />
          {report.data.sections.map((section) => (
            <Section key={section.kind} section={section} />
          ))}
        </>
      )}
    </>
  );
}

function Section({ section }: { section: MonthlyReportSectionDto }): ReactElement {
  const { t } = useTranslation();
  const isRoll = section.kind === 'Roll';
  const isBag = section.kind === 'Bag';
  const number = (value: number): string => value.toLocaleString('en-GB');
  const unweighed = (count: number): ReactElement | null =>
    count === 0 ? null : (
      <span className="block text-xs font-normal text-warn">
        {count} {t('monthlyRpt.unweighed')}
      </span>
    );

  return (
    <section className="mb-6">
      <h3 className="mb-2 text-sm font-bold tracking-wider text-ink-muted uppercase">
        {t(kinds[section.kind])}
      </h3>
      {section.rows.length === 0 ? (
        <p className="card p-6 text-center text-sm text-ink-muted">
          {t('monthlyRpt.nothing')}
        </p>
      ) : (
        <div className="card overflow-x-auto">
          <table className="w-full text-start text-sm">
            <thead>
              <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                <th className="px-4 py-3 font-semibold">{t('stock.generalCode')}</th>
                {!isRoll && (
                  <th className="px-4 py-3 font-semibold">{t('term.product')}</th>
                )}
                <th className="px-4 py-3 font-semibold">{t('monthlyRpt.type')}</th>
                <th className="px-4 py-3 font-semibold">{t('term.colour')}</th>
                <th className="px-4 py-3 text-end font-semibold">
                  {t(numbers[section.kind])}
                </th>
                {isBag && (
                  <th className="px-4 py-3 text-end font-semibold">
                    {t('monthlyRpt.numberOfPlates')}
                  </th>
                )}
                <th className="px-4 py-3 text-end font-semibold">
                  {t('field.weightKg')}
                </th>
              </tr>
            </thead>
            <tbody>
              {section.rows.map((row) => (
                <tr
                  key={row.code ?? `${row.typeName}-${row.colorName}`}
                  className="border-b border-line last:border-0"
                >
                  <td className="px-4 py-3 font-mono font-semibold text-ink">
                    {row.code ?? (
                      <span className="font-sans font-normal text-ink-muted">
                        {t('monthlyRpt.noCode')}
                      </span>
                    )}
                  </td>
                  {!isRoll && (
                    <td className="px-4 py-3 text-ink-soft">{row.productName}</td>
                  )}
                  <td className="px-4 py-3 text-ink-soft">{row.typeName}</td>
                  <td className="px-4 py-3 text-ink-soft">{row.colorName}</td>
                  <td className="px-4 py-3 text-end tabular-nums">
                    {number(row.count)}
                    {unweighed(row.unweighed)}
                  </td>
                  {isBag && (
                    <td className="px-4 py-3 text-end tabular-nums">
                      {number(row.plates ?? 0)}
                    </td>
                  )}
                  <td className="px-4 py-3 text-end font-semibold text-ink tabular-nums">
                    {number(row.weight)}
                  </td>
                </tr>
              ))}
              <tr className="bg-canvas font-semibold text-ink">
                <td className="px-4 py-3" colSpan={isRoll ? 3 : 4}>
                  {t('thermoRpt.total')}
                </td>
                <td className="px-4 py-3 text-end tabular-nums">
                  {number(section.totalCount)}
                  {unweighed(section.totalUnweighed)}
                </td>
                {isBag && (
                  <td className="px-4 py-3 text-end tabular-nums">
                    {number(section.totalPlates ?? 0)}
                  </td>
                )}
                <td className="px-4 py-3 text-end tabular-nums">
                  {number(section.totalWeight)}
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}

function Field({
  id,
  label,
  children,
}: {
  id: string;
  label: string;
  children: ReactNode;
}): ReactElement {
  return (
    <div>
      <label className="field-label" htmlFor={id}>
        {label}
      </label>
      {children}
    </div>
  );
}
