import { apiRequest } from '../../lib/apiClient';
import { pageQuery, type Page } from '../../lib/paging';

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

  /**
   * One page of the movements, newest first (section 19.41). `scope` keeps to the
   * section on screen — raw or packing — so a page is never full of the other kind.
   */
  movements: (
    materialId: number | null,
    scope: 'RawOnly' | 'PackingOnly',
    after: string | null,
  ): Promise<Page<InventoryMovementDto>> =>
    apiRequest<Page<InventoryMovementDto>>(
      `/api/inventory/movements?${pageQuery({ materialId, scope }, after)}`,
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
