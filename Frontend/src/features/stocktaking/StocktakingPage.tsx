import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { ConfirmDialog, type ConfirmRequest } from '../../components/ui/ConfirmDialog';
import { PageHeader } from '../../components/ui/PageHeader';
import { ScanField } from '../../components/ui/ScanField';
import { useAuth } from '../../hooks/useAuth';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import type { TranslationKey } from '../../lib/i18n/en';
import { RoleNames } from '../../lib/roles';
import { LabelPrintScreen } from '../labels/LabelPrintScreen';
import { formatMoment } from '../shifts/shiftFormat';
import {
  stocktakeApi,
  type ReviewGroup,
  type StocktakeDto,
  type StocktakeReviewLineDto,
  type StocktakeScanDto,
  type StocktakeSummaryDto,
} from './api';
import { choiceWords } from './choices';
import { ContainerWeight, NewContainerDialog } from './ContainerCounting';
import { StartStocktakeDialog } from './StartStocktakeDialog';

/**
 * Counting the warehouse's rolls, bags and pallets (specification section 19.66), and its
 * containers of recycled material (section 19.75).
 *
 * Three steps, and only the last changes anything. The administrator opens a count
 * between shifts, choosing what it counts (section 19.76); the stocktakers scan everything in the warehouse — a pallet with its
 * bags, or its bags one by one when what is on it is in doubt; the administrator reviews
 * what differs from the system and applies it, leaving out anything that looks wrong.
 */
