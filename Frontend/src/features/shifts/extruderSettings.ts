import type { TranslationKey } from '../../lib/i18n/en';
import type { ExtruderSettingsDto } from './api';

/** The extruder's machine settings, in the order they are asked for and shown (section 19.74). */
export const extruderSettings: {
  key: keyof ExtruderSettingsDto;
  label: TranslationKey;
}[] = [
  { key: 'pressure', label: 'shifts.pressure' },
  { key: 'averageHeat', label: 'shifts.averageHeat' },
  { key: 'speed', label: 'shifts.extruderSpeed' },
  { key: 'tensionSpeed', label: 'shifts.tensionSpeed' },
];
