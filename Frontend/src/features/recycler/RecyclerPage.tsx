import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { LoadMore } from '../../components/ui/LoadMore';
import { PageHeader } from '../../components/ui/PageHeader';
import {
  StartOnLineButton,
  type StartableLine,
} from '../../components/ui/StartOnLineButton';
import { useAuth } from '../../hooks/useAuth';
import { usePagedList } from '../../hooks/usePagedList';
import { ApiError } from '../../lib/apiClient';
import { RoleNames } from '../../lib/roles';
import { shiftReportsApi } from '../shifts/api';
import { formatDate } from '../shifts/shiftFormat';
import { recyclerApi, type RecyclerPage, type RecyclerProductionDto } from './api';

/**
 * Line 3 — the recycler (specification section 11).
 *
 * The smallest screen in the system: one weight. How much recycled material the shift
 * produced, which goes straight back into the store.
 *
 * <b>The scrap going in is not asked for, because it cannot be weighed.</b> The factory
 * keeps scrap in two silos and draws it out to be ground, so there is no moment when a
 * shift's scrap sits on a scale. Nothing here works out a loss from it, and nothing
 * compares it against what the thermo calculated — that figure stands on its own, on the
 * thermo's screens.
 */
export function RecyclerPage(): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const { hasRole } = useAuth();
  const canRecord = hasRole(RoleNames.Administrator, RoleNames.RecyclerOperator);

  const [recording, setRecording] = useState<StartableLine | null>(null);
  const [recycled, setRecycled] = useState('');
  const [notes, setNotes] = useState('');
  const [actionError, setActionError] = useState<string | null>(null);

  // A page at a time as it is scrolled (section 19.41).
  const records = usePagedList<RecyclerProductionDto, RecyclerPage>(
    ['recycler'],
    (after) => recyclerApi.list(after),
  );

  // The output is recorded where it is made (specification section 4).
  const recyclingLines = useQuery({
    queryKey: ['shift-reports', 'recycling-lines'],
    queryFn: async () => {
      const open = await shiftReportsApi.list(undefined, true);
      const full = await Promise.all(open.map((s) => shiftReportsApi.get(s.id)));
      return full.flatMap((shift) =>
        shift.lines
          .filter((line) => line.recycles)
          .map((line) => ({
            shiftLineId: line.id,
            lineName: line.productionLineName,
            shiftLabel: `shift ${shift.shiftName}, ${formatDate(shift.productionDate)}`,
          })),
      );
    },
  });

  const draft = useQuery({
    queryKey: ['recycler-draft', recording?.shiftLineId ?? null],
    queryFn: () => recyclerApi.draft(recording?.shiftLineId ?? 0),
    enabled: recording !== null,
  });

  const save = useMutation({
    mutationFn: () =>
      recyclerApi.save({
        shiftLineId: recording?.shiftLineId ?? 0,
        recycledMaterialWeight: Number(recycled) || 0,
        notes: notes.trim() === '' ? null : notes.trim(),
      }),
    onSuccess: () => {
      setActionError(null);
      setRecording(null);
      setRecycled('');
      setNotes('');
      void queryClient.invalidateQueries({ queryKey: ['recycler'] });
      // The output went into the store, so both inventory screens are now stale.
      void queryClient.invalidateQueries({ queryKey: ['inventory'] });
      void queryClient.invalidateQueries({ queryKey: ['inventory-movements'] });
    },
    onError: (caught: unknown) => {
      setActionError(
        caught instanceof ApiError ? caught.message : t('common.somethingWrong'),
      );
    },
  });

  const lines = recyclingLines.data ?? [];
  const nothingWeighed = (Number(recycled) || 0) <= 0;

  return (
    <>
      <PageHeader
        title={t('page.recycler.title')}
        subtitle={t('page.recycler.subtitle')}
        actions={
          canRecord ? (
            <StartOnLineButton
              lines={lines}
              action="Record what it produced"
              onStart={(shiftLineId) => {
                const line = lines.find((l) => l.shiftLineId === shiftLineId);
                if (line !== undefined) {
                  setRecording(line);
                  setRecycled('');
                  setNotes('');
                }
              }}
            />
          ) : undefined
        }
      />

      {canRecord && lines.length === 0 && (
        <p className="mb-4 rounded-control border border-line bg-canvas px-4 py-3 text-sm text-ink-soft">
          {t('recycler.noLineOpen')}
        </p>
      )}

      {actionError !== null && (
        <p
          role="alert"
          className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
        >
          {actionError}
        </p>
      )}

      {recording !== null && draft.data !== undefined && (
        <section className="card mb-8 p-5">
          <div className="mb-4 flex flex-wrap items-start justify-between gap-3 border-b border-line pb-3">
            <div>
              <h2 className="text-lg font-bold text-ink">
                {draft.data.productionLineName} · shift {draft.data.shiftName}
              </h2>
              <p className="text-sm text-ink-muted">
                {formatDate(draft.data.productionDate)}
              </p>
            </div>
            <button
              type="button"
              className="text-sm font-medium text-ink-muted hover:text-ink"
              onClick={() => {
                setRecording(null);
              }}
            >
              {t('common.cancel')}
            </button>
          </div>

          {draft.data.alreadyRecorded ? (
            <p className="rounded-control border border-line bg-canvas px-4 py-3 text-sm text-ink-soft">
              {t('msg.alreadyRecordedForLine')}
            </p>
          ) : (
            <>
              <div className="mb-4 max-w-sm">
                <label className="field-label" htmlFor="recycled-weight">
                  {t('recycler.producedKg')}
                </label>
                <input
                  id="recycled-weight"
                  type="number"
                  step="0.001"
                  min="0"
                  className="field-input text-base"
                  value={recycled}
                  onChange={(event) => {
                    setRecycled(event.target.value);
                  }}
                />
                {draft.data.recycledMaterialName !== null && (
                  <p className="mt-1 text-xs text-ink-muted">
                    Added to {draft.data.recycledMaterialName} in the store.
                  </p>
                )}
              </div>

              <div className="mb-4 max-w-sm">
                <label className="field-label" htmlFor="recycler-notes">
                  {t('field.note')}{' '}
                  <span className="font-normal text-ink-muted">(optional)</span>
                </label>
                <input
                  id="recycler-notes"
                  className="field-input"
                  maxLength={300}
                  value={notes}
                  onChange={(event) => {
                    setNotes(event.target.value);
                  }}
                />
              </div>

              <button
                type="button"
                className="btn-primary"
                disabled={save.isPending || nothingWeighed}
                onClick={() => {
                  save.mutate();
                }}
              >
                {save.isPending ? 'Saving…' : t('recycler.recordAndAdd')}
              </button>
              <p className="mt-2 text-xs text-ink-muted">
                {t('msg.writtenOnceAtShiftEnd')}
              </p>
            </>
          )}
        </section>
      )}

      <h2 className="mb-3 text-lg font-bold text-ink">{t('state.recorded')}</h2>

      {records.isPending && <p className="p-6 text-ink-muted">{t('common.loading')}</p>}
      {records.isError && <p className="p-6 text-bad">{t('recycler.loadFailed')}</p>}

      {!records.isPending && records.items.length === 0 && (
        <p className="card p-8 text-center text-ink-muted">{t('recycler.none')}</p>
      )}

      {records.items.length > 0 && (
        <div className="card overflow-x-auto">
          <table className="w-full text-start text-sm">
            <thead>
              <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                <th className="px-4 py-3 font-semibold">{t('term.shift')}</th>
                <th className="px-4 py-3 font-semibold">{t('term.line')}</th>
                <th className="px-4 py-3 text-end font-semibold">
                  {t('recycler.produced')}
                </th>
                <th className="px-4 py-3 font-semibold">{t('field.recordedBy')}</th>
              </tr>
            </thead>
            <tbody>
              {records.items.map((record) => (
                <tr key={record.id} className="border-b border-line last:border-0">
                  <td className="px-4 py-3">
                    {record.shiftName} · {formatDate(record.productionDate)}
                  </td>
                  <td className="px-4 py-3 text-ink-soft">{record.productionLineName}</td>
                  <td className="px-4 py-3 text-end font-semibold tabular-nums text-ink">
                    {record.recycledMaterialWeight} kg
                  </td>
                  <td className="px-4 py-3 text-ink-soft">
                    {record.recordedByName}
                    {record.notes !== null && (
                      <span className="block text-xs text-ink-muted">{record.notes}</span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
            {/* What every shift on the list produced altogether, worked out on the
                server — not just the rows scrolled to — so the figure is never short. */}
            <tfoot>
              <tr className="border-t-2 border-line font-semibold">
                <td className="px-4 py-3 text-ink" colSpan={2}>
                  {records.total} shift{records.total === 1 ? '' : 's'}
                </td>
                <td className="px-4 py-3 text-end tabular-nums text-ink">
                  {(records.firstPage?.totalWeight ?? 0).toFixed(1)} kg
                </td>
                <td className="px-4 py-3" />
              </tr>
            </tfoot>
          </table>
        </div>
      )}
      <LoadMore
        hasMore={records.hasMore}
        isLoadingMore={records.isLoadingMore}
        onLoadMore={records.loadMore}
        shown={records.items.length}
        total={records.total}
      />
    </>
  );
}
