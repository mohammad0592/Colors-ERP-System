import { apiRequest } from '../../lib/apiClient';
import type { EntryMethod } from '../../lib/barcodeScanner';

/**
 * Line 2 — thermoforming, mirroring Colors.Application.Features.Thermo.
 * Specification section 9.
 */

export type ProducedBagStatus = 'Available' | 'Assigned' | 'Defective';

export interface ThermoRunSummaryDto {
  id: number;
  rollId: number;
  rollCode: string;
  rollBarcode: string;
  colorName: string;
  recipeNumber: number;
  recipeFamilyName: string;
  isAbsorbent: boolean;
  shiftLineId: number;
  productionLineName: string;
  shiftName: string;
  productionDate: string;
  operatorName: string;
  startedAt: string;
  finishedAt: string | null;
  /** Worked out from the two timestamps, never stored. */
  totalTimeMinutes: number | null;
  isFinished: boolean;
  needsTest: boolean;
  productName: string | null;
  bagCount: number | null;
  pieceCount: number | null;
  /** What the roll weighed. Null until it has been tested. */
  rollWeight: number | null;
  /**
   * What this run threw away: roll weight less the weight of the plates it made.
   * Calculated, never stored, and null until the roll is weighed and the run counted.
   *
   * Its share of the roll is the thermoforming waste — a different figure from the
   * recycler's loss, which is a share of the scrap that went into the grinder.
   */
  scrapWeight: number | null;
  /** Taken out before it was finished, and why (section 19.23). */
  leftUnfinished: boolean;
  unfinishedReason: string | null;
  /**
   * Quality Control's latest sample of this roll failed (section 19.46): what failed it,
   * until a later sample passes. Null when there is nothing to fix.
   */
  qualityWarning: QualityWarningDto | null;
}

/** What failed a roll's latest quality sample: weight, cut, solid, colour. */
export interface QualityWarningDto {
  sampleNumber: number;
  failures: QualityFailure[];
  takenAt: string;
}

export type QualityFailure = 'weight' | 'cut' | 'solid' | 'colour';

export interface ThermoTestReportDto {
  id: number;
  productId: number;
  productName: string;
  bagCount: number;
  /** Bags × the product's pieces per bag, frozen at save. */
  pieceCount: number;
  pieceWeight: number;
  bagWeight: number;
  absorbentPercentage: number;
  testedByName: string;
  testedAt: string;
  notes: string | null;
  /** The last correction of the counts, if there was one (section 19.27). */
  correctedAt: string | null;
  correctedByName: string | null;
  correctionReason: string | null;
  /**
   * When the last entry, made after the roll came out, closed the count. Null while bags
   * may still be added (section 19.35).
   */
  countClosedAt: string | null;
  countClosedByName: string | null;
  /** Each entry of bags, oldest first. */
  additions: ThermoBagAdditionDto[] | null;
}

/** One entry of bags against a run (section 19.35). */
export interface ThermoBagAdditionDto {
  bagCount: number;
  addedAt: string;
  addedByName: string;
  /** Entered after the roll came out — the last entry. */
  afterRunEnded: boolean;
}

/** The roll's own measurements, shown read-only — never asked for again. */
export interface RollReadingsDto {
  weight: number;
  length: number;
  plateWeight: number;
  averageThickness: number;
}

export interface ProducedBagDto {
  id: number;
  barcode: string;
  colorName: string;
  productName: string;
  weight: number;
  pieceCount: number;
  status: ProducedBagStatus;
  createdAt: string;
}

export interface ThermoRunDto {
  id: number;
  rollId: number;
  rollCode: string;
  rollBarcode: string;
  colorId: number;
  colorName: string;
  recipeNumber: number;
  recipeFamilyName: string;
  isAbsorbent: boolean;
  shiftLineId: number;
  productionLineName: string;
  shiftName: string;
  productionDate: string;
  /** What the roll was made for, so what its bags will be. */
  productName: string | null;
  operatorName: string;
  startedAt: string;
  finishedAt: string | null;
  totalTimeMinutes: number | null;
  notes: string | null;
  rollReadings: RollReadingsDto | null;
  testReport: ThermoTestReportDto | null;
  /** Roll weight less the weight of the plates it made. Calculated, never stored. */
  scrapWeight: number | null;
  bags: ProducedBagDto[];
  /** Taken out before it was finished, and why (section 19.23). */
  leftUnfinished: boolean;
  unfinishedReason: string | null;
}

export interface AvailableRollDto {
  id: number;
  rollCode: string;
  barcode: string;
  colorName: string;
  recipeNumber: number;
  recipeFamilyName: string;
  isAbsorbent: boolean;
  productionDate: string;
  weight: number | null;
  length: number | null;
  /**
   * What it is formed into. Null until it goes in, and the start dialog asks; set only on
   * rolls logged when the extruder still asked (section 19.17).
   */
  productId: number | null;
  productName: string | null;
  /** So the start dialog offers only the products this recipe makes. */
  recipeFamilyId: number;
  /** Taken out of the thermo unfinished before, and going in again (section 19.23). */
  notCompleted: boolean;
  /** The factory's general code for the kind of roll (section 19.55). */
  generalCode: string | null;
}

