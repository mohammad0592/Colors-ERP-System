import { apiDownload, apiRequest } from '../../lib/apiClient';
import type { RollStatus } from '../production/api';
import type { QualityRunDto } from '../quality/api';
import type { ExtruderSettingsDto } from '../shifts/api';

/**
 * Reports, mirroring Colors.Application.Features.Reports.
 * Specification section 13.
 *
 * Every figure here is read from records that already exist. Nothing is stored, so a
 * report cannot disagree with the data underneath it.
 */

export interface ShiftProductLineDto {
  productId: number;
  productName: string;
  rollsUsed: number;
  rollWeightUsed: number;
  bagCount: number;
  pieceCount: number;
  /** Pieces × each roll's own measured plate weight, never one shared figure. */
  productWeight: number;
  lossWeight: number;
  lossPercentage: number | null;
}

export interface ShiftSummaryReportDto {
  shiftReportId: number;
  productionDate: string;
  shiftName: string;
  status: string;
  supervisorName: string | null;
  electricityUsed: number | null;
  rollsProduced: number;
  rollWeightProduced: number;
  rollsFormed: number;
  rollWeightUsed: number;
  bagCount: number;
  pieceCount: number;
  productWeight: number;
  lossWeight: number;
  lossPercentage: number | null;
  palletsBuilt: number;
  palletsCompleted: number;
  recycledMaterialProduced: number;
  products: ShiftProductLineDto[];
}

/** One roll formed on the shift — a row of the thermoforming form. */
export interface ThermoReportRollDto {
  rollCode: string;
  colorName: string;
  rollWeight: number | null;
  rollLength: number | null;
  averageThickness: number | null;
  totalTimeMinutes: number | null;
  productName: string | null;
  piecesPerBag: number | null;
  /** Null until the bags have been counted. */
  bagCount: number | null;
  pieceCount: number | null;
  /** Grams, as weighed. */
  pieceWeight: number | null;
  bagWeight: number | null;
  isAbsorbent: boolean;
  absorbentPercentage: number | null;
  /** The share of recycled material in the roll's recipe, 0–100. */
  recycledPercentage: number | null;
  /** The shift the roll was made on at the extruder. */
  rollShiftName: string;
  scrapWeight: number | null;
  /** Taken out unfinished, and why. Its weight is given on the run that finishes it. */
  leftUnfinished: boolean;
  unfinishedReason: string | null;
  /** Finished a roll that had been taken out unfinished before — worked twice. */
  workedBefore: boolean;
  /** Still in the machine at the end of this shift, or now (section 19.51). */
  stillForming: boolean;
  /** Carried over from the shift before, or on to the next — "A · 07/09/2026". */
  carriedFromShift: string | null;
  carriedToShift: string | null;
  /** The roll's whole count, when it formed across shifts; bags above are this shift's. */
  runBagCount: number | null;
}

export interface ThermoReportProductDto {
  productName: string;
  productCode: string;
  rollWeight: number;
  pieceCount: number;
  productWeight: number;
  scrapWeight: number;
  scrapPercentage: number | null;
}

export interface ThermoReportPalletDto {
  palletNumber: number;
  status: string;
  bagCount: number;
  piecesPerBag: number | null;
  pieceCount: number | null;
  productName: string | null;
  colorName: string | null;
  rollCodes: string[];
  /** Its code — its name everywhere (section 19.42). The number is never shown. */
  barcode: string;
  /** The bags put on it during this shift; bagCount is everything on it (19.51). */
  bagsThisShift: number;
  piecesThisShift: number | null;
  /** Started on an earlier shift, or carried on into the next. */
  carriedFromShift: string | null;
  carriedToShift: string | null;
  /** Still being built when this shift ended. */
  stillBeingBuilt: boolean;
  /** Closed short of full (section 19.21), by whom and when. */
  closedNotFull: boolean;
  closedByName: string | null;
  closedAt: string | null;
}

/** Packing Inventory Manager - P issued the line on the shift (section 19.38). */
export interface ThermoReportPackagingDto {
  materialName: string;
  unitSymbol: string;
  issued: number;
  returned: number;
  /** Issued less returned. */
  used: number;
  /** The count and the weight, out, back and used (section 19.39). Null where not given. */
  issuedCount: number | null;
  returnedCount: number | null;
  usedCount: number | null;
  issuedWeight: number | null;
  returnedWeight: number | null;
  usedWeight: number | null;
}

