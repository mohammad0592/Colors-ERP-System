import { apiRequest } from '../../lib/apiClient';
import type { TranslationKey } from '../../lib/i18n/en';
import type { QualityFailure } from '../thermo/api';

/**
 * Quality Control, mirroring Colors.Application.Features.Quality.
 * Specification section 19.46.
 */

export type SampleGrade = 'Bad' | 'Acceptable' | 'Good';
export type SampleColour = 'PureColor' | 'MixColor';

export interface QualitySampleDto {
  id: number;
  sampleNumber: number;
  /** One piece, in grams. */
  pieceWeight: number;
  /** The range the sample was judged by, kept with it. */
  minPieceWeight: number;
  maxPieceWeight: number;
  cut: SampleGrade;
  solid: SampleGrade;
  colour: SampleColour;
  passed: boolean;
  /** What failed it; empty when it passed. */
  failures: QualityFailure[];
  notes: string | null;
  takenByName: string;
  takenAt: string;
}

export interface QualityRunDto {
  runId: number;
  rollCode: string;
  rollBarcode: string;
  colorName: string;
  productId: number | null;
  productName: string | null;
  /** The product's range now; null when it has none and no sample can be judged. */
  minPieceWeight: number | null;
  maxPieceWeight: number | null;
  productionLineName: string;
  shiftName: string;
  productionDate: string;
  startedAt: string;
  finishedAt: string | null;
  /** Still in the machine: samples can be taken. */
  inMachine: boolean;
  /** Its latest sample failed. */
  hasWarning: boolean;
  samples: QualitySampleDto[];
}

export interface QualityBoardDto {
  inMachine: QualityRunDto[];
  finished: QualityRunDto[];
}

export interface QualityRangeDto {
  productId: number;
  productName: string;
  arabicName: string | null;
  isActive: boolean;
  minPieceWeight: number | null;
  maxPieceWeight: number | null;
}

export interface TakeSample {
  pieceWeight: number;
  cut: SampleGrade;
  solid: SampleGrade;
  colour: SampleColour;
  notes: string | null;
}

export const qualityApi = {
  board: (): Promise<QualityBoardDto> =>
    apiRequest<QualityBoardDto>('/api/quality/board'),

  takeSample: (runId: number, body: TakeSample): Promise<QualityRunDto> =>
    apiRequest<QualityRunDto>(`/api/quality/runs/${String(runId)}/samples`, {
      method: 'POST',
      body,
    }),

  ranges: (): Promise<QualityRangeDto[]> =>
    apiRequest<QualityRangeDto[]>('/api/quality/ranges'),

  saveRange: (
    productId: number,
    minPieceWeight: number | null,
    maxPieceWeight: number | null,
  ): Promise<QualityRangeDto> =>
    apiRequest<QualityRangeDto>(`/api/quality/ranges/${String(productId)}`, {
      method: 'PUT',
      body: { minPieceWeight, maxPieceWeight },
    }),
};

/** The words for each choice and each failure, in one place for every screen. */
export const gradeKeys: Record<SampleGrade, TranslationKey> = {
  Bad: 'quality.grade.bad',
  Acceptable: 'quality.grade.acceptable',
  Good: 'quality.grade.good',
};

export const colourKeys: Record<SampleColour, TranslationKey> = {
  PureColor: 'quality.colour.pure',
  MixColor: 'quality.colour.mix',
};

export const failureKeys: Record<QualityFailure, TranslationKey> = {
  weight: 'quality.failed.weight',
  cut: 'quality.failed.cut',
  solid: 'quality.failed.solid',
  colour: 'quality.failed.colour',
};

/**
 * The rule of section 19.46, as the server applies it: the weight in its range, cut and
 * solid not Bad, the colour pure. Used only to show the verdict while the form is filled
 * in; the server judges the sample that is saved.
 */
export function failuresOf(
  weight: number,
  min: number,
  max: number,
  cut: SampleGrade,
  solid: SampleGrade,
  colour: SampleColour,
): QualityFailure[] {
  const failures: QualityFailure[] = [];
  if (weight < min || weight > max) failures.push('weight');
  if (cut === 'Bad') failures.push('cut');
  if (solid === 'Bad') failures.push('solid');
  if (colour !== 'PureColor') failures.push('colour');
  return failures;
}
