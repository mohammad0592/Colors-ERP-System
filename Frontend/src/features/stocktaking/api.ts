import { apiDownload, apiRequest } from '../../lib/apiClient';

/**
 * Counting the warehouse's rolls, bags, pallets and containers of recycled material,
 * mirroring Colors.Application.Features.Stocktaking (specification sections 19.66 and
 * 19.75).
 */

export type StocktakeStatus = 'Counting' | 'Applied' | 'Cancelled';

/**
 * What a stocktake counts, chosen when it is opened (section 19.76). What is not chosen is
 * not counted, and its stock is not changed.
 */
export interface StocktakeCounts {
  countsRolls: boolean;
  countsBagsAndPallets: boolean;
  countsRecycle: boolean;
}

export interface StocktakeSummaryDto extends StocktakeCounts {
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
  /** Roll, Bag, Pallet or Container; null for a label the system does not know. */
  kind: 'Roll' | 'Bag' | 'Pallet' | 'Container' | null;
  code: string;
  description: string;
  isRecount: boolean;
  recountOfPallet: string | null;
  scannedByName: string;
  scannedAt: string;
  /** What the system says is in a container, in kg. Null for one labelled in this count. */
  systemWeight: number | null;
  /** What the container weighed, when it was weighed. */
  countedWeight: number | null;
  /** This stocktake gave it its label: it had none (section 19.75). */
  isNewContainer: boolean;
  /** The product, a roll's recipe or a container's material. */
  product: string | null;
  colour: string | null;
  /** "Available". Null for what has no status, and once the stocktake is closed. */
  state: string | null;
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

export interface StocktakeDto extends StocktakeCounts {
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
  containersScanned: number;
  recentScans: StocktakeScanDto[];
  recounts: StocktakeRecountDto[];
  changes: StocktakeChangeDto[];
}

/** Written off, back in stock, moved, another weight — or only to be looked at. */
export type ReviewGroup =
  'Missing' | 'Found' | 'Moved' | 'Weighed' | 'Attention' | 'Unknown';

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
  containersExpected: number;
  containersScanned: number;
  recycled: StocktakeRecycledDto[];
  lines: StocktakeReviewLineDto[];
}

/** A recycled material: its stock in Inventory now, and what the counted containers hold. */
export interface StocktakeRecycledDto {
  code: string;
  name: string;
  inStock: number;
  counted: number;
}

const base = '/api/stocktakes';

export const stocktakeApi = {
  list: (): Promise<StocktakeSummaryDto[]> => apiRequest<StocktakeSummaryDto[]>(base),

  get: (id: number): Promise<StocktakeDto> =>
    apiRequest<StocktakeDto>(`${base}/${String(id)}`),

  /** Everything counted in it (section 19.77). */
  scans: (id: number): Promise<StocktakeScanDto[]> =>
    apiRequest<StocktakeScanDto[]>(`${base}/${String(id)}/scans`),

  /** Opens a count of what is chosen — between shifts only. The administrator's. */
  start: (counts: StocktakeCounts): Promise<StocktakeDto> =>
    apiRequest<StocktakeDto>(base, {
      method: 'POST',
      body: {
        rolls: counts.countsRolls,
        bagsAndPallets: counts.countsBagsAndPallets,
        recycle: counts.countsRecycle,
      },
    }),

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

  /** What a scanned container weighed; null takes the weight back. */
  setWeight: (
    id: number,
    scanId: number,
    weight: number | null,
  ): Promise<StocktakeScanDto> =>
    apiRequest<StocktakeScanDto>(`${base}/${String(id)}/scans/${String(scanId)}/weight`, {
      method: 'PUT',
      body: { weight },
    }),

  /** Recycled material found with no label: a container and its code. */
  addContainer: (
    id: number,
    body: { colorId: number; weight: number },
  ): Promise<StocktakeScanDto> =>
    apiRequest<StocktakeScanDto>(`${base}/${String(id)}/containers`, {
      method: 'POST',
      // The container's code carries the time on the factory's clock; the server keeps UTC.
      body: { ...body, utcOffsetMinutes: -new Date().getTimezoneOffset() },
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
