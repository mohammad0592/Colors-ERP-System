import { apiRequest } from '../../lib/apiClient';
import { pageQuery, type Page } from '../../lib/paging';

/**
 * The recycler and its containers, mirroring Colors.Application.Features.Recycler.
 * Specification sections 11 and 19.48.
 */

/**
 * One container of recycled material. Records from before containers have no code and no
 * colour, and nothing is left in them; they stay as what those shifts produced.
 */
export interface RecycledContainerDto {
  id: number;
  /** Its code, which is also its barcode. Null on a record from before containers. */
  barcode: string | null;
  colorId: number | null;
  colorName: string | null;
  /** What was put in it, and what is still in it, in kg. */
  weight: number;
  remainingWeight: number;
  isEmpty: boolean;
  /** Left over from an issue ticket, rather than filled by the recycler. */
  isLeftover: boolean;
  shiftLineId: number | null;
  productionLineName: string;
  shiftName: string;
  productionDate: string;
  /** A leftover's ticket. */
  ticketNumber: number | null;
  recordedByName: string;
  recordedAt: string;
  notes: string | null;
  editedByName: string | null;
  editedAt: string | null;
  /** The material it is stocked as: white, black, or the general one (19.72). */
  materialId: number | null;
  materialName: string | null;
  /**
   * Given its label at this stocktake, having had none (section 19.75). It belongs to no
   * shift: the date above is the day it was found.
   */
  stocktakeNumber: number | null;
  /** What stocktakes have added to it, or taken off, in kg. */
  stocktakeChange: number;
}

/** The form for one line of a shift, with the containers it has filled so far. */
export interface RecyclerDraftDto {
  shiftLineId: number;
  productionLineName: string;
  shiftName: string;
  productionDate: string;
  /**
   * The materials the containers are added to, by colour (section 19.72). The one with no
   * colour takes every colour without a material of its own.
   */
  piles: { colorId: number | null; name: string }[];
  /** False once the shift has finished: its containers can be corrected, no more added. */
  takesContainers: boolean;
  containers: RecycledContainerDto[];
}

/**
 * A page of containers, with what every container on the list weighed altogether — so
 * the total under the table is the whole list's, not the part scrolled to (section 19.41).
 */
export interface RecyclerPage extends Page<RecycledContainerDto> {
  totalWeight: number;
}

export interface RecycledColourStockDto {
  colorId: number;
  colorName: string;
  weight: number;
  containers: number;
  /** The material it is stocked as (section 19.72). */
  materialName: string | null;
}

/** The recycled material in the store, colour by colour (section 19.48). */
export interface RecycledStockDto {
  total: number;
  byColour: RecycledColourStockDto[];
}

export const recyclerApi = {
  /** The containers the recycler filled, newest first (section 19.41). */
  list: (after: string | null, shiftReportId?: number): Promise<RecyclerPage> =>
    apiRequest<RecyclerPage>(`/api/recycler?${pageQuery({ shiftReportId }, after)}`),

  /** Every container, leftovers too — the store's view, by colour or code. */
  containers: (
    filter: { inStoreOnly: boolean; colorId: number | null; search: string },
    after: string | null,
  ): Promise<RecyclerPage> =>
    apiRequest<RecyclerPage>(
      `/api/recycler/containers?${pageQuery(
        {
          inStoreOnly: filter.inStoreOnly,
          colorId: filter.colorId,
          search: filter.search.trim() === '' ? null : filter.search.trim(),
        },
        after,
      )}`,
    ),

  stock: (): Promise<RecycledStockDto> =>
    apiRequest<RecycledStockDto>('/api/recycler/stock'),

  /** A container by its id, as a draft ticket names it (section 19.53). */
  byId: (id: number): Promise<RecycledContainerDto> =>
    apiRequest<RecycledContainerDto>(`/api/recycler/containers/${String(id)}`),

  /** A container by the code on its label, as scanned at the store. */
  byCode: (code: string): Promise<RecycledContainerDto> =>
    apiRequest<RecycledContainerDto>(
      `/api/recycler/containers/by-code/${encodeURIComponent(code)}`,
    ),

  draft: (shiftLineId: number): Promise<RecyclerDraftDto> =>
    apiRequest<RecyclerDraftDto>(`/api/recycler/draft/${String(shiftLineId)}`),

  /** A container just filled: recorded, given its code and added to the store. */
  add: (body: {
    shiftLineId: number;
    colorId: number;
    weight: number;
    notes: string | null;
  }): Promise<RecycledContainerDto> =>
    apiRequest<RecycledContainerDto>('/api/recycler/containers', {
      method: 'POST',
      // The container's code carries the time on the factory's clock; the server keeps UTC.
      body: { ...body, utcOffsetMinutes: -new Date().getTimezoneOffset() },
    }),

  /** A container's weight or colour put right. */
  update: (
    id: number,
    body: { colorId: number; weight: number; notes: string | null },
  ): Promise<RecycledContainerDto> =>
    apiRequest<RecycledContainerDto>(`/api/recycler/containers/${String(id)}`, {
      method: 'PUT',
      body,
    }),
};
