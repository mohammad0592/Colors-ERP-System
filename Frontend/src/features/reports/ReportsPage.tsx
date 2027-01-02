import {
  useMutation,
  useQuery,
  useQueryClient,
  type UseQueryResult,
} from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { PageHeader } from '../../components/ui/PageHeader';
import { WorkCalendar } from '../../components/ui/WorkCalendar';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { weekdayName } from '../../lib/dates';
import type { TranslationKey } from '../../lib/i18n/en';
import { formatDate } from '../shifts/shiftFormat';
import { reportsApi, type ReportShiftDto, type ShiftReportName } from './api';
import { matches, type DeportedFilter } from './deportedFilter';
import { ExtruderShiftReport } from './ExtruderShiftReport';
import { MonthlyReport } from './MonthlyReport';
import { QualityShiftReport } from './QualityShiftReport';
import { RecycleShiftReport } from './RecycleShiftReport';
import { ReportList } from './ReportList';
import { StocktakeReport } from './StocktakeReport';
import { ThermoShiftReport } from './ThermoShiftReport';

/**
 * Reports (specification sections 13, 19.68, 19.69, 19.73 and 19.84).
 *
 * Every one is a read over records that already exist — no figure here is stored, so a
 * report cannot disagree with the data underneath it — and every one can be saved as an
 * Excel file. The one thing kept is whether it has been deported to the accounting system.
 *
 * One for each line of a shift, and Quality Control's, are picked from the shifts that line
 * worked. The monthly report reads a month and the stocktake report a stocktake, and both
 * have filters of their own.
 */
type ShiftName = 'extruder' | 'thermo' | 'recycle' | 'quality';
type ReportName = ShiftName | 'monthly' | 'stocktake';

const reports: { name: ReportName; label: TranslationKey }[] = [
  { name: 'extruder', label: 'reports.extruderShift' },
  { name: 'thermo', label: 'reports.thermoShift' },
  { name: 'recycle', label: 'reports.recycleShift' },
  { name: 'quality', label: 'reports.quality' },
  { name: 'monthly', label: 'reports.monthly' },
  { name: 'stocktake', label: 'reports.stocktake' },
];

export function ReportsPage(): ReactElement {
  const { t } = useTranslation();
  const [report, setReport] = useState<ReportName>('extruder');

  return (
    <>
      <PageHeader title={t('page.reports.title')} subtitle={t('page.reports.subtitle')} />

      <section className="mb-6 flex flex-wrap gap-2">
        {reports.map(({ name, label }) => (
          <Chip
            key={name}
            label={t(label)}
            active={report === name}
            onClick={() => {
              setReport(name);
            }}
          />
        ))}
      </section>

      {report === 'monthly' ? (
        <MonthlyReport />
      ) : report === 'stocktake' ? (
        <StocktakeReport />
      ) : (
        <ShiftReports name={report} />
      )}
    </>
  );
}

const serverNames: Record<ShiftName, ShiftReportName> = {
  extruder: 'Extruder',
  thermo: 'Thermo',
  recycle: 'Recycle',
  quality: 'Quality',
};

/**
 * The shifts the report's line worked, on a calendar and in a list, and the report of the
 * one chosen (specification section 19.73).
 */
