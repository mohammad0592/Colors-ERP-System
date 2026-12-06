import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { PageHeader } from '../../components/ui/PageHeader';
import { useAuth } from '../../hooks/useAuth';
import { useTranslation } from '../../hooks/useTranslation';
import { RoleNames } from '../../lib/roles';
import { formatDate } from '../shifts/shiftFormat';
import {
  colourKeys,
  failureKeys,
  gradeKeys,
  qualityApi,
  type QualityRunDto,
} from './api';
import { TakeSampleDialog } from './TakeSampleDialog';

/**
 * Quality Control (specification section 19.46).
 *
 * A roll appears here the moment it goes into the thermo. Samples are taken of it while it
 * forms — as many as the man likes — each judged on one piece's weight, the cut, how solid
 * it is and its colour. A failed sample puts a warning on the thermo's screen until a later
 * sample of the same roll passes. Once the roll leaves the machine it moves to the list
 * below, where its samples are read but no more are taken.
 */
export function QualityPage(): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const { hasRole } = useAuth();
  const canSample = hasRole(
    RoleNames.Administrator,
    RoleNames.Supervisor,
    RoleNames.QualityController,
  );
  const [sampling, setSampling] = useState<QualityRunDto | null>(null);

  // Asked again every 20 seconds: a roll put into the thermo shows up without a reload.
  const board = useQuery({
    queryKey: ['quality-board'],
    queryFn: () => qualityApi.board(),
    refetchInterval: 20_000,
  });

  if (board.isPending) {
    return <p className="p-6 text-ink-muted">{t('common.loading')}</p>;
  }

  if (board.isError) {
    return <p className="p-6 text-bad">{t('quality.loadFailed')}</p>;
  }

  return (
    <>
      <PageHeader title={t('page.quality.title')} subtitle={t('page.quality.subtitle')} />

      <h2 className="mb-3 text-lg font-bold text-ink">{t('quality.inMachine')}</h2>
      {board.data.inMachine.length === 0 ? (
        <p className="card mb-8 p-8 text-center text-ink-muted">
          {t('quality.noneInMachine')}
        </p>
      ) : (
        <div className="mb-8 flex flex-col gap-4">
          {board.data.inMachine.map((run) => (
            <RunCard
              key={run.runId}
              run={run}
              onSample={
                canSample
                  ? () => {
                      setSampling(run);
                    }
                  : undefined
              }
            />
          ))}
        </div>
      )}

      <h2 className="mb-1 text-lg font-bold text-ink">{t('quality.outOfMachine')}</h2>
      <p className="mb-3 text-sm text-ink-muted">{t('quality.outOfMachineNote')}</p>
      {board.data.finished.length === 0 ? (
        <p className="card p-8 text-center text-ink-muted">{t('quality.noneFinished')}</p>
      ) : (
        <div className="flex flex-col gap-4">
          {board.data.finished.map((run) => (
            <RunCard key={run.runId} run={run} />
          ))}
        </div>
      )}

      {sampling !== null && (
        <TakeSampleDialog
          run={sampling}
          onClose={() => {
            setSampling(null);
          }}
          onSaved={() => {
            void queryClient.invalidateQueries({ queryKey: ['quality-board'] });
            // The thermo's warning follows the latest sample.
            void queryClient.invalidateQueries({ queryKey: ['thermo-runs'] });
          }}
        />
      )}
    </>
  );
}

