import { useQuery } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { Modal } from '../../components/ui/Modal';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { colorsApi } from '../master-data/api';
import { recyclerApi, type RecycledContainerDto } from './api';

interface ContainerEditDialogProps {
  container: RecycledContainerDto;
  onClose: () => void;
  onSaved: (container: RecycledContainerDto) => void;
}

/**
 * Putting a container's weight or colour right (specification section 19.48).
 *
 * A change of weight moves the store by the difference, as an adjustment the ledger
 * shows, and the audit log keeps who changed what. What has already been issued out of
 * the container has gone to the extruder, so its weight cannot be made less than that.
 */
export function ContainerEditDialog({
  container,
  onClose,
  onSaved,
}: ContainerEditDialogProps): ReactElement {
  const { t } = useTranslation();
  const colours = useQuery({
    queryKey: ['colors', 'active'],
    queryFn: () => colorsApi.list(false),
  });
  const [colorId, setColorId] = useState(container.colorId ?? 0);
  const [weight, setWeight] = useState(String(container.weight));
  const [notes, setNotes] = useState(container.notes ?? '');
  const [error, setError] = useState<string | null>(null);
  const [isSaving, setIsSaving] = useState(false);

  const gone = Math.round((container.weight - container.remainingWeight) * 1000) / 1000;
  // What a stocktake added or took off was not issued to anybody (section 19.75).
  const taken = Math.round((gone + container.stocktakeChange) * 1000) / 1000;

  async function save(): Promise<void> {
    setError(null);
    setIsSaving(true);
    try {
      const saved = await recyclerApi.update(container.id, {
        colorId,
        weight: Number(weight) || 0,
        notes: notes.trim() === '' ? null : notes.trim(),
      });
      onSaved(saved);
      onClose();
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setIsSaving(false);
    }
  }

  return (
    <Modal
      title={`${t('recycler.correctContainer')} — ${container.barcode ?? ''}`}
      onClose={onClose}
    >
      <form
        onSubmit={(event) => {
          event.preventDefault();
          void save();
        }}
        noValidate
      >
        <div className="mb-4">
          <label className="field-label" htmlFor="container-colour">
            {t('term.colour')}
          </label>
          <select
            id="container-colour"
            className="field-input"
            value={colorId}
            disabled={isSaving}
            onChange={(event) => {
              setColorId(Number(event.target.value));
            }}
          >
            {(colours.data ?? []).map((colour) => (
              <option key={colour.id} value={colour.id}>
                {colour.name}
              </option>
            ))}
          </select>
        </div>

        <div className="mb-4">
          <label className="field-label" htmlFor="container-weight">
            {t('recycler.weightKg')}
          </label>
          <input
            id="container-weight"
            type="number"
            step="0.001"
            min={Math.max(gone, 0)}
            className="field-input"
            value={weight}
            disabled={isSaving}
            onChange={(event) => {
              setWeight(event.target.value);
            }}
          />
          {taken > 0 && (
            <p className="mt-1 text-xs text-ink-muted">
              {taken} kg {t('recycler.alreadyTaken')}
            </p>
          )}
        </div>

        <div className="mb-4">
          <label className="field-label" htmlFor="container-notes">
            {t('field.note')}{' '}
            <span className="font-normal text-ink-muted">(optional)</span>
          </label>
          <input
            id="container-notes"
            className="field-input"
            maxLength={300}
            value={notes}
            disabled={isSaving}
            onChange={(event) => {
              setNotes(event.target.value);
            }}
          />
        </div>

        <p className="mb-4 text-xs text-ink-muted">{t('recycler.correctExplain')}</p>

        {error !== null && (
          <p
            role="alert"
            className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
          >
            {error}
          </p>
        )}

        <button
          type="submit"
          className="btn-primary"
          disabled={isSaving || colorId === 0 || (Number(weight) || 0) <= 0}
        >
          {isSaving ? 'Saving…' : t('recycler.saveCorrection')}
        </button>
      </form>
    </Modal>
  );
}
