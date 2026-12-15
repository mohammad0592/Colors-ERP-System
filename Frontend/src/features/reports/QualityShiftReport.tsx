import type { ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { colourKeys, failureKeys, gradeKeys } from '../quality/api';
import { formatDate, formatMoment } from '../shifts/shiftFormat';
import type { QualityShiftReportDto, QualityTotalsDto } from './api';

/**
 * The Quality Control report for one shift (specification section 19.67): every sample
 * taken on it, roll by roll, and how many passed — overall and by product.
 *
 * A sample is on the shift its roll was on when it was taken: a roll carried into the next
 * shift (section 19.51) takes its later samples there.
 */
export function QualityShiftReport({
  report,
}: {
  report: QualityShiftReportDto;
}): ReactElement {
  const { t } = useTranslation();

  return (
    <>
      <section className="card mb-4 p-5">
        <h2 className="text-lg font-bold text-ink">
          {t('reports.quality')} · {t('term.shift')} {report.shiftName} ·{' '}
          {formatDate(report.productionDate)}
        </h2>
        <p className="text-sm text-ink-muted">{report.status}</p>
      </section>

      {report.totals.samples === 0 ? (
        <p className="card p-6 text-center text-sm text-ink-muted">
          {t('qualityRpt.noSamples')}
        </p>
      ) : (
        <>
          <section className="mb-6 grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            <Figure
              label={t('qualityRpt.samples')}
              value={String(report.totals.samples)}
            />
            <Figure
              label={t('quality.passed')}
              value={String(report.totals.passed)}
              tone="ok"
            />
            <Figure
              label={t('quality.failedLabel')}
              value={String(report.totals.failed)}
              tone={report.totals.failed > 0 ? 'bad' : undefined}
            />
            <Figure label={t('qualityRpt.passRate')} value={rate(report.totals)} />
          </section>

          <section className="mb-6">
            <h3 className="mb-2 text-sm font-bold tracking-wider text-ink-muted uppercase">
              {t('qualityRpt.byProduct')}
            </h3>
            <div className="card overflow-x-auto">
              <table className="w-full text-start text-sm">
                <thead>
                  <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                    <th className="px-4 py-2.5 font-semibold">{t('term.product')}</th>
                    <th className="px-4 py-2.5 text-end font-semibold">
                      {t('qualityRpt.samples')}
                    </th>
                    <th className="px-4 py-2.5 text-end font-semibold">
                      {t('quality.passed')}
                    </th>
                    <th className="px-4 py-2.5 text-end font-semibold">
                      {t('quality.failedLabel')}
                    </th>
                    <th className="px-4 py-2.5 text-end font-semibold">
                      {t('qualityRpt.passRate')}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {report.products.map((product) => (
                    <tr
                      key={product.productName ?? '—'}
                      className="border-b border-line last:border-0"
                    >
                      <td className="px-4 py-2.5 font-medium text-ink">
                        {product.productName ?? '—'}
                      </td>
                      <td className="px-4 py-2.5 text-end tabular-nums">
                        {product.samples}
                      </td>
                      <td className="px-4 py-2.5 text-end text-ok tabular-nums">
                        {product.passed}
                      </td>
                      <td
                        className={`px-4 py-2.5 text-end tabular-nums ${product.failed > 0 ? 'font-semibold text-bad' : ''}`}
                      >
                        {product.failed}
                      </td>
                      <td className="px-4 py-2.5 text-end font-semibold tabular-nums">
                        {rate(product)}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>

          <h3 className="mb-2 text-sm font-bold tracking-wider text-ink-muted uppercase">
            {t('qualityRpt.everySample')}
          </h3>
          {report.rolls.map((roll) => (
            <section key={roll.runId} className="card mb-4 overflow-x-auto p-4">
              <p className="mb-2 text-sm">
                <span className="font-mono font-semibold text-ink">{roll.rollCode}</span>
                <span className="ms-2 text-ink-soft">
                  {roll.productName ?? '—'} · {roll.colorName}
                </span>
              </p>
              <table className="w-full text-start text-sm">
                <thead>
                  <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                    <th className="py-2 pe-3 font-semibold">#</th>
                    <th className="px-3 py-2 font-semibold">{t('field.when')}</th>
                    <th className="px-3 py-2 text-end font-semibold">
                      {t('quality.weightG')}
                    </th>
                    <th className="px-3 py-2 font-semibold">{t('quality.range')}</th>
                    <th className="px-3 py-2 font-semibold">{t('quality.cut')}</th>
                    <th className="px-3 py-2 font-semibold">{t('quality.solid')}</th>
                    <th className="px-3 py-2 font-semibold">{t('quality.colour')}</th>
                    <th className="px-3 py-2 font-semibold">{t('quality.result')}</th>
                    <th className="py-2 ps-3 font-semibold">{t('quality.takenBy')}</th>
                  </tr>
                </thead>
                <tbody>
                  {roll.samples.map((sample) => (
                    <tr key={sample.id} className="border-b border-line last:border-0">
                      <td className="py-2 pe-3 font-semibold text-ink">
                        {sample.sampleNumber}
                      </td>
                      <td className="px-3 py-2 whitespace-nowrap text-ink-soft">
                        {formatMoment(sample.takenAt)}
                      </td>
                      <td
                        className={`px-3 py-2 text-end tabular-nums ${sample.failures.includes('weight') ? 'font-semibold text-bad' : 'text-ink-soft'}`}
                      >
                        {sample.pieceWeight}
                      </td>
                      <td className="px-3 py-2 whitespace-nowrap text-ink-muted">
                        {sample.minPieceWeight}–{sample.maxPieceWeight} g
                      </td>
                      <Graded failed={sample.failures.includes('cut')}>
                        {t(gradeKeys[sample.cut])}
                      </Graded>
                      <Graded failed={sample.failures.includes('solid')}>
                        {t(gradeKeys[sample.solid])}
                      </Graded>
                      <Graded failed={sample.failures.includes('colour')}>
                        {t(colourKeys[sample.colour])}
                      </Graded>
                      <td className="px-3 py-2">
                        {sample.passed ? (
                          <span className="font-semibold text-ok">
                            {t('quality.passed')}
                          </span>
                        ) : (
                          <span className="font-semibold text-bad">
                            {t('quality.failedLabel')}:{' '}
                            {sample.failures.map((f) => t(failureKeys[f])).join(', ')}
                          </span>
                        )}
                        {sample.notes !== null && (
                          <span className="block text-xs text-ink-muted">
                            {sample.notes}
                          </span>
                        )}
                      </td>
                      <td className="py-2 ps-3 text-ink-soft">{sample.takenByName}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </section>
          ))}
        </>
      )}
    </>
  );
}

function rate(totals: QualityTotalsDto): string {
  return totals.passRate === null ? '—' : `${String(totals.passRate)}%`;
}

function Figure({
  label,
  value,
  tone,
}: {
  label: string;
  value: string;
  tone?: 'ok' | 'bad' | undefined;
}): ReactElement {
  return (
    <div className="card p-4">
      <p className="text-xs font-semibold tracking-wider text-ink-muted uppercase">
        {label}
      </p>
      <p
        className={`mt-1 text-xl font-bold ${tone === 'ok' ? 'text-ok' : tone === 'bad' ? 'text-bad' : 'text-ink'}`}
      >
        {value}
      </p>
    </div>
  );
}

function Graded({
  failed,
  children,
}: {
  failed: boolean;
  children: string;
}): ReactElement {
  return (
    <td className={`px-3 py-2 ${failed ? 'font-semibold text-bad' : 'text-ink-soft'}`}>
      {children}
    </td>
  );
}
