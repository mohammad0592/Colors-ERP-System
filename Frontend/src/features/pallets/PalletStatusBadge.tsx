import type { ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import type { PalletStatus } from './api';
import { palletStatusLabels } from './palletStatus';

const tones: Record<PalletStatus, string> = {
  Empty: 'bg-line text-ink-muted',
  Opened: 'bg-brand-50 text-brand-700',
  Completed: 'bg-ok-soft text-ok',
  ClosedNotFull: 'bg-warn-soft text-warn',
  PartlyDispatched: 'bg-brand-50 text-brand-700',
  Shipped: 'bg-canvas text-ink-soft',
  Cancelled: 'bg-bad-soft text-bad',
  WrittenOff: 'bg-line text-ink-muted line-through',
};

export function PalletStatusBadge({ status }: { status: PalletStatus }): ReactElement {
  const { t } = useTranslation();

  return (
    <span className={`rounded-full px-2.5 py-0.5 text-xs font-semibold ${tones[status]}`}>
      {t(palletStatusLabels[status])}
    </span>
  );
}
