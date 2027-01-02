import { useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { Modal } from '../../components/ui/Modal';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { toField, toNumberOrNull } from '../shifts/shiftFormat';
import {
  extruderFigures,
  extruderSetupApi,
  presetsKey,
  type ExtruderPresetDto,
} from './extruderSetupApi';

/**
 * Adds a settings preset for a recipe, or corrects one (specification section 19.80).
 *
 * The same window from both screens: the list on Extruder Shift Configuration, and Roll
 * Production, where a recipe run for the first time has none yet and a roll is waiting.
 */
export function ExtruderPresetDialog({
  recipe,
  preset,
  onClose,
  onSaved,
}: {
  recipe: { id: number; name: string };
  /** The one being corrected. Left out to add one. */
  preset?: ExtruderPresetDto;
  onClose: () => void;
  onSaved?: (saved: ExtruderPresetDto) => void;
}): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [name, setName] = useState(preset?.name ?? '');
  const [figures, setFigures] = useState(() => ({
    pressure: toField(preset?.pressure ?? null),
    averageHeat: toField(preset?.averageHeat ?? null),
    speed: toField(preset?.speed ?? null),
    tensionSpeed: toField(preset?.tensionSpeed ?? null),
  }));
  const [error, setError] = useState<string | null>(null);
  const [isSaving, setIsSaving] = useState(false);

  async function save(): Promise<void> {
    setError(null);
    setIsSaving(true);
    const body = {
      recipeFamilyId: recipe.id,
      name: name.trim(),
      pressure: toNumberOrNull(figures.pressure),
      averageHeat: toNumberOrNull(figures.averageHeat),
      speed: toNumberOrNull(figures.speed),
      tensionSpeed: toNumberOrNull(figures.tensionSpeed),
    };
    try {
      const saved = await (preset === undefined
        ? extruderSetupApi.addPreset(body)
        : extruderSetupApi.updatePreset(preset.id, body));
      await queryClient.invalidateQueries({ queryKey: presetsKey });
      if (preset !== undefined) {
        // Corrected while it is on the machine, its new figures go on the machine too.
        void queryClient.invalidateQueries({ queryKey: ['extruder-setup'] });
      }
      onClose();
      onSaved?.(saved);
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
      setIsSaving(false);
    }
  }

  return (
    <Modal
      title={`${t(preset === undefined ? 'preset.add' : 'preset.edit')} — ${recipe.name}`}
      onClose={onClose}
    >
      <form
        noValidate
        onSubmit={(event) => {
          event.preventDefault();
          void save();
        }}
      >
        <div className="mb-4">
          <label className="field-label" htmlFor="preset-name">
            {t('preset.name')}
          </label>
          <input
            id="preset-name"
            className="field-input"
            maxLength={60}
            autoComplete="off"
            value={name}
            disabled={isSaving}
            onChange={(event) => {
              setName(event.target.value);
            }}
          />
          <p className="mt-1 text-xs text-ink-muted">{t('preset.nameHint')}</p>
        </div>

        <div className="grid grid-cols-2 gap-x-4">
          {extruderFigures.map(({ key, label }) => (
            <div key={key} className="mb-4">
              <label className="field-label" htmlFor={`preset-${key}`}>
                {t(label)}
              </label>
              <input
                id={`preset-${key}`}
                type="number"
                inputMode="decimal"
                step="0.01"
                min="0"
                className="field-input"
                value={figures[key]}
                disabled={isSaving}
                onChange={(event) => {
                  const value = event.target.value;
                  setFigures((current) => ({ ...current, [key]: value }));
                }}
              />
            </div>
          ))}
        </div>

        {preset !== undefined && (
          <p className="mb-4 text-xs text-ink-muted">{t('preset.editExplain')}</p>
        )}

        {error !== null && (
          <p
            role="alert"
            className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
          >
            {error}
          </p>
        )}

        <button type="submit" className="btn-primary" disabled={isSaving}>
          {isSaving ? t('common.saving') : t('preset.save')}
        </button>
      </form>
    </Modal>
  );
}
