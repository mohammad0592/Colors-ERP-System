import { apiRequest } from '../../lib/apiClient';
import { pageQuery, query, type Page } from '../../lib/paging';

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

export type ProducedGrouping =
  'Type' | 'Colour' | 'Shift' | 'Status' | 'Month' | 'Year' | 'Age';

export interface ProducedStockFilter {
  kind: ProducedKind;
  search: string;
  status: string;
  /** In the warehouse now, ready or not: what a stocktake would expect to find. */
  inStoreOnly: boolean;
  /** A roll's recipe, a bag's or a pallet's product. */
  typeId: string;
  colorId: string;
  shiftId: string;
  from: string | null;
  to: string | null;
  /** One of STOCK_AGES: how many days ago it was made. */
  age: string;
}

/** The ages stock is looked at by, mirroring StockAge in the API. */
export const STOCK_AGES = ['0-30', '31-60', '61-90', '91-180', '181+'] as const;

export interface ProducedTotalsDto {
  count: number;
  weight: number;
  /** Rolls only. */
  length: number;
  pieces: number;
  /** Pallets only: the bags standing on them now. */
  bags: number;
  /** Rolls only: how many have no weight yet, so are not in it. */
  unweighed: number;
}

export interface ProducedGroupDto {
  /** What to filter the list on to see it. Empty for a pallet with nothing on it. */
  key: string;
  name: string;
  totals: ProducedTotalsDto;
}

export interface ProducedSummaryDto {
  totals: ProducedTotalsDto;
  groups: ProducedGroupDto[];
}

export interface ProducedChoicesDto {
  statuses: string[];
  types: { id: number; name: string }[];
  colours: { id: number; name: string }[];
  shifts: { id: number; name: string }[];
  firstYear: number | null;
}

/** False is "do not filter on it", and is left out like any other filter not set. */
function asked(filter: ProducedStockFilter): Record<string, string | true | null> {
  return { ...filter, inStoreOnly: filter.inStoreOnly ? true : null };
}

export const producedStockApi = {
  /** One page, searched and filtered on the server (section 19.41). */
  list: (
    filter: ProducedStockFilter,
    oldestFirst: boolean,
    after: string | null,
  ): Promise<Page<ProducedStockItemDto>> =>
    apiRequest<Page<ProducedStockItemDto>>(
      `/api/inventory/produced?${pageQuery(
        { ...asked(filter), oldestFirst: oldestFirst ? true : null },
        after,
      )}`,
    ),

  /** How much the filter matches, altogether and split by one thing (section 19.78). */
  summary: (
    filter: ProducedStockFilter,
    groupBy: ProducedGrouping,
  ): Promise<ProducedSummaryDto> =>
    apiRequest<ProducedSummaryDto>(
      `/api/inventory/produced/summary?${query({ ...asked(filter), groupBy })}`,
    ),

  /** What the kind can be filtered by: only what some of it actually is. */
  choices: (kind: ProducedKind): Promise<ProducedChoicesDto> =>
    apiRequest<ProducedChoicesDto>(`/api/inventory/produced/choices?kind=${kind}`),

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
