import type { ReactElement } from 'react';
import { Cell } from '../../components/ui/DataTable';
import { useTranslation } from '../../hooks/useTranslation';
import { figure } from '../../lib/figures';
import type { StockBalanceDto } from './api';

/** Opening, in, out, closing: the four that some days of stock are made of. */
export function BalanceCells({
  balance,
  unit,
  now,
}: {
  /** Null while it is being read. */
  balance: StockBalanceDto | null;
  /** Said beside the closing figure, where the table does not say it above. */
  unit?: string;
  /** What is there today, when the days end before it. */
  now?: number | undefined;
}): ReactElement {
  const { t } = useTranslation();
  const said = (value: number): string => (balance === null ? '…' : figure(value));
  const { opening, in: came, out, closing } = balance ?? NOTHING;
  return (
    <>
      <Cell end label={t('inventory.opening')}>
        {said(opening)}
      </Cell>
      {/* In Arabic a sign would otherwise be drawn after its number. */}
      <Cell end label={t('inventory.cameIn')}>
        <bdi dir="ltr" className={came > 0 ? 'font-semibold text-ok-ink' : ''}>
          {came > 0 ? `+${said(came)}` : said(came)}
        </bdi>
      </Cell>
      <Cell end label={t('inventory.wentOut')}>
        <bdi dir="ltr" className={out > 0 ? 'font-semibold text-bad-ink' : ''}>
          {out > 0 ? `−${said(out)}` : said(out)}
        </bdi>
      </Cell>
      <Cell end label={t('inventory.closing')}>
        <span className="font-bold text-ink">{said(closing)}</span>
        {unit !== undefined && ` ${unit}`}
        {now !== undefined && (
          <span className="block text-xs">
            {t('inventory.now')} {figure(now)}
          </span>
        )}
      </Cell>
    </>
  );
}

const NOTHING: StockBalanceDto = { opening: 0, in: 0, out: 0, closing: 0, movements: 0 };
