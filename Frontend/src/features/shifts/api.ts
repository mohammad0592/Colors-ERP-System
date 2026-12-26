import { apiRequest } from '../../lib/apiClient';
import { pageQuery, type Page } from '../../lib/paging';

/**
 * Shift reports, mirroring the C# records in Colors.Application.Features.ShiftReports.
 * Specification section 2.
 *
 * A shift is one date and one shift for the whole factory; the lines that ran hang
 * underneath it.
 */

/**
 * `Correcting` is a shift reopened to fix its record while another one is running.
 * It takes edits but no production (specification section 2).
 */
export type ShiftReportStatus = 'Open' | 'Closed' | 'Correcting';

export interface ShiftWorkerDto {
  /** One of the two: a system user, or a staff member with no account (section 19.19). */
  userId: number | null;
  staffMemberId: number | null;
  /** Empty for a staff member who has no number. */
  employeeNumber: string;
  fullName: string;
  /**
   * The jobs they did on this shift — a list, because one man commonly does two.
   * Not the same as the roles they hold.
   */
  roleInShiftIds: number[];
  roleInShiftNames: string[];
  isTrainee: boolean;
}

export interface SaveShiftWorker {
  /** One of the two: a system user, or a staff member with no account (section 19.19). */
  userId: number | null;
  staffMemberId: number | null;
  roleInShiftIds: number[];
  isTrainee: boolean;
}

/** What the extruder was set to on a shift (section 19.74). */
export interface ExtruderSettingsDto {
  pressure: number | null;
  averageHeat: number | null;
  speed: number | null;
  tensionSpeed: number | null;
}

export interface ShiftLineDto {
  id: number;
  productionLineId: number;
  productionLineName: string;
  /**
   * From the line itself: true only for the thermo, and it decides whether the screen
   * shows the machine settings at all.
   */
  recordsMachineSettings: boolean;
  /**
   * What the line does. The server refuses the wrong line anyway, but a screen that
   * offers only the lines that can do the job never puts the man in that position.
   */
  makesRolls: boolean;
  formsBags: boolean;
  takesRawMaterial: boolean;
  recycles: boolean;
  /**
   * The job the line's operator must hold — ExtruderOperator, ThermoOperator,
   * RecyclerOperator — so the picker offers only people who hold it.
   */
  operatorRole: string | null;
  /** Chosen by the supervisor. Only this person fills in the line. */
  operatorUserId: number | null;
  operatorName: string | null;
  /** "HH:mm" */
  productionStartTime: string | null;
  productionEndTime: string | null;
  downtimeHours: number | null;
  /** Worked out by the server, so the screen shows what the reports will show. */
  actualProductionHours: number | null;
  machineSpeed: number | null;
  feedDistanceMm: number | null;
  cycleTimeSeconds: number | null;
  /** The operator's own notes for this line. */
  notes: string | null;
  /** The extruder only: this shift started the roll numbers again at 01 (19.16). */
  isStartingShift: boolean;
  workers: ShiftWorkerDto[];
  /**
   * When the operator marked the line done — every figure of the shift in (section
   * 19.45). Null until then, or after it was taken back.
   */
  doneAt: string | null;
  doneByName: string | null;
  /** Null on a line that makes no rolls. */
  extruderSettings: ExtruderSettingsDto | null;
  /** The line makes rolls and its settings are not all in: no roll can be logged yet. */
  needsExtruderSettings: boolean;
}

export interface UpdateShiftLine {
  productionStartTime: string | null;
  productionEndTime: string | null;
  downtimeHours: number | null;
  machineSpeed: number | null;
  feedDistanceMm: number | null;
  cycleTimeSeconds: number | null;
  workers: SaveShiftWorker[];
  notes: string | null;
  /** Null on a line that makes no rolls. One left null keeps what it was. */
  extruderSettings: ExtruderSettingsDto | null;
}

export interface ShiftReportSummaryDto {
  id: number;
  /** "yyyy-MM-dd" — a plain date, never a moment in time. */
  productionDate: string;
  shiftId: number;
  shiftName: string;
  status: ShiftReportStatus;
  isOpen: boolean;
  /**
   * Its record may still be changed. True while it is running, and also while it is
   * being corrected after a reopen — a correcting shift takes edits but no production.
   */
  canEdit: boolean;
  supervisorName: string | null;
  lineNames: string[];
  lineCount: number;
  workerCount: number;
  electricityUsed: number | null;
  openedAt: string;
  closedAt: string | null;
}

export interface ShiftReportDto {
  id: number;
  productionDate: string;
  shiftId: number;
  shiftName: string;
  status: ShiftReportStatus;
  isOpen: boolean;
  /**
   * Its record may still be changed. True while it is running, and also while it is
   * being corrected after a reopen — a correcting shift takes edits but no production.
   */
  canEdit: boolean;
  supervisorUserId: number | null;
  supervisorName: string | null;
  /** One meter for the whole building, so it is read once per shift. */
  electricityStartMeter: number | null;
  electricityEndMeter: number | null;
  electricityUsed: number | null;
  /** Who entered each reading last, and when — shown to every operator. */
  electricityStartRecordedBy: string | null;
  electricityStartRecordedAt: string | null;
  electricityEndRecordedBy: string | null;
  electricityEndRecordedAt: string | null;
  notes: string | null;
  openedByName: string;
  openedAt: string;
  closedByName: string | null;
  closedAt: string | null;
  lines: ShiftLineDto[];
}