/** Raw material Inventory Manager - R issued the extruder on the shift (section 19.38). */
export interface ExtruderReportIssuedDto {
  materialCode: string;
  materialName: string;
  unitSymbol: string;
  issued: number;
  returned: number;
  /** Issued less returned. */
  used: number;
}

/** The thermoforming line's report for one shift (specification section 13). */
/** One roll made on the shift, with everything recorded against it (section 13.1). */
export interface ExtruderReportRollDto {
  rollNumber: number;
  rollCode: string;
  /** The out time, as a moment; shown in the tablet's own time. */
  producedAt: string;
  batchNumber: number;
  recipeNumber: number;
  recipeFamilyName: string;
  isAbsorbent: boolean;
  /** What it was formed into, once the thermo has named it (section 19.17). */
  productName: string | null;
  colorName: string;
  status: RollStatus;
  /** Each null until it is taken. */
  weight: number | null;
  length: number | null;
  plateWeight: number | null;
  thicknessRs: number | null;
  thicknessRm: number | null;
  thicknessLm: number | null;
  thicknessLs: number | null;
  averageThickness: number | null;
  minThickness: number | null;
  maxThickness: number | null;
  /** The verdict kept when it was tested. Null where the product has no range. */
  thicknessInSpec: boolean | null;
  absorbencyDryWeight: number | null;
  absorbencyWetWeight: number | null;
  absorbencyPercentage: number | null;
  testComplete: boolean;
  producedByName: string;
  measuredByName: string | null;
  testedByName: string | null;
  /** The thermo shift that formed it, once it has gone in. */
  formedOnDate: string | null;
  formedOnShiftName: string | null;
  notes: string | null;
  testNotes: string | null;
}

export interface ExtruderReportRecipeDto {
  /** "3 — Absorbent": the roll's type (section 19.17). */
  recipeName: string;
  rollCount: number;
  /** Measured rolls only. */
  totalWeight: number;
  totalLength: number;
  averageThickness: number | null;
  outOfSpecCount: number;
}

/** How the machine was set for a stretch of the shift, and the rolls made that way. */
export interface ExtruderReportSetupDto extends ExtruderSettingsDto {
  setAt: string;
  recipeNumber: number;
  recipeFamilyName: string;
  presetName: string;
  rollNumbers: number[];
}

/** The extruder's report for one shift: every roll made on it (section 13.1). */
export interface ExtruderShiftReportDto {
  shiftReportId: number;
  productionDate: string;
  shiftName: string;
  status: string;
  lineName: string;
  operatorName: string | null;
  operatorEmployeeNumber: string | null;
  productionStartTime: string | null;
  productionEndTime: string | null;
  downtimeHours: number | null;
  actualProductionHours: number | null;
  workers: string[];
  trainees: string[];
  notes: string | null;
  batchNumbers: number[];
  rolls: ExtruderReportRollDto[];
  rollCount: number;
  measuredCount: number;
  testedCount: number;
  /** Measured and tested: free for the thermo, or already in it. */
  readyCount: number;
  outOfSpecCount: number;
  totalWeight: number;
  totalLength: number;
  recipes: ExtruderReportRecipeDto[];
  rawIssued: ExtruderReportIssuedDto[] | null;
  /** What the machine was set to, on a shift worked before presets (section 19.74). */
  settings: ExtruderSettingsDto | null;
  /** Each recipe and preset it ran, in the order they were set (section 19.80). */
  setups: ExtruderReportSetupDto[] | null;
}

export interface ThermoShiftReportDto {
  shiftReportId: number;
  productionDate: string;
  shiftName: string;
  status: string;
  lineName: string;
  operatorName: string | null;
  operatorEmployeeNumber: string | null;
  electricityStartMeter: number | null;
  electricityEndMeter: number | null;
  electricityUsed: number | null;
  cycleTimeSeconds: number | null;
  feedDistanceMm: number | null;
  machineSpeed: number | null;
  productionStartTime: string | null;
  productionEndTime: string | null;
  downtimeHours: number | null;
  actualProductionHours: number | null;
  workers: string[];
  trainees: string[];
  notes: string | null;
  rolls: ThermoReportRollDto[];
  totalRollWeight: number;
  totalBagCount: number;
  totalPieceCount: number;
  products: ThermoReportProductDto[];
  pallets: ThermoReportPalletDto[];
  /** False while Inventory Manager - P has issued the line no packing this shift. */
  packingIssued: boolean;
  packaging: ThermoReportPackagingDto[];
}

