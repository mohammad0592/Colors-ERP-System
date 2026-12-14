import { apiDownload, apiRequest } from '../../lib/apiClient';

/**
 * Counting the warehouse's rolls, bags and pallets, mirroring
 * Colors.Application.Features.Stocktaking (specification section 19.66).
 */

export type StocktakeStatus = 'Counting' | 'Applied' | 'Cancelled';

export interface StocktakeSummaryDto {
  id: number;
  number: number;
  status: StocktakeStatus;
  openedByName: string;
  openedAt: string;
  appliedByName: string | null;
  appliedAt: string | null;
  scanCount: number;
}

export interface StocktakeScanDto {
  id: number;
  value: string;
  /** Roll, Bag or Pallet; null for a label the system does not know. */
  kind: 'Roll' | 'Bag' | 'Pallet' | null;
  code: string;
  description: string;
  isRecount: boolean;
  recountOfPallet: string | null;
  scannedByName: string;
  scannedAt: string;
}

export interface StocktakeRecountDto {
  palletId: number;
  palletCode: string;
  bagsScanned: number;
  bagsRecorded: number;
}

export interface StocktakeChangeDto {
  group: ReviewGroup;
  kind: string;
  code: string;
  description: string;
  was: string;
  now: string;
}

export interface StocktakeDto {
  id: number;
  number: number;
  status: StocktakeStatus;
  openedByName: string;
  openedAt: string;
  appliedByName: string | null;
  appliedAt: string | null;
  rollsScanned: number;
  bagsScanned: number;
  palletsScanned: number;
  unknownScanned: number;
  recentScans: StocktakeScanDto[];
  recounts: StocktakeRecountDto[];
  changes: StocktakeChangeDto[];
}

/** Written off, back in stock, moved — or only to be looked at. */
export type ReviewGroup = 'Missing' | 'Found' | 'Moved' | 'Attention' | 'Unknown';

export interface StocktakeReviewLineDto {
  key: string;
  group: ReviewGroup;
  kind: string;
  code: string;
  description: string;
  was: string;
  now: string;
  canApply: boolean;
}

export interface StocktakeReviewDto {
  stocktakeId: number;
  number: number;
  rollsExpected: number;
  bagsExpected: number;
  palletsExpected: number;
  rollsScanned: number;
  bagsScanned: number;
  palletsScanned: number;
  lines: StocktakeReviewLineDto[];
}

const base = '/api/stocktakes';

export const stocktakeApi = {
  list: (): Promise<StocktakeSummaryDto[]> => apiRequest<StocktakeSummaryDto[]>(base),

  get: (id: number): Promise<StocktakeDto> =>
    apiRequest<StocktakeDto>(`${base}/${String(id)}`),

  /** Opens a count — between shifts only. The administrator's. */
  start: (): Promise<StocktakeDto> =>
    apiRequest<StocktakeDto>(base, { method: 'POST', body: {} }),

  /** One label counted. A bag with a pallet named is counted onto that pallet. */
  scan: (
    id: number,
    value: string,
    recountPalletId: number | null,
  ): Promise<StocktakeScanDto> =>
    apiRequest<StocktakeScanDto>(`${base}/${String(id)}/scans`, {
      method: 'POST',
      body: { value, recountPalletId },
    }),

  /** Counts a pallet and starts counting its bags one by one. */
  recount: (id: number, value: string): Promise<StocktakeRecountDto> =>
    apiRequest<StocktakeRecountDto>(`${base}/${String(id)}/recounts`, {
      method: 'POST',
      body: { value },
    }),

  removeScan: (id: number, scanId: number): Promise<undefined> =>
    apiRequest<undefined>(`${base}/${String(id)}/scans/${String(scanId)}`, {
      method: 'DELETE',
    }),

  review: (id: number): Promise<StocktakeReviewDto> =>
    apiRequest<StocktakeReviewDto>(`${base}/${String(id)}/review`),

  /** Applies the review, less the lines named. */
  apply: (id: number, excluded: string[]): Promise<StocktakeDto> =>
    apiRequest<StocktakeDto>(`${base}/${String(id)}/apply`, {
      method: 'POST',
      body: { excluded },
    }),

  cancel: (id: number): Promise<StocktakeDto> =>
    apiRequest<StocktakeDto>(`${base}/${String(id)}/cancel`, {
      method: 'POST',
      body: {},
    }),

  excel: (stocktake: { id: number; number: number }): Promise<void> =>
    apiDownload(
      `${base}/${String(stocktake.id)}/excel`,
      `Stocktake ${String(stocktake.number)}.xlsx`,
    ),
};
