import { useQuery } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { Modal } from '../../components/ui/Modal';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import type { EntryMethod } from '../../lib/barcodeScanner';
import {
  palletName,
  palletsApi,
  type PalletDto,
  type PalletSummaryDto,
} from '../pallets/api';

interface DispatchDialogProps {
  pallet: PalletSummaryDto;
  /** How the pallet's code arrived, for the whole-pallet record (section 12). */
  entry: EntryMethod;
  onClose: () => void;
  onDone: (message: string) => void;
}

/**
 * Sending a pallet out: the whole of it, or some of its bags (specification section 19.47).
 *
 * Some bags: each one that goes is ticked, or its label scanned, so the record says which
 * bags left rather than how many — a bag found later is traced to the lorry it went on.
 * The rest stay on the pallet, Partly dispatched. Sending the last of them ships it.
 */
export function DispatchDialog({
  pallet,
  entry,
  onClose,
  onDone,
}: DispatchDialogProps): ReactElement {
  const { t } = useTranslation();
  const [mode, setMode] = useState<'choose' | 'some'>('choose');
  const [chosen, setChosen] = useState<Set<number>>(new Set());
  const [scan, setScan] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [isSaving, setIsSaving] = useState(false);

  // The bags on it, for choosing; asked fresh, so a bag sent a moment ago is not offered.
  const full = useQuery({
    queryKey: ['pallet', pallet.id],
    queryFn: () => palletsApi.get(pallet.id),
    staleTime: 0,
  });
  const onIt = (full.data?.bags ?? []).filter(
    (b) => b.isActive && b.dispatchedAt === null,
  );
  const name = palletName(pallet);

  async function run(
    action: () => Promise<PalletDto>,
    message: (p: PalletDto) => string,
  ): Promise<void> {
    setError(null);
    setIsSaving(true);
    try {
      const done = await action();
      onDone(message(done));
      onClose();
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setIsSaving(false);
    }
  }

  function toggle(bagId: number): void {
    setChosen((current) => {
      const next = new Set(current);
      if (next.has(bagId)) {
        next.delete(bagId);
      } else {
        next.add(bagId);
      }
      return next;
    });
  }

  /** A bag's label scanned or typed: ticked if it is on this pallet, refused if not. */
  function scanned(code: string): void {
    const clean = code.trim().toUpperCase();
    if (clean === '') {
      return;
    }
    const bag = onIt.find((b) => b.barcode.toUpperCase() === clean);
    if (bag === undefined) {
      setError(`${clean}: ${t('dispatch.bagNotOnThisPallet')}`);
    } else {
      setError(null);
      setChosen((current) => new Set(current).add(bag.producedBagId));
    }
    setScan('');
  }

  const chosenBags = onIt.filter((b) => chosen.has(b.producedBagId));
  const pieces = chosenBags.reduce((sum, b) => sum + b.pieceCount, 0);
  const all = chosenBags.length === onIt.length && onIt.length > 0;

  return (
    <Modal
      title={`${t('dispatch.sendOut')} — ${name}`}
      onClose={onClose}
      wide={mode === 'some'}
    >
      <p className="mb-4 text-sm text-ink-muted">
        {pallet.colorName ?? '—'} {pallet.productName ?? ''} · {pallet.bagCount}{' '}
        {t('term.bags').toLowerCase()} · {pallet.pieceCount.toLocaleString('en-GB')}{' '}
        {t('dispatch.pieces')}
      </p>

      {mode === 'choose' && (
        <div className="flex flex-col gap-3">
          <button
            type="button"
            className="btn-primary"
            disabled={isSaving}
            onClick={() => {
              void run(
                () =>
                  palletsApi.ship({ palletBarcode: null, palletId: pallet.id }, entry),
                (p) => `${palletName(p)} ${t('dispatch.hasGone')}`,
              );
            }}
          >
            {t('dispatch.wholePallet')}
          </button>
          <button
            type="button"
            className="min-h-touch rounded-control border border-line px-5 text-sm font-semibold text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
            disabled={isSaving}
            onClick={() => {
              setMode('some');
            }}
          >
            {t('dispatch.someBags')}
          </button>
          <p className="text-xs text-ink-muted">{t('dispatch.someBagsHint')}</p>
        </div>
      )}

      {mode === 'some' && (
        <>
          <form
            className="mb-3 flex gap-2"
            onSubmit={(event) => {
              event.preventDefault();
              scanned(scan);
            }}
          >
            <input
              className="field-input flex-1"
              placeholder={t('dispatch.scanBag')}
              aria-label={t('dispatch.scanBag')}
              autoComplete="off"
              value={scan}
              disabled={isSaving}
              onChange={(event) => {
                setScan(event.target.value);
              }}
            />
            <button
              type="submit"
              className="min-h-touch rounded-control border border-line px-4 text-sm font-semibold text-ink-soft hover:bg-canvas"
              disabled={isSaving || scan.trim() === ''}
            >
              {t('dispatch.tick')}
            </button>
          </form>

          {full.isPending && (
            <p className="py-4 text-sm text-ink-muted">{t('common.loading')}</p>
          )}

          {!full.isPending && (
            <div className="mb-4 max-h-80 overflow-y-auto rounded-control border border-line">
              <table className="w-full text-start text-sm">
                <thead>
                  <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                    <th className="px-3 py-2">
                      <input
                        type="checkbox"
                        aria-label={t('dispatch.allBags')}
                        className="h-4 w-4"
                        checked={all}
                        disabled={isSaving || onIt.length === 0}
                        onChange={() => {
                          setChosen(
                            all ? new Set() : new Set(onIt.map((b) => b.producedBagId)),
                          );
                        }}
                      />
                    </th>
                    <th className="px-3 py-2 text-start font-semibold">
                      {t('term.bag')}
                    </th>
                    <th className="px-3 py-2 text-start font-semibold">
                      {t('term.fromRoll')}
                    </th>
                    <th className="px-3 py-2 text-end font-semibold">
                      {t('field.pieces')}
                    </th>
                    <th className="px-3 py-2 text-end font-semibold">
                      {t('field.weight')}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {onIt.map((bag) => (
                    <tr
                      key={bag.producedBagId}
                      className={[
                        'border-b border-line last:border-0',
                        chosen.has(bag.producedBagId) ? 'bg-brand-50' : '',
                      ].join(' ')}
                    >
                      <td className="px-3 py-2">
                        <input
                          type="checkbox"
                          aria-label={bag.barcode}
                          className="h-4 w-4"
                          checked={chosen.has(bag.producedBagId)}
                          disabled={isSaving}
                          onChange={() => {
                            toggle(bag.producedBagId);
                          }}
                        />
                      </td>
                      <td className="px-3 py-2 font-mono font-semibold text-ink">
                        {bag.barcode}
                      </td>
                      <td className="px-3 py-2 font-mono text-xs text-ink-soft">
                        {bag.rollCode}
                      </td>
                      <td className="px-3 py-2 text-end tabular-nums text-ink-soft">
                        {bag.pieceCount}
                      </td>
                      <td className="px-3 py-2 text-end tabular-nums text-ink-soft">
                        {bag.weight}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}

          {all && (
            <p className="mb-3 rounded-control border border-s-4 border-warn/30 border-s-warn bg-warn-soft px-4 py-3 text-sm text-warn">
              {t('dispatch.lastBagsShip')}
            </p>
          )}

          <div className="flex flex-wrap items-center gap-3">
            <button
              type="button"
              className="btn-primary w-auto px-6"
              disabled={isSaving || chosenBags.length === 0}
              onClick={() => {
                const ids = chosenBags.map((b) => b.producedBagId);
                void run(
                  () => palletsApi.dispatchBags(pallet.id, ids),
                  (p) =>
                    `${String(ids.length)} ${t('dispatch.bagsFrom')} ${palletName(p)} ${t('dispatch.haveGone')}`,
                );
              }}
            >
              {isSaving
                ? 'Saving…'
                : `${t('dispatch.sendBags')} (${String(chosenBags.length)} · ${pieces.toLocaleString('en-GB')} ${t('dispatch.pieces')})`}
            </button>
            <button
              type="button"
              className="min-h-touch rounded-control px-4 text-sm font-semibold text-ink-soft hover:bg-canvas"
              disabled={isSaving}
              onClick={() => {
                setMode('choose');
                setChosen(new Set());
                setError(null);
              }}
            >
              {t('dispatch.back')}
            </button>
          </div>
        </>
      )}

      {error !== null && (
        <p
          role="alert"
          className="mt-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
        >
          {error}
        </p>
      )}
    </Modal>
  );
}
