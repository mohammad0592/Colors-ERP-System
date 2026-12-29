import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { ConfirmDialog, type ConfirmRequest } from '../../components/ui/ConfirmDialog';
import { PageHeader } from '../../components/ui/PageHeader';
import { useAuth } from '../../hooks/useAuth';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import type { TranslationKey } from '../../lib/i18n/en';
import { RoleNames } from '../../lib/roles';
import { formatMoment } from '../shifts/shiftFormat';
import { stocktakeApi, type StocktakeDto, type StocktakeSummaryDto } from './api';
import { choiceWords } from './choices';
import { CountedStock } from './CountedStock';
import { CountPanel } from './CountPanel';
import { AppliedPanel, ReviewPanel } from './ReviewPanel';
import { StartStocktakeDialog } from './StartStocktakeDialog';

/**
 * Counting the warehouse's rolls, bags and pallets (specification section 19.66), and its
 * containers of recycled material (section 19.75).
 *
 * Three steps, and only the last changes anything. The administrator opens a count
 * between shifts, choosing what it counts (section 19.76); the stocktakers scan everything in
 * the warehouse — a pallet with its bags, or its bags one by one when what is on it is in
 * doubt; the administrator reviews what differs from the system and applies it, leaving out
 * anything that looks wrong.
 *
 * One thing at a time on the screen (section 19.77): a stocktake, or the list of them. The
 * one being counted opens by itself, because that is what the man with the scanner came for.
 */
export function StocktakingPage(): ReactElement {
  const { t } = useTranslation();
  const { hasRole } = useAuth();
  const isAdmin = hasRole(RoleNames.Administrator);
  const queryClient = useQueryClient();
  // Null until something is chosen: the count in progress, or the list when there is none.
  const [viewing, setViewing] = useState<number | 'list' | null>(null);
  const [choosing, setChoosing] = useState(false);

  const list = useQuery({ queryKey: ['stocktakes'], queryFn: stocktakeApi.list });
  const counting = list.data?.find((s) => s.status === 'Counting') ?? null;
  const shown = viewing === 'list' ? null : (viewing ?? counting?.id ?? null);

  return (
    <>
      <PageHeader
        title={t('page.stocktaking.title')}
        subtitle={t('page.stocktaking.subtitle')}
        actions={
          isAdmin && list.isSuccess && counting === null ? (
            <button
              type="button"
              className="btn-primary w-auto px-5"
              onClick={() => {
                setChoosing(true);
              }}
            >
              {t('stocktake.start')}
            </button>
          ) : undefined
        }
      />

      {choosing && (
        <StartStocktakeDialog
          onClose={() => {
            setChoosing(false);
          }}
          onStarted={(opened) => {
            setChoosing(false);
            setViewing(opened.id);
            void queryClient.invalidateQueries({ queryKey: ['stocktakes'] });
          }}
        />
      )}

      {shown !== null ? (
        <StocktakePanel
          key={shown}
          id={shown}
          isAdmin={isAdmin}
          onBack={() => {
            setViewing('list');
          }}
          // Closed, it is no longer the count in progress; it stays open to show how it ended.
          onClosed={() => {
            setViewing(shown);
          }}
        />
      ) : (
        <>
          {list.isSuccess && counting === null && (
            <p className="card mb-4 p-5 text-sm text-ink-soft">
              {isAdmin ? t('stocktake.noneOpenAdmin') : t('stocktake.noneOpen')}
            </p>
          )}
          {list.isError && (
            <p role="alert" className="card mb-4 p-5 text-sm text-bad">
              {t('stocktake.loadFailed')}
            </p>
          )}
          <History
            stocktakes={list.data ?? []}
            loading={!list.isSuccess}
            onOpen={(id) => {
              setViewing(id);
              window.scrollTo({ top: 0 });
            }}
          />
        </>
      )}
    </>
  );
}

