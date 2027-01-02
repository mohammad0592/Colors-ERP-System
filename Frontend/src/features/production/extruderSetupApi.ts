import { apiRequest } from '../../lib/apiClient';
import type { TranslationKey } from '../../lib/i18n/en';

/**
 * What the extruder is running, and the settings presets it is run with. Mirrors
 * Colors.Application.Features.Production.ExtruderSetupContracts. Specification section 19.80.
 */

export interface ExtruderPresetDto {
  id: number;
  recipeFamilyId: number;
  recipeFamilyName: string;
  name: string;
  pressure: number;
  averageHeat: number;
  speed: number;
  tensionSpeed: number;
}

export interface SaveExtruderPreset {
  recipeFamilyId: number;
  name: string;
  pressure: number | null;
  averageHeat: number | null;
  speed: number | null;
  tensionSpeed: number | null;
}

export interface ExtruderSetupDto {
  id: number;
  recipeVersionId: number;
  recipeNumber: number;
  /** The presets belong to the main recipe, not to one version of it. */
  recipeFamilyId: number;
  recipeFamilyName: string;
  /** Null until the preset is chosen for the recipe. No roll is logged until then. */
  presetId: number | null;
  presetName: string | null;
  /** The preset's figures as they were when it was chosen. */
  pressure: number | null;
  averageHeat: number | null;
  speed: number | null;
  tensionSpeed: number | null;
  setByName: string;
  setAt: string;
}

export interface ExtruderLineSetupDto {
  shiftLineId: number;
  /** Null until the recipe is chosen: every shift starts with nothing set. */
  now: ExtruderSetupDto | null;
  /** Newest first, the one now included. */
  changes: ExtruderSetupDto[];
}

/** The four figures, in the order they are asked for and shown. */
export const extruderFigures: {
  key: 'pressure' | 'averageHeat' | 'speed' | 'tensionSpeed';
  label: TranslationKey;
}[] = [
  { key: 'pressure', label: 'shifts.pressure' },
  { key: 'averageHeat', label: 'shifts.averageHeat' },
  { key: 'speed', label: 'shifts.extruderSpeed' },
  { key: 'tensionSpeed', label: 'shifts.tensionSpeed' },
];

/** One list, whichever screen asks: a preset added on one shows on the other. */
export const presetsKey = ['extruder-presets'];

export function setupKey(shiftLineId: number): (string | number)[] {
  return ['extruder-setup', shiftLineId];
}

export const extruderSetupApi = {
  presets: (): Promise<ExtruderPresetDto[]> =>
    apiRequest<ExtruderPresetDto[]>('/api/production/extruder-presets'),

  addPreset: (body: SaveExtruderPreset): Promise<ExtruderPresetDto> =>
    apiRequest<ExtruderPresetDto>('/api/production/extruder-presets', {
      method: 'POST',
      body,
    }),

  updatePreset: (id: number, body: SaveExtruderPreset): Promise<ExtruderPresetDto> =>
    apiRequest<ExtruderPresetDto>(`/api/production/extruder-presets/${String(id)}`, {
      method: 'PUT',
      body,
    }),

  removePreset: (id: number): Promise<boolean> =>
    apiRequest<boolean>(`/api/production/extruder-presets/${String(id)}`, {
      method: 'DELETE',
    }),

  lineSetup: (shiftLineId: number): Promise<ExtruderLineSetupDto> =>
    apiRequest<ExtruderLineSetupDto>(
      `/api/production/lines/${String(shiftLineId)}/setup`,
    ),

  setRecipe: (
    shiftLineId: number,
    recipeVersionId: number,
  ): Promise<ExtruderLineSetupDto> =>
    apiRequest<ExtruderLineSetupDto>(
      `/api/production/lines/${String(shiftLineId)}/recipe`,
      { method: 'PUT', body: { recipeVersionId } },
    ),

  choosePreset: (shiftLineId: number, presetId: number): Promise<ExtruderLineSetupDto> =>
    apiRequest<ExtruderLineSetupDto>(
      `/api/production/lines/${String(shiftLineId)}/preset`,
      { method: 'PUT', body: { presetId } },
    ),
};
