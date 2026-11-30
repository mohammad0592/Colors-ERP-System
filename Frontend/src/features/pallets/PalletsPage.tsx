import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { PageHeader } from '../../components/ui/PageHeader';
import { StartOnLineButton } from '../../components/ui/StartOnLineButton';
import { useAuth } from '../../hooks/useAuth';
import { ApiError } from '../../lib/apiClient';
import { RoleNames } from '../../lib/roles';
import { LabelPrintScreen } from '../labels/LabelPrintScreen';
import { shiftReportsApi } from '../shifts/api';
import { formatDate } from '../shifts/shiftFormat';
import {
  palletName,
  palletsApi,
  type PalletDto,
  type PalletStatus,
  type PalletSummaryDto,
} from './api';
import { ConfirmDialog, type ConfirmRequest } from '../../components/ui/ConfirmDialog';
import { CancelPalletDialog } from './CancelPalletDialog';
import { PalletCard } from './PalletCard';
import { PalletScanBox } from './PalletScanBox';
import { palletStatusLabels } from './palletStatus';
import { PalletStatusBadge } from './PalletStatusBadge';
import { ReverseScanDialog } from './ReverseScanDialog';

/** "Being built" is the floor's everyday view: the empty pallets and the ones filling. */
type StatusFilter = 'building' | 'all' | PalletStatus;

const statuses: PalletStatus[] = [
  'Empty',
  'Opened',
  'Completed',
  'ClosedNotFull',
  'Shipped',
  'Cancelled',
];

/**
 * Pallets (specification sections 10 and 19.40).
 *
 * The chosen pallet at the top, the list under it in one column. A pallet is picked
 * once and then scanned into many times, so the scan box lives in the chosen pallet's
 * panel rather than in a dialog that would have to be opened for every one of a couple
 * of dozen bags; and putting that panel at the top means picking a pallet further down
 * the list never leaves it out of sight.
 *
 * The list is searched and filtered on the tablet, over the latest pallets the server
 * sends, so typing narrows it at once without a round trip per key.
 *
 * The panel never asks for the colour or the product. The first bag scanned decides
 * both, in the factory's own words, so there is nothing here to pick wrongly.
 */