function ShiftReports({ name }: { name: ShiftName }): ReactElement {
  const { t, language } = useTranslation();
  const queryClient = useQueryClient();
  // Kept as the reader moves between the lines, which are usually read for one shift.
  const [shiftReportId, setShiftReportId] = useState<number | null>(null);
  const [filter, setFilter] = useState<DeportedFilter>('all');
  const report = serverNames[name];

  const shifts = useQuery({
    queryKey: ['report-shifts', report],
    queryFn: () => reportsApi.shifts(report),
  });
  const deport = useMutation({
    mutationFn: (change: { report: ShiftReportName; id: number; deported: boolean }) =>
      reportsApi.setShiftDeported(change.report, change.id, change.deported),
    onSuccess: (saved, change) => {
      queryClient.setQueryData<ReportShiftDto[]>(
        ['report-shifts', change.report],
        (current) =>
          current?.map((shift) =>
            shift.shiftReportId === saved.shiftReportId ? saved : shift,
          ),
      );
    },
    // Refused because the shift is not as this screen shows it: read it again.
    onError: (_, change) =>
      queryClient.invalidateQueries({ queryKey: ['report-shifts', change.report] }),
  });

  if (shifts.isPending) {
    return <p className="p-6 text-ink-muted">{t('common.loading')}</p>;
  }
  if (shifts.isError) {
    return <p className="p-6 text-bad">{t('msg.reportFailed')}</p>;
  }
  if (shifts.data.length === 0) {
    return (
      <p className="card p-6 text-sm text-ink-muted">{t('reports.lineNeverWorked')}</p>
    );
  }

  const matching = shifts.data.filter((shift) => matches(shift, filter));
  // The one picked, while this line worked on it. Otherwise the newest: the shift being
  // asked about is nearly always the last one.
  const chosen =
    shifts.data.find((shift) => shift.shiftReportId === shiftReportId) ?? matching[0];

  // A day is done once every report of it that is listed has been deported.
  const days = new Map<string, boolean>();
  for (const shift of matching) {
    days.set(
      shift.productionDate,
      (days.get(shift.productionDate) ?? true) && shift.deportedAt !== null,
    );
  }

  return (
    <>
      <section className="card mb-4 grid gap-6 p-4 lg:grid-cols-[20rem_1fr]">
        <WorkCalendar
          days={days}
          chosen={chosen?.productionDate ?? null}
          onChoose={(day) => {
            const first = matching.find((shift) => shift.productionDate === day);
            if (first !== undefined) setShiftReportId(first.shiftReportId);
          }}
        />
        <ReportList
          rows={matching.map((shift) => ({
            ...shift,
            key: String(shift.shiftReportId),
            name: `${weekdayName(shift.productionDate, language)} · ${formatDate(shift.productionDate)} · ${t('term.shift')} ${shift.shiftName}`,
          }))}
          filter={filter}
          onFilter={(next) => {
            setFilter(next);
            // What was being read may not be among these; start from the newest that is.
            setShiftReportId(null);
          }}
          chosen={chosen === undefined ? null : String(chosen.shiftReportId)}
          onChoose={(key) => {
            setShiftReportId(Number(key));
          }}
          onDeport={(key, deported) => {
            // Under a filter the row leaves the list once ticked. The report being read
            // stays open, rather than another taking its place under the reader's eyes.
            setShiftReportId(chosen?.shiftReportId ?? null);
            deport.mutate({ report, id: Number(key), deported });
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

      {chosen !== undefined && (
        <ShiftReport name={name} shiftReportId={chosen.shiftReportId} />
      )}
    </>
  );
}

/** One of the reports of a shift, read when it is chosen. */
function ShiftReport({
  name,
  shiftReportId,
}: {
  name: ShiftName;
  shiftReportId: number;
}): ReactElement {
  const extruder = useQuery({
    queryKey: ['report-extruder', shiftReportId],
    queryFn: () => reportsApi.extruderShift(shiftReportId),
    enabled: name === 'extruder',
    // A shift the line did not run on is answered in words, not retried.
    retry: false,
  });
  const thermo = useQuery({
    queryKey: ['report-thermo', shiftReportId],
    queryFn: () => reportsApi.thermoShift(shiftReportId),
    enabled: name === 'thermo',
    retry: false,
  });
  const recycle = useQuery({
    queryKey: ['report-recycle', shiftReportId],
    queryFn: () => reportsApi.recycleShift(shiftReportId),
    enabled: name === 'recycle',
    retry: false,
  });
  const quality = useQuery({
    queryKey: ['report-quality', shiftReportId],
    queryFn: () => reportsApi.qualityShift(shiftReportId),
    enabled: name === 'quality',
  });

  switch (name) {
    case 'extruder':
      return (
        <Loaded query={extruder}>
          {(data) => <ExtruderShiftReport report={data} />}
        </Loaded>
      );
    case 'thermo':
      return (
        <Loaded query={thermo}>{(data) => <ThermoShiftReport report={data} />}</Loaded>
      );
    case 'recycle':
      return (
        <Loaded query={recycle}>{(data) => <RecycleShiftReport report={data} />}</Loaded>
      );
    case 'quality':
      return (
        <Loaded query={quality}>{(data) => <QualityShiftReport report={data} />}</Loaded>
      );
  }
}

/** The report once it has come, and until then why it is not there. */
function Loaded<T>({
  query,
  children,
}: {
  query: UseQueryResult<T>;
  children: (data: T) => ReactElement;
}): ReactElement {
  const { t } = useTranslation();
  if (query.isPending) {
    return <p className="p-6 text-ink-muted">{t('common.loading')}</p>;
  }
  if (query.isError) {
    return (
      <p className="p-6 text-bad">
        {query.error instanceof ApiError ? query.error.message : t('msg.reportFailed')}
      </p>
    );
  }
  return children(query.data);
}

function Chip({
  label,
  active,
  onClick,
}: {
  label: string;
  active: boolean;
  onClick: () => void;
}): ReactElement {
  return (
    <button
      type="button"
      onClick={onClick}
      className={[
        'min-h-9 rounded-full border px-4 text-sm font-medium transition-colors',
        active
          ? 'border-brand-600 bg-brand-50 text-brand-700'
          : 'border-line text-ink-soft hover:border-brand-200 hover:bg-brand-50',
      ].join(' ')}
    >
      {label}
    </button>
  );
}
