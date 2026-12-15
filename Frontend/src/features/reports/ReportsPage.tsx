import { useQuery } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { PageHeader } from '../../components/ui/PageHeader';
import { ApiError } from '../../lib/apiClient';
import { shiftReportsApi } from '../shifts/api';
import { formatDate } from '../shifts/shiftFormat';
import { reportsApi } from './api';
import { ConsumptionReport } from './ConsumptionReport';
import { dayFromNow, type DateRange } from './dateRange';
import { DateRangePicker } from './DateRangePicker';
import { ExtruderShiftReport } from './ExtruderShiftReport';
import { MaterialWasteReport } from './MaterialWasteReport';
import { PalletProductionReport } from './PalletProductionReport';
import { QualityShiftReport } from './QualityShiftReport';
import { RecycledMaterialReport } from './RecycledMaterialReport';
import { ShiftSummaryReport } from './ShiftSummaryReport';
import { ThermoShiftReport } from './ThermoShiftReport';

/**
 * Reports (specification section 13).
 *
 * Every one is a read over records that already exist — nothing here is stored, so a
 * report cannot disagree with the data underneath it.
 *
 * Two of them answer for one shift and share a shift picker; the other three read a
 * stretch of days and share a date range. Whichever the chosen report needs is the one
 * shown, and both keep their value while the reader moves between reports.
 */
type ReportName =
  | 'waste'
  | 'summary'
  | 'extruder'
  | 'thermo'
  | 'quality'
  | 'consumption'
  | 'pallets'
  | 'recycled';

/** True for the reports that read a stretch of days rather than one shift. */
const readsARange: Record<ReportName, boolean> = {
  waste: false,
  summary: false,
  extruder: false,
  thermo: false,
  quality: false,
  consumption: true,
  pallets: true,
  recycled: true,
};

export function ReportsPage(): ReactElement {
  const { t } = useTranslation();
  const [shiftReportId, setShiftReportId] = useState<number | null>(null);
  const [report, setReport] = useState<ReportName>('waste');

  // Read once, when the screen opens, rather than on every render — the clock is not a
  // pure value and the range must not shift under the reader.
  const [range, setRange] = useState<DateRange>(() => ({
    from: dayFromNow(-30),
    to: dayFromNow(1),
  }));

  // Newest first: the shift being asked about is nearly always the last one.
  const shifts = useQuery({
    queryKey: ['shift-reports', 'for-reports'],
    queryFn: () => shiftReportsApi.list(),
  });

  const chosen = shiftReportId ?? shifts.data?.[0]?.id ?? null;
  const byRange = readsARange[report];

  const waste = useQuery({
    queryKey: ['report-waste', chosen],
    queryFn: () => reportsApi.materialWaste(chosen ?? 0),
    enabled: chosen !== null && report === 'waste',
  });

  const extruder = useQuery({
    queryKey: ['report-extruder', chosen],
    queryFn: () => reportsApi.extruderShift(chosen ?? 0),
    enabled: chosen !== null && report === 'extruder',
    // A shift the extruder did not run on is answered in words, not retried.
    retry: false,
  });

  const thermo = useQuery({
    queryKey: ['report-thermo', chosen],
    queryFn: () => reportsApi.thermoShift(chosen ?? 0),
    enabled: chosen !== null && report === 'thermo',
    // A shift without the thermo line is answered in words, not retried.
    retry: false,
  });

  // Every Quality Control sample taken on the shift (section 19.67).
  const quality = useQuery({
    queryKey: ['report-quality', chosen],
    queryFn: () => reportsApi.qualityShift(chosen ?? 0),
    enabled: chosen !== null && report === 'quality',
  });

  const summary = useQuery({
    queryKey: ['report-summary', chosen],
    queryFn: () => reportsApi.shiftSummary(chosen ?? 0),
    enabled: chosen !== null && report === 'summary',
  });

  return (
    <>
      <PageHeader title={t('page.reports.title')} subtitle={t('page.reports.subtitle')} />

      <section className="mb-6 flex flex-wrap gap-2">
        <Chip
          label={t('reports.wasteControl')}
          active={report === 'waste'}
          onClick={() => {
            setReport('waste');
          }}
        />
        <Chip
          label={t('reports.shiftSummary')}
          active={report === 'summary'}
          onClick={() => {
            setReport('summary');
          }}
        />
        <Chip
          label={t('reports.extruderShift')}
          active={report === 'extruder'}
          onClick={() => {
            setReport('extruder');
          }}
        />
        <Chip
          label={t('reports.thermoShift')}
          active={report === 'thermo'}
          onClick={() => {
            setReport('thermo');
          }}
        />
        <Chip
          label={t('reports.quality')}
          active={report === 'quality'}
          onClick={() => {
            setReport('quality');
          }}
        />
        <Chip
          label={t('reports.consumption')}
          active={report === 'consumption'}
          onClick={() => {
            setReport('consumption');
          }}
        />
        <Chip
          label={t('reports.palletProduction')}
          active={report === 'pallets'}
          onClick={() => {
            setReport('pallets');
          }}
        />
        <Chip
          label={t('term.recycledMaterial')}
          active={report === 'recycled'}
          onClick={() => {
            setReport('recycled');
          }}
        />
      </section>

      {byRange ? (
        <DateRangePicker range={range} onChange={setRange} />
      ) : (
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
      )}

      {report === 'consumption' && <ConsumptionReport range={range} />}
      {report === 'pallets' && <PalletProductionReport range={range} />}
      {report === 'recycled' && <RecycledMaterialReport range={range} />}

      {report === 'waste' && chosen !== null && (
        <>
          {waste.isPending && <p className="p-6 text-ink-muted">{t('common.loading')}</p>}
          {waste.isError && <p className="p-6 text-bad">{t('msg.reportFailed')}</p>}
          {waste.data !== undefined && <MaterialWasteReport report={waste.data} />}
        </>
      )}

      {report === 'extruder' && chosen !== null && (
        <>
          {extruder.isPending && (
            <p className="p-6 text-ink-muted">{t('common.loading')}</p>
          )}
          {extruder.isError && (
            <p className="p-6 text-bad">
              {extruder.error instanceof ApiError
                ? extruder.error.message
                : t('msg.reportFailed')}
            </p>
          )}
          {extruder.data !== undefined && <ExtruderShiftReport report={extruder.data} />}
        </>
      )}

      {report === 'thermo' && chosen !== null && (
        <>
          {thermo.isPending && (
            <p className="p-6 text-ink-muted">{t('common.loading')}</p>
          )}
          {thermo.isError && (
            <p className="p-6 text-bad">
              {thermo.error instanceof ApiError
                ? thermo.error.message
                : t('msg.reportFailed')}
            </p>
          )}
          {thermo.data !== undefined && <ThermoShiftReport report={thermo.data} />}
        </>
      )}

      {report === 'quality' && chosen !== null && (
        <>
          {quality.isPending && (
            <p className="p-6 text-ink-muted">{t('common.loading')}</p>
          )}
          {quality.isError && <p className="p-6 text-bad">{t('msg.reportFailed')}</p>}
          {quality.data !== undefined && <QualityShiftReport report={quality.data} />}
        </>
      )}

      {report === 'summary' && chosen !== null && (
        <>
          {summary.isPending && (
            <p className="p-6 text-ink-muted">{t('common.loading')}</p>
          )}
          {summary.isError && <p className="p-6 text-bad">{t('msg.reportFailed')}</p>}
          {summary.data !== undefined && <ShiftSummaryReport report={summary.data} />}
        </>
      )}
    </>
  );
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
