import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { recyclerApi } from '../recycler/api';
import { whereItIs } from '../recycler/whereItIs';

/** A container on a ticket, and what goes out in it: everything that is in it. */
export interface PickedContainer {
  id: number;
  barcode: string;
  colorName: string | null;
  weight: number;
  /** Weighed back in already, so it stays on the ticket. */
  isBack?: boolean;
  /** Saved on a draft, and no longer in the store: where it is instead. */
  gone?: string | null;
}

interface ContainerPickerProps {
  /** The recycled material these are for: white, black, or the general one (19.72). */
  materialId: number;
  picked: PickedContainer[];
  /**
   * What went out in each container of a ticket being put right (section 19.81). Taken off
   * the ticket and scanned again, that is what it has in it.
   */
  own?: Record<number, number>;
  disabled: boolean;
  onChange: (picked: PickedContainer[]) => void;
}

/**
 * Recycled material going out on a ticket (specification sections 19.48 and 19.82): each
 * container it comes from is scanned, or its code typed, and goes out whole. No weight is
 * asked: what is used of it is known when the container comes back and is weighed.
 *
 * Not a form of its own — it sits inside the ticket's form, and a form inside a form is
 * not allowed — so Enter in the box adds the container rather than issuing the ticket.
 */
export function ContainerPicker({
  materialId,
  picked,
  own = {},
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
      const found = await recyclerApi.byCode(typed);
      const code = found.barcode ?? typed;
      const weight = own[found.id] ?? found.remainingWeight;
      if (picked.some((p) => p.id === found.id)) {
        setError(`${code}: ${t('issue.containerAlreadyScanned')}`);
      } else if (weight <= 0) {
        setError(
          `${code}: ${found.outOnTicket === null ? t('issue.containerEmpty') : whereItIs(found, t)}`,
        );
      } else if (found.materialId !== materialId) {
        // Said at the scan, with the container still in hand, not when the ticket is issued.
        setError(
          `${code}: ${t('issue.containerScanUnder')} ${found.materialName ?? '—'}`,
        );
      } else {
        onChange([
          ...picked,
          { id: found.id, barcode: code, colorName: found.colorName, weight },
        ]);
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

  const total = picked.reduce((sum, p) => sum + p.weight, 0);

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
          {picked.map((p) => (
            <li key={p.id} className="flex flex-wrap items-center gap-2 px-2 py-1.5">
              <span className="font-mono text-xs font-semibold text-ink">
                {p.barcode}
              </span>
              <span className="text-xs text-ink-soft">{p.colorName}</span>
              {p.gone != null && (
                <span className="text-xs font-medium text-bad">{p.gone}</span>
              )}
              <span className="ms-auto text-sm font-semibold text-ink tabular-nums">
                {p.weight} kg
              </span>
              {p.isBack === true ? (
                <span className="text-xs text-ink-muted">{t('issue.weighedBack')}</span>
              ) : (
                <button
                  type="button"
                  aria-label={`${t('issue.removeContainer')} ${p.barcode}`}
                  className="min-h-9 min-w-9 rounded text-base text-ink-muted hover:bg-bad-soft hover:text-bad"
                  disabled={disabled}
                  onClick={() => {
                    onChange(picked.filter((other) => other.id !== p.id));
                  }}
                >
                  ×
                </button>
              )}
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