/** One stocktake: counting, being reviewed, or looked back on. */
function StocktakePanel({
  id,
  isAdmin,
  onBack,
  onClosed,
}: {
  id: number;
  isAdmin: boolean;
  onBack: () => void;
  onClosed: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [reviewing, setReviewing] = useState(false);
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);
  const [error, setError] = useState<string | null>(null);
  const stocktake = useQuery({
    queryKey: ['stocktake', id],
    queryFn: () => stocktakeApi.get(id),
    // Several counters scan at once; each sees the others' scans arrive.
    refetchInterval: (query) => (query.state.data?.status === 'Counting' ? 5000 : false),
  });

  async function cancel(): Promise<void> {
    setError(null);
    try {
      await stocktakeApi.cancel(id);
      onClosed();
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    }
    void queryClient.invalidateQueries({ queryKey: ['stocktake', id] });
    void queryClient.invalidateQueries({ queryKey: ['stocktakes'] });
  }

  const back = (
    <button
      type="button"
      className="mb-3 inline-flex min-h-9 items-center gap-2 text-sm font-medium text-ink-soft hover:text-brand-700"
      onClick={onBack}
    >
      <span aria-hidden="true" className="rtl:rotate-180">
        ←
      </span>
      {t('stocktake.all')}
    </button>
  );

  if (stocktake.isPending || stocktake.isError) {
    return (
      <>
        {back}
        <p className="card p-5 text-ink-soft">
          {stocktake.isPending ? t('common.loading') : t('stocktake.loadFailed')}
        </p>
      </>
    );
  }

  const data = stocktake.data;
  const counting = data.status === 'Counting';
  return (
    <>
      {back}
      <section className="card mb-4 flex flex-wrap items-start justify-between gap-4 p-5">
        <div className="min-w-0">
          <h2 className="flex flex-wrap items-center gap-2 text-lg font-bold text-ink">
            {t('stocktake.title')} {data.number}
            <StatusChip status={data.status} />
          </h2>
          <p className="mt-1 text-sm text-ink-soft">
            {t('stocktake.counts')}{' '}
            <span className="font-semibold text-ink">{choiceWords(data, t)}</span>
          </p>
          <p className="mt-1 text-sm text-ink-muted">
            {t('stocktake.openedBy')} {data.openedByName} · {formatMoment(data.openedAt)}
            {data.appliedAt !== null &&
              ` · ${t('stocktake.appliedBy')} ${data.appliedByName ?? '—'} · ${formatMoment(data.appliedAt)}`}
          </p>
          {data.status === 'Cancelled' && (
            <p className="mt-2 text-sm text-ink-soft">{t('stocktake.cancelledNote')}</p>
          )}
        </div>

        {counting && !reviewing && isAdmin && (
          <div className="flex flex-wrap gap-2">
            <button
              type="button"
              className="min-h-touch rounded-control border border-line px-4 text-sm font-semibold text-ink-soft hover:border-bad/40 hover:bg-bad-soft hover:text-bad"
              onClick={() => {
                setConfirm({
                  title: `${t('stocktake.cancel')} ${String(data.number)}?`,
                  message: t('stocktake.cancelNote'),
                  confirmLabel: t('stocktake.cancel'),
                  tone: 'danger',
                  onConfirm: () => {
                    void cancel();
                  },
                });
              }}
            >
              {t('stocktake.cancel')}
            </button>
            <button
              type="button"
              className="min-h-touch rounded-control bg-brand-600 px-5 text-sm font-semibold text-white transition-colors hover:bg-brand-700"
              onClick={() => {
                setReviewing(true);
              }}
            >
              {t('stocktake.review')}
            </button>
          </div>
        )}
        {error !== null && (
          <p role="alert" className="w-full text-sm font-medium text-bad">
            {error}
          </p>
        )}
      </section>

      {counting && !reviewing && <CountPanel stocktake={data} />}

      {counting && reviewing && (
        <section className="card p-5">
          <ReviewPanel
            stocktake={data}
            onApplied={onClosed}
            onBack={() => {
              setReviewing(false);
            }}
          />
        </section>
      )}

      {data.status === 'Applied' && (
        <>
          <section className="card mb-4 p-5">
            <AppliedPanel stocktake={data} isAdmin={isAdmin} />
          </section>
          <CountedStock stocktake={data} />
        </>
      )}

      {confirm !== null && (
        <ConfirmDialog
          request={confirm}
          onCancel={() => {
            setConfirm(null);
          }}
        />
      )}
    </>
  );
}

