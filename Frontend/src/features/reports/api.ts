import { apiDownload, apiRequest } from '../../lib/apiClient';
import type { RollStatus } from '../production/api';
import type { QualityRunDto } from '../quality/api';

/**
 * Reports, mirroring Colors.Application.Features.Reports.
 * Specification section 13.
 *
 * Every figure here is read from records that already exist. Nothing is stored, so a
 * report cannot disagree with the data underneath it.
 */

export interface MaterialWasteLineDto {
  materialId: number;
  materialCode: string;
  materialName: string;
  unitSymbol: string;
  /** True for the polymer that forms the recipe's 100% base — GPPS and recycle. */
  isBaseResin: boolean;
  issued: number;
  returned: number;
  netUsed: number;
  /** The recipe's target for this material, or null where it names none. */
  targetPercentage: number | null;
  /** Target percentage of the resin actually used. Null where unknown. */
  required: number | null;
  /** Used less required. Positive means more went in than the recipe asks. */
  difference: number | null;
  differencePercentage: number | null;
}

export interface MaterialWasteReportDto {
  shiftReportId: number;
  productionDate: string;
  shiftName: string;
  status: string;
  recipeNumber: number | null;
  recipeFamilyName: string | null;
  recipeVersionNumber: number | null;
  /** More than one and there is no single requirement to compare against. */
  recipeCount: number;
  resinUsed: number;
  rollsProduced: number;
  rollWeightProduced: number;
  lines: MaterialWasteLineDto[];
}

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

export interface ConsumptionMaterialDto {
  materialId: number;
  materialCode: string;
  materialName: string;
  unitSymbol: string;
  issued: number;
  returned: number;
  netUsed: number;
  /** Used per kilogram of roll, so a long shift and a short one can be compared. */
  perKilogramOfRoll: number | null;
}

export interface ConsumptionGroupDto {
  label: string;
  shiftReportId: number | null;
  productionDate: string | null;
  shiftName: string | null;
  recipeNumber: number | null;
  recipeFamilyName: string | null;
  /** How many shifts are behind this row. Always 1 when grouped by shift. */
  shifts: number;
  rollsProduced: number;
  rollWeightProduced: number;
  totalUsed: number;
  materials: ConsumptionMaterialDto[];
}

export interface ConsumptionReportDto {
  from: string;
  to: string;
  groupedBy: string;
  groups: ConsumptionGroupDto[];
  /** Shifts left out of a by-recipe report because they ran more than one recipe. */
  mixedRecipeShifts: number;
}

export interface PalletProductLineDto {
  productId: number;
  productName: string;
  palletsCompleted: number;
  bags: number;
  pieces: number;
  weight: number;
  /** The product's own bags-per-pallet, for reading the bag count against. */
  bagsPerPallet: number;
}

export interface PalletProductionReportDto {
  from: string;
  to: string;
  palletsStarted: number;
  palletsCompleted: number;
  /** Started and given up on. Their wood went back, so they consumed nothing. */
  palletsCancelled: number;
  /** Started and still being filled — no product until the first bag lands. */
  palletsStillOpen: number;
  /** Closed with bags but not full, stored as they are (section 19.21). */
  palletsClosedNotFull: number;
  products: PalletProductLineDto[];
}

export interface RecycledShiftLineDto {
  shiftReportId: number;
  productionDate: string;
  shiftName: string;
  productionLineName: string;
  produced: number;
  recordedByName: string;
  notes: string | null;
}

export interface RecycledMaterialReportDto {
  from: string;
  to: string;
  materialName: string | null;
  totalProduced: number;
  /** How much the mixer took back out — the black recipes are all that consume it. */
  totalConsumed: number;
  /** Produced less consumed. Negative means the pile is being drawn down. */
  difference: number;
  /** What the store holds now, which no date range changes. */
  inStock: number;
  shifts: RecycledShiftLineDto[];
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

export const reportsApi = {
  materialWaste: (shiftReportId: number): Promise<MaterialWasteReportDto> =>
    apiRequest<MaterialWasteReportDto>(
      `/api/reports/material-waste/${String(shiftReportId)}`,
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

  shiftSummary: (shiftReportId: number): Promise<ShiftSummaryReportDto> =>
    apiRequest<ShiftSummaryReportDto>(
      `/api/reports/shift-summary/${String(shiftReportId)}`,
    ),

  consumption: (
    from: string,
    to: string,
    groupBy: 'Shift' | 'Recipe',
  ): Promise<ConsumptionReportDto> =>
    apiRequest<ConsumptionReportDto>(
      `/api/reports/consumption?from=${from}&to=${to}&groupBy=${groupBy}`,
    ),

  palletProduction: (from: string, to: string): Promise<PalletProductionReportDto> =>
    apiRequest<PalletProductionReportDto>(
      `/api/reports/pallet-production?from=${from}&to=${to}`,
    ),

  recycledMaterial: (from: string, to: string): Promise<RecycledMaterialReportDto> =>
    apiRequest<RecycledMaterialReportDto>(
      `/api/reports/recycled-material?from=${from}&to=${to}`,
    ),
};