export interface OpenShiftReport {
  productionDate: string;
  shiftId: number;
  supervisorUserId: number | null;
  productionLineIds: number[];
  /** The extruder's starting shift: opening it puts the roll numbers back to 01. */
  extruderStartingShift: boolean;
}

export const shiftReportsApi = {
  /**
   * The Shifts screen's list, one page at a time, newest first (section 19.41). The
   * pickers that choose a shift keep using `list`.
   */
  page: (
    productionLineId: number | undefined,
    openOnly: boolean,
    after: string | null,
  ): Promise<Page<ShiftReportSummaryDto>> =>
    apiRequest<Page<ShiftReportSummaryDto>>(
      `/api/shift-reports/paged?${pageQuery({ productionLineId, openOnly }, after)}`,
    ),

  list: (
    productionLineId?: number,
    openOnly = false,
  ): Promise<ShiftReportSummaryDto[]> => {
    const query = new URLSearchParams();
    if (productionLineId !== undefined) {
      query.set('productionLineId', String(productionLineId));
    }
    if (openOnly) {
      query.set('openOnly', 'true');
    }
    const suffix = query.size === 0 ? '' : `?${query.toString()}`;
    return apiRequest<ShiftReportSummaryDto[]>(`/api/shift-reports${suffix}`);
  },

  get: (id: number): Promise<ShiftReportDto> =>
    apiRequest<ShiftReportDto>(`/api/shift-reports/${String(id)}`),

  open: (body: OpenShiftReport): Promise<ShiftReportDto> =>
    apiRequest<ShiftReportDto>('/api/shift-reports', { method: 'POST', body }),

  update: (
    id: number,
    body: {
      supervisorUserId: number | null;
      electricityStartMeter: number | null;
      electricityEndMeter: number | null;
      notes: string | null;
    },
  ): Promise<ShiftReportDto> =>
    apiRequest<ShiftReportDto>(`/api/shift-reports/${String(id)}`, {
      method: 'PUT',
      body,
    }),

  /** Adds a line that started after the shift was opened. */
  addLine: (id: number, productionLineId: number): Promise<ShiftReportDto> =>
    apiRequest<ShiftReportDto>(`/api/shift-reports/${String(id)}/lines`, {
      method: 'POST',
      body: { productionLineId },
    }),

  /**
   * The line's operator says every figure of the shift is in for his line, or takes it
   * back (section 19.45). The supervisor and the administrator can do it for him.
   */
  setLineDone: (id: number, lineId: number, done: boolean): Promise<ShiftReportDto> =>
    apiRequest<ShiftReportDto>(
      `/api/shift-reports/${String(id)}/lines/${String(lineId)}/done`,
      { method: 'PUT', body: { done } },
    ),

  updateLine: (
    id: number,
    lineId: number,
    body: UpdateShiftLine,
  ): Promise<ShiftReportDto> =>
    apiRequest<ShiftReportDto>(
      `/api/shift-reports/${String(id)}/lines/${String(lineId)}`,
      { method: 'PUT', body },
    ),

  /** The supervisor puts an operator on a line, or takes him off with null. */
  setLineOperator: (
    id: number,
    lineId: number,
    operatorUserId: number | null,
  ): Promise<ShiftReportDto> =>
    apiRequest<ShiftReportDto>(
      `/api/shift-reports/${String(id)}/lines/${String(lineId)}/operator`,
      { method: 'PUT', body: { operatorUserId } },
    ),

  /** The factory's one meter. Any operator on the shift may enter it. */
  recordElectricity: (
    id: number,
    body: { electricityStartMeter: number | null; electricityEndMeter: number | null },
  ): Promise<ShiftReportDto> =>
    apiRequest<ShiftReportDto>(`/api/shift-reports/${String(id)}/electricity`, {
      method: 'PUT',
      body,
    }),

  removeLine: (id: number, lineId: number): Promise<ShiftReportDto> =>
    apiRequest<ShiftReportDto>(
      `/api/shift-reports/${String(id)}/lines/${String(lineId)}`,
      { method: 'DELETE' },
    ),

  /** Ends the shift and every line on it. */
  close: (id: number): Promise<ShiftReportDto> =>
    apiRequest<ShiftReportDto>(`/api/shift-reports/${String(id)}/close`, {
      method: 'POST',
      body: {},
    }),

  /**
   * The extruder's starting-shift mark, changed while the shift is worked. The shift's
   * rolls are numbered again to match and their new labels queued (section 19.56).
   */
  setStartingShift: (id: number, isStartingShift: boolean): Promise<ShiftReportDto> =>
    apiRequest<ShiftReportDto>(`/api/shift-reports/${String(id)}/starting-shift`, {
      method: 'PUT',
      body: { isStartingShift },
    }),

  /** Administrator only, and the reason is kept on the record. */
  reopen: (id: number, reason: string): Promise<ShiftReportDto> =>
    apiRequest<ShiftReportDto>(`/api/shift-reports/${String(id)}/reopen`, {
      method: 'POST',
      body: { reason },
    }),

  remove: (id: number): Promise<undefined> =>
    apiRequest<undefined>(`/api/shift-reports/${String(id)}`, { method: 'DELETE' }),
};