function History({
  stocktakes,
  loading,
  onOpen,
}: {
  stocktakes: StocktakeSummaryDto[];
  loading: boolean;
  onOpen: (id: number) => void;
}): ReactElement {
  const { t } = useTranslation();
  return (
    <section>
      <h2 className="mb-2 text-sm font-bold tracking-wider text-ink-muted uppercase">
        {t('stocktake.history')}
      </h2>
      <div className="card overflow-x-auto">
        <table className="w-full text-start text-sm">
          <thead>
            <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
              <th className="px-4 py-3 text-start font-semibold">#</th>
              <th className="px-4 py-3 text-start font-semibold">{t('field.status')}</th>
              <th className="px-4 py-3 text-start font-semibold">
                {t('stocktake.countedColumn')}
              </th>
              <th className="px-4 py-3 text-start font-semibold">
                {t('stocktake.opened')}
              </th>
              <th className="px-4 py-3 text-start font-semibold">
                {t('stocktake.applied')}
              </th>
              <th className="px-4 py-3 text-end font-semibold">{t('stocktake.scans')}</th>
              <th className="px-4 py-3" />
            </tr>
          </thead>
          <tbody>
            {!loading && stocktakes.length === 0 && (
              <tr>
                <td colSpan={7} className="px-4 py-6 text-center text-ink-muted">
                  {t('stocktake.noneYet')}
                </td>
              </tr>
            )}
            {stocktakes.map((s) => (
              <tr
                key={s.id}
                className={`border-b border-line last:border-0 ${s.status === 'Counting' ? 'bg-brand-50' : ''}`}
              >
                <td className="px-4 py-3 font-semibold text-ink">{s.number}</td>
                <td className="px-4 py-3">
                  <StatusChip status={s.status} />
                </td>
                <td className="px-4 py-3 text-ink-soft">{choiceWords(s, t)}</td>
                <td className="px-4 py-3 text-ink-soft">
                  {s.openedByName} · {formatMoment(s.openedAt)}
                </td>
                <td className="px-4 py-3 text-ink-soft">
                  {s.appliedAt === null
                    ? '—'
                    : `${s.appliedByName ?? '—'} · ${formatMoment(s.appliedAt)}`}
                </td>
                <td className="px-4 py-3 text-end text-ink-soft tabular-nums">
                  {s.scanCount}
                </td>
                <td className="px-4 py-3 text-end">
                  <button
                    type="button"
                    className="min-h-9 rounded-control border border-line px-3 text-sm font-medium text-ink-soft hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                    onClick={() => {
                      onOpen(s.id);
                    }}
                  >
                    {s.status === 'Counting' ? t('stocktake.continue') : t('common.view')}
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  );
}

function StatusChip({ status }: { status: StocktakeDto['status'] }): ReactElement {
  const { t } = useTranslation();
  const tone =
    status === 'Counting'
      ? 'bg-brand-50 text-brand-700'
      : status === 'Applied'
        ? 'bg-ok-soft text-ok'
        : 'bg-line text-ink-muted';
  const label: TranslationKey =
    status === 'Counting'
      ? 'stocktake.status.counting'
      : status === 'Applied'
        ? 'stocktake.status.applied'
        : 'stocktake.status.cancelled';
  return (
    <span className={`rounded-full px-2.5 py-0.5 text-xs font-semibold ${tone}`}>
      {t(label)}
    </span>
  );
}
