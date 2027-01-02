import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { ConfirmDialog, type ConfirmRequest } from '../../components/ui/ConfirmDialog';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import type { RecipeVersionSummaryDto } from '../recipes/api';
import { formatMoment } from '../shifts/shiftFormat';
import { ExtruderPresetDialog } from './ExtruderPresetDialog';
import {
  extruderFigures,
  extruderSetupApi,
  presetsKey,
  setupKey,
  type ExtruderLineSetupDto,
} from './extruderSetupApi';

/**
 * The recipe the extruder is running, then the settings preset it runs it with
 * (specification section 19.80).
 *
 * Chosen here once rather than for every roll, as the thermo's product is (19.49): the
 * machine runs one recipe for hours. Another recipe takes the preset off, so no roll is
 * logged under settings that belonged to the one before. Each change is kept, who and when.
 */
export function ExtruderSetupPicker({
  line,
  recipes,
  canSet,
}: {
  line: { shiftLineId: number; lineName: string; shiftLabel: string };
  /** Only recipes in production — a draft may still change. */
  recipes: RecipeVersionSummaryDto[];
  /** The extruder operator, the supervisor and the administrator set it. */
  canSet: boolean;
}): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [adding, setAdding] = useState(false);
  const [showChanges, setShowChanges] = useState(false);

  const setup = useQuery({
    queryKey: setupKey(line.shiftLineId),
    queryFn: () => extruderSetupApi.lineSetup(line.shiftLineId),
  });
  const presets = useQuery({
    queryKey: presetsKey,
    queryFn: () => extruderSetupApi.presets(),
  });

  const now = setup.data?.now ?? null;
  const changes = setup.data?.changes ?? [];
  const ofRecipe = (presets.data ?? []).filter(
    (preset) => preset.recipeFamilyId === now?.recipeFamilyId,
  );
  const id = String(line.shiftLineId);

  async function save(change: () => Promise<ExtruderLineSetupDto>): Promise<void> {
    setError(null);
    setSaving(true);
    try {
      const saved = await change();
      // One being read since before the change would put the old answer back on the screen.
      await queryClient.cancelQueries({ queryKey: setupKey(line.shiftLineId) });
      queryClient.setQueryData(setupKey(line.shiftLineId), saved);
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
      // Refused because another tablet changed it first: show what it is now.
      void queryClient.invalidateQueries({ queryKey: setupKey(line.shiftLineId) });
      void queryClient.invalidateQueries({ queryKey: presetsKey });
    } finally {
      setSaving(false);
    }
  }

  function chooseRecipe(recipeVersionId: number): void {
    const next = recipes.find((recipe) => recipe.id === recipeVersionId);
    if (next === undefined || recipeVersionId === now?.recipeVersionId) {
      return;
    }
    const set = (): void => {
      void save(() => extruderSetupApi.setRecipe(line.shiftLineId, recipeVersionId));
    };

    // Nothing was made under a recipe that has no preset yet, so there is nothing to ask.
    if (now?.presetName == null) {
      set();
      return;
    }
    setConfirm({
      title: t('setup.changeRecipeTitle'),
      message: (
        <>
          {recipeName(now.recipeNumber, now.recipeFamilyName)} →{' '}
          <strong>{recipeName(next.recipeNumber, next.familyName)}</strong>
          <br />
          <br />
          {t('setup.changeRecipeExplain')}
        </>
      ),
      confirmLabel: t('setup.changeRecipe'),
      tone: 'primary',
      onConfirm: set,
    });
  }

  function choosePreset(presetId: number): void {
    void save(() => extruderSetupApi.choosePreset(line.shiftLineId, presetId));
  }

  return (
    <section className={`card mb-6 p-5 ${now?.presetId == null ? 'border-warn/50' : ''}`}>
      <p className="mb-4 text-sm text-ink-muted">
        {line.lineName} — {line.shiftLabel}
      </p>

      <div className="grid gap-5 md:grid-cols-2">
        <div>
          <label className="field-label" htmlFor={`setup-recipe-${id}`}>
            {t('setup.recipe')}
          </label>
          {canSet ? (
            <select
              id={`setup-recipe-${id}`}
              className="field-input text-base font-semibold"
              value={now?.recipeVersionId ?? 0}
              disabled={saving || setup.isPending}
              onChange={(event) => {
                chooseRecipe(Number(event.target.value));
              }}
            >
              <option value={0} disabled>
                {t('setup.chooseRecipe')}
              </option>
              {/* Retired since it was chosen, it is still what the machine is running. */}
              {now !== null && !recipes.some((r) => r.id === now.recipeVersionId) && (
                <option value={now.recipeVersionId}>
                  {recipeName(now.recipeNumber, now.recipeFamilyName)}
                </option>
              )}
              {recipes.map((recipe) => (
                <option key={recipe.id} value={recipe.id}>
                  {recipeName(recipe.recipeNumber, recipe.familyName)}
                </option>
              ))}
            </select>
          ) : (
            <p className="text-base font-semibold text-ink">
              {now === null
                ? t('setup.notSet')
                : recipeName(now.recipeNumber, now.recipeFamilyName)}
            </p>
          )}
        </div>

        <div>
          <label className="field-label" htmlFor={`setup-preset-${id}`}>
            {t('setup.presetStep')}
          </label>
          {canSet ? (
            <div className="flex flex-wrap gap-2">
              <select
                id={`setup-preset-${id}`}
                className="field-input min-w-0 flex-1 basis-48 text-base font-semibold"
                value={now?.presetId ?? 0}
                disabled={saving || now === null || ofRecipe.length === 0}
                onChange={(event) => {
                  choosePreset(Number(event.target.value));
                }}
              >
                <option value={0} disabled>
                  {now !== null && presets.isSuccess && ofRecipe.length === 0
                    ? t('preset.noneYet')
                    : t('setup.choosePreset')}
                </option>
                {ofRecipe.map((preset) => (
                  <option key={preset.id} value={preset.id}>
                    {preset.name}
                  </option>
                ))}
              </select>
              {now !== null && (
                <button
                  type="button"
                  className="min-h-touch rounded-control border border-line px-4 text-sm font-semibold whitespace-nowrap text-brand-700 transition-colors hover:bg-brand-50"
                  disabled={saving}
                  onClick={() => {
                    setAdding(true);
                  }}
                >
                  {t('preset.add')}
                </button>
              )}
            </div>
          ) : (
            <p className="text-base font-semibold text-ink">
              {now?.presetName ?? t('setup.notSet')}
            </p>
          )}
        </div>
      </div>

      {now?.presetId != null && (
        <dl className="mt-5 grid grid-cols-2 gap-4 rounded-control bg-canvas px-4 py-3 sm:grid-cols-4">
          {extruderFigures.map(({ key, label }) => (
            <div key={key}>
              <dt className="text-xs text-ink-muted">{t(label)}</dt>
              <dd className="text-lg font-bold text-ink tabular-nums">{now[key]}</dd>
            </div>
          ))}
        </dl>
      )}

      {setup.isSuccess && presets.isSuccess && now?.presetId == null && (
        <p className="mt-4 text-sm font-medium text-warn-ink">
          {now === null
            ? t('setup.recipeFirst')
            : ofRecipe.length === 0
              ? t('setup.addPresetFirst')
              : t('setup.presetFirst')}
        </p>
      )}

      {now !== null && (
        <p className="mt-3 text-xs text-ink-muted">
          {t('thermo.setBy')} {now.setByName}, {formatMoment(now.setAt)}
          {changes.length > 1 && (
            <button
              type="button"
              aria-expanded={showChanges}
              className="ms-2 font-medium text-brand-700 hover:underline"
              onClick={() => {
                setShowChanges((shown) => !shown);
              }}
            >
              {t('thermo.changesThisShift')} ({changes.length})
            </button>
          )}
        </p>
      )}

      {showChanges && (
        <ul className="mt-3 divide-y divide-line rounded-control border border-line text-sm">
          {changes.map((change) => (
            <li
              key={change.id}
              className="flex flex-wrap justify-between gap-x-3 px-3 py-2"
            >
              <span className="font-medium text-ink">
                {recipeName(change.recipeNumber, change.recipeFamilyName)}
                {change.presetName !== null && ` · ${change.presetName}`}
              </span>
              <span className="text-ink-muted">
                {change.setByName}, {formatMoment(change.setAt)}
              </span>
            </li>
          ))}
        </ul>
      )}

      {(error !== null || setup.isError || presets.isError) && (
        <p
          role="alert"
          className="mt-3 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
        >
          {error ?? t('setup.loadFailed')}
        </p>
      )}

      {adding && now !== null && (
        <ExtruderPresetDialog
          recipe={{ id: now.recipeFamilyId, name: now.recipeFamilyName }}
          onClose={() => {
            setAdding(false);
          }}
          // Added from here, it is for the roll that is waiting: put it on the machine.
          onSaved={(preset) => {
            choosePreset(preset.id);
          }}
        />
      )}

      {confirm !== null && (
        <ConfirmDialog
          request={confirm}
          onCancel={() => {
            setConfirm(null);
          }}
        />
      )}
    </section>
  );
}

function recipeName(number: number, family: string): string {
  return `${String(number)} — ${family}`;
}
