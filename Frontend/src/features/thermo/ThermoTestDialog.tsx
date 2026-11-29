import { useEffect, useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { Modal } from '../../components/ui/Modal';
import { ApiError } from '../../lib/apiClient';
import { thermoApi, type ThermoRunDto, type ThermoRunSummaryDto } from './api';

interface ThermoTestDialogProps {
  run: ThermoRunSummaryDto;
  onClose: () => void;
  /** With the barcodes of the bags this entry made, for their labels. */
  onSaved: (run: ThermoRunDto, newBarcodes: string[]) => void;
}

/** One roll does not make this many bags. The wall a typo hits, not a judgement. */
const MaxBags = 200;

/**
 * Bags entered against a roll (specification sections 9 and 19.35).
 *
 * The bags come off the machine while the roll is still forming, so they are entered as
 * they are packed: as many times as the men like while the roll runs, each entry adding
 * to the total shown at the top. Once the roll is out, one last entry — the bags made
 * since the one before, or none — closes the count.
 *
 * The weights are asked for with the first bags only. Later entries are a count and
 * nothing else, and their bags weigh what the first ones did.
 *
 * Two things are deliberately missing. The product, because the roll named it at the
 * extruder. And the piece count, because it is the bag count times what the product
 * holds — shown as he types, never typed.
 *
 * Saving makes the bags and prints their labels — only this entry's.
 */
export function ThermoTestDialog({
  run,
  onClose,
  onSaved,
}: ThermoTestDialogProps): ReactElement {
  const { t } = useTranslation();
  const [bagCount, setBagCount] = useState('');
  const [pieceWeight, setPieceWeight] = useState('');
  const [bagWeight, setBagWeight] = useState('');
  const [absorbent, setAbsorbent] = useState('');
  const [notes, setNotes] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [isSaving, setIsSaving] = useState(false);

  // The full run carries the roll's readings and every entry so far, which the list
  // does not.
  const [detail, setDetail] = useState<ThermoRunDto | null>(null);

  useEffect(() => {
    let cancelled = false;
    void thermoApi.run(run.id).then(
      (loaded) => {
        if (!cancelled) {
          setDetail(loaded);
        }
      },
      () => {
        // The readings and the history are a courtesy; the form still works without them.
      },
    );
    return () => {
      cancelled = true;
    };
  }, [run.id]);

  // No bags entered yet: this entry writes the count and takes the weights.
  const first = run.bagCount === null;
  // Out of the machine: this is the last entry, and it closes the count.
  const closing = run.isFinished;
  const soFar = run.bagCount ?? 0;

  const bags = Number(bagCount);
  const bagsTyped =
    bagCount.trim() !== '' &&
    Number.isInteger(bags) &&
    // Nothing more came off is an answer only on the last entry of a count with bags.
    (bags > 0 || (bags === 0 && closing && !first));
  const total = soFar + (bagsTyped ? bags : 0);
  const bagsLookWrong = bagsTyped && total > MaxBags;

  const complete =
    bagsTyped &&
    !bagsLookWrong &&
    (!first ||
      (Number(pieceWeight) > 0 &&
        Number(bagWeight) > 0 &&
        (!run.isAbsorbent || absorbent.trim() !== '')));

  async function save(): Promise<void> {
    setError(null);
    setIsSaving(true);
    try {
      const saved = await thermoApi.saveTest(run.id, {
        bagCount: bags,
        pieceWeight: first ? Number(pieceWeight) : null,
        bagWeight: first ? Number(bagWeight) : null,
        // A normal roll cannot have absorbed anything, so the box is not even shown.
        absorbentPercentage: first ? (run.isAbsorbent ? Number(absorbent) : 0) : null,
        notes: first && notes.trim() !== '' ? notes.trim() : null,
      });
      // The bags are listed oldest first, so this entry's are the last ones.
      onSaved(saved, bags === 0 ? [] : saved.bags.slice(-bags).map((bag) => bag.barcode));
      onClose();
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setIsSaving(false);
    }
  }

  const readings = detail?.rollReadings ?? null;
  const additions = detail?.testReport?.additions ?? [];

  return (
    <Modal
      title={`${closing ? t('thermo.lastBagsTitle') : t('thermo.addBagsTitle')} ${run.rollCode}`}
      onClose={onClose}
    >
      <form
        onSubmit={(event) => {
          event.preventDefault();
          void save();
        }}
        noValidate
      >
        <div className="mb-5 flex flex-wrap items-center gap-3 border-b border-line pb-4 text-sm text-ink-muted">
          <span className="font-mono font-semibold text-ink">{run.rollCode}</span>
          <span>
            · {run.colorName} · recipe {run.recipeNumber} {run.recipeFamilyName}
          </span>
          {run.totalTimeMinutes !== null && (
            <span>· {run.totalTimeMinutes} minutes in the machine</span>
          )}
        </div>

        {/* The running total, which is what the men come back to this screen to see. */}
        <div className="mb-5 rounded-control border border-line px-4 py-3">
          <div className="flex items-baseline justify-between gap-3">
            <span className="text-sm font-semibold text-ink-soft">
              {t('thermo.bagsSoFar')}
            </span>
            <span className="text-2xl font-black text-ink tabular-nums">{soFar}</span>
          </div>
          {additions.length > 0 && (
            <ul className="mt-2 space-y-0.5 border-t border-line pt-2 text-xs text-ink-muted">
              {additions.map((entry, index) => (
                <li key={index} className="flex justify-between gap-3">
                  <span>
                    +{entry.bagCount} · {entry.addedByName}
                  </span>
                  <span className="tabular-nums">{clock(entry.addedAt)}</span>
                </li>
              ))}
            </ul>
          )}
        </div>

        <p
          className={`mb-4 rounded-control border border-s-4 px-4 py-3 text-sm font-medium ${
            closing
              ? 'border-warn/30 border-s-warn bg-warn-soft text-warn'
              : 'border-brand-200 border-s-brand-600 bg-brand-50 text-brand-700'
          }`}
        >
          {closing ? t('thermo.lastEntryNote') : t('thermo.runningEntryNote')}
        </p>

        {/* Already measured at the extruder. Shown, never asked for again. */}
        {first && readings !== null && (
          <div className="mb-5 rounded-control bg-canvas px-4 py-3">
            <p className="mb-2 text-xs font-semibold tracking-wider text-ink-muted uppercase">
              {t('thermo.rollMeasured')}
            </p>
            <div className="grid grid-cols-2 gap-3 text-sm sm:grid-cols-4">
              <Reading
                label={t('field.weight')}
                value={`${String(readings.weight)} kg`}
              />
              <Reading label={t('field.length')} value={String(readings.length)} />
              <Reading
                label={t('thermo.plateWeight')}
                value={`${String(readings.plateWeight)} g`}
              />
              <Reading
                label={t('thermo.thickness')}
                value={String(readings.averageThickness)}
              />
            </div>
          </div>
        )}

        <div className={`grid gap-4 ${first ? 'sm:grid-cols-3' : 'sm:max-w-xs'}`}>
          <Field
            label={t('thermo.bagsToAdd')}
            arabic="عدد الأكياس المضافة"
            htmlFor="thermo-bags"
          >
            <input
              id="thermo-bags"
              type="number"
              step="1"
              min={closing && !first ? '0' : '1'}
              className="field-input"
              value={bagCount}
              disabled={isSaving}
              onChange={(event) => {
                setBagCount(event.target.value);
              }}
            />
          </Field>
          {first && (
            <>
              <Field
                label={t('thermo.pieceWeightG')}
                arabic="وزن الصحن المنتج"
                htmlFor="thermo-piece-weight"
              >
                <input
                  id="thermo-piece-weight"
                  type="number"
                  step="0.001"
                  className="field-input"
                  value={pieceWeight}
                  disabled={isSaving}
                  onChange={(event) => {
                    setPieceWeight(event.target.value);
                  }}
                />
              </Field>
              <Field
                label={t('thermo.bagWeightKg')}
                arabic="وزن الكيس المنتج الواحد"
                htmlFor="thermo-bag-weight"
              >
                <input
                  id="thermo-bag-weight"
                  type="number"
                  step="0.001"
                  className="field-input"
                  value={bagWeight}
                  disabled={isSaving}
                  onChange={(event) => {
                    setBagWeight(event.target.value);
                  }}
                />
              </Field>
            </>
          )}
        </div>

        {bagsLookWrong && (
          <p className="mb-4 rounded-control border border-s-4 border-warn/30 border-s-warn bg-warn-soft px-4 py-3 text-sm font-medium text-warn">
            One roll does not make {total} bags. Check the number.
          </p>
        )}

        {/* Absorbency comes from what was mixed, so a normal roll is never asked. */}
        {first && run.isAbsorbent && (
          <div className="mb-4 sm:max-w-xs">
            <Field
              label={t('thermo.absorbencyPct')}
              arabic="نسبة الإمتصاص للصحن المنتج"
              htmlFor="thermo-absorbent"
            >
              <input
                id="thermo-absorbent"
                type="number"
                step="0.01"
                min="0"
                max="100"
                className="field-input"
                value={absorbent}
                disabled={isSaving}
                onChange={(event) => {
                  setAbsorbent(event.target.value);
                }}
              />
            </Field>
          </div>
        )}

        <div className="mb-4 rounded-control bg-canvas px-4 py-3">
          <div className="flex items-baseline justify-between gap-3">
            <span className="text-sm font-medium text-ink-soft">
              {t('thermo.totalAfterThis')}
            </span>
            <span className="text-lg font-bold text-ink tabular-nums">
              {bagsTyped && !bagsLookWrong ? total : '—'}
            </span>
          </div>
          <p className="mt-1 text-xs text-ink-muted">{t('thermo.eachBagItsBarcode')}</p>
        </div>

        {first && (
          <div className="mb-4">
            <label className="field-label" htmlFor="thermo-notes">
              {t('field.note')}{' '}
              <span className="font-normal text-ink-muted">(optional)</span>
            </label>
            <input
              id="thermo-notes"
              className="field-input"
              maxLength={300}
              value={notes}
              disabled={isSaving}
              onChange={(event) => {
                setNotes(event.target.value);
              }}
            />
          </div>
        )}

        {error !== null && (
          <p
            role="alert"
            className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
          >
            {error}
          </p>
        )}

        <button type="submit" className="btn-primary" disabled={isSaving || !complete}>
          {isSaving
            ? 'Saving…'
            : bagsTyped && bags === 0
              ? t('thermo.closeCount')
              : t('thermo.saveAndPrint')}
        </button>
      </form>
    </Modal>
  );
}

/** "14:05", on the clock of the tablet showing it. */
function clock(at: string): string {
  return new Date(at).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' });
}

function Reading({ label, value }: { label: string; value: string }): ReactElement {
  return (
    <div>
      <p className="text-xs text-ink-muted">{label}</p>
      <p className="font-semibold text-ink">{value}</p>
    </div>
  );
}

function Field({
  label,
  arabic,
  htmlFor,
  children,
}: {
  label: string;
  arabic: string;
  htmlFor: string;
  children: ReactElement;
}): ReactElement {
  return (
    <div className="mb-4">
      <label className="field-label" htmlFor={htmlFor}>
        {label}{' '}
        {/* The label the form has always had, so the man finds his box by eye. */}
        <span className="font-normal text-ink-muted" dir="rtl">
          {arabic}
        </span>
      </label>
      {children}
    </div>
  );
}
