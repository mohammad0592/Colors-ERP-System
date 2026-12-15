import { useQuery, type UseQueryResult } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { PageHeader } from '../../components/ui/PageHeader';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import type { TranslationKey } from '../../lib/i18n/en';
import { shiftReportsApi } from '../shifts/api';
import { formatDate } from '../shifts/shiftFormat';
import { reportsApi } from './api';
import { ExtruderShiftReport } from './ExtruderShiftReport';
import { MonthlyReport } from './MonthlyReport';
import { QualityShiftReport } from './QualityShiftReport';
import { RecycleShiftReport } from './RecycleShiftReport';
import { ThermoShiftReport } from './ThermoShiftReport';

/**
 * Reports (specification sections 13, 19.68 and 19.69).
 *
 * Every one is a read over records that already exist — nothing here is stored, so a
 * report cannot disagree with the data underneath it — and every one can be saved as an
 * Excel file.
 *
 * One for each line of a shift, and Quality Control's, share a shift picker that keeps its
 * value as the reader moves between them. The monthly report reads a month and has filters
 * of its own.
 */
type ReportName = 'extruder' | 'thermo' | 'recycle' | 'quality' | 'monthly';

const reports: { name: ReportName; label: TranslationKey }[] = [
  { name: 'extruder', label: 'reports.extruderShift' },
  { name: 'thermo', label: 'reports.thermoShift' },
  { name: 'recycle', label: 'reports.recycleShift' },
  { name: 'quality', label: 'reports.quality' },
  { name: 'monthly', label: 'reports.monthly' },
];

export function ReportsPage(): ReactElement {
  const { t } = useTranslation();
  const [shiftReportId, setShiftReportId] = useState<number | null>(null);
  const [report, setReport] = useState<ReportName>('extruder');

  // Newest first: the shift being asked about is nearly always the last one.
  const shifts = useQuery({
    queryKey: ['shift-reports', 'for-reports'],
    queryFn: () => shiftReportsApi.list(),
  });
  const chosen = shiftReportId ?? shifts.data?.[0]?.id ?? null;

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
      ) : (
        <>
          <section className="card mb-4 p-4">
            <label className="field-label" htmlFor="report-shift">
              {t('term.shift')}
            </label>
            <select
              id="report-shift"
              className="field-input max-w-md"
              value={chosen ?? ''}
              disabled={shifts.isPending}
              onChange={(event) => {
                setShiftReportId(Number(event.target.value));
              }}
            >
              {(shifts.data ?? []).map((shift) => (
                <option key={shift.id} value={shift.id}>
                  {formatDate(shift.productionDate)} · shift {shift.shiftName} ·{' '}
                  {shift.status}
                </option>
              ))}
            </select>

            {shifts.data?.length === 0 && (
              <p className="mt-2 text-sm text-ink-muted">{t('reports.noShiftYet')}</p>
            )}
          </section>

          {chosen !== null && <ShiftReport name={report} shiftReportId={chosen} />}
        </>
      )}
    </>
  );
}

/** One of the reports of a shift, read when it is chosen. */
function ShiftReport({
  name,
  shiftReportId,
}: {
  name: Exclude<ReportName, 'monthly'>;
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