/** The product the thermo is making on one line of the shift (section 19.49). */
export interface ThermoLineProductDto {
  shiftLineId: number;
  /** Null until somebody sets it: every shift starts with nothing set. */
  productId: number | null;
  productName: string | null;
  /** Newest first, so a mould change in the middle of the shift is on record. */
  changes: ThermoProductChangeDto[];
}

export interface ThermoProductChangeDto {
  productId: number;
  productName: string;
  setByName: string;
  setAt: string;
}

export const thermoApi = {
  /** The product the thermo is making on this line of the shift, and its history. */
  lineProduct: (shiftLineId: number): Promise<ThermoLineProductDto> =>
    apiRequest<ThermoLineProductDto>(`/api/thermo/lines/${String(shiftLineId)}/product`),

  /** Sets it: every roll put in after takes it. */
  setLineProduct: (
    shiftLineId: number,
    productId: number,
  ): Promise<ThermoLineProductDto> =>
    apiRequest<ThermoLineProductDto>(`/api/thermo/lines/${String(shiftLineId)}/product`, {
      method: 'PUT',
      body: { productId },
    }),

  /** `currentShiftOnly` is the line screen's view (specification section 19.6). */
  runs: (openOnly = false, currentShiftOnly = false): Promise<ThermoRunSummaryDto[]> =>
    apiRequest<ThermoRunSummaryDto[]>(
      `/api/thermo/runs?openOnly=${String(openOnly)}` +
        `&currentShiftOnly=${String(currentShiftOnly)}`,
    ),

  run: (id: number): Promise<ThermoRunDto> =>
    apiRequest<ThermoRunDto>(`/api/thermo/runs/${String(id)}`),

  availableRolls: (): Promise<AvailableRollDto[]> =>
    apiRequest<AvailableRollDto[]>('/api/thermo/available-rolls'),

  /** Scan a roll to start. Everything else is inherited from it. */
  startRun: (
    body: {
      rollBarcode: string | null;
      rollId: number | null;
      shiftLineId: number;
      startedAt: string | null;
      notes: string | null;
    },
    entry?: EntryMethod,
  ): Promise<ThermoRunDto> =>
    apiRequest<ThermoRunDto>('/api/thermo/runs', {
      method: 'POST',
      body,
      ...(entry === undefined ? {} : { entry }),
    }),

  /**
   * Takes the roll out before it is finished, with the reason (section 19.23). It goes
   * back to stock as Not completed; what it made so far is counted next.
   */
  /**
   * Corrects saved counts (section 19.27). A higher bag count makes the missing bags; a
   * lower one cancels extra bags that are not on a pallet.
   */
  correctTest: (
    runId: number,
    body: {
      bagCount: number;
      pieceWeight: number;
      bagWeight: number;
      absorbentPercentage: number;
      notes: string | null;
      reason: string;
    },
  ): Promise<ThermoRunDto> =>
    apiRequest<ThermoRunDto>(`/api/thermo/runs/${String(runId)}/test/correct`, {
      method: 'POST',
      body: { ...body, utcOffsetMinutes: -new Date().getTimezoneOffset() },
    }),

  /** Takes back a run started with the wrong roll, while it is in the machine (19.27). */
  undoStart: (runId: number, reason: string): Promise<boolean> =>
    apiRequest<boolean>(`/api/thermo/runs/${String(runId)}/undo-start`, {
      method: 'POST',
      body: { reason },
    }),

  /** Marks a bag not on a pallet defective (section 19.27). */
  markBagDefective: (bagId: number, reason: string): Promise<ProducedBagDto> =>
    apiRequest<ProducedBagDto>(`/api/thermo/bags/${String(bagId)}/defective`, {
      method: 'POST',
      body: { reason },
    }),

  leaveUnfinished: (id: number, reason: string): Promise<ThermoRunDto> =>
    apiRequest<ThermoRunDto>(`/api/thermo/runs/${String(id)}/unfinished`, {
      method: 'POST',
      body: { reason },
    }),

  finishRun: (id: number, finishedAt: string | null): Promise<ThermoRunDto> =>
    apiRequest<ThermoRunDto>(`/api/thermo/runs/${String(id)}/finish`, {
      method: 'POST',
      body: { finishedAt },
    }),

  /**
   * Saving the counts creates the bags and prints their labels.
   *
   * The tablet's time zone goes with it: each bag's code carries the date and time on the
   * factory's clock, and its number starts again at the factory's midnight (section
   * 19.25). The server keeps time in UTC and cannot tell which zone the factory is in.
   */
  saveTest: (
    runId: number,
    // The weights and the note go with the first entry only; later ones are counts.
    body: {
      bagCount: number;
      pieceWeight: number | null;
      bagWeight: number | null;
      absorbentPercentage: number | null;
      notes: string | null;
    },
  ): Promise<ThermoRunDto> =>
    apiRequest<ThermoRunDto>(`/api/thermo/runs/${String(runId)}/test`, {
      method: 'POST',
      body: { ...body, utcOffsetMinutes: -new Date().getTimezoneOffset() },
    }),
};
