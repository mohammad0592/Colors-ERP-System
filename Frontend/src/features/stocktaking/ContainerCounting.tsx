import { useQuery } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { Modal } from '../../components/ui/Modal';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { colorsApi } from '../master-data/api';
import { stocktakeApi, type StocktakeScanDto } from './api';

/**
 * The container just scanned, and what it weighs (specification section 19.75).
 *
 * Scanned, it is counted with the weight the system has. Weighed and found different, the
 * real weight is typed here. One the system says is empty has to be weighed: nobody has said
 * what is in it.
 */
export function ContainerWeight({
  stocktakeId,
  scan,
  onSaved,
}: {
  stocktakeId: number;
  scan: StocktakeScanDto;
  onSaved: (scan: StocktakeScanDto) => void;
}): ReactElement {
  const { t } = useTranslation();
  const [weight, setWeight] = useState(
    scan.countedWeight === null ? '' : String(scan.countedWeight),
  );
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const isEmpty = scan.systemWeight === 0;

  async function save(): Promise<void> {
    setError(null);
    setSaving(true);
    try {
      onSaved(
        await stocktakeApi.setWeight(
          stocktakeId,
          scan.id,
          weight.trim() === '' ? null : Number(weight),
        ),
      );
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setSaving(false);
    }
  }

  return (
    <form
      className="mb-4 rounded-control border border-brand-200 bg-brand-50 p-4"
      onSubmit={(event) => {
        event.preventDefault();
        void save();
      }}
      noValidate
    >
      <p className="mb-3 text-sm text-ink">
        <span className="font-mono font-semibold">{scan.code}</span> · {scan.description}
        {scan.systemWeight !== null && (
          <>
            {' · '}
            {t('stocktake.systemSays')}{' '}
            <strong className="tabular-nums">
              {isEmpty ? t('recycler.empty') : `${String(scan.systemWeight)} kg`}
            </strong>
          </>
        )}
      </p>
      <label className="field-label" htmlFor="counted-weight">
        {t('stocktake.weighed')}
      </label>
      <div className="flex flex-wrap items-center gap-3">
        <input
          id="counted-weight"
          type="number"
          inputMode="decimal"
          step="0.001"
          min="0"
          className="field-input w-40"
          value={weight}
          disabled={saving}
          onChange={(event) => {
            setWeight(event.target.value);
          }}
        />
        <button
          type="submit"
          className="min-h-touch rounded-control border border-brand-200 bg-white px-4 text-sm font-semibold text-brand-700"
          disabled={saving}
        >
          {t('stocktake.saveWeight')}
        </button>
      </div>
      <p className="mt-2 text-xs text-ink-muted">
        {isEmpty ? t('stocktake.weighEmpty') : t('stocktake.weighHint')}
      </p>
      {error !== null && (
        <p role="alert" className="mt-2 text-sm font-medium text-bad">
          {error}
        </p>
      )}
    </form>
  );
}

/** Recycled material found with no label on it: given a container and its code. */
export function NewContainerDialog({
  stocktakeId,
  onClose,
  onAdded,
}: {
  stocktakeId: number;
  onClose: () => void;
  onAdded: (scan: StocktakeScanDto) => void;
}): ReactElement {
  const { t } = useTranslation();
  const colours = useQuery({
    queryKey: ['colors', 'active'],
    queryFn: () => colorsApi.list(false),
  });
  const [colorId, setColorId] = useState(0);
  const [weight, setWeight] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  async function save(): Promise<void> {
    setError(null);
    setSaving(true);
    try {
      onAdded(
        await stocktakeApi.addContainer(stocktakeId, { colorId, weight: Number(weight) }),
      );
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
      setSaving(false);
    }
  }

  return (
    <Modal title={t('stocktake.newContainer')} onClose={onClose}>
      <form
        onSubmit={(event) => {
          event.preventDefault();
          void save();
        }}
        noValidate
      >
        <p className="mb-4 text-sm text-ink-soft">{t('stocktake.newContainerNote')}</p>
        <div className="mb-4">
          <label className="field-label" htmlFor="new-container-colour">
            {t('term.colour')}
          </label>
          <select
            id="new-container-colour"
            className="field-input"
            value={colorId}
            disabled={saving}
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
        <div className="mb-4">
          <label className="field-label" htmlFor="new-container-weight">
            {t('recycler.weightKg')}
          </label>
          <input
            id="new-container-weight"
            type="number"
            inputMode="decimal"
            step="0.001"
            min="0"
            className="field-input"
            value={weight}
            disabled={saving}
            onChange={(event) => {
              setWeight(event.target.value);
            }}
          />
        </div>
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
          disabled={saving || colorId === 0 || !(Number(weight) > 0)}
        >
          {saving ? t('common.saving') : t('stocktake.addContainer')}
        </button>
      </form>
    </Modal>
  );
}
