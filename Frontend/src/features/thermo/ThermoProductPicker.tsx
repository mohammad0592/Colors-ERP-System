import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { ConfirmDialog, type ConfirmRequest } from '../../components/ui/ConfirmDialog';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { productsApi } from '../master-data/api';
import { formatMoment } from '../shifts/shiftFormat';
import { thermoApi } from './api';

interface ThermoProductPickerProps {
  line: { shiftLineId: number; lineName: string; shiftLabel: string };
  /** The thermo operator, the supervisor and the administrator set it. */
  canSet: boolean;
}

/**
 * The product the thermo is making on this shift (specification section 19.49).
 *
 * The mould on the machine is the product, and it is changed rarely — so it is chosen
 * once here, and every roll put in takes it, rather than chosen again for each roll. The
 * next shift starts with nothing set, so the first roll of a shift is never put in under
 * yesterday's mould without anybody saying so. Changing it asks first, since every roll
 * after is that product and its bags carry its code; each change is kept, who and when.
 */
export function ThermoProductPicker({
  line,
  canSet,
}: ThermoProductPickerProps): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [showChanges, setShowChanges] = useState(false);

  const current = useQuery({
    queryKey: ['thermo-line-product', line.shiftLineId],
    queryFn: () => thermoApi.lineProduct(line.shiftLineId),
  });
  const products = useQuery({
    queryKey: ['products', 'active'],
    queryFn: () => productsApi.list(false),
  });

  async function set(productId: number): Promise<void> {
    setError(null);
    setSaving(true);
    try {
      const saved = await thermoApi.setLineProduct(line.shiftLineId, productId);
      queryClient.setQueryData(['thermo-line-product', line.shiftLineId], saved);
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setSaving(false);
    }
  }

  function choose(productId: number): void {
    const now = current.data;
    if (productId === 0 || productId === now?.productId) {
      return;
    }

    // The first choice of the shift goes straight in; a change is a mould change, asked.
    if (now?.productId === null || now === undefined) {
      void set(productId);
      return;
    }

    const next = (products.data ?? []).find((p) => p.id === productId)?.name ?? '';
    setConfirm({
      title: t('thermo.changeProductTitle'),
      message: (
        <>
          {now.productName} → <strong>{next}</strong>
          <br />
          <br />
          {t('thermo.changeProductExplain')}
        </>
      ),
      confirmLabel: t('thermo.changeProduct'),
      tone: 'primary',
      onConfirm: () => {
        void set(productId);
      },
    });
  }

  const data = current.data;
  const latest = data?.changes[0];

  return (
    <section
      className={['card mb-6 p-5', data?.productId === null ? 'border-warn/50' : ''].join(
        ' ',
      )}
    >
      <div className="max-w-xl">
        <div>
          <label
            className="field-label"
            htmlFor={`thermo-product-${String(line.shiftLineId)}`}
          >
            {t('thermo.productOnMachine')}{' '}
            <span className="font-normal text-ink-muted">
              · {line.lineName} — {line.shiftLabel}
            </span>
          </label>
          {canSet ? (
            <select
              id={`thermo-product-${String(line.shiftLineId)}`}
              className="field-input text-base font-semibold"
              value={data?.productId ?? 0}
              disabled={saving || current.isPending}
              onChange={(event) => {
                choose(Number(event.target.value));
              }}
            >
              <option value={0} disabled>
                {t('thermo.chooseProductForShift')}
              </option>
              {(products.data ?? []).map((product) => (
                <option key={product.id} value={product.id}>
                  {product.name}
                </option>
              ))}
            </select>
          ) : (
            <p className="text-base font-semibold text-ink">
              {data?.productName ?? t('thermo.noProductSet')}
            </p>
          )}
        </div>

        {latest !== undefined && (
          <p className="mt-1.5 text-xs text-ink-muted">
            {t('thermo.setBy')} {latest.setByName}, {formatMoment(latest.setAt)}
            {(data?.changes.length ?? 0) > 1 && (
              <button
                type="button"
                className="ms-2 font-medium text-brand-700 hover:underline"
                onClick={() => {
                  setShowChanges((shown) => !shown);
                }}
              >
                {t('thermo.changesThisShift')} ({data?.changes.length})
              </button>
            )}
          </p>
        )}
      </div>

      {data?.productId === null && (
        <p className="mt-3 text-sm font-medium text-warn">
          {t('thermo.setProductFirst')}
        </p>
      )}

      {showChanges && data !== undefined && (
        <ul className="mt-3 divide-y divide-line rounded-control border border-line text-sm">
          {data.changes.map((change) => (
            <li
              key={`${String(change.productId)}-${change.setAt}`}
              className="flex justify-between gap-3 px-3 py-2"
            >
              <span className="font-medium text-ink">{change.productName}</span>
              <span className="text-ink-muted">
                {change.setByName}, {formatMoment(change.setAt)}
              </span>
            </li>
          ))}
        </ul>
      )}

      {error !== null && (
        <p
          role="alert"
          className="mt-3 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
        >
          {error}
        </p>
      )}

      {confirm !== null && (
        <ConfirmDialog
          request={confirm}
          onCancel={() => {
            setConfirm(null);
          }}
        />
      )}
    </section>
  );
}
