import type { ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { figure } from '../../lib/figures';
import type { StockBalanceDto } from './api';

/** Opening, in, out, closing: the four that a period of stock is made of. */
export function BalanceHeadings(): ReactElement {
  const { t } = useTranslation();
  return (
    <>
      {(
        [
          'inventory.opening',
          'inventory.cameIn',
          'inventory.wentOut',
          'inventory.closing',
        ] as const
      ).map((key) => (
        <th key={key} className="px-4 py-3 text-end font-semibold">
          {t(key)}
        </th>
      ))}
    </>
  );
}

export function BalanceCells({
  balance,
  unit,
}: {
  /** Null while it is being read. */
  balance: StockBalanceDto | null;
  /** Said beside the closing figure, where the table does not say it above. */
  unit?: string;
}): ReactElement {
  const cell = 'px-4 py-3 text-end tabular-nums whitespace-nowrap';
  if (balance === null) {
    return (
      <td colSpan={4} className={`${cell} text-ink-muted`}>
        …
      </td>
    );
  }
  return (
    <>
      <td className={`${cell} text-ink-soft`}>{figure(balance.opening)}</td>
      <td className={`${cell} ${balance.in > 0 ? 'text-ok' : 'text-ink-muted'}`}>
        {/* In Arabic the sign would otherwise be drawn after the number. */}
        <bdi dir="ltr">{balance.in > 0 ? `+${figure(balance.in)}` : '—'}</bdi>
      </td>
      <td className={`${cell} ${balance.out > 0 ? 'text-bad' : 'text-ink-muted'}`}>
        <bdi dir="ltr">{balance.out > 0 ? `−${figure(balance.out)}` : '—'}</bdi>
      </td>
      <td className={`${cell} font-semibold text-ink`}>
        {figure(balance.closing)}
        {unit !== undefined && <span className="text-ink-muted"> {unit}</span>}
      </td>
    </>
  );
}
