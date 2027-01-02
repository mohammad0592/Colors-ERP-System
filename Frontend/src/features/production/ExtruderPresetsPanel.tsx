import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { ConfirmDialog } from '../../components/ui/ConfirmDialog';
import { Cell, DataTable, Row } from '../../components/ui/DataTable';
import { RowButton, RowMenu } from '../../components/ui/RowMenu';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { recipesApi } from '../recipes/api';
import { ExtruderPresetDialog } from './ExtruderPresetDialog';
import {
  extruderFigures,
  extruderSetupApi,
  presetsKey,
  setupKey,
  type ExtruderPresetDto,
} from './extruderSetupApi';

/**
 * Every settings preset, under the recipe it is for (specification section 19.80). A recipe
 * with none is listed too, since it cannot be run until it has one.
 *
 * They belong to the factory and not to a shift, so they are here with no shift open as well.
 */
export function ExtruderPresetsPanel({
  shiftLineId,
  canEdit,
}: {
  /** The extruder's line of the shift that is running, to mark the preset on the machine. */
  shiftLineId: number | null;
  canEdit: boolean;
}): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [editing, setEditing] = useState<{
    recipe: { id: number; name: string };
    preset?: ExtruderPresetDto;
  } | null>(null);
  const [removing, setRemoving] = useState<ExtruderPresetDto | null>(null);
  const [error, setError] = useState<string | null>(null);

  const recipes = useQuery({
    queryKey: ['recipe-families', 'active'],
    queryFn: () => recipesApi.families(),
  });
  const presets = useQuery({
    queryKey: presetsKey,
    queryFn: () => extruderSetupApi.presets(),
  });
  const setup = useQuery({
    queryKey: setupKey(shiftLineId ?? 0),
    queryFn: () => extruderSetupApi.lineSetup(shiftLineId ?? 0),
    enabled: shiftLineId !== null,
  });

  async function remove(preset: ExtruderPresetDto): Promise<void> {
    setError(null);
    try {
      await extruderSetupApi.removePreset(preset.id);
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      void queryClient.invalidateQueries({ queryKey: presetsKey });
    }
  }

  return (
    <section className="card @container mb-6 overflow-clip">
      <div className="p-5">
        <h2 className="text-lg font-bold text-ink">{t('preset.title')}</h2>
        <p className="mt-1 text-sm text-ink-muted">{t('preset.explain')}</p>
        {(error !== null || recipes.isError || presets.isError) && (
          <p
            role="alert"
            className="mt-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
          >
            {error ?? t('setup.loadFailed')}
          </p>
        )}
        {(recipes.isPending || presets.isPending) && (
          <p className="mt-4 text-sm text-ink-muted">{t('common.loading')}</p>
        )}
      </div>

      {presets.isSuccess &&
        (recipes.data ?? []).map((recipe) => {
          const own = presets.data.filter((p) => p.recipeFamilyId === recipe.id);
          return (
            <section
              key={recipe.id}
              aria-label={recipe.name}
              className="border-t border-line"
            >
              <div className="flex flex-wrap items-center justify-between gap-3 px-5 py-3">
                <h3 className="font-bold text-ink">
                  {recipe.name}{' '}
                  <span className="font-normal text-ink-muted">({own.length})</span>
                </h3>
                {canEdit && (
                  <RowButton
                    label={t('preset.add')}
                    name={`${t('preset.add')} — ${recipe.name}`}
                    onClick={() => {
                      setEditing({ recipe });
                    }}
                  />
                )}
              </div>

              {own.length === 0 ? (
                <p className="px-5 pb-4 text-sm text-ink-muted">{t('preset.none')}</p>
              ) : (
                <DataTable
                  label={`${t('preset.title')} — ${recipe.name}`}
                  columns={[
                    { label: t('preset.one') },
                    ...extruderFigures.map(({ label }) => ({
                      label: t(label),
                      end: true,
                    })),
                    { label: t('inventory.actions'), hidden: true, end: true },
                  ]}
                >
                  {own.map((preset) => (
                    <Row key={preset.id}>
                      {/* All the room left over, so the figures of every recipe's table
                          stand in the same columns. */}
                      <Cell wide className="w-full">
                        <span className="flex flex-wrap items-center gap-2 font-semibold text-ink">
                          {preset.name}{' '}
                          {setup.data?.now?.presetId === preset.id && (
                            <StatusBadge tone="ok">{t('preset.onMachine')}</StatusBadge>
                          )}
                        </span>
                      </Cell>
                      {extruderFigures.map(({ key, label }) => (
                        <Cell key={key} label={t(label)} end className="min-w-20">
                          {preset[key]}
                        </Cell>
                      ))}
                      <Cell wide end>
                        {canEdit && (
                          <span className="flex items-center justify-end gap-1">
                            <RowButton
                              label={t('action.edit')}
                              name={`${t('action.edit')} — ${preset.name}`}
                              onClick={() => {
                                setEditing({ recipe, preset });
                              }}
                            />
                            <RowMenu
                              label={`${t('inventory.actions')} — ${preset.name}`}
                              actions={[
                                {
                                  label: t('preset.remove'),
                                  danger: true,
                                  onSelect: () => {
                                    setRemoving(preset);
                                  },
                                },
                              ]}
                            />
                          </span>
                        )}
                      </Cell>
                    </Row>
                  ))}
                </DataTable>
              )}
            </section>
          );
        })}

      {editing !== null && (
        <ExtruderPresetDialog
          {...editing}
          onClose={() => {
            setEditing(null);
          }}
        />
      )}

      {removing !== null && (
        <ConfirmDialog
          request={{
            title: `${t('preset.remove')} — ${removing.name}`,
            message: t('preset.removeExplain'),
            confirmLabel: t('preset.remove'),
            onConfirm: () => {
              void remove(removing);
            },
          }}
          onCancel={() => {
            setRemoving(null);
          }}
        />
      )}
    </section>
  );
}