/** Samples taken, and how many passed — for a shift, or one product on it. */
export interface QualityTotalsDto {
  productName: string | null;
  samples: number;
  passed: number;
  failed: number;
  /** Passed as a share of samples, 0–100. Null when nothing was sampled. */
  passRate: number | null;
}

/** The Quality Control report for one shift (section 19.67). */
export interface QualityShiftReportDto {
  shiftReportId: number;
  productionDate: string;
  shiftName: string;
  status: string;
  totals: QualityTotalsDto;
  products: QualityTotalsDto[];
  /** Each roll with only the samples taken on this shift. */
  rolls: QualityRunDto[];
}

/** One container of recycled material filled on the shift. */
export interface RecycleReportContainerDto {
  /** Empty on a record from before containers had codes (section 19.48). */
  code: string;
  colorName: string | null;
  weight: number;
  /** What is still in it today. Null on a record from before containers. */
  remainingWeight: number | null;
  recordedAt: string;
  recordedByName: string;
  notes: string | null;
}

/** The recycler's report for one shift (section 19.68). */
export interface RecycleShiftReportDto {
  shiftReportId: number;
  productionDate: string;
  shiftName: string;
  status: string;
  lineName: string;
  operatorName: string | null;
  operatorEmployeeNumber: string | null;
  productionStartTime: string | null;
  productionEndTime: string | null;
  downtimeHours: number | null;
  actualProductionHours: number | null;
  workers: string[];
  trainees: string[];
  notes: string | null;
  containers: RecycleReportContainerDto[];
  totalWeight: number;
  colours: { colorName: string | null; containers: number; weight: number }[];
}

export type MonthlyKind = 'Roll' | 'Bag' | 'Pallet';

/** What to show of a month. Null is everything. */
export interface MonthlyFilter {
  /** "2026-12". */
  month: string;
  kind: MonthlyKind | null;
  typeId: number | null;
  colorId: number | null;
}

/** One general code, and everything made under it in the month. */
export interface MonthlyReportRowDto {
  /** Null for a kind of roll with no code on the factory's list. */
  code: string | null;
  /** Null for a roll. */
  productName: string | null;
  typeName: string;
  /** More than one where a code covers several colours. */
  colorName: string;
  count: number;
  weight: number;
  /** Rolls only: counted, but with no weight yet. */
  unweighed: number;
  /** Bags only: the plates in them, each with the number it was packed with. */
  plates: number | null;
}

export interface MonthlyReportSectionDto {
  kind: MonthlyKind;
  rows: MonthlyReportRowDto[];
  totalCount: number;
  totalWeight: number;
  totalUnweighed: number;
  totalPlates: number | null;
}

/** What was made in a month, by general code and weight (section 19.69). */
export interface MonthlyReportDto {
  /** The first day of the month. */
  month: string;
  sections: MonthlyReportSectionDto[];
  colours: { id: number; name: string }[];
  types: { id: number; name: string }[];
}

/** The tables of a stocktake's report. */
export type StocktakePart = 'TakenOut' | 'Stayed' | 'NotInStock';

/** What to show of a stocktake. Null is everything. */
export interface StocktakeReportFilter {
  part: StocktakePart | null;
  typeId: number | null;
  colorId: number | null;
}

export interface StocktakeReportRollDto {
  rollCode: string;
  generalCode: string | null;
  recipeNumber: number;
  typeName: string;
  colorName: string;
  productionDate: string;
  shiftName: string;
  weight: number | null;
  length: number | null;
  plateWeight: number | null;
  averageThickness: number | null;
  absorbencyPercentage: number | null;
  /** NotCounted: in stock, not scanned, and left as it was by whoever applied the count. */
  result: 'Counted' | 'PutBack' | 'NotCounted' | 'TakenOut' | 'NotInStock';
  /** Where the system had it just before. PartUsed: out of the thermo unfinished. */
  was:
    | 'InStock'
    | 'PartUsed'
    | 'InThermo'
    | 'Formed'
    | 'WrittenOff'
    | 'Scrapped'
    | 'Cancelled';
  countedByName: string | null;
  countedAt: string | null;
  /** Today's, not the day's: a roll that stayed may have been formed since. */
  statusNow: RollStatus;
  notes: string | null;
}