export function PalletsPage(): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const { hasRole } = useAuth();
  const canPack = hasRole(RoleNames.Administrator, RoleNames.ThermoOperator);
  // The thermo operator puts right a bag on the wrong pallet himself (section 19.40).
  const canReverse = hasRole(
    RoleNames.Administrator,
    RoleNames.Supervisor,
    RoleNames.ThermoOperator,
  );

  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState<StatusFilter>('building');
  const [productFilter, setProductFilter] = useState('');
  const [colourFilter, setColourFilter] = useState('');
  const [selectedId, setSelectedId] = useState<number | null>(null);
  const [reversing, setReversing] = useState<{ id: number; barcode: string } | null>(
    null,
  );
  const [cancelling, setCancelling] = useState<{ id: number; number: number } | null>(
    null,
  );
  const [labelFor, setLabelFor] = useState<string | null>(null);
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  // Every pallet, newest first; the filters below narrow it on the tablet.
  const pallets = useQuery({
    queryKey: ['pallets', 'all'],
    queryFn: () => palletsApi.list(false),
  });

  const selected = useQuery({
    queryKey: ['pallet', selectedId],
    queryFn: () => palletsApi.get(selectedId ?? 0),
    enabled: selectedId !== null,
  });

  const availableBags = useQuery({
    queryKey: ['available-bags', selectedId],
    queryFn: () => palletsApi.availableBags(selectedId ?? undefined),
  });

  // Pallets are built where the bags come off (specification section 4).
  const packingLines = useQuery({
    queryKey: ['shift-reports', 'packing-lines'],
    queryFn: async () => {
      const open = await shiftReportsApi.list(undefined, true);
      const full = await Promise.all(open.map((s) => shiftReportsApi.get(s.id)));
      return full.flatMap((shift) =>
        shift.lines
          .filter((line) => line.formsBags)
          .map((line) => ({
            shiftLineId: line.id,
            lineName: line.productionLineName,
            shiftLabel: `shift ${shift.shiftName}, ${formatDate(shift.productionDate)}`,
          })),
      );
    },
  });

  function invalidate(): void {
    void queryClient.invalidateQueries({ queryKey: ['pallets'] });
    void queryClient.invalidateQueries({ queryKey: ['pallet'] });
    void queryClient.invalidateQueries({ queryKey: ['available-bags'] });

    // The bags' places in the store change as they go on and off pallets, so the
    // inventory screen asks again rather than serving its cached figures.
    void queryClient.invalidateQueries({ queryKey: ['inventory'] });
    void queryClient.invalidateQueries({ queryKey: ['inventory-movements'] });
  }

  /** Picks a pallet and brings its panel, at the top of the page, into view. */
  function choose(id: number): void {
    setSelectedId(id);
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }

  /**
   * The label comes up when a pallet is finished — full, or closed not full — because
   * that is when it is given its code (section 19.26). A pallet reopened and finished
   * again keeps the code it had, and its label is already on it.
   */
  function labelIfJustCoded(before: { barcode: string }, after: PalletDto): void {
    if (before.barcode === '' && after.barcode !== '') {
      setLabelFor(after.barcode);
    }
  }

  // Closing a pallet that is not full to store it, and opening it again (section 19.21).
  const closeOrReopen = useMutation({
    mutationFn: ({ id, action }: { id: number; action: 'close' | 'reopen' }) =>
      action === 'close' ? palletsApi.close(id) : palletsApi.reopen(id),
    onSuccess: (pallet) => {
      setActionError(null);
      if (selected.data !== undefined) {
        labelIfJustCoded(selected.data, pallet);
      }
      invalidate();
    },
    onError: (caught: unknown) => {
      setActionError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    },
  });

  const startPallet = useMutation({
    mutationFn: (shiftLineId: number) => palletsApi.start(shiftLineId, null),
    onSuccess: (pallet) => {
      setActionError(null);
      // No label yet: it is printed when the pallet is finished (section 19.26).
      choose(pallet.id);
    },
    onError: (caught: unknown) => {
      setActionError(
        caught instanceof ApiError ? caught.message : t('common.somethingWrong'),
      );
    },
    onSettled: invalidate,
  });

  if (pallets.isPending) {
    return <p className="p-6 text-ink-muted">{t('common.loading')}</p>;
  }

  if (pallets.isError) {
    return <p className="p-6 text-bad">{t('pallets.loadFailed')}</p>;
  }

  const lines = packingLines.data ?? [];
  const open = selected.data ?? null;

  // What the filters can offer: only the products and colours some pallet has.
  const products = distinct(pallets.data, (p) => p.productName);
  const colours = distinct(pallets.data, (p) => p.colorName);

  const query = search.trim().toLowerCase();
  const shown = pallets.data.filter(
    (pallet) =>
      matchesStatus(pallet.status, statusFilter) &&
      (productFilter === '' || pallet.productName === productFilter) &&
      (colourFilter === '' || pallet.colorName === colourFilter) &&
      (query === '' || searchText(pallet).includes(query)),
  );
  const isFiltered =
    query !== '' || statusFilter !== 'all' || productFilter !== '' || colourFilter !== '';

  return (
    <>
      <PageHeader
        title={t('page.pallets.title')}
        subtitle={t('page.pallets.subtitle')}
        actions={
          canPack ? (
            <StartOnLineButton
              lines={lines}
              action="Start a pallet"
              onStart={(shiftLineId) => {
                startPallet.mutate(shiftLineId);
              }}
            />
          ) : undefined
        }
      />

      {canPack && lines.length === 0 && (
        <p className="mb-4 rounded-control border border-line bg-canvas px-4 py-3 text-sm text-ink-soft">
          {t('msg.noPackingLineOpen')}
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

      {/* The chosen pallet, at the top whichever row it was picked from. */}
      {open === null ? (
        <div className="card mb-6 p-5 text-sm text-ink-muted">
          {t('pallets.choosePallet')}
        </div>
      ) : (
        <section className="card mb-6 p-5">
          <div className="mb-4 flex flex-wrap items-start gap-3">
            <div className="min-w-0 flex-1">
              <h2 className="flex flex-wrap items-center gap-3 font-mono text-lg font-bold text-ink">
                {palletName(open)}
                <PalletStatusBadge status={open.status} />
              </h2>
              <p className="mt-1 text-sm text-ink-muted">
                Pallet {open.palletNumber} · {open.productionLineName}, shift{' '}
                {open.shiftName}, {formatDate(open.productionDate)}
              </p>
            </div>
            <button
              type="button"
              className="min-h-9 rounded-control border border-line px-3 text-sm font-medium text-ink-soft transition-colors hover:bg-canvas"
              onClick={() => {
                setSelectedId(null);
              }}
            >
              {t('pallets.closePanel')}
            </button>
          </div>

          <div className="grid gap-5 lg:grid-cols-2">
            <div>
              {/* One button under another, full width: pressed on a tablet with a
                  glove, and a text link that size is too easy to miss. */}
              <div className="mb-4 flex flex-col gap-2">
                {/* Only once it has its code, which it is given when it is finished. */}
                {open.barcode !== '' && (
                  <button
                    type="button"
                    className="min-h-touch w-full rounded-control border px-4 text-sm font-semibold transition-colors disabled:opacity-50 border-line text-ink-soft hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                    onClick={() => {
                      setLabelFor(open.barcode);
                    }}
                  >
                    {t('pallets.printLabel')}
                  </button>
                )}

                {/* Only while it is empty — after its shift has closed too (section
                    19.40). After the first bag, the way back is to take the bags off. */}
                {canPack && open.status === 'Empty' && (
                  <button
                    type="button"
                    className="min-h-touch w-full rounded-control border px-4 text-sm font-semibold transition-colors disabled:opacity-50 border-line text-ink-soft hover:border-bad/40 hover:bg-bad-soft hover:text-bad"
                    onClick={() => {
                      setCancelling({ id: open.id, number: open.palletNumber });
                    }}
                  >
                    {t('pallets.cancelThis')}
                  </button>
                )}

                {/* Holding bags but not going to be filled now: closed and put away in
                    the warehouse as it is, and reopened if it is to be filled later. */}
                {canPack && open.status === 'Opened' && (
                  <button
                    type="button"
                    className="min-h-touch w-full rounded-control border px-4 text-sm font-semibold transition-colors disabled:opacity-50 border-warn/40 text-warn hover:bg-warn-soft"
                    disabled={closeOrReopen.isPending}
                    onClick={() => {
                      setConfirm({
                        title: `${t('pallets.closeNotFull')} — ${palletName(open)}`,
                        message: t('pallets.closeConfirm'),
                        confirmLabel: t('pallets.closeNotFull'),
                        onConfirm: () => {
                          closeOrReopen.mutate({ id: open.id, action: 'close' });
                        },
                      });
                    }}
                  >
                    {t('pallets.closeNotFull')}
                  </button>
                )}
                {canPack && open.status === 'ClosedNotFull' && (
                  <button
                    type="button"
                    className="min-h-touch w-full rounded-control border px-4 text-sm font-semibold transition-colors disabled:opacity-50 border-brand-600 bg-brand-600 text-white hover:bg-brand-700"
                    disabled={closeOrReopen.isPending}
                    onClick={() => {
                      closeOrReopen.mutate({ id: open.id, action: 'reopen' });
                    }}
                  >
                    {t('pallets.reopen')}
                  </button>
                )}
              </div>

              {open.status === 'ClosedNotFull' && open.closedAt !== null && (
                <p className="mb-4 rounded-control border border-s-4 border-warn/30 border-s-warn bg-warn-soft px-4 py-3 text-sm text-warn">
                  {t('pallets.closedBy')} <strong>{open.closedByName}</strong> ·{' '}
                  {new Date(open.closedAt).toLocaleString('en-GB', {
                    day: '2-digit',
                    month: '2-digit',
                    hour: '2-digit',
                    minute: '2-digit',
                  })}
                  . {t('pallets.closedNote')}
                </p>
              )}

              {open.cancelledAt !== null && (
                <p className="mb-4 rounded-control border border-line bg-canvas px-4 py-3 text-sm text-ink-soft">
                  Cancelled by {open.cancelledByName} — {open.cancellationReason}.
                </p>
              )}

              {canPack && open.status !== 'Cancelled' && (
                <PalletScanBox
                  pallet={open}
                  bags={availableBags.data ?? []}
                  onScanned={(updated) => {
                    labelIfJustCoded(open, updated);
                    invalidate();
                  }}
                />
              )}
            </div>

            <dl className="self-start rounded-control bg-canvas px-4 py-3 text-sm">
              <Row label={t('term.bags')}>
                {open.bagCount}
                {open.capacity === null ? '' : ` / ${String(open.capacity)}`}
              </Row>
              <Row label={t('pallets.totalPieces')}>
                {open.pieceCount.toLocaleString('en-GB')}
              </Row>
              <Row label={t('field.weight')}>{open.weight} kg</Row>
              <Row label={t('term.colour')}>
                {open.colorName ?? <span className="text-ink-muted">not set yet</span>}
              </Row>
              <Row label={t('term.product')}>
                {open.productName ?? <span className="text-ink-muted">not set yet</span>}
              </Row>
            </dl>
          </div>

          <h3 className="mt-6 mb-3 font-bold text-ink">What is on {palletName(open)}</h3>
          <div className="overflow-x-auto rounded-control border border-line">
            <table className="w-full text-start text-sm">
              <thead>
                <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                  <th className="px-4 py-3 font-semibold">{t('term.bag')}</th>
                  <th className="px-4 py-3 font-semibold">{t('term.fromRoll')}</th>
                  <th className="px-4 py-3 text-end font-semibold">
                    {t('field.pieces')}
                  </th>
                  <th className="px-4 py-3 text-end font-semibold">
                    {t('field.weight')}
                  </th>
                  <th className="px-4 py-3 font-semibold">{t('pallets.scannedBy')}</th>
                  <th className="px-4 py-3" />
                </tr>
              </thead>
              <tbody>
                {open.bags.length === 0 && (
                  <tr>
                    <td colSpan={6} className="px-4 py-8 text-center text-ink-muted">
                      {t('pallets.nothingOnItLong')}
                    </td>
                  </tr>
                )}
                {open.bags.map((bag) => (
                  <tr
                    key={bag.assignmentId}
                    className={[
                      'border-b border-line last:border-0',
                      bag.isActive ? '' : 'text-ink-muted',
                    ].join(' ')}
                  >
                    <td className="px-4 py-3 font-mono font-semibold">
                      <button
                        type="button"
                        className={[
                          'underline-offset-2 hover:underline',
                          bag.isActive ? 'text-ink' : 'line-through',
                        ].join(' ')}
                        onClick={() => {
                          setLabelFor(bag.barcode);
                        }}
                      >
                        {bag.barcode}
                      </button>
                      {/* Kept for ever, with the reason it was undone. */}
                      {!bag.isActive && (
                        <span className="ms-2 font-sans text-xs font-normal">
                          taken off by {bag.reversedByName} — {bag.reversalReason}
                        </span>
                      )}
                    </td>
                    <td className="px-4 py-3 font-mono text-xs">{bag.rollCode}</td>
                    <td className="px-4 py-3 text-end tabular-nums">{bag.pieceCount}</td>
                    <td className="px-4 py-3 text-end tabular-nums">{bag.weight}</td>
                    <td className="px-4 py-3">{bag.assignedByName}</td>
                    <td className="px-4 py-3">
                      <div className="flex justify-end">
                        {bag.isActive && canReverse && open.status !== 'Shipped' && (
                          <button
                            type="button"
                            className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-bad/40 hover:bg-bad-soft hover:text-bad"
                            onClick={() => {
                              setReversing({
                                id: bag.assignmentId,
                                barcode: bag.barcode,
                              });
                            }}
                          >
                            {t('pallets.takeItOff')}
                          </button>
                        )}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}

      {/* Search and filters over the list (section 19.40). */}
      <section className="mb-4 flex flex-wrap items-center gap-2">
        <input
          type="search"
          className="field-input min-w-56 flex-1"
          placeholder={t('pallets.search')}
          aria-label={t('pallets.search')}
          value={search}
          onChange={(event) => {
            setSearch(event.target.value);
          }}
        />
        <select
          className="field-input w-auto"
          aria-label={t('field.status')}
          value={statusFilter}
          onChange={(event) => {
            setStatusFilter(event.target.value as StatusFilter);
          }}
        >
          <option value="building">{t('pallets.beingBuilt')}</option>
          <option value="all">{t('pallets.allStatuses')}</option>
          {statuses.map((status) => (
            <option key={status} value={status}>
              {t(palletStatusLabels[status])}
            </option>
          ))}
        </select>
        <select
          className="field-input w-auto"
          aria-label={t('term.product')}
          value={productFilter}
          onChange={(event) => {
            setProductFilter(event.target.value);
          }}
        >
          <option value="">{t('pallets.allProducts')}</option>
          {products.map((product) => (
            <option key={product} value={product}>
              {product}
            </option>
          ))}
        </select>
        <select
          className="field-input w-auto"
          aria-label={t('term.colour')}
          value={colourFilter}
          onChange={(event) => {
            setColourFilter(event.target.value);
          }}
        >
          <option value="">{t('pallets.allColours')}</option>
          {colours.map((colour) => (
            <option key={colour} value={colour}>
              {colour}
            </option>
          ))}
        </select>
        {isFiltered && (
          <button
            type="button"
            className="min-h-9 rounded-control px-3 text-sm font-medium text-brand-700 hover:bg-brand-50"
            onClick={() => {
              setSearch('');
              setStatusFilter('all');
              setProductFilter('');
              setColourFilter('');
            }}
          >
            {t('pallets.clearFilters')}
          </button>
        )}
      </section>

      <p className="mb-2 text-xs text-ink-muted">
        {shown.length} / {pallets.data.length} {t('pallets.palletsShown')}
      </p>

      {shown.length === 0 ? (
        <p className="card p-8 text-center text-ink-muted">
          {pallets.data.length === 0 ? t('pallets.noneStarted') : t('pallets.noneMatch')}
        </p>
      ) : (
        <div className="flex flex-col gap-2">
          {shown.map((pallet) => (
            <PalletCard
              key={pallet.id}
              pallet={pallet}
              isSelected={selectedId === pallet.id}
              onSelect={() => {
                choose(pallet.id);
              }}
            />
          ))}
        </div>
      )}

      {labelFor !== null && (
        <LabelPrintScreen
          barcodes={[labelFor]}
          onClose={() => {
            setLabelFor(null);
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

      {cancelling !== null && (
        <CancelPalletDialog
          palletId={cancelling.id}
          palletNumber={cancelling.number}
          onClose={() => {
            setCancelling(null);
          }}
          onCancelled={invalidate}
        />
      )}

      {reversing !== null && (
        <ReverseScanDialog
          assignmentId={reversing.id}
          barcode={reversing.barcode}
          onClose={() => {
            setReversing(null);
          }}
          onReversed={invalidate}
        />
      )}
    </>
  );
}

function matchesStatus(status: PalletStatus, filter: StatusFilter): boolean {
  if (filter === 'all') {
    return true;
  }
  if (filter === 'building') {
    return status === 'Empty' || status === 'Opened';
  }
  return status === filter;
}

/** Everything a person might type to find a pallet: its number, code, product, colour. */
function searchText(pallet: PalletSummaryDto): string {
  return [
    String(pallet.palletNumber),
    pallet.barcode,
    pallet.productName ?? '',
    pallet.colorName ?? '',
  ]
    .join(' ')
    .toLowerCase();
}

function distinct(
  pallets: PalletSummaryDto[],
  pick: (pallet: PalletSummaryDto) => string | null,
): string[] {
  const values = new Set<string>();
  for (const pallet of pallets) {
    const value = pick(pallet);
    if (value !== null) {
      values.add(value);
    }
  }
  return [...values].sort((a, b) => a.localeCompare(b));
}

function Row({
  label,
  children,
}: {
  label: string;
  children: React.ReactNode;
}): ReactElement {
  return (
    <div className="flex items-center justify-between gap-3 border-b border-line py-2 last:border-0">
      <dt className="text-ink-soft">{label}</dt>
      <dd className="font-semibold text-ink">{children}</dd>
    </div>
  );
}
