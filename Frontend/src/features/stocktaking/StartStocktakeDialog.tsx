import { useState, type ReactElement } from 'react';
import { Modal } from '../../components/ui/Modal';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { stocktakeApi, type StocktakeCounts, type StocktakeDto } from './api';
import { CHOICES } from './choices';

/**
 * What the new stocktake is to count (specification section 19.76).
 *
 * Nothing is ticked to begin with: what is counted and not found is written off, so each
 * one is chosen on purpose rather than left on by mistake.
 */
export function StartStocktakeDialog({
  onClose,
  onStarted,
}: {
  onClose: () => void;
  onStarted: (stocktake: StocktakeDto) => void;
}): ReactElement {
  const { t } = useTranslation();
  const [counts, setCounts] = useState<StocktakeCounts>({
    countsRolls: false,
    countsBagsAndPallets: false,
    countsRecycle: false,
  });
  const [error, setError] = useState<string | null>(null);
  const [starting, setStarting] = useState(false);
  const nothing = !CHOICES.some(({ key }) => counts[key]);

  async function start(): Promise<void> {
    setError(null);
    setStarting(true);
    try {
      onStarted(await stocktakeApi.start(counts));
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
      setStarting(false);
    }
  }

  return (
    <Modal title={t('stocktake.choose')} onClose={onClose}>
      <form
        onSubmit={(event) => {
          event.preventDefault();
          void start();
        }}
        noValidate
      >
        <p className="mb-4 text-sm text-ink-soft">{t('stocktake.chooseNote')}</p>
        <div className="mb-4 space-y-2">
          {CHOICES.map(({ key, label }) => (
            <label
              key={key}
              className={[
                'flex min-h-touch cursor-pointer items-center gap-3 rounded-control border px-4 py-3 text-sm font-semibold',
                counts[key]
                  ? 'border-brand-600 bg-brand-50 text-brand-700'
                  : 'border-line text-ink hover:bg-canvas',
              ].join(' ')}
            >
              <input
                type="checkbox"
                className="h-5 w-5"
                checked={counts[key]}
                disabled={starting}
                onChange={(event) => {
                  setCounts({ ...counts, [key]: event.target.checked });
                }}
              />
              {t(label)}
            </label>
          ))}
        </div>
        {error !== null && (
          <p
            role="alert"
            className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
          >
            {error}
          </p>
        )}
        <button type="submit" className="btn-primary" disabled={starting || nothing}>
          {starting ? t('common.saving') : t('stocktake.startCounting')}
        </button>
      </form>
    </Modal>
  );
}