export interface StocktakeAmountDto {
  rolls: number;
  weight: number;
  length: number;
  /** Counted, but with no weight yet. */
  unweighed: number;
}

export interface StocktakeReportSectionDto {
  part: StocktakePart;
  rolls: StocktakeReportRollDto[];
  total: StocktakeAmountDto;
}

/** One kind of roll through the stocktake. */
export interface StocktakeReportKindDto {
  code: string | null;
  typeName: string;
  colorName: string;
  before: StocktakeAmountDto;
  takenOut: StocktakeAmountDto;
  putBack: StocktakeAmountDto;
  stayed: StocktakeAmountDto;
}

/** What a stocktake did to the rolls (section 19.84). */
export interface StocktakeReportDto {
  stocktakeId: number;
  number: number;
  openedByName: string;
  openedAt: string;
  appliedByName: string;
  appliedAt: string;
  before: StocktakeAmountDto;
  takenOut: StocktakeAmountDto;
  putBack: StocktakeAmountDto;
  stayed: StocktakeAmountDto;
  /** Of those that stayed, the ones nobody scanned. */
  notCounted: number;
  sections: StocktakeReportSectionDto[];
  kinds: StocktakeReportKindDto[];
  colours: { id: number; name: string }[];
  types: { id: number; name: string }[];
}

/** The reports of one shift. The names are the server's. */
export type ShiftReportName = 'Extruder' | 'Thermo' | 'Recycle' | 'Quality';

/** Whether a report has been deported — entered into the accounting system (19.73). */
export interface DeportedMark {
  /** Until the shift is closed its figures can still change, so it cannot be deported. */
  isFinished: boolean;
  /** Null while it has not been deported. */
  deportedAt: string | null;
  deportedByName: string | null;
}

/** A shift the report's line worked. */
export interface ReportShiftDto extends DeportedMark {
  shiftReportId: number;
  /** "yyyy-MM-dd" */
  productionDate: string;
  shiftName: string;
}

/** A month the factory worked in. */
export interface ReportMonthDto extends DeportedMark {
  /** The first day of the month. */
  month: string;
}

/** An applied stocktake that counted the rolls. */
export interface ReportStocktakeDto extends DeportedMark {
  stocktakeId: number;
  number: number;
  appliedAt: string;
}

/** The browser's own clock, so the times in a file read as the factory's. */
const clock = (): string => `utcOffsetMinutes=${String(-new Date().getTimezoneOffset())}`;

function monthlyQuery(filter: MonthlyFilter): string {
  const query = new URLSearchParams({ month: filter.month });
  if (filter.kind !== null) query.set('kind', filter.kind);
  if (filter.typeId !== null) query.set('typeId', String(filter.typeId));
  if (filter.colorId !== null) query.set('colorId', String(filter.colorId));
  return query.toString();
}

function stocktakeQuery(filter: StocktakeReportFilter): string {
  const query = new URLSearchParams();
  if (filter.part !== null) query.set('part', filter.part);
  if (filter.typeId !== null) query.set('typeId', String(filter.typeId));
  if (filter.colorId !== null) query.set('colorId', String(filter.colorId));
  return query.toString();
}

