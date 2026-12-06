import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { PageHeader } from '../../components/ui/PageHeader';
import { ReasonDialog } from '../../components/ui/ReasonDialog';
import { ScanField } from '../../components/ui/ScanField';
import type { EntryMethod } from '../../lib/barcodeScanner';
import {
  palletName,
  palletsApi,
  type PalletDispatchDto,
  type PalletSummaryDto,
} from '../pallets/api';
import { PalletStatusBadge } from '../pallets/PalletStatusBadge';
import { formatDate, formatMoment } from '../shifts/shiftFormat';
import { DispatchDialog } from './DispatchDialog';
import { isStale, waitingLabel } from './dispatchFormat';
import { UnshipDialog } from './UnshipDialog';

/**
 * Dispatch — sending a finished pallet out of the factory (specification section 10).
 *
 * Until this screen existed the Shipped state was defined and unreachable: `ShippedAt`
 * was a column nothing ever set.
 *
 * Two lists, because they answer two different questions. **In the factory** is what is
 * finished and still here — the only place the system says what finished goods it holds,
 * and the list the man loading the lorry works down. **Gone** is the last few that left,
 * carried on screen only so a wrong scan can be undone by the man who made it, while he
 * still remembers.
 *
 * The box itself is `ScanField`, shared with every other screen that takes a code, so
 * the camera, the typing and the list behave here exactly as they do at the pallet.
 *
 * A pallet scanned asks what is going (section 19.47): the whole of it, or some of its
 * bags, each one ticked or scanned. A pallet some of whose bags have gone stays in the
 * factory, Partly dispatched; the partial dispatches are listed under it, each one able
 * to be taken back if the bags did not go.
 */
