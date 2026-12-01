import { apiRequest } from '../../lib/apiClient';
import { pageQuery, type Page } from '../../lib/paging';

/**
 * The recycler, mirroring Colors.Application.Features.Recycler.
 * Specification section 11.
 */

export interface RecyclerProductionDto {
  id: number;
  shiftLineId: number;
  productionLineName: string;
  shiftName: string;
  productionDate: string;
  /**
   * The whole record. What went into the grinder cannot be weighed — scrap lives in two
   * silos and is drawn out to be ground (specification section 11).
   */
  recycledMaterialWeight: number;
  recordedByName: string;
  recordedAt: string;
  notes: string | null;
}

export interface RecyclerDraftDto {
  shiftLineId: number;
  productionLineName: string;
  shiftName: string;
  productionDate: string;
  /** The material the output is added to. */
  recycledMaterialName: string | null;
  alreadyRecorded: boolean;
  recorded: RecyclerProductionDto | null;
}

/**
 * A page of the records, with what every record on the list produced altogether — so the
 * total under the table is the whole list's, not the part scrolled to (section 19.41).
 */
export interface RecyclerPage extends Page<RecyclerProductionDto> {
  totalWeight: number;
}

export const recyclerApi = {
  /** One page of the records, newest first, with the whole list's total (section 19.41). */
  list: (after: string | null, shiftReportId?: number): Promise<RecyclerPage> =>
    apiRequest<RecyclerPage>(`/api/recycler?${pageQuery({ shiftReportId }, after)}`),

  /** The form: one box, and the name of the pile the output goes into. */
  draft: (shiftLineId: number): Promise<RecyclerDraftDto> =>
    apiRequest<RecyclerDraftDto>(`/api/recycler/draft/${String(shiftLineId)}`),

  save: (body: {
    shiftLineId: number;
    recycledMaterialWeight: number;
    notes: string | null;
  }): Promise<RecyclerProductionDto> =>
    apiRequest<RecyclerProductionDto>('/api/recycler', { method: 'POST', body }),
};