function RunCard({
  run,
  onSample,
}: {
  run: QualityRunDto;
  onSample?: (() => void) | undefined;
}): ReactElement {
  const { t } = useTranslation();
  const last = run.samples.at(-1);
  const hasRange = run.minPieceWeight !== null && run.maxPieceWeight !== null;

  return (
    <section
      className={[
        'card p-5',
        run.hasWarning ? 'border-bad/50 ring-1 ring-bad/40' : '',
      ].join(' ')}
    >
      <div className="mb-3 flex flex-wrap items-start gap-x-4 gap-y-2">
        <div className="min-w-0 flex-1">
          <h3 className="font-mono text-lg font-bold text-ink">{run.rollCode}</h3>
          <p className="text-sm text-ink-soft">
            {run.productName ?? t('quality.noProduct')} · {run.colorName}
          </p>
          <p className="text-xs text-ink-muted">
            {run.productionLineName} · {t('term.shift')} {run.shiftName},{' '}
            {formatDate(run.productionDate)} · {t('quality.inAt')}{' '}
            {new Date(run.startedAt).toLocaleTimeString('en-GB', {
              hour: '2-digit',
              minute: '2-digit',
            })}
          </p>
        </div>
        <div className="flex flex-col items-end gap-2">
          <span
            className={[
              'rounded-full px-2.5 py-0.5 text-xs font-semibold',
              last === undefined
                ? 'bg-line text-ink-muted'
                : last.passed
                  ? 'bg-ok-soft text-ok'
                  : 'bg-bad-soft text-bad',
            ].join(' ')}
          >
            {last === undefined
              ? t('quality.noSamples')
              : last.passed
                ? t('quality.lastPassed')
                : t('quality.lastFailed')}
          </span>
          <span className="text-xs text-ink-muted">
            {hasRange
              ? `${t('quality.range')} ${String(run.minPieceWeight)}–${String(run.maxPieceWeight)} g`
              : t('quality.noRange')}
          </span>
        </div>
      </div>

      {onSample !== undefined && run.inMachine && (
        <button
          type="button"
          className="btn-primary mb-4 w-auto px-6"
          disabled={!hasRange}
          onClick={onSample}
        >
          {t('quality.takeSample')}
        </button>
      )}

      {run.samples.length > 0 && (
        <div className="overflow-x-auto">
          <table className="w-full text-start text-sm">
            <thead>
              <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                <th className="py-2 pe-3 font-semibold">#</th>
                <th className="px-3 py-2 font-semibold">{t('field.when')}</th>
                <th className="px-3 py-2 text-end font-semibold">
                  {t('quality.weightG')}
                </th>
                <th className="px-3 py-2 font-semibold">{t('quality.cut')}</th>
                <th className="px-3 py-2 font-semibold">{t('quality.solid')}</th>
                <th className="px-3 py-2 font-semibold">{t('quality.colour')}</th>
                <th className="px-3 py-2 font-semibold">{t('quality.result')}</th>
                <th className="py-2 ps-3 font-semibold">{t('quality.takenBy')}</th>
              </tr>
            </thead>
            <tbody>
              {run.samples.map((sample) => (
                <tr key={sample.id} className="border-b border-line last:border-0">
                  <td className="py-2 pe-3 font-semibold text-ink">
                    {sample.sampleNumber}
                  </td>
                  <td className="px-3 py-2 whitespace-nowrap text-ink-soft">
                    {new Date(sample.takenAt).toLocaleTimeString('en-GB', {
                      hour: '2-digit',
                      minute: '2-digit',
                    })}
                  </td>
                  <td
                    className={[
                      'px-3 py-2 text-end whitespace-nowrap tabular-nums',
                      sample.failures.includes('weight')
                        ? 'font-semibold text-bad'
                        : 'text-ink-soft',
                    ].join(' ')}
                    title={`${String(sample.minPieceWeight)}–${String(sample.maxPieceWeight)} g`}
                  >
                    {sample.pieceWeight}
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
                      <span className="font-semibold text-ok">{t('quality.passed')}</span>
                    ) : (
                      <span className="font-semibold text-bad">
                        {t('quality.failedLabel')}:{' '}
                        {sample.failures.map((f) => t(failureKeys[f])).join(', ')}
                      </span>
                    )}
                    {sample.notes !== null && (
                      <span className="block text-xs text-ink-muted">{sample.notes}</span>
                    )}
                  </td>
                  <td className="py-2 ps-3 text-ink-soft">{sample.takenByName}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}

function Graded({
  failed,
  children,
}: {
  failed: boolean;
  children: React.ReactNode;
}): ReactElement {
  return (
    <td
      className={[
        'px-3 py-2 whitespace-nowrap',
        failed ? 'font-semibold text-bad' : 'text-ink-soft',
      ].join(' ')}
    >
      {children}
    </td>
  );
}