export const reportsApi = {
  /** Only the shifts the report's line worked, newest first. */
  shifts: (report: ShiftReportName): Promise<ReportShiftDto[]> =>
    apiRequest<ReportShiftDto[]>(`/api/reports/shifts?report=${report}`),

  months: (): Promise<ReportMonthDto[]> =>
    apiRequest<ReportMonthDto[]>('/api/reports/months'),

  setShiftDeported: (
    report: ShiftReportName,
    shiftReportId: number,
    deported: boolean,
  ): Promise<ReportShiftDto> =>
    apiRequest<ReportShiftDto>(
      `/api/reports/shifts/${String(shiftReportId)}/deported?report=${report}`,
      { method: 'PUT', body: { deported } },
    ),

  /** `month` is "2026-12". */
  setMonthDeported: (month: string, deported: boolean): Promise<ReportMonthDto> =>
    apiRequest<ReportMonthDto>(`/api/reports/months/${month}/deported`, {
      method: 'PUT',
      body: { deported },
    }),

  stocktakes: (): Promise<ReportStocktakeDto[]> =>
    apiRequest<ReportStocktakeDto[]>('/api/reports/stocktakes'),

  setStocktakeDeported: (id: number, deported: boolean): Promise<ReportStocktakeDto> =>
    apiRequest<ReportStocktakeDto>(`/api/reports/stocktakes/${String(id)}/deported`, {
      method: 'PUT',
      body: { deported },
    }),

  stocktake: (id: number, filter: StocktakeReportFilter): Promise<StocktakeReportDto> =>
    apiRequest<StocktakeReportDto>(
      `/api/reports/stocktakes/${String(id)}?${stocktakeQuery(filter)}`,
    ),

  /** The same stocktake with the same filters. */
  stocktakeExcel: (
    report: StocktakeReportDto,
    filter: StocktakeReportFilter,
  ): Promise<void> =>
    apiDownload(
      `/api/reports/stocktakes/${String(report.stocktakeId)}/excel?${clock()}&${stocktakeQuery(filter)}`,
      `Stocktake ${String(report.number)} report.xlsx`,
    ),

  qualityShift: (shiftReportId: number): Promise<QualityShiftReportDto> =>
    apiRequest<QualityShiftReportDto>(
      `/api/reports/quality-shift/${String(shiftReportId)}`,
    ),

  thermoShift: (shiftReportId: number): Promise<ThermoShiftReportDto> =>
    apiRequest<ThermoShiftReportDto>(
      `/api/reports/thermo-shift/${String(shiftReportId)}`,
    ),

  /** The same report as the factory's Excel form, saved by the browser. */
  thermoShiftExcel: (report: ThermoShiftReportDto): Promise<void> =>
    apiDownload(
      `/api/reports/thermo-shift/${String(report.shiftReportId)}/excel` +
        `?utcOffsetMinutes=${String(-new Date().getTimezoneOffset())}`,
      `Thermo report ${report.productionDate} shift ${report.shiftName}.xlsx`,
    ),

  extruderShift: (shiftReportId: number): Promise<ExtruderShiftReportDto> =>
    apiRequest<ExtruderShiftReportDto>(
      `/api/reports/extruder-shift/${String(shiftReportId)}`,
    ),

  /**
   * The same report as an Excel file. The browser's own offset goes with it, so the out
   * times in the file read as the factory's clock — the server knows no time zone.
   */
  extruderShiftExcel: (report: ExtruderShiftReportDto): Promise<void> =>
    apiDownload(
      `/api/reports/extruder-shift/${String(report.shiftReportId)}/excel` +
        `?utcOffsetMinutes=${String(-new Date().getTimezoneOffset())}`,
      `Extruder report ${report.productionDate} shift ${report.shiftName}.xlsx`,
    ),

  qualityShiftExcel: (report: QualityShiftReportDto): Promise<void> =>
    apiDownload(
      `/api/reports/quality-shift/${String(report.shiftReportId)}/excel?${clock()}`,
      `Quality report ${report.productionDate} shift ${report.shiftName}.xlsx`,
    ),

  recycleShift: (shiftReportId: number): Promise<RecycleShiftReportDto> =>
    apiRequest<RecycleShiftReportDto>(
      `/api/reports/recycle-shift/${String(shiftReportId)}`,
    ),

  recycleShiftExcel: (report: RecycleShiftReportDto): Promise<void> =>
    apiDownload(
      `/api/reports/recycle-shift/${String(report.shiftReportId)}/excel?${clock()}`,
      `Recycle report ${report.productionDate} shift ${report.shiftName}.xlsx`,
    ),

  monthly: (filter: MonthlyFilter): Promise<MonthlyReportDto> =>
    apiRequest<MonthlyReportDto>(`/api/reports/monthly?${monthlyQuery(filter)}`),

  /** The same month with the same filters. */
  monthlyExcel: (filter: MonthlyFilter): Promise<void> =>
    apiDownload(
      `/api/reports/monthly/excel?${monthlyQuery(filter)}`,
      `Monthly report ${filter.month}.xlsx`,
    ),
};
