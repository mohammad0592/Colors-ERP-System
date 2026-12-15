import { apiRequest } from '../../lib/apiClient';
import { pageQuery, type Page } from '../../lib/paging';

/**
 * Material issue and return, mirroring Colors.Application.Features.MaterialIssue.
 * Specification section 7.
 */

export type IssueTicketStatus = 'Draft' | 'Open' | 'Closed' | 'Cancelled';

export interface IssueTicketLineDto {
  id: number;
  materialId: number;
  materialCode: string;
  materialName: string;
  baseUnitSymbol: string;
  issuedQuantity: number;
  returnedQuantity: number;
  /** Issued minus returned — what was really used. Calculated, never stored. */
  netUsed: number;
  /**
   * Packing's two figures, out and back (section 19.39). The required one is also the
   * quantity above; the other is null where it was not given. Null on raw material.
   */
  issuedCount: number | null;
  issuedWeight: number | null;
  returnedCount: number | null;
  returnedWeight: number | null;
  /** Packing that goes by its weight — the bags. Otherwise packing goes by its count. */
  weighedWhenIssued: boolean;
  /** Recycled material, taken from labelled containers (section 19.48). */
  isRecycled: boolean;
  /** The containers it was taken from. Null on every other material. */
  takenFrom: TicketContainerDto[] | null;
  /** The containers its leftover was weighed back into, each with its own label. */
  leftoverInto: TicketContainerDto[] | null;
  /** Recycled material of one colour: its leftover is that colour, unasked (19.72). */
  recycledColorId: number | null;
}

/** A recycled container on a ticket, and the kilograms that went with it (19.48). */
export interface TicketContainerDto {
  containerId: number;
  barcode: string;
  colorName: string | null;
  weight: number;
}

/**
 * One material going out or coming back. Raw material gives its weight as the quantity.
 * Packing gives a count and a weight instead, the material's required one at least, and
 * the server moves the store by that one (section 19.39).
 */
export interface MeasuredLine {
  materialId: number;
  quantity: number;
  count?: number | null;
  weight?: number | null;
  /** Recycled material going out: each container scanned, and how much from it (19.48). */
  containers?: { containerId: number; weight: number }[];
  /** Recycled material coming back: the colour of the new container it goes into. */
  colorId?: number | null;
}

export interface IssueTicketSummaryDto {
  id: number;
  ticketNumber: number;
  shiftLineId: number;
  productionLineName: string;
  shiftName: string;
  productionDate: string;
  status: IssueTicketStatus;
  isOpen: boolean;
  issuedByName: string;
  lineCount: number;
  totalIssued: number;
  totalReturned: number;
  createdAt: string;
  closedAt: string | null;
  /** Packing from Inventory Manager - P, not raw material (section 19.38). */
  isPacking: boolean;
}

export interface IssueTicketDto {
  id: number;
  ticketNumber: number;
  shiftLineId: number;
  productionLineName: string;
  shiftName: string;
  productionDate: string;
  status: IssueTicketStatus;
  isOpen: boolean;
  issuedByName: string;
  closedByName: string | null;
  createdAt: string;
  closedAt: string | null;
  notes: string | null;
  lines: IssueTicketLineDto[];
  /** Why a ticket issued by mistake was cancelled (section 19.27). */
  cancellationReason: string | null;
  /** Packing from Inventory Manager - P, not raw material (section 19.38). */
  isPacking: boolean;
  /** Started and not yet issued (section 19.53), and what is typed on it so far. */
  isDraft: boolean;
  draftLines: IssueDraftLineDto[] | null;
}

/** A material typed on a draft ticket, not yet issued (section 19.53). */
export interface IssueDraftLineDto {
  materialId: number;
  quantity: number;
  count: number | null;
  weight: number | null;
  containers: { containerId: number; weight: number }[];
}

/** Which tickets to list: both kinds, or one storekeeper's own (section 19.38). */
export type TicketScope = 'All' | 'RawOnly' | 'PackingOnly';

export const materialIssueApi = {
  /** One page of the tickets, newest first (section 19.41). */
  list: (
    openOnly: boolean,
    scope: TicketScope,
    after: string | null,
  ): Promise<Page<IssueTicketSummaryDto>> =>
    apiRequest<Page<IssueTicketSummaryDto>>(
      `/api/material-issue?${pageQuery({ openOnly, scope }, after)}`,
    ),

  get: (id: number): Promise<IssueTicketDto> =>
    apiRequest<IssueTicketDto>(`/api/material-issue/${String(id)}`),

  create: (body: {
    shiftLineId: number;
    notes: string | null;
    lines: MeasuredLine[];
  }): Promise<IssueTicketDto> =>
    apiRequest<IssueTicketDto>('/api/material-issue', { method: 'POST', body }),

  /** Starts an empty ticket — its kind and line only; numbered now (section 19.53). */
  start: (body: {
    shiftLineId: number;
    isPacking: boolean;
    /** The materials picked to issue; each starts on the draft empty (section 19.59). */
    materialIds: number[];
  }): Promise<IssueTicketDto> =>
    apiRequest<IssueTicketDto>('/api/material-issue/start', { method: 'POST', body }),

  /** Keeps what is typed on a draft, without touching the store. */
  saveDraft: (
    id: number,
    body: { notes: string | null; lines: MeasuredLine[] },
  ): Promise<IssueTicketDto> =>
    apiRequest<IssueTicketDto>(`/api/material-issue/${String(id)}/draft`, {
      method: 'PUT',
      body,
    }),

  /** Issues a draft: every check of issuing, and the material leaves the store. */
  issue: (
    id: number,
    body: { notes: string | null; lines: MeasuredLine[] },
  ): Promise<IssueTicketDto> =>
    apiRequest<IssueTicketDto>(`/api/material-issue/${String(id)}/issue`, {
      method: 'POST',
      body,
    }),

  /** Deletes a draft nobody needs; it took nothing from the store. */
  deleteDraft: (id: number): Promise<undefined> =>
    apiRequest<undefined>(`/api/material-issue/${String(id)}`, { method: 'DELETE' }),

  /** Weighs the leftover back in. May be called again as more comes back. */
  recordReturns: (id: number, lines: MeasuredLine[]): Promise<IssueTicketDto> =>
    apiRequest<IssueTicketDto>(`/api/material-issue/${String(id)}/returns`, {
      method: 'POST',
      // A recycled leftover's new container is named by the factory's clock (19.48).
      body: { lines, utcOffsetMinutes: -new Date().getTimezoneOffset() },
    }),

  /** Cancels an open ticket issued by mistake; what is still out goes back (19.27). */
  cancel: (id: number, reason: string): Promise<IssueTicketDto> =>
    apiRequest<IssueTicketDto>(`/api/material-issue/${String(id)}/cancel`, {
      method: 'POST',
      body: { reason },
    }),

  close: (id: number): Promise<IssueTicketDto> =>
    apiRequest<IssueTicketDto>(`/api/material-issue/${String(id)}/close`, {
      method: 'POST',
      body: {},
    }),
};