export function StocktakingPage(): ReactElement {
  const { t } = useTranslation();
  const { hasRole } = useAuth();
  const isAdmin = hasRole(RoleNames.Administrator);
  const queryClient = useQueryClient();
  const [viewing, setViewing] = useState<number | null>(null);
  const [choosing, setChoosing] = useState(false);

  const list = useQuery({ queryKey: ['stocktakes'], queryFn: stocktakeApi.list });
  const counting = list.data?.find((s) => s.status === 'Counting') ?? null;
  const shown = viewing ?? counting?.id ?? null;

  return (
    <>
      <PageHeader
        title={t('page.stocktaking.title')}
        subtitle={t('page.stocktaking.subtitle')}
        actions={
          isAdmin && counting === null ? (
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

      {shown !== null && (
        <StocktakePanel
          key={shown}
          id={shown}
          isAdmin={isAdmin}
          onClose={() => {
            setViewing(null);
          }}
          // Applied, it is no longer the count in progress; it stays open to show its changes.
          onApplied={() => {
            setViewing(shown);
          }}
        />
      )}

      {counting === null && shown === null && (
        <p className="card mb-6 p-5 text-sm text-ink-muted">
          {isAdmin ? t('stocktake.noneOpenAdmin') : t('stocktake.noneOpen')}
        </p>
      )}

      <History
        stocktakes={list.data ?? []}
        loading={list.isPending}
        onOpen={(id) => {
          setViewing(id);
          window.scrollTo({ top: 0, behavior: 'smooth' });
        }}
      />
    </>
  );
}

/** One stocktake: counting, being reviewed, or looked back on. */
function StocktakePanel({
  id,
  isAdmin,
  onClose,
  onApplied,
}: {
  id: number;
  isAdmin: boolean;
  onClose: () => void;
  onApplied: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const [reviewing, setReviewing] = useState(false);
  const stocktake = useQuery({
    queryKey: ['stocktake', id],
    queryFn: () => stocktakeApi.get(id),
    // Several counters scan at once; each sees the others' scans arrive.
    refetchInterval: (query) => (query.state.data?.status === 'Counting' ? 5000 : false),
  });

  if (stocktake.isPending) {
    return <p className="card mb-6 p-5 text-ink-muted">{t('common.loading')}</p>;
  }

  if (stocktake.isError) {
    return <p className="card mb-6 p-5 text-bad">{t('stocktake.loadFailed')}</p>;
  }

  const data = stocktake.data;
  return (
    <section className="card mb-6 p-5">
      <div className="mb-4 flex flex-wrap items-start justify-between gap-3 border-b border-line pb-3">
        <div>
          <h2 className="text-lg font-bold text-ink">
            {t('stocktake.title')} {data.number}
            <StatusChip status={data.status} />
          </h2>
          <p className="text-sm text-ink-muted">
            {t('stocktake.openedBy')} {data.openedByName} · {formatMoment(data.openedAt)}
            {data.appliedAt !== null &&
              ` · ${t('stocktake.appliedBy')} ${data.appliedByName ?? '—'} · ${formatMoment(data.appliedAt)}`}
          </p>
          <p className="mt-1 text-sm text-ink-soft">
            {t('stocktake.counts')}{' '}
            <span className="font-semibold text-ink">{choiceWords(data, t)}</span>
          </p>
        </div>
        {data.status !== 'Counting' && (
          <button
            type="button"
            className="text-sm font-medium text-ink-muted hover:text-ink"
            onClick={onClose}
          >
            {t('common.close')}
          </button>
        )}
      </div>

      {data.status === 'Counting' && !reviewing && (
        <CountPanel
          stocktake={data}
          isAdmin={isAdmin}
          onReview={() => {
            setReviewing(true);
          }}
        />
      )}

      {data.status === 'Counting' && reviewing && (
        <ReviewPanel
          stocktake={data}
          onApplied={onApplied}
          onBack={() => {
            setReviewing(false);
          }}
        />
      )}

      {data.status === 'Applied' && <AppliedPanel stocktake={data} isAdmin={isAdmin} />}

      {data.status === 'Cancelled' && (
        <p className="text-sm text-ink-muted">{t('stocktake.cancelledNote')}</p>
      )}
    </section>
  );
}

/** Scanning: everything in the warehouse, a pallet's bags one by one when recounted. */
function CountPanel({
  stocktake,
  isAdmin,
  onReview,
}: {
  stocktake: StocktakeDto;
  isAdmin: boolean;
  onReview: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [value, setValue] = useState('');
  const [busy, setBusy] = useState(false);
  // What the box is for: a scan, the pallet to recount, or the bags on that pallet.
  const [mode, setMode] = useState<'scan' | 'pickPallet'>('scan');
  const [recounting, setRecounting] = useState<{ id: number; code: string } | null>(null);
  const [last, setLast] = useState<{ ok: boolean; text: string } | null>(null);
  // The container just scanned, so its weight can be typed while it is on the scale.
  const [container, setContainer] = useState<StocktakeScanDto | null>(null);
  const [adding, setAdding] = useState(false);
  const [printing, setPrinting] = useState<string | null>(null);
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);

  function refresh(): void {
    void queryClient.invalidateQueries({ queryKey: ['stocktake', stocktake.id] });
    void queryClient.invalidateQueries({ queryKey: ['stocktakes'] });
  }

  async function submit(code: string): Promise<void> {
    if (code.trim() === '') {
      return;
    }

    setBusy(true);
    setContainer(null);
    try {
      if (mode === 'pickPallet') {
        const recount = await stocktakeApi.recount(stocktake.id, code);
        setRecounting({ id: recount.palletId, code: recount.palletCode });
        setMode('scan');
        setLast({
          ok: true,
          text: `${t('stocktake.recountStarted')} ${recount.palletCode}`,
        });
      } else {
        const scan = await stocktakeApi.scan(stocktake.id, code, recounting?.id ?? null);
        setContainer(scan.kind === 'Container' ? scan : null);
        setLast({
          ok: scan.kind !== null,
          text:
            scan.kind === null
              ? `${scan.code} — ${t('stocktake.unknownLabel')}`
              : `${kindWord(scan.kind, t)} ${scan.code} ${t('stocktake.counted')}${
                  scan.recountOfPallet === null
                    ? ''
                    : ` · ${t('stocktake.on')} ${scan.recountOfPallet}`
                }`,
        });
      }
      setValue('');
      refresh();
    } catch (caught) {
      setLast({
        ok: false,
        text:
          caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      });
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <div className="mb-4 grid grid-cols-2 gap-3 sm:grid-cols-5">
        {stocktake.countsRolls && (
          <Count label={t('term.rolls')} value={stocktake.rollsScanned} />
        )}
        {stocktake.countsBagsAndPallets && (
          <>
            <Count label={t('term.bags')} value={stocktake.bagsScanned} />
            <Count label={t('stocktake.pallets')} value={stocktake.palletsScanned} />
          </>
        )}
        {stocktake.countsRecycle && (
          <Count label={t('stocktake.containers')} value={stocktake.containersScanned} />
        )}
        <Count label={t('stocktake.unknown')} value={stocktake.unknownScanned} warn />
      </div>

      {recounting !== null && (
        <div className="mb-3 flex flex-wrap items-center justify-between gap-3 rounded-control border border-s-4 border-brand-200 border-s-brand-600 bg-brand-50 px-4 py-3 text-sm text-brand-700">
          <span>
            {t('stocktake.recountingNow')}{' '}
            <span className="font-mono font-semibold">{recounting.code}</span> —{' '}
            {t('stocktake.recountHint')}
          </span>
          <button
            type="button"
            className="min-h-9 rounded-control border border-brand-200 bg-white px-3 font-semibold"
            onClick={() => {
              setRecounting(null);
              setLast(null);
            }}
          >
            {t('stocktake.finishRecount')}
          </button>
        </div>
      )}

      <div className="mb-3 max-w-xl">
        <ScanField
          label={
            mode === 'pickPallet'
              ? t('stocktake.scanPalletToRecount')
              : recounting !== null
                ? `${t('stocktake.scanBagsOn')} ${recounting.code}`
                : choiceWords(stocktake, t, false) === ''
                  ? t('stocktake.scanAnything')
                  : `${t('stocktake.scanOnly')} ${choiceWords(stocktake, t)}`
          }
          value={value}
          onChange={setValue}
          busy={busy}
          onSubmit={(code) => {
            void submit(code);
          }}
        />
      </div>

      {last !== null && (
        <p
          role="status"
          className={[
            'mb-4 rounded-control border border-s-4 px-4 py-3 text-sm font-medium',
            last.ok
              ? 'border-ok/30 border-s-ok bg-ok-soft text-ok'
              : 'border-bad/30 border-s-bad bg-bad-soft text-bad',
          ].join(' ')}
        >
          {last.text}
        </p>
      )}

      {container !== null && (
        <ContainerWeight
          key={container.id}
          stocktakeId={stocktake.id}
          scan={container}
          onSaved={(saved) => {
            setContainer(null);
            setLast({
              ok: true,
              text: `${t('recycler.container')} ${saved.code} ${t('stocktake.counted')} · ${weightWords(saved)}`,
            });
            refresh();
          }}
        />
      )}

      <div className="mb-5 flex flex-wrap gap-2">
        {stocktake.countsRecycle && recounting === null && mode === 'scan' && (
          <button
            type="button"
            className="min-h-touch rounded-control border border-line px-4 text-sm font-semibold text-ink-soft hover:bg-canvas"
            onClick={() => {
              setAdding(true);
            }}
          >
            {t('stocktake.newContainer')}
          </button>
        )}
        {stocktake.countsBagsAndPallets && recounting === null && (
          <button
            type="button"
            className="min-h-touch rounded-control border border-line px-4 text-sm font-semibold text-ink-soft hover:bg-canvas"
            onClick={() => {
              setMode(mode === 'pickPallet' ? 'scan' : 'pickPallet');
              setLast(null);
            }}
          >
            {mode === 'pickPallet' ? t('common.cancel') : t('stocktake.recountPallet')}
          </button>
        )}
        {isAdmin && (
          <>
            <button type="button" className="btn-primary w-auto px-5" onClick={onReview}>
              {t('stocktake.review')}
            </button>
            <button
              type="button"
              className="ms-auto min-h-touch rounded-control border border-line px-4 text-sm font-semibold text-ink-soft hover:border-bad/40 hover:bg-bad-soft hover:text-bad"
              onClick={() => {
                setConfirm({
                  title: `${t('stocktake.cancel')} ${String(stocktake.number)}?`,
                  message: t('stocktake.cancelNote'),
                  confirmLabel: t('stocktake.cancel'),
                  tone: 'danger',
                  onConfirm: () => {
                    void stocktakeApi.cancel(stocktake.id).then(refresh);
                  },
                });
              }}
            >
              {t('stocktake.cancel')}
            </button>
          </>
        )}
      </div>

      {stocktake.recounts.length > 0 && (
        <div className="mb-5">
          <h3 className="mb-2 text-xs font-bold tracking-wider text-ink-muted uppercase">
            {t('stocktake.recounts')}
          </h3>
          <ul className="flex flex-wrap gap-2">
            {stocktake.recounts.map((r) => (
              <li key={r.palletId}>
                <button
                  type="button"
                  className="rounded-control border border-line px-3 py-2 text-start text-sm hover:border-brand-200 hover:bg-brand-50"
                  onClick={() => {
                    setRecounting({ id: r.palletId, code: r.palletCode });
                    setMode('scan');
                  }}
                >
                  <span className="font-mono font-semibold text-ink">{r.palletCode}</span>
                  <span className="ms-2 text-ink-muted">
                    {r.bagsScanned} / {r.bagsRecorded}{' '}
                    {t('stocktake.bagsCountedOfRecorded')}
                  </span>
                </button>
              </li>
            ))}
          </ul>
        </div>
      )}

      <h3 className="mb-2 text-xs font-bold tracking-wider text-ink-muted uppercase">
        {t('stocktake.lastScans')}
      </h3>
      {stocktake.recentScans.length === 0 ? (
        <p className="text-sm text-ink-muted">{t('stocktake.nothingScanned')}</p>
      ) : (
        <ul className="divide-y divide-line rounded-control border border-line text-sm">
          {stocktake.recentScans.map((scan) => (
            <li key={scan.id} className="flex flex-wrap items-center gap-3 px-3 py-2">
              <span className="w-14 text-xs font-semibold text-ink-muted">
                {scan.kind === null ? '?' : kindWord(scan.kind, t)}
              </span>
              <span className="font-mono font-semibold text-ink">{scan.code}</span>
              <span className="flex-1 text-ink-muted">
                {scan.description}
                {scan.isRecount && ` · ${t('stocktake.recounted')}`}
                {scan.recountOfPallet !== null &&
                  ` · ${t('stocktake.on')} ${scan.recountOfPallet}`}
                {scan.kind === 'Container' && ` · ${weightWords(scan)}`}
              </span>
              {scan.kind === 'Container' && (
                <>
                  <button
                    type="button"
                    className="text-xs font-medium text-brand-700 hover:underline"
                    onClick={() => {
                      setLast(null);
                      setContainer(scan);
                    }}
                  >
                    {t('stocktake.weigh')}
                  </button>
                  <button
                    type="button"
                    className="text-xs font-medium text-brand-700 hover:underline"
                    onClick={() => {
                      setPrinting(scan.code);
                    }}
                  >
                    {t('recycler.label')}
                  </button>
                </>
              )}
              <span className="text-xs text-ink-muted">{scan.scannedByName}</span>
              <button
                type="button"
                title={t('stocktake.undoScan')}
                className="rounded px-2 text-ink-muted hover:bg-bad-soft hover:text-bad"
                onClick={() => {
                  setContainer((current) => (current?.id === scan.id ? null : current));
                  void stocktakeApi.removeScan(stocktake.id, scan.id).then(refresh);
                }}
              >
                ×
              </button>
            </li>
          ))}
        </ul>
      )}

      {adding && (
        <NewContainerDialog
          stocktakeId={stocktake.id}
          onClose={() => {
            setAdding(false);
          }}
          onAdded={(scan) => {
            setAdding(false);
            setContainer(null);
            setLast({
              ok: true,
              text: `${t('recycler.container')} ${scan.code} ${t('stocktake.counted')} · ${weightWords(scan)}`,
            });
            // Its label at once, to be stuck on while the man is standing at it.
            setPrinting(scan.code);
            refresh();
          }}
        />
      )}

      {printing !== null && (
        <LabelPrintScreen
          barcodes={[printing]}
          headline={printing}
          onClose={() => {
            setPrinting(null);
          }}
        />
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

const GROUPS: { group: ReviewGroup; title: TranslationKey; note: TranslationKey }[] = [
  {
    group: 'Missing',
    title: 'stocktake.group.missing',
    note: 'stocktake.group.missingNote',
  },
  { group: 'Found', title: 'stocktake.group.found', note: 'stocktake.group.foundNote' },
  { group: 'Moved', title: 'stocktake.group.moved', note: 'stocktake.group.movedNote' },
  {
    group: 'Weighed',
    title: 'stocktake.group.weighed',
    note: 'stocktake.group.weighedNote',
  },
  {
    group: 'Attention',
    title: 'stocktake.group.attention',
    note: 'stocktake.group.attentionNote',
  },
  {
    group: 'Unknown',
    title: 'stocktake.group.unknown',
    note: 'stocktake.group.unknownNote',
  },
];

/** The differences, grouped, each ticked to be applied unless taken out. */
function ReviewPanel({
  stocktake,
  onApplied,
  onBack,
}: {
  stocktake: StocktakeDto;
  onApplied: () => void;
  onBack: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const review = useQuery({
    queryKey: ['stocktake-review', stocktake.id],
    queryFn: () => stocktakeApi.review(stocktake.id),
    staleTime: 0,
  });
  // Left out of applying: unticked.
  const [left, setLeft] = useState<Set<string>>(() => new Set());
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [applying, setApplying] = useState(false);

  if (review.isPending) {
    return <p className="text-ink-muted">{t('stocktake.working')}</p>;
  }

  if (review.isError) {
    return <p className="text-bad">{t('stocktake.loadFailed')}</p>;
  }

  const data = review.data;
  const applicable = data.lines.filter((l) => l.canApply);
  const going = applicable.filter((l) => !left.has(l.key)).length;
  const notCounted = choiceWords(stocktake, t, false);

  async function apply(): Promise<void> {
    setError(null);
    setApplying(true);
    try {
      await stocktakeApi.apply(stocktake.id, [...left]);
      onApplied();
      await queryClient.invalidateQueries({ queryKey: ['stocktake', stocktake.id] });
      await queryClient.invalidateQueries({ queryKey: ['stocktakes'] });
      // Statuses changed across the stock lists.
      void queryClient.invalidateQueries({ queryKey: ['produced-stock'] });
      for (const key of [
        'inventory',
        'inventory-movements',
        'recycled-stock',
        'recycled-containers',
      ]) {
        void queryClient.invalidateQueries({ queryKey: [key] });
      }
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setApplying(false);
    }
  }

  function toggle(lines: StocktakeReviewLineDto[], on: boolean): void {
    setLeft((current) => {
      const next = new Set(current);
      for (const line of lines) {
        if (on) {
          next.delete(line.key);
        } else {
          next.add(line.key);
        }
      }
      return next;
    });
  }

  return (
    <>
      <div className="mb-5 grid grid-cols-2 gap-3 sm:grid-cols-4">
        {stocktake.countsRolls && (
          <Count
            label={t('term.rolls')}
            value={data.rollsScanned}
            of={data.rollsExpected}
          />
        )}
        {stocktake.countsBagsAndPallets && (
          <>
            <Count
              label={t('term.bags')}
              value={data.bagsScanned}
              of={data.bagsExpected}
            />
            <Count
              label={t('stocktake.pallets')}
              value={data.palletsScanned}
              of={data.palletsExpected}
            />
          </>
        )}
        {stocktake.countsRecycle && (
          <Count
            label={t('stocktake.containers')}
            value={data.containersScanned}
            of={data.containersExpected}
          />
        )}
      </div>
      <p className="mb-5 text-xs text-ink-muted">{t('stocktake.expectedNote')}</p>

      {notCounted !== '' && (
        <p className="mb-5 rounded-control border border-line bg-canvas px-4 py-3 text-sm text-ink-soft">
          {t('stocktake.notCounted')}{' '}
          <span className="font-semibold text-ink">{notCounted}</span>.{' '}
          {t('stocktake.notCountedNote')}
        </p>
      )}

      {data.recycled.length > 0 && (
        <section className="mb-6">
          <h3 className="mb-1 text-sm font-bold text-ink">
            {t('recycler.recycledMaterial')}
          </h3>
          <p className="mb-2 text-xs text-ink-muted">{t('stocktake.recycledNote')}</p>
          <div className="overflow-x-auto rounded-control border border-line">
            <table className="w-full text-start text-sm">
              <thead>
                <tr className="border-b border-line text-xs text-ink-muted">
                  <th className="px-3 py-2 text-start font-semibold">
                    {t('term.material')}
                  </th>
                  <th className="px-3 py-2 text-end font-semibold">
                    {t('stocktake.inInventory')}
                  </th>
                  <th className="px-3 py-2 text-end font-semibold">
                    {t('stocktake.inCounted')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {data.recycled.map((material) => (
                  <tr key={material.code} className="border-b border-line last:border-0">
                    <td className="px-3 py-2 text-ink-soft">
                      <span className="font-mono text-xs font-semibold text-ink">
                        {material.code}
                      </span>{' '}
                      {material.name}
                    </td>
                    <td className="px-3 py-2 text-end text-ink-muted tabular-nums">
                      {material.inStock} kg
                    </td>
                    <td className="px-3 py-2 text-end font-semibold text-ink tabular-nums">
                      {material.counted} kg
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}

      {data.lines.length === 0 && (
        <p className="mb-5 rounded-control border border-s-4 border-ok/30 border-s-ok bg-ok-soft px-4 py-3 text-sm font-medium text-ok">
          {t('stocktake.noDifferences')}
        </p>
      )}

      {GROUPS.map(({ group, title, note }) => {
        const lines = data.lines.filter((l) => l.group === group);
        if (lines.length === 0) {
          return null;
        }
        const ticks = lines.filter((l) => l.canApply);
        return (
          <section key={group} className="mb-6">
            <div className="mb-1 flex flex-wrap items-center gap-3">
              <h3 className="text-sm font-bold text-ink">
                {t(title)} <span className="text-ink-muted">({lines.length})</span>
              </h3>
              {ticks.length > 0 && (
                <>
                  <button
                    type="button"
                    className="text-xs font-medium text-brand-700 hover:underline"
                    onClick={() => {
                      toggle(ticks, true);
                    }}
                  >
                    {t('stocktake.tickAll')}
                  </button>
                  <button
                    type="button"
                    className="text-xs font-medium text-ink-muted hover:underline"
                    onClick={() => {
                      toggle(ticks, false);
                    }}
                  >
                    {t('stocktake.untickAll')}
                  </button>
                </>
              )}
            </div>
            <p className="mb-2 text-xs text-ink-muted">{t(note)}</p>
            <div className="overflow-x-auto rounded-control border border-line">
              <table className="w-full text-start text-sm">
                <tbody>
                  {lines.map((line, index) => (
                    <tr
                      key={`${line.key}-${String(index)}`}
                      className="border-b border-line last:border-0"
                    >
                      <td className="w-10 px-3 py-2">
                        {line.canApply && (
                          <input
                            type="checkbox"
                            className="h-4 w-4"
                            aria-label={line.code}
                            checked={!left.has(line.key)}
                            onChange={(event) => {
                              toggle([line], event.target.checked);
                            }}
                          />
                        )}
                      </td>
                      <td className="px-3 py-2 text-xs font-semibold whitespace-nowrap text-ink-muted">
                        {kindWord(line.kind, t)}
                      </td>
                      <td className="px-3 py-2 font-mono text-xs font-semibold whitespace-nowrap text-ink">
                        {line.code}
                      </td>
                      <td className="px-3 py-2 text-ink-soft">{line.description}</td>
                      <td className="px-3 py-2 whitespace-nowrap text-ink-muted">
                        {line.was} →{' '}
                        <span className="font-medium text-ink">{line.now}</span>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>
        );
      })}

      {error !== null && <Alert>{error}</Alert>}

      <div className="flex flex-wrap items-center gap-3">
        <button
          type="button"
          className="btn-primary w-auto px-6"
          disabled={applying}
          onClick={() => {
            setConfirm({
              title: `${t('stocktake.apply')} ${String(stocktake.number)}?`,
              message: `${String(going)} ${t('stocktake.applyNote')}`,
              confirmLabel: t('stocktake.apply'),
              tone: 'primary',
              onConfirm: () => {
                void apply();
              },
            });
          }}
        >
          {applying ? t('common.saving') : `${t('stocktake.apply')} (${String(going)})`}
        </button>
        <button
          type="button"
          className="min-h-touch rounded-control border border-line px-5 text-sm font-semibold text-ink-soft hover:bg-canvas"
          onClick={() => {
            void stocktakeApi.excel(stocktake);
          }}
        >
          {t('stocktake.excel')}
        </button>
        <button
          type="button"
          className="min-h-touch rounded-control border border-line px-5 text-sm font-semibold text-ink-soft hover:bg-canvas"
          onClick={onBack}
        >
          {t('stocktake.backToCounting')}
        </button>
      </div>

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

/** What an applied stocktake changed, kept to look back on. */
function AppliedPanel({
  stocktake,
  isAdmin,
}: {
  stocktake: StocktakeDto;
  isAdmin: boolean;
}): ReactElement {
  const { t } = useTranslation();
  return (
    <>
      <div className="mb-3 flex flex-wrap items-center justify-between gap-3">
        <p className="text-sm text-ink-soft">
          {stocktake.changes.length} {t('stocktake.changesMade')}
        </p>
        {isAdmin && (
          <button
            type="button"
            className="min-h-9 rounded-control border border-line px-4 text-sm font-semibold text-ink-soft hover:bg-canvas"
            onClick={() => {
              void stocktakeApi.excel(stocktake);
            }}
          >
            {t('stocktake.excel')}
          </button>
        )}
      </div>
      {stocktake.changes.length > 0 && (
        <div className="overflow-x-auto rounded-control border border-line">
          <table className="w-full text-start text-sm">
            <tbody>
              {stocktake.changes.map((change, index) => (
                <tr
                  key={`${change.code}-${String(index)}`}
                  className="border-b border-line last:border-0"
                >
                  <td className="px-3 py-2 text-xs font-semibold text-ink-muted">
                    {change.group}
                  </td>
                  <td className="px-3 py-2 text-xs text-ink-muted">
                    {kindWord(change.kind, t)}
                  </td>
                  <td className="px-3 py-2 font-mono text-xs font-semibold text-ink">
                    {change.code}
                  </td>
                  <td className="px-3 py-2 text-ink-soft">{change.description}</td>
                  <td className="px-3 py-2 whitespace-nowrap text-ink-muted">
                    {change.was} →{' '}
                    <span className="font-medium text-ink">{change.now}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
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
              <th className="px-4 py-3 font-semibold">#</th>
              <th className="px-4 py-3 font-semibold">{t('field.status')}</th>
              <th className="px-4 py-3 font-semibold">{t('stocktake.countedColumn')}</th>
              <th className="px-4 py-3 font-semibold">{t('stocktake.opened')}</th>
              <th className="px-4 py-3 font-semibold">{t('stocktake.applied')}</th>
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
              <tr key={s.id} className="border-b border-line last:border-0">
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
                    {t('common.view')}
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
    <span className={`ms-2 rounded-full px-2.5 py-0.5 text-xs font-semibold ${tone}`}>
      {t(label)}
    </span>
  );
}

function Count({
  label,
  value,
  of,
  warn = false,
}: {
  label: string;
  value: number;
  of?: number;
  warn?: boolean;
}): ReactElement {
  return (
    <div className="rounded-control bg-canvas p-3">
      <p className="text-xs font-medium text-ink-muted">{label}</p>
      <p
        className={`mt-1 text-xl font-bold ${warn && value > 0 ? 'text-warn' : 'text-ink'}`}
      >
        {value}
        {of !== undefined && (
          <span className="text-sm font-medium text-ink-muted"> / {of}</span>
        )}
      </p>
    </div>
  );
}

function Alert({ children }: { children: string }): ReactElement {
  return (
    <p
      role="alert"
      className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
    >
      {children}
    </p>
  );
}

const KINDS: Record<string, TranslationKey> = {
  Roll: 'term.roll',
  Bag: 'term.bag',
  Pallet: 'term.pallet',
  Container: 'recycler.container',
  Material: 'term.material',
  Label: 'recycler.label',
};

function kindWord(kind: string, t: (key: TranslationKey) => string): string {
  const key = KINDS[kind];
  return key === undefined ? kind : t(key);
}

/** What a container was counted as: "30 kg", or "25 → 24.5 kg" once weighed. */
function weightWords(scan: StocktakeScanDto): string {
  if (scan.countedWeight === null || scan.countedWeight === scan.systemWeight) {
    return `${String(scan.systemWeight ?? 0)} kg`;
  }
  return scan.systemWeight === null
    ? `${String(scan.countedWeight)} kg`
    : `${String(scan.systemWeight)} → ${String(scan.countedWeight)} kg`;
}
