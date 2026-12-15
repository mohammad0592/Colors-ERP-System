import type { ReactElement, ReactNode } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { formatDate, formatMoment } from '../shifts/shiftFormat';
import { reportsApi, type RecycleShiftReportDto } from './api';
import { ReportHeader } from './ReportHeader';

/**
 * The recycler's report for one shift (specification section 19.68): every container it
 * filled, with the line's hours, crew and notes — the same shape as the extruder's and the
 * thermo's, so the three lines of a shift are read the same way.
 */
export function RecycleShiftReport({
  report,
}: {
  report: RecycleShiftReportDto;
}): ReactElement {
  const { t } = useTranslation();
  const kg = (value: number): string => `${value.toLocaleString('en-GB')} kg`;

  return (
    <>
      <ReportHeader
        title={`${report.lineName} · ${t('term.shift')} ${report.shiftName} · ${formatDate(report.productionDate)}`}
        subtitle={report.status}
        onExport={() => reportsApi.recycleShiftExcel(report)}
      />

      <section className="mb-6 grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <Figure label={t('recycleRpt.made')} value={kg(report.totalWeight)}>
          {report.containers.length} {t('recycleRpt.containers')}
        </Figure>
        <Figure label={t('thermoRpt.operator')} value={report.operatorName ?? '—'}>
          {report.operatorEmployeeNumber ?? t('thermoRpt.notSet')}
        </Figure>
        <Figure
          label={t('thermoRpt.hours')}
          value={`${report.productionStartTime ?? '—'} – ${report.productionEndTime ?? '—'}`}
        >
          {report.downtimeHours ?? '—'} h {t('thermoRpt.down')} ·{' '}
          {report.actualProductionHours ?? '—'} h {t('thermoRpt.producing')}
        </Figure>
        <Figure
          label={t('term.crew')}
          value={report.workers.length === 0 ? '—' : report.workers.join(', ')}
          small
        >
          {t('thermoRpt.trainees')}:{' '}
          {report.trainees.length === 0 ? '—' : report.trainees.join(', ')}
        </Figure>
      </section>

      {report.containers.length === 0 ? (
        <p className="card p-8 text-center text-sm text-ink-muted">
          {t('recycleRpt.nothing')}
        </p>
      ) : (
        <>
          <Title>{t('recycleRpt.filled')}</Title>
          <div className="card mb-6 overflow-x-auto">
            <table className="w-full text-start text-sm">
              <thead>
                <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                  <th className="px-4 py-3 font-semibold">{t('recycleRpt.container')}</th>
                  <th className="px-4 py-3 font-semibold">{t('term.colour')}</th>
                  <th className="px-4 py-3 text-end font-semibold">
                    {t('field.weightKg')}
                  </th>
                  <th className="px-4 py-3 text-end font-semibold">
                    {t('recycleRpt.leftNow')}
                  </th>
                  <th className="px-4 py-3 font-semibold">{t('field.when')}</th>
                  <th className="px-4 py-3 font-semibold">{t('field.recordedBy')}</th>
                  <th className="px-4 py-3 font-semibold">{t('field.note')}</th>
                </tr>
              </thead>
              <tbody>
                {report.containers.map((container, index) => (
                  <tr
                    // Records from before containers have no code to tell them apart.
                    key={`${container.code}-${String(index)}`}
                    className="border-b border-line last:border-0"
                  >
                    <td className="px-4 py-3 font-mono font-semibold text-ink">
                      {container.code === '' ? '—' : container.code}
                    </td>
                    <td className="px-4 py-3 text-ink-soft">
                      {container.colorName ?? '—'}
                    </td>
                    <td className="px-4 py-3 text-end font-semibold text-ink tabular-nums">
                      {container.weight}
                    </td>
                    <td className="px-4 py-3 text-end text-ink-soft tabular-nums">
                      {container.remainingWeight ?? '—'}
                    </td>
                    <td className="px-4 py-3 whitespace-nowrap text-ink-soft">
                      {formatMoment(container.recordedAt)}
                    </td>
                    <td className="px-4 py-3 text-ink-soft">
                      {container.recordedByName}
                    </td>
                    <td className="px-4 py-3 text-ink-muted">{container.notes ?? ''}</td>
                  </tr>
                ))}
                <tr className="bg-canvas font-semibold text-ink">
                  <td className="px-4 py-3" colSpan={2}>
                    {t('thermoRpt.total')}
                  </td>
                  <td className="px-4 py-3 text-end tabular-nums">
                    {report.totalWeight}
                  </td>
                  <td colSpan={4} />
                </tr>
              </tbody>
            </table>
          </div>

          <Title>{t('recycleRpt.byColour')}</Title>
          <div className="card mb-6 max-w-xl overflow-x-auto">
            <table className="w-full text-start text-sm">
              <thead>
                <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                  <th className="px-4 py-3 font-semibold">{t('term.colour')}</th>
                  <th className="px-4 py-3 text-end font-semibold">
                    {t('recycleRpt.containers')}
                  </th>
                  <th className="px-4 py-3 text-end font-semibold">
                    {t('field.weightKg')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {report.colours.map((colour) => (
                  <tr
                    key={colour.colorName ?? '—'}
                    className="border-b border-line last:border-0"
                  >
                    <td className="px-4 py-3 text-ink">{colour.colorName ?? '—'}</td>
                    <td className="px-4 py-3 text-end tabular-nums">
                      {colour.containers}
                    </td>
                    <td className="px-4 py-3 text-end font-semibold tabular-nums">
                      {colour.weight}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}

      {/* The line's shift report, written on its shift configuration (section 19.36). */}
      {report.notes !== null && (
        <>
          <Title>{t('shiftCfg.lineNotes')}</Title>
          <p className="card p-4 text-sm whitespace-pre-line text-ink-soft">
            {report.notes}
          </p>
        </>
      )}
    </>
  );
}

function Title({ children }: { children: string }): ReactElement {
  return (
    <h3 className="mb-2 text-sm font-bold tracking-wider text-ink-muted uppercase">
      {children}
    </h3>
  );
}

function Figure({
  label,
  value,
  small = false,
  children,
}: {
  label: string;
  value: string;
  /** A list of names, which at the size of a number would fill the screen. */
  small?: boolean;
  children: ReactNode;
}): ReactElement {
  return (
    <div className="card p-4">
      <p className="text-xs font-semibold tracking-wider text-ink-muted uppercase">
        {label}
      </p>
      <p className={`mt-1 font-bold text-ink ${small ? 'text-sm' : 'text-xl'}`}>
        {value}
      </p>
      <p className="mt-1 text-xs text-ink-muted">{children}</p>
    </div>
  );
}
