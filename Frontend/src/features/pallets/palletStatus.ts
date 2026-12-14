import type { TranslationKey } from '../../lib/i18n/en';
import type { PalletStatus } from './api';

/**
 * Each pallet status's words. None of these is stored: they are read off the pallet's
 * dates and the bags on it (specification sections 10 and 19.21). Shared by the badge
 * and the Pallets list's status filter (section 19.40).
 */
export const palletStatusLabels: Record<PalletStatus, TranslationKey> = {
  Empty: 'status.pallet.empty',
  Opened: 'status.pallet.building',
  Completed: 'status.pallet.full',
  ClosedNotFull: 'status.pallet.closedNotFull',
  PartlyDispatched: 'status.pallet.partlyDispatched',
  Shipped: 'status.pallet.shipped',
  Cancelled: 'status.pallet.cancelled',
  WrittenOff: 'status.pallet.writtenOff',
};
