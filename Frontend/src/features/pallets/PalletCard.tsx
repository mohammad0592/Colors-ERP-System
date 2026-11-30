import type { ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { formatDate } from '../shifts/shiftFormat';
import { palletName, type PalletSummaryDto } from './api';
import { PalletStatusBadge } from './PalletStatusBadge';

interface PalletCardProps {
  pallet: PalletSummaryDto;
  isSelected: boolean;
  onSelect: () => void;
}

/**
 * One pallet in the list, a full-width row with a slot for every bag it can hold
 * (specification sections 10 and 19.40).
 *
 * The slots are the point: "9 of 15" is read faster as nine filled squares than as a
 * number, and the packer is looking at this from a step away with his hands full.
 *
 * How many slots there are comes from the product the pallet took off its first bag —
 * 15 for plates, about 21 for meal boxes. An empty pallet has no product yet, so it
 * honestly has no slots to draw.
 */
export function PalletCard({
  pallet,
  isSelected,
  onSelect,
}: PalletCardProps): ReactElement {
  const { t } = useTranslation();
  const capacity = pallet.capacity;
  const filled = pallet.bagCount;
  const isFull = pallet.status === 'Completed' || pallet.status === 'Shipped';

  return (
    <button
      type="button"
      onClick={onSelect}
      aria-pressed={isSelected}
      className={[
        'card w-full px-4 py-3 text-start transition-colors',
        isSelected
          ? 'border-brand-600 ring-1 ring-brand-600'
          : 'hover:border-brand-200 hover:bg-brand-50/30',
      ].join(' ')}
    >
      <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
        <span className="font-mono text-base font-bold text-ink">
          {palletName(pallet)}
        </span>
        <PalletStatusBadge status={pallet.status} />
        <span className="text-sm text-ink-soft">
          {pallet.productName === null ? (
            <span className="text-ink-muted">{t('pallets.nothingOnIt')}</span>
          ) : (
            <>
              {pallet.productName} · {pallet.colorName}
            </>
          )}
        </span>
        <span className="ms-auto text-sm font-semibold whitespace-nowrap text-ink">
          {capacity === null
            ? `${String(filled)} bag${filled === 1 ? '' : 's'}`
            : `${String(filled)}/${String(capacity)} bags`}
          <span className="ms-2 font-normal text-ink-muted">
            {pallet.pieceCount.toLocaleString('en-GB')} pieces
          </span>
        </span>
      </div>

      <div className="mt-2 flex flex-wrap items-center gap-x-4 gap-y-2">
        {capacity !== null && (
          <div className="flex flex-wrap gap-1" aria-hidden="true">
            {Array.from({ length: capacity }, (_, slot) => (
              <span
                key={slot}
                className={[
                  'h-3.5 w-3.5 rounded-sm border',
                  slot < filled
                    ? isFull
                      ? 'border-ok bg-ok'
                      : 'border-brand-600 bg-brand-600'
                    : 'border-line bg-canvas',
                ].join(' ')}
              />
            ))}
          </div>
        )}
        <span className="text-xs text-ink-muted">
          {pallet.productionLineName} · shift {pallet.shiftName},{' '}
          {formatDate(pallet.productionDate)}
        </span>
      </div>
    </button>
  );
}
