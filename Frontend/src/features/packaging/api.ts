import { apiRequest } from '../../lib/apiClient';

/**
 * The packing given to the lines, mirroring Colors.Application.Features.Packaging.
 * Specification sections 10 and 19.38.
 *
 * Read only: packing leaves the store on a packing ticket from Inventory Manager - P, and
 * the line sees what it was given.
 */

/** One packing material a line was given in a shift, over all its packing tickets. */
export interface PackingIssuedMaterialDto {
  materialId: number;
  materialCode: string;
  materialName: string;
  unitSymbol: string;
  issued: number;
  returned: number;
  /** Issued less returned. */
  used: number;
  /**
   * The count and the weight, out, back and used (section 19.39). Null where none of
   * its tickets gave that figure.
   */
  issuedCount: number | null;
  returnedCount: number | null;
  usedCount: number | null;
  issuedWeight: number | null;
  returnedWeight: number | null;
  usedWeight: number | null;
}

export interface PackingTicketDto {
  id: number;
  ticketNumber: number;
  status: string;
  issuedByName: string;
  createdAt: string;
}

/** The packing one line of a shift was given. */
export interface PackingIssuedDto {
  shiftLineId: number;
  productionLineName: string;
  shiftName: string;
  /** "yyyy-MM-dd" */
  productionDate: string;
  materials: PackingIssuedMaterialDto[];
  tickets: PackingTicketDto[];
}

export const packagingApi = {
  /** The running shift's packing lines, with what each has been given so far. */
  current: (): Promise<PackingIssuedDto[]> =>
    apiRequest<PackingIssuedDto[]>('/api/packaging/current'),
};
