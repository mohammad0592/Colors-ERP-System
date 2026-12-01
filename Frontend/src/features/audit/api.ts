import { apiRequest } from '../../lib/apiClient';
import { pageQuery, type Page } from '../../lib/paging';

/**
 * The audit log, mirroring Colors.Application.Features.Audit.
 * Specification section 15.
 *
 * Reading only. Nothing writes a line from a screen, and nothing edits or deletes one.
 */

export interface AuditEntryDto {
  id: number;
  userId: number | null;
  userName: string | null;
  shiftReportId: number | null;
  shiftLabel: string | null;
  /** `Added` / `Modified` / `Deleted` for a success; the endpoint for a refusal. */
  action: string;
  objectType: string;
  objectId: number | null;
  result: 'Success' | 'Rejected';
  details: string | null;
  timestamp: string;
}

export const auditApi = {
  /** One page of the log, newest first (section 19.41). */
  list: (
    query: {
      shiftReportId?: number;
      objectType?: string;
      refusalsOnly?: boolean;
    },
    after: string | null,
    size?: number,
  ): Promise<Page<AuditEntryDto>> =>
    apiRequest<Page<AuditEntryDto>>(
      `/api/audit?${pageQuery(
        { ...query, refusalsOnly: query.refusalsOnly === true ? true : null },
        after,
        size,
      )}`,
    ),
};
