import { apiRequest } from '../../lib/apiClient';
import { pageQuery, type Page } from '../../lib/paging';

/**
 * Produced stock and its labels, mirroring
 * Colors.Application.Features.Inventory. Specification sections 8 to 12.
 */

export type ProducedKind = 'Roll' | 'Bag' | 'Pallet';

export interface ProducedStockItemDto {
  kind: ProducedKind;
  id: number;
  barcode: string;
  /** What a person reads: the roll code, the product code, or the pallet number. */
  code: string;
  description: string;
  status: string;
  isAvailable: boolean;
  /** Its batch, the pallet it sits on, or the line that built it. */
  whereabouts: string;
  weight: number | null;
  /** A roll only. Bags and pallets are counted, not measured by length. */
  length: number | null;
  pieceCount: number | null;
  productionDate: string;
  createdAt: string;
  /** A roll only: the factory's general code for its kind (section 19.55). */
  generalCode: string | null;
}

/** What a label can name: produced stock, or a container of recycled material (19.48). */
export type LabelKind = ProducedKind | 'Container';

export interface BarcodeLabelDto {
  barcode: string;
  kind: LabelKind;
  headlineCode: string;
  /** The roll a bag came from — the factory prints this today. */
  rollCode: string | null;
  /** AB500B: the kind of bag, not the bag. Text only, never the barcode. */
  productCode: string | null;
  productName: string | null;
  colorName: string | null;
  pieceCount: number | null;
  weight: number | null;
  length: number | null;
  shiftName: string | null;
  productionDate: string;
  createdAt: string;
  /**
   * A roll only: the thickness its product asks for, printed so the man holding it can
   * see what it was meant to be (section 19.1). Null on bags, pallets, and wherever the
   * range has not been set.
   */
  minThickness: number | null;
  maxThickness: number | null;
  /** A roll only: its recipe, "3 — Absorbent" — the roll's type (section 19.17). */
  recipeName: string | null;
  /** A bag only: the product's name in Arabic, under the English one (section 19.33). */
  productArabicName: string | null;
}

export const producedStockApi = {
  /** One page, newest first, searched and filtered on the server (section 19.41). */
  list: (
    filters: {
      kind?: ProducedKind;
      status?: string;
      search?: string;
      availableOnly?: boolean;
    },
    after: string | null,
  ): Promise<Page<ProducedStockItemDto>> =>
    apiRequest<Page<ProducedStockItemDto>>(
      `/api/inventory/produced?${pageQuery(
        { ...filters, availableOnly: filters.availableOnly === true ? true : null },
        after,
      )}`,
    ),

  /** Every status the kind can be in, as the list shows them, for its filter. */
  statuses: (kind?: ProducedKind): Promise<string[]> =>
    apiRequest<string[]>(
      `/api/inventory/produced/statuses${kind === undefined ? '' : `?kind=${kind}`}`,
    ),

  label: (barcode: string): Promise<BarcodeLabelDto> =>
    apiRequest<BarcodeLabelDto>(
      `/api/inventory/produced/label/${encodeURIComponent(barcode)}`,
    ),

  /**
   * A whole run's labels at once. A POST because a thermo run can make a couple of
   * hundred bags, and that many codes in a query string is a length limit waiting to
   * be hit.
   */
  labels: (barcodes: string[]): Promise<BarcodeLabelDto[]> =>
    apiRequest<BarcodeLabelDto[]>('/api/inventory/produced/labels', {
      method: 'POST',
      body: { barcodes },
    }),
};
