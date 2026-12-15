import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { recyclerApi, type RecycledContainerDto } from '../recycler/api';

/** A container scanned onto a ticket, and the kilograms typed to take from it. */
export interface PickedContainer {
  container: RecycledContainerDto;
  weight: string;
}

interface ContainerPickerProps {
  /** The recycled material these are for: white, black, or the general one (19.72). */
  materialId: number;
  picked: PickedContainer[];
  disabled: boolean;
  onChange: (picked: PickedContainer[]) => void;
}

/**
 * Recycled material going out on a ticket (specification section 19.48): each container
 * it comes from is scanned, or its code typed. The whole container is taken unless a
 * smaller weight is typed, and what is not taken stays in it, in the store.
 *
 * Not a form of its own — it sits inside the ticket's form, and a form inside a form is
 * not allowed — so Enter in the box adds the container rather than issuing the ticket.
 */
export function ContainerPicker({
  materialId,
  picked,
  disabled,
  onChange,
}: ContainerPickerProps): ReactElement {
  const { t } = useTranslation();
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [looking, setLooking] = useState(false);

  async function add(): Promise<void> {
    const typed = code.trim();
    if (typed === '') {
      return;
    }

    setError(null);
    setLooking(true);
    try {
      const container = await recyclerApi.byCode(typed);
      if (picked.some((p) => p.container.id === container.id)) {
        setError(`${container.barcode ?? typed}: ${t('issue.containerAlreadyScanned')}`);
      } else if (container.isEmpty) {
        setError(`${container.barcode ?? typed}: ${t('issue.containerEmpty')}`);
      } else if (container.materialId !== materialId) {
        // Said at the scan, with the container still in hand, not when the ticket is issued.
        setError(
          `${container.barcode ?? typed}: ${t('issue.containerScanUnder')} ${container.materialName ?? '—'}`,
        );
      } else {
        onChange([...picked, { container, weight: String(container.remainingWeight) }]);
        setCode('');
      }
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setLooking(false);
    }
  }

  const total = picked.reduce((sum, p) => sum + (Number(p.weight) || 0), 0);

  return (
    <div className="mt-2">
      <div className="flex gap-2">
        <input
          className="field-input h-9 flex-1 py-0"
          placeholder={t('issue.scanContainer')}
          aria-label={t('issue.scanContainer')}
          autoComplete="off"
          value={code}
          disabled={disabled || looking}
          onChange={(event) => {
            setCode(event.target.value);
          }}
          onKeyDown={(event) => {
            if (event.key === 'Enter') {
              event.preventDefault();
              void add();
            }
          }}
        />
        <button
          type="button"
          className="min-h-9 rounded-control border border-line px-3 text-sm font-medium text-ink-soft hover:bg-canvas"
          disabled={disabled || looking || code.trim() === ''}
          onClick={() => {
            void add();
          }}
        >
          {t('issue.addContainer')}
        </button>
      </div>

      {error !== null && (
        <p role="alert" className="mt-1 text-xs font-medium text-bad">
          {error}
        </p>
      )}

      {picked.length > 0 && (
        <ul className="mt-2 divide-y divide-line rounded-control border border-line">
          {picked.map((p, index) => (
            <li
              key={p.container.id}
              className="flex flex-wrap items-center gap-2 px-2 py-1.5"
            >
              <span className="font-mono text-xs font-semibold text-ink">
                {p.container.barcode}
              </span>
              <span className="text-xs text-ink-soft">
                {p.container.colorName} · {p.container.remainingWeight} kg{' '}
                {t('issue.inIt')}
              </span>
              <input
                type="number"
                step="0.001"
                min="0"
                max={p.container.remainingWeight}
                aria-label={`${t('issue.takeFrom')} ${p.container.barcode ?? ''}`}
                className="field-input ms-auto h-8 w-24 px-2 py-0 text-end"
                value={p.weight}
                disabled={disabled}
                onChange={(event) => {
                  const next = [...picked];
                  next[index] = { ...p, weight: event.target.value };
                  onChange(next);
                }}
              />
              <span className="text-xs text-ink-muted">kg</span>
              <button
                type="button"
                aria-label={`${t('issue.removeContainer')} ${p.container.barcode ?? ''}`}
                className="px-1 text-sm text-ink-muted hover:text-bad"
                disabled={disabled}
                onClick={() => {
                  onChange(
                    picked.filter((other) => other.container.id !== p.container.id),
                  );
                }}
              >
                ×
              </button>
            </li>
          ))}
          <li className="flex justify-between px-2 py-1.5 text-xs font-semibold text-ink">
            <span>{t('issue.takenAltogether')}</span>
            <span className="tabular-nums">{Math.round(total * 1000) / 1000} kg</span>
          </li>
        </ul>
      )}
    </div>
  );
}
