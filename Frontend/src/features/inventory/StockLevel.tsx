import type { ReactElement } from 'react';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { useTranslation } from '../../hooks/useTranslation';
import { figure } from '../../lib/figures';
import type { MaterialStockDto } from './api';

/** Said beside the name, only where there is something to do about it. */
export function LowBadge({
  material,
}: {
  material: MaterialStockDto;
}): ReactElement | null {
  const { t } = useTranslation();
  if (material.currentQuantity <= 0 && material.minQuantity > 0) {
    return <StatusBadge tone="bad">{t('inventory.noneLeft')}</StatusBadge>;
  }
  return material.isBelowMinimum ? (
    <StatusBadge tone="warn">{t('inventory.low')}</StatusBadge>
  ) : null;
}

/**
 * How the stock stands against its minimum (specification section 19.79). The mark in the
 * middle is the minimum, and a full bar is twice that or more: what matters is which side of
 * the mark it is, and the store has no most to measure against.
 */
export function StockLevel({ material }: { material: MaterialStockDto }): ReactElement {
  const { t } = useTranslation();
  const { currentQuantity: now, minQuantity: least, isBelowMinimum } = material;
  if (least <= 0) {
    return <span className="text-xs text-ink-soft">{t('inventory.noMinimum')}</span>;
  }
  const filled = Math.max(0, Math.min(100, (now / (least * 2)) * 100));

  return (
    <span className="block w-full max-w-44 min-w-28">
      <span aria-hidden="true" className="relative block h-2 rounded-full bg-line">
        <span
          className={`absolute inset-y-0 start-0 rounded-full ${isBelowMinimum ? 'bg-warn' : 'bg-ok'}`}
          style={{ width: `${String(filled)}%` }}
        />
        <span className="absolute -inset-y-0.5 start-1/2 w-0.5 bg-ink-soft" />
      </span>
      <span className="mt-1.5 block text-xs text-ink-soft tabular-nums">
        {t('field.minimum')} {figure(least)} {material.baseUnitSymbol}
      </span>
    </span>
  );
}
