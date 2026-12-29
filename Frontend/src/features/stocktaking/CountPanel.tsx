import { useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement, type ReactNode } from 'react';
import { ConfirmDialog, type ConfirmRequest } from '../../components/ui/ConfirmDialog';
import { ScanField } from '../../components/ui/ScanField';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import type { TranslationKey } from '../../lib/i18n/en';
import { LabelPrintScreen } from '../labels/LabelPrintScreen';
import { stocktakeApi, type StocktakeDto, type StocktakeScanDto } from './api';
import { choiceWords } from './choices';
import { ContainerWeight, NewContainerDialog } from './ContainerCounting';
import { kindWord, weightWords } from './counted';
import { CountedStock } from './CountedStock';

interface Outcome {
  ok: boolean;
  text: string;
}

/**
 * Counting: the scanner over the stock counted so far. A scan says how it went beside the
 * box; the list under it is for finding a thing again, weighing it or deleting it.
 */
export function CountPanel({ stocktake }: { stocktake: StocktakeDto }): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [last, setLast] = useState<Outcome | null>(null);
  // The container just scanned, so its weight can be typed while it is on the scale.
  const [container, setContainer] = useState<StocktakeScanDto | null>(null);
  const [printing, setPrinting] = useState<string | null>(null);
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);

  function refresh(): void {
    for (const key of [
      ['stocktake', stocktake.id],
      ['stocktake-scans', stocktake.id],
      ['stocktakes'],
    ]) {
      void queryClient.invalidateQueries({ queryKey: key });
    }
  }

  async function remove(scan: StocktakeScanDto): Promise<void> {
    setContainer((current) => (current?.id === scan.id ? null : current));
    try {
      await stocktakeApi.removeScan(stocktake.id, scan.id);
      setLast({ ok: true, text: `${scan.code} ${t('stocktake.deleted')}` });
    } catch (caught) {
      setLast({
        ok: false,
        text: caught instanceof ApiError ? caught.message : t('common.deleteFailed'),
      });
    }
    refresh();
  }

  return (
    <>
      <Scanner
        stocktake={stocktake}
        last={last}
        onLast={setLast}
        container={container}
        onContainer={setContainer}
        onPrint={setPrinting}
        onChanged={refresh}
      />

      <CountedStock
        stocktake={stocktake}
        actions={{
          onDelete: (scan) => {
            setConfirm({
              title: `${t('stocktake.deleteTitle')} ${scan.code}?`,
              message: t(deleteNote(scan)),
              confirmLabel: t('action.delete'),
              tone: 'danger',
              onConfirm: () => {
                void remove(scan);
              },
            });
          },
          onWeigh: (scan) => {
            setLast(null);
            setContainer(scan);
            // The weight is typed at the scanner, which a long list has pushed off the screen.
            window.scrollTo({ top: 0, behavior: 'smooth' });
          },
          onLabel: (scan) => {
            setPrinting(scan.code);
          },
        }}
      />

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

/** What deleting it means, which is not the same for a bag and for a label printed here. */
function deleteNote(scan: StocktakeScanDto): TranslationKey {
  if (scan.kind === null) {
    return 'stocktake.deleteUnknownNote';
  }
  if (scan.isNewContainer) {
    return 'stocktake.deleteNewContainerNote';
  }
  if (scan.kind === 'Pallet') {
    return scan.isRecount ? 'stocktake.deleteRecountNote' : 'stocktake.deletePalletNote';
  }
  return 'stocktake.deleteNote';
}

/**
 * The box to scan into, and the two other ways of counting. On its own so that typing a code
 * does not redraw the list under it, which can be hundreds of lines.
 */
function Scanner({
  stocktake,
  last,
  onLast,
  container,
  onContainer,
  onPrint,
  onChanged,
}: {
  stocktake: StocktakeDto;
  last: Outcome | null;
  onLast: (last: Outcome | null) => void;
  container: StocktakeScanDto | null;
  onContainer: (scan: StocktakeScanDto | null) => void;
  onPrint: (code: string) => void;
  onChanged: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const [value, setValue] = useState('');
  const [busy, setBusy] = useState(false);
  // What the box is for: a scan, the pallet to recount, or the bags on that pallet.
  const [mode, setMode] = useState<'scan' | 'pickPallet'>('scan');
  const [recounting, setRecounting] = useState<{ id: number; code: string } | null>(null);
  const [adding, setAdding] = useState(false);

  async function submit(code: string): Promise<void> {
    if (code.trim() === '') {
      return;
    }

    setBusy(true);
    onContainer(null);
    try {
      if (mode === 'pickPallet') {
        const recount = await stocktakeApi.recount(stocktake.id, code);
        setRecounting({ id: recount.palletId, code: recount.palletCode });
        setMode('scan');
        onLast({
          ok: true,
          text: `${t('stocktake.recountStarted')} ${recount.palletCode}`,
        });
      } else {
        const scan = await stocktakeApi.scan(stocktake.id, code, recounting?.id ?? null);
        onContainer(scan.kind === 'Container' ? scan : null);
        onLast({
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
      onChanged();
    } catch (caught) {
      onLast({
        ok: false,
        text:
          caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      });
    } finally {
      setBusy(false);
    }
  }

  const otherWays = stocktake.countsBagsAndPallets || stocktake.countsRecycle;

  return (
    <section
      className={`card mb-4 grid gap-x-8 gap-y-5 p-5 ${otherWays ? 'lg:grid-cols-[minmax(0,2fr)_minmax(0,1fr)]' : ''}`}
    >
      <div className="min-w-0">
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
                onLast(null);
              }}
            >
              {t('stocktake.finishRecount')}
            </button>
          </div>
        )}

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

        {last !== null && (
          <p
            role="status"
            className={[
              'mb-3 rounded-control border border-s-4 px-4 py-3 text-sm font-medium',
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
              onContainer(null);
              onLast({
                ok: true,
                text: `${t('recycler.container')} ${saved.code} ${t('stocktake.counted')} · ${weightWords(saved)}`,
              });
              onChanged();
            }}
          />
        )}
      </div>

      {otherWays && (
        <div className="min-w-0 border-t border-line pt-4 lg:border-s lg:border-t-0 lg:ps-8 lg:pt-0">
          <h3 className="field-label">{t('stocktake.otherWays')}</h3>
          <div className="flex flex-wrap gap-2 lg:flex-col">
            {stocktake.countsBagsAndPallets && recounting === null && (
              <QuietButton
                onClick={() => {
                  setMode(mode === 'pickPallet' ? 'scan' : 'pickPallet');
                  onLast(null);
                }}
              >
                {mode === 'pickPallet'
                  ? t('common.cancel')
                  : t('stocktake.recountPallet')}
              </QuietButton>
            )}
            {stocktake.countsRecycle && (
              <QuietButton
                disabled={recounting !== null || mode === 'pickPallet'}
                onClick={() => {
                  setAdding(true);
                }}
              >
                {t('stocktake.newContainer')}
              </QuietButton>
            )}
          </div>

          {stocktake.recounts.length > 0 && (
            <>
              <h3 className="mt-4 mb-2 text-xs font-semibold text-ink-soft">
                {t('stocktake.recounts')}
              </h3>
              <ul className="space-y-2">
                {stocktake.recounts.map((r) => (
                  <li key={r.palletId}>
                    <button
                      type="button"
                      className="w-full rounded-control border border-line px-3 py-2 text-start text-sm hover:border-brand-200 hover:bg-brand-50"
                      onClick={() => {
                        setRecounting({ id: r.palletId, code: r.palletCode });
                        setMode('scan');
                      }}
                    >
                      <span className="font-mono font-semibold text-ink">
                        {r.palletCode}
                      </span>
                      <span className="block text-xs text-ink-muted">
                        {r.bagsScanned} / {r.bagsRecorded}{' '}
                        {t('stocktake.bagsCountedOfRecorded')}
                      </span>
                    </button>
                  </li>
                ))}
              </ul>
            </>
          )}
        </div>
      )}

      {adding && (
        <NewContainerDialog
          stocktakeId={stocktake.id}
          onClose={() => {
            setAdding(false);
          }}
          onAdded={(scan) => {
            setAdding(false);
            onContainer(null);
            onLast({
              ok: true,
              text: `${t('recycler.container')} ${scan.code} ${t('stocktake.counted')} · ${weightWords(scan)}`,
            });
            // Its label at once, to be stuck on while the man is standing at it.
            onPrint(scan.code);
            onChanged();
          }}
        />
      )}
    </section>
  );
}

function QuietButton({
  disabled = false,
  onClick,
  children,
}: {
  disabled?: boolean;
  onClick: () => void;
  children: ReactNode;
}): ReactElement {
  return (
    <button
      type="button"
      disabled={disabled}
      className="min-h-touch rounded-control border border-line px-4 text-sm font-semibold text-ink-soft hover:bg-canvas disabled:cursor-not-allowed disabled:opacity-50"
      onClick={onClick}
    >
      {children}
    </button>
  );
}