export function DispatchPage(): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();

  const [barcode, setBarcode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [lastShipped, setLastShipped] = useState<string | null>(null);
  const [unshipping, setUnshipping] = useState<{ id: number; name: string } | null>(null);
  const [dispatching, setDispatching] = useState<{
    pallet: PalletSummaryDto;
    entry: EntryMethod;
  } | null>(null);
  const [takingBack, setTakingBack] = useState<PalletDispatchDto | null>(null);

  const inStock = useQuery({
    queryKey: ['pallets', 'in-stock'],
    queryFn: () => palletsApi.inStock(),
  });

  // The last ten to leave, asked of the server as "shipped only" (section 19.41) rather
  // than picked out of whichever pallets happened to be loaded.
  const shipped = useQuery({
    queryKey: ['pallets', 'shipped'],
    queryFn: () => palletsApi.list({ status: 'Shipped' }, null, 10),
  });

  // The latest partial dispatches (section 19.47), each one able to be taken back.
  const partial = useQuery({
    queryKey: ['pallet-dispatches'],
    queryFn: () => palletsApi.partialDispatches(10),
  });

  async function refresh(): Promise<void> {
    await queryClient.invalidateQueries({ queryKey: ['pallets'] });
    await queryClient.invalidateQueries({ queryKey: ['pallet'] });
    await queryClient.invalidateQueries({ queryKey: ['pallet-dispatches'] });
  }

  /**
   * A pallet scanned, typed or picked: what goes is asked next, whole or some bags. Only a
   * finished pallet still in the factory can leave, and that is exactly the list below.
   */
  function send(code: string, entry: EntryMethod): void {
    const clean = code.trim().toUpperCase();
    if (clean === '') {
      return;
    }

    setLastShipped(null);
    const pallet = waiting.find((p) => p.barcode.toUpperCase() === clean);
    if (pallet === undefined) {
      // Kept on screen so the man can see what he scanned.
      setError(`${clean}: ${t('dispatch.notInFactory')}`);
      return;
    }

    setError(null);
    setBarcode('');
    setDispatching({ pallet, entry });
  }

  const now = new Date();
  const waiting = inStock.data ?? [];
  const gone = shipped.data?.items ?? [];

  return (
    <div>
      <PageHeader
        title={t('page.dispatch.title')}
        subtitle={t('page.dispatch.subtitle')}
      />

      <div className="mb-6 max-w-xl">
        <ScanField
          label={t('dispatch.scanAPallet')}
          placeholder="P010111261244"
          value={barcode}
          onChange={setBarcode}
          onSubmit={(code, entry) => {
            send(code, entry);
          }}
          // The list is every finished pallet still here, which is exactly what may be
          // sent out — so a torn label costs nothing.
          options={waiting.map((pallet) => ({
            value: pallet.barcode,
            label: `${pallet.barcode} — ${pallet.colorName ?? ''} ${pallet.productName ?? ''}`,
            title: pallet.productName ?? undefined,
            colour: pallet.colorName ?? undefined,
            details: [
              `${String(pallet.bagCount)} ${(pallet.bagCount === 1 ? t('term.bag') : t('term.bags')).toLowerCase()}`,
              formatDate(pallet.productionDate),
            ],
            // Leaving short of full is allowed (section 19.21), but worth seeing; so is
            // a pallet some of whose bags have already gone (section 19.47).
            flag:
              pallet.status === 'ClosedNotFull'
                ? t('status.pallet.closedNotFull')
                : pallet.status === 'PartlyDispatched'
                  ? t('status.pallet.partlyDispatched')
                  : undefined,
          }))}
          optionsHint="finished pallets still in the factory"
          submitLabel="Send out"
        />

        {error !== null && (
          <p
            role="alert"
            className="mt-3 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
          >
            {error}
          </p>
        )}

        {error === null && lastShipped !== null && (
          <p className="mt-3 rounded-control border border-s-4 border-ok/30 border-s-ok bg-ok-soft px-4 py-3 text-sm font-medium text-ok">
            {lastShipped}
          </p>
        )}
      </div>

      <section className="mb-8">
        <h2 className="mb-1 text-lg font-semibold text-ink">
          {t('dispatch.inTheFactory')}
        </h2>
        <p className="mb-3 text-sm text-ink-muted">{t('dispatch.oldestFirst')}</p>

        {inStock.isPending && (
          <p className="text-sm text-ink-muted">{t('common.loading')}</p>
        )}

        {!inStock.isPending && waiting.length === 0 && (
          <p className="rounded-control border border-line bg-canvas px-4 py-3 text-sm text-ink-soft">
            {t('dispatch.nothingWaiting')}
          </p>
        )}

        {waiting.length > 0 && (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead>
                <tr className="border-b border-line text-start text-ink-muted">
                  <th className="py-2 pe-4 font-medium">{t('term.pallet')}</th>
                  <th className="py-2 pe-4 font-medium">{t('dispatch.whatIsOnIt')}</th>
                  <th className="py-2 pe-4 font-medium">{t('term.bags')}</th>
                  <th className="py-2 pe-4 font-medium">{t('field.weight')}</th>
                  <th className="py-2 pe-4 font-medium">{t('state.finished')}</th>
                  <th className="py-2 pe-4 font-medium">{t('dispatch.waiting')}</th>
                  <th className="py-2 pe-4 font-medium" />
                </tr>
              </thead>
              <tbody>
                {waiting.map((pallet) => (
                  <Row
                    key={pallet.id}
                    pallet={pallet}
                    now={now}
                    onSend={() => {
                      setLastShipped(null);
                      setDispatching({ pallet, entry: 'Picked' });
                    }}
                  />
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <section>
        <h2 className="mb-1 text-lg font-semibold text-ink">{t('dispatch.gone')}</h2>
        <p className="mb-3 text-sm text-ink-muted">{t('dispatch.lastTen')}</p>

        {gone.length === 0 && (
          <p className="rounded-control border border-line bg-canvas px-4 py-3 text-sm text-ink-soft">
            {t('dispatch.nothingSentYet')}
          </p>
        )}

        {gone.length > 0 && (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead>
                <tr className="border-b border-line text-start text-ink-muted">
                  <th className="py-2 pe-4 font-medium">{t('term.pallet')}</th>
                  <th className="py-2 pe-4 font-medium">{t('dispatch.whatWasOnIt')}</th>
                  <th className="py-2 pe-4 font-medium">{t('term.bags')}</th>
                  <th className="py-2 pe-4 font-medium">{t('dispatch.went')}</th>
                  <th className="py-2 pe-4 font-medium" />
                </tr>
              </thead>
              <tbody>
                {gone.map((pallet) => (
                  <tr key={pallet.id} className="border-b border-line/60">
                    <td className="py-2 pe-4 font-mono">{palletName(pallet)}</td>
                    <td className="py-2 pe-4">
                      {pallet.colorName ?? '—'} {pallet.productName ?? ''}
                    </td>
                    <td className="py-2 pe-4">{pallet.bagCount}</td>
                    <td className="py-2 pe-4">
                      {pallet.shippedAt === null ? '—' : formatMoment(pallet.shippedAt)}
                    </td>
                    <td className="py-2 pe-4">
                      <button
                        type="button"
                        className="text-sm font-medium text-brand-700 underline"
                        onClick={() => {
                          setUnshipping({
                            id: pallet.id,
                            name: palletName(pallet),
                          });
                        }}
                      >
                        {t('dispatch.itDidNotGo')}
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {/* Bags sent out on their own, from pallets that stayed (section 19.47). */}
      <section className="mt-8">
        <h2 className="mb-1 text-lg font-semibold text-ink">
          {t('dispatch.partialTitle')}
        </h2>
        <p className="mb-3 text-sm text-ink-muted">{t('dispatch.partialNote')}</p>

        {(partial.data ?? []).length === 0 ? (
          <p className="rounded-control border border-line bg-canvas px-4 py-3 text-sm text-ink-soft">
            {t('dispatch.noPartial')}
          </p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead>
                <tr className="border-b border-line text-start text-ink-muted">
                  <th className="py-2 pe-4 font-medium">{t('term.pallet')}</th>
                  <th className="py-2 pe-4 font-medium">{t('dispatch.whatWasOnIt')}</th>
                  <th className="py-2 pe-4 font-medium">{t('term.bags')}</th>
                  <th className="py-2 pe-4 font-medium">{t('field.pieces')}</th>
                  <th className="py-2 pe-4 font-medium">{t('dispatch.went')}</th>
                  <th className="py-2 pe-4 font-medium" />
                </tr>
              </thead>
              <tbody>
                {(partial.data ?? []).map((d) => (
                  <tr key={d.id} className="border-b border-line/60">
                    <td className="py-2 pe-4 font-mono">{d.palletBarcode || '—'}</td>
                    <td className="py-2 pe-4">
                      {d.colorName ?? '—'} {d.productName ?? ''}
                      {d.emptiedPallet && (
                        <span className="ms-2 text-xs text-ink-muted">
                          {t('dispatch.lastBags')}
                        </span>
                      )}
                    </td>
                    <td className="py-2 pe-4">{d.bagCount}</td>
                    <td className="py-2 pe-4">{d.pieceCount.toLocaleString('en-GB')}</td>
                    <td className="py-2 pe-4 whitespace-nowrap">
                      {formatMoment(d.dispatchedAt)} · {d.dispatchedByName}
                    </td>
                    <td className="py-2 pe-4">
                      {d.reversedAt === null ? (
                        <button
                          type="button"
                          className="text-sm font-medium text-brand-700 underline"
                          onClick={() => {
                            setTakingBack(d);
                          }}
                        >
                          {t('dispatch.theyDidNotGo')}
                        </button>
                      ) : (
                        <span className="text-xs text-ink-muted">
                          {t('dispatch.takenBack')} — {d.reversalReason}
                        </span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {dispatching !== null && (
        <DispatchDialog
          pallet={dispatching.pallet}
          entry={dispatching.entry}
          onClose={() => {
            setDispatching(null);
          }}
          onDone={(message) => {
            setLastShipped(message);
            void refresh();
          }}
        />
      )}

      {takingBack !== null && (
        <ReasonDialog
          title={`${t('dispatch.theyDidNotGo')} — ${takingBack.palletBarcode}`}
          explanation={t('dispatch.takeBackExplain')}
          question={t('dispatch.whyBack')}
          confirmLabel={t('dispatch.takeBack')}
          tone="primary"
          onConfirm={async (reason) => {
            await palletsApi.reversePartialDispatch(takingBack.id, reason);
            await refresh();
          }}
          onClose={() => {
            setTakingBack(null);
          }}
        />
      )}

      {unshipping !== null && (
        <UnshipDialog
          palletId={unshipping.id}
          palletName={unshipping.name}
          onClose={() => {
            setUnshipping(null);
          }}
          onReversed={() => {
            void refresh();
          }}
        />
      )}
    </div>
  );
}

function Row({
  pallet,
  now,
  onSend,
}: {
  pallet: PalletSummaryDto;
  now: Date;
  onSend: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const stale = pallet.completedAt !== null && isStale(pallet.completedAt, now);

  return (
    <tr className="border-b border-line/60">
      <td className="py-2 pe-4 font-mono">
        {palletName(pallet)} <PalletStatusBadge status={pallet.status} />
      </td>
      <td className="py-2 pe-4">
        {pallet.colorName ?? '—'} {pallet.productName ?? ''}
      </td>
      <td className="py-2 pe-4">{pallet.bagCount}</td>
      <td className="py-2 pe-4">{pallet.weight.toFixed(1)} kg</td>
      <td className="py-2 pe-4">
        {pallet.completedAt === null ? '—' : formatMoment(pallet.completedAt)}
      </td>
      <td className={`py-2 pe-4 ${stale ? 'font-semibold text-bad' : 'text-ink-muted'}`}>
        {pallet.completedAt === null ? '—' : waitingLabel(pallet.completedAt, now)}
      </td>
      <td className="py-2 pe-4 text-end">
        <button
          type="button"
          className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
          onClick={onSend}
        >
          {t('dispatch.sendOut')}
        </button>
      </td>
    </tr>
  );
}
