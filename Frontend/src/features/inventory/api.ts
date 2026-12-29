import { apiRequest } from '../../lib/apiClient';
import { pageQuery, query, type Page } from '../../lib/paging';

/**
 * The store, mirroring the C# records in Colors.Application.Features.Inventory.
 * Specification section 6.
 */

export interface MaterialStockDto {
  materialId: number;
  code: string;
  name: string;
  categoryName: string;
  /**
   * True only for raw material, which Inventory Manager - R issues by weight. Packing
   * goes out on a packing ticket from Inventory Manager - P (section 19.38).
   */
  issuedOnTickets: boolean;
  baseUnitName: string;
  baseUnitSymbol: string;
  /** Always in the material's base unit. */
  currentQuantity: number;
  minQuantity: number;
  /** Worked out on the server, so the screen and the reports agree on what is low. */
  isBelowMinimum: boolean;
  lastUpdated: string | null;
  /** Packing issued by its weight, the bags; other packing by its count (19.39). */
  weighedWhenIssued: boolean;
  /**
   * The recycled material, held in labelled containers (section 19.48): issued by
   * scanning them, never received or counted by hand.
   */
  isRecycled: boolean;
  /**
   * Recycled material only (section 19.75): how much of the stock is in containers, in how
   * many, and their colour. What is in none is put right by the next stocktake.
   */
  inContainers: number | null;
  containers: number | null;
  recycledColorId: number | null;
  categoryId: number;
}

/** What there was, what came in and went out, and what was left (section 19.78). */
export interface StockBalanceDto {
  opening: number;
  in: number;
  out: number;
  closing: number;
  movements: number;
}

export interface MaterialPeriodDto {
  materialId: number;
  balance: StockBalanceDto;
}

/** One month ("2026-12") or year ("2026") of one material. */
export interface MaterialHistoryRowDto {
  period: string;
  balance: StockBalanceDto;
}

/** One thing to pick in a filter. */
export interface FilterChoiceDto {
  id: number;
  name: string;
}

export interface MovementChoicesDto {
  types: FilterChoiceDto[];
  users: FilterChoiceDto[];
  firstYear: number | null;
}

/** Raw material or packing, the two sections the materials are shown in. */
export type MaterialScope = 'RawOnly' | 'PackingOnly';

export interface MovementFilter {
  scope: MaterialScope;
  materialId: string | number | null;
  categoryId: string;
  search: string;
  movementTypeId: string;
  userId: string;
  from: string | null;
  to: string | null;
}

export interface InventoryMovementDto {
  id: number;
  materialId: number;
  materialCode: string;
  materialName: string;
  movementTypeName: string;
  /** +1 in, −1 out. The quantity itself never carries a sign. */
  direction: number;
  quantity: number;
  baseUnitSymbol: string;
  userName: string;
  movementDate: string;
  notes: string | null;
  /** A delivery booked by mistake and taken back out (section 19.27). */
  isReversed: boolean;
  /** Set on the movement that took a delivery back out. */
  reversesMovementId: number | null;
}

export interface ReceivingUnitDto {
  unitId: number;
  unitName: string;
  unitSymbol: string;
  /** What one of these is worth in the base unit — a pallet might be 750 kg. */
  quantityInBaseUnit: number;
  isDefault: boolean;
}

export const inventoryApi = {
  stock: (belowMinimumOnly = false): Promise<MaterialStockDto[]> =>
    apiRequest<MaterialStockDto[]>(
      `/api/inventory?belowMinimumOnly=${String(belowMinimumOnly)}`,
    ),

  receivingUnits: (materialId: number): Promise<ReceivingUnitDto[]> =>
    apiRequest<ReceivingUnitDto[]>(
      `/api/inventory/materials/${String(materialId)}/units`,
    ),

  /** One page of the movements, newest first (section 19.41), filtered on the server. */
  movements: (
    filter: MovementFilter,
    after: string | null,
  ): Promise<Page<InventoryMovementDto>> =>
    apiRequest<Page<InventoryMovementDto>>(
      `/api/inventory/movements?${pageQuery({ ...filter }, after)}`,
    ),

  /** What the movements can be filtered by: only what has moved, and who moved it. */
  movementChoices: (scope: MaterialScope): Promise<MovementChoicesDto> =>
    apiRequest<MovementChoicesDto>(`/api/inventory/movements/choices?scope=${scope}`),

  /** What each material did over some days (section 19.78). */
  period: (
    scope: MaterialScope,
    from: string | null,
    to: string | null,
  ): Promise<MaterialPeriodDto[]> =>
    apiRequest<MaterialPeriodDto[]>(
      `/api/inventory/period?${query({ scope, from, to })}`,
    ),

  /** One material month by month or year by year, newest first. */
  history: (
    materialId: number,
    byYear: boolean,
    from: string | null,
    to: string | null,
  ): Promise<MaterialHistoryRowDto[]> =>
    apiRequest<MaterialHistoryRowDto[]>(
      `/api/inventory/materials/${String(materialId)}/history?${query({ byYear, from, to })}`,
    ),

  receive: (body: {
    materialId: number;
    unitId: number;
    quantity: number;
    notes: string | null;
  }): Promise<MaterialStockDto> =>
    apiRequest<MaterialStockDto>('/api/inventory/receive', { method: 'POST', body }),

  /** Corrects a balance to what a stock count found. Always with a reason. */
  /** Takes back a delivery booked by mistake (section 19.27). */
  reverseDelivery: (movementId: number, reason: string): Promise<boolean> =>
    apiRequest<boolean>(`/api/inventory/movements/${String(movementId)}/reverse`, {
      method: 'POST',
      body: { reason },
    }),

  adjust: (body: {
    materialId: number;
    countedQuantity: number;
    reason: string;
  }): Promise<MaterialStockDto> =>
    apiRequest<MaterialStockDto>('/api/inventory/adjust', { method: 'POST', body }),
};
