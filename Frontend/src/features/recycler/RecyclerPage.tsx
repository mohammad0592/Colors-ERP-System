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
import { LabelPrintScreen } from '../labels/LabelPrintScreen';
import { colorsApi } from '../master-data/api';
import { shiftReportsApi } from '../shifts/api';
import { formatDate } from '../shifts/shiftFormat';
import { recyclerApi, type RecycledContainerDto, type RecyclerPage as Page } from './api';
import { ContainerEditDialog } from './ContainerEditDialog';
import { ContainerTable } from './ContainerTable';

/**
 * Line 3 — the recycler (specification sections 11 and 19.48).
 *
 * While the recycler runs, each container it fills is recorded here: its colour and its
 * weight. It is given a code and a label at once, and its weight goes into the store, so
 * the store knows what is on the floor, colour by colour, while the shift is still on.
 *
 * <b>The scrap going in is not asked for, because it cannot be weighed.</b> The factory
 * keeps scrap in two silos and draws it out to be ground, so there is no moment when a
 * shift's scrap sits on a scale.
 */
export function RecyclerPage(): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const { hasRole } = useAuth();
  const canRecord = hasRole(RoleNames.Administrator, RoleNames.RecyclerOperator);
  const canCorrect = hasRole(
    RoleNames.Administrator,
    RoleNames.Supervisor,
    RoleNames.RecyclerOperator,
  );

  const [recording, setRecording] = useState<StartableLine | null>(null);
  const [colorId, setColorId] = useState(0);
  const [weight, setWeight] = useState('');
  const [notes, setNotes] = useState('');
  const [actionError, setActionError] = useState<string | null>(null);
  const [printing, setPrinting] = useState<{ barcode: string; headline: string } | null>(
    null,
  );
  const [correcting, setCorrecting] = useState<RecycledContainerDto | null>(null);

  // A page at a time as it is scrolled (section 19.41).
  const records = usePagedList<RecycledContainerDto, Page>(['recycler'], (after) =>
    recyclerApi.list(after),
  );

  const colours = useQuery({
    queryKey: ['colors', 'active'],
    queryFn: () => colorsApi.list(false),
  });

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

  function refresh(): void {
    void queryClient.invalidateQueries({ queryKey: ['recycler'] });
    void queryClient.invalidateQueries({ queryKey: ['recycler-draft'] });
    void queryClient.invalidateQueries({ queryKey: ['recycled-stock'] });
    void queryClient.invalidateQueries({ queryKey: ['recycled-containers'] });
    // The containers went into the store, so both inventory screens are now stale.
    void queryClient.invalidateQueries({ queryKey: ['inventory'] });
    void queryClient.invalidateQueries({ queryKey: ['inventory-movements'] });
  }

  const add = useMutation({
    mutationFn: () =>
      recyclerApi.add({
        shiftLineId: recording?.shiftLineId ?? 0,
        colorId,
        weight: Number(weight) || 0,
        notes: notes.trim() === '' ? null : notes.trim(),
      }),
    onSuccess: (container) => {
      setActionError(null);
      // The colour stays: the next container is usually the same.
      setWeight('');
      setNotes('');
      refresh();
      // Its label at once — the container is in front of him now.
      if (container.barcode !== null) {
        setPrinting({
          barcode: container.barcode,
          headline: `${container.barcode} — ${container.colorName ?? ''}, ${String(container.weight)} kg ${t('recycler.recorded')}`,
        });
      }
    },
    onError: (caught: unknown) => {
      setActionError(
        caught instanceof ApiError ? caught.message : t('common.somethingWrong'),
      );
    },
  });

  const lines = recyclingLines.data ?? [];
  const nothingWeighed = (Number(weight) || 0) <= 0;
  // The material the chosen colour goes into (section 19.72): its own, or the general one.
  const pile =
    draft.data?.piles.find((p) => p.colorId === colorId) ??
    draft.data?.piles.find((p) => p.colorId === null);
  const onLine = draft.data?.containers ?? [];

  return (
    <>
      <PageHeader
        title={t('page.recycler.title')}
        subtitle={t('page.recycler.subtitle')}
        actions={
          canRecord ? (
            <StartOnLineButton
              lines={lines}
              action={t('recycler.fillContainers')}
              onStart={(shiftLineId) => {
                const line = lines.find((l) => l.shiftLineId === shiftLineId);
                if (line !== undefined) {
                  setRecording(line);
                  setWeight('');
                  setNotes('');
                  setActionError(null);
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
              {t('action.done')}
            </button>
          </div>

          {draft.data.takesContainers && (
            <form
              className="mb-5"
              onSubmit={(event) => {
                event.preventDefault();
                if (colorId !== 0 && !nothingWeighed && !add.isPending) {
                  add.mutate();
                }
              }}
              noValidate
            >
              <p className="mb-3 text-sm text-ink-soft">
                {t('recycler.oneContainerHint')}
              </p>
              <div className="grid gap-3 sm:grid-cols-[1fr_10rem_1fr_auto] sm:items-end">
                <div>
                  <label className="field-label" htmlFor="container-colour-new">
                    {t('term.colour')}
                  </label>
                  <select
                    id="container-colour-new"
                    className="field-input text-base"
                    value={colorId}
                    disabled={add.isPending}
                    onChange={(event) => {
                      setColorId(Number(event.target.value));
                    }}
                  >
                    <option value={0}>{t('recycler.chooseColour')}</option>
                    {(colours.data ?? []).map((colour) => (
                      <option key={colour.id} value={colour.id}>
                        {colour.name}
                      </option>
                    ))}
                  </select>
                </div>
                <div>
                  <label className="field-label" htmlFor="container-weight-new">
                    {t('recycler.weightKg')}
                  </label>
                  <input
                    id="container-weight-new"
                    type="number"
                    step="0.001"
                    min="0"
                    className="field-input text-base"
                    value={weight}
                    disabled={add.isPending}
                    onChange={(event) => {
                      setWeight(event.target.value);
                    }}
                  />
                </div>
                <div>
                  <label className="field-label" htmlFor="container-notes-new">
                    {t('field.note')}{' '}
                    <span className="font-normal text-ink-muted">(optional)</span>
                  </label>
                  <input
                    id="container-notes-new"
                    className="field-input"
                    maxLength={300}
                    value={notes}
                    disabled={add.isPending}
                    onChange={(event) => {
                      setNotes(event.target.value);
                    }}
                  />
                </div>
                <button
                  type="submit"
                  className="btn-primary w-auto px-6"
                  disabled={add.isPending || nothingWeighed || colorId === 0}
                >
                  {add.isPending ? 'Saving…' : t('recycler.recordContainer')}
                </button>
              </div>
              {/* White and black go into materials of their own (section 19.72). */}
              {colorId !== 0 && pile !== undefined && (
                <p className="mt-2 text-xs text-ink-muted">
                  {t('recycler.addedTo')} {pile.name}.
                </p>
              )}
            </form>
          )}

          {actionError !== null && (
            <p
              role="alert"
              className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
            >
              {actionError}
            </p>
          )}

          <h3 className="mb-2 text-sm font-semibold text-ink-soft">
            {t('recycler.thisShift')} — {onLine.length} ·{' '}
            {onLine.reduce((sum, c) => sum + c.weight, 0).toFixed(1)} kg
          </h3>
          {onLine.length === 0 ? (
            <p className="rounded-control border border-line bg-canvas px-4 py-3 text-sm text-ink-soft">
              {t('recycler.noneThisShift')}
            </p>
          ) : (
            <ContainerTable
              containers={onLine}
              canCorrect={canCorrect}
              onPrint={(c) => {
                if (c.barcode !== null) {
                  setPrinting({ barcode: c.barcode, headline: c.barcode });
                }
              }}
              onCorrect={setCorrecting}
            />
          )}
        </section>
      )}

      <h2 className="mb-3 text-lg font-bold text-ink">{t('recycler.containers')}</h2>

      {records.isPending && <p className="p-6 text-ink-muted">{t('common.loading')}</p>}
      {records.isError && <p className="p-6 text-bad">{t('recycler.loadFailed')}</p>}

      {!records.isPending && records.items.length === 0 && (
        <p className="card p-8 text-center text-ink-muted">{t('recycler.none')}</p>
      )}

      {records.items.length > 0 && (
        <div className="card overflow-x-auto">
          <ContainerTable
            containers={records.items}
            canCorrect={canCorrect}
            showShift
            onPrint={(c) => {
              if (c.barcode !== null) {
                setPrinting({ barcode: c.barcode, headline: c.barcode });
              }
            }}
            onCorrect={setCorrecting}
            footer={
              // What every container on the list weighed altogether, worked out on the
              // server — not just the rows scrolled to — so the figure is never short.
              <tr className="border-t-2 border-line font-semibold">
                <td className="px-4 py-3 text-ink" colSpan={2}>
                  {records.total}{' '}
                  {records.total === 1
                    ? t('recycler.containerOne')
                    : t('recycler.containersCount')}
                </td>
                <td className="px-4 py-3 text-end tabular-nums text-ink">
                  {(records.firstPage?.totalWeight ?? 0).toFixed(1)} kg
                </td>
                <td className="px-4 py-3" colSpan={4} />
              </tr>
            }
          />
        </div>
      )}
      <LoadMore
        hasMore={records.hasMore}
        isLoadingMore={records.isLoadingMore}
        onLoadMore={records.loadMore}
        shown={records.items.length}
        total={records.total}
      />

      {correcting !== null && (
        <ContainerEditDialog
          container={correcting}
          onClose={() => {
            setCorrecting(null);
          }}
          onSaved={refresh}
        />
      )}

      {printing !== null && (
        <LabelPrintScreen
          barcodes={[printing.barcode]}
          headline={printing.headline}
          onClose={() => {
            setPrinting(null);
          }}
        />
      )}
    </>
  );
}
