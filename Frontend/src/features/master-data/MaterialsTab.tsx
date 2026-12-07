import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from '../../hooks/useTranslation';
import { useState, type ReactElement } from 'react';
import { ConfirmDialog, type ConfirmRequest } from '../../components/ui/ConfirmDialog';
import { Modal } from '../../components/ui/Modal';
import { ApiError } from '../../lib/apiClient';
import {
  materialCategoriesApi,
  materialsApi,
  unitsApi,
  type MaterialDto,
  type SaveMaterial,
} from './api';
import { RowButton, StatusBadge } from './LookupTab';

/**
 * Materials, with their pack sizes edited in place — the storekeeper's
 * "1 pallet = 750 kg" lives on the material itself (specification section 4).
 *
 * Shown as two tabs, raw material and packaging material (section 19.22). Which one a
 * material is on is read off its category's "goes on an issue ticket", the same fact the
 * store already runs on — raw material leaves weighed on a ticket, packaging does not —
 * rather than off the category's name, which can be rewritten.
 */
export function MaterialsTab({ raw }: { raw: boolean }): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [editing, setEditing] = useState<MaterialDto | 'new' | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);

  const materials = useQuery({
    queryKey: ['materials'],
    queryFn: () => materialsApi.list(true),
  });

  // Every category, switched-off ones too: a material in one still has to land on a tab.
  const categories = useQuery({
    queryKey: ['material-categories', 'all'],
    queryFn: () => materialCategoriesApi.list(true),
  });
  const units = useQuery({
    queryKey: ['units', 'active'],
    queryFn: () => unitsApi.list(false),
  });

  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['materials'] });

  const setActive = useMutation({
    mutationFn: ({ id, isActive }: { id: number; isActive: boolean }) =>
      materialsApi.setActive(id, isActive),
    onSettled: invalidate,
  });

  const remove = useMutation({
    mutationFn: (id: number) => materialsApi.remove(id),
    onSuccess: () => {
      setActionError(null);
    },
    onError: (caught) => {
      setActionError(
        caught instanceof ApiError ? caught.message : t('common.deleteFailed'),
      );
    },
    onSettled: invalidate,
  });

  if (materials.isPending || categories.isPending || units.isPending) {
    return <p className="p-6 text-ink-muted">{t('common.loading')}</p>;
  }

  if (materials.isError || categories.isError || units.isError) {
    return <p className="p-6 text-bad">{t('md.materialsFailed')}</p>;
  }

  // This tab's kind of category, and the materials in them.
  const ofThisKind = categories.data.filter((c) => c.issuedOnTickets === raw);
  const kindIds = new Set(ofThisKind.map((c) => c.id));
  const shown = materials.data.filter((m) => kindIds.has(m.categoryId));
  // The picker offers active rows only; an inactive category cannot gain new materials.
  const pickable = ofThisKind.filter((c) => c.isActive);

  return (
    <div>
      <div className="mb-4 flex items-center justify-between gap-3">
        <p className="text-sm text-ink-muted">{shown.length} materials</p>
        <button
          type="button"
          className="btn-primary h-touch w-auto px-5 text-base"
          onClick={() => {
            setEditing('new');
          }}
        >
          {t(raw ? 'md.addRawMaterial' : 'md.addPackagingMaterial')}
        </button>
      </div>

      {actionError !== null && (
        <p
          role="alert"
          className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
        >
          {actionError}
        </p>
      )}

      <div className="card overflow-x-auto">
        <table className="w-full text-start text-sm">
          <thead>
            <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
              <th className="px-4 py-3 font-semibold">{t('field.code')}</th>
              <th className="px-4 py-3 font-semibold">{t('field.name')}</th>
              <th className="px-4 py-3 font-semibold">{t('field.category')}</th>
              <th className="px-4 py-3 font-semibold">{t('field.baseUnit')}</th>
              <th className="px-4 py-3 font-semibold">{t('field.minimum')}</th>
              <th className="px-4 py-3 font-semibold">{t('field.packSizes')}</th>
              <th className="px-4 py-3 font-semibold">{t('field.status')}</th>
              <th className="px-4 py-3" />
            </tr>
          </thead>
          <tbody>
            {shown.length === 0 && (
              <tr>
                <td colSpan={8} className="px-4 py-8 text-center text-ink-muted">
                  {t('md.noMaterialsOfKind')}
                </td>
              </tr>
            )}
            {shown.map((material) => (
              <tr key={material.id} className="border-b border-line last:border-0">
                <td className="px-4 py-3 font-mono text-xs font-semibold text-ink-soft">
                  {material.code}
                </td>
                <td className="px-4 py-3 font-medium text-ink">
                  {material.name}
                  {material.arabicName !== null && (
                    <span
                      dir="rtl"
                      lang="ar"
                      className="block text-xs font-normal text-ink-muted"
                    >
                      {material.arabicName}
                    </span>
                  )}
                </td>
                <td className="px-4 py-3 text-ink-soft">{material.categoryName}</td>
                <td className="px-4 py-3 text-ink-soft">{material.baseUnitSymbol}</td>
                <td className="px-4 py-3 text-ink-soft">
                  {material.minQuantity} {material.baseUnitSymbol}
                </td>
                <td className="px-4 py-3 text-ink-soft">
                  {material.packagings.length === 0
                    ? '—'
                    : material.packagings
                        .map(
                          (p) =>
                            `1 ${p.unitName} = ${String(p.quantityInBaseUnit)} ${material.baseUnitSymbol}`,
                        )
                        .join(' · ')}
                </td>
                <td className="px-4 py-3">
                  <StatusBadge isActive={material.isActive} />
                </td>
                <td className="px-4 py-3">
                  <div className="flex justify-end gap-2">
                    <RowButton
                      label={t('action.edit')}
                      onClick={() => {
                        setEditing(material);
                      }}
                    />
                    <RowButton
                      label={
                        material.isActive ? t('common.deactivate') : t('common.activate')
                      }
                      onClick={() => {
                        setActive.mutate({
                          id: material.id,
                          isActive: !material.isActive,
                        });
                      }}
                    />
                    {/* Hidden once a recipe uses the material. */}
                    {material.canDelete && (
                      <RowButton
                        label={t('action.delete')}
                        tone="danger"
                        onClick={() => {
                          setConfirm({
                            title: t('md.deleteMaterial'),
                            message: (
                              <>
                                <strong>
                                  {material.code} {material.name}
                                </strong>{' '}
                                will be removed for good. No recipe uses it, so no records
                                are affected.
                              </>
                            ),
                            confirmLabel: t('action.delete'),
                            onConfirm: () => {
                              remove.mutate(material.id);
                            },
                          });
                        }}
                      />
                    )}
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {confirm !== null && (
        <ConfirmDialog
          request={confirm}
          onCancel={() => {
            setConfirm(null);
          }}
        />
      )}

      {editing !== null && (
        <MaterialDialog
          material={editing === 'new' ? null : editing}
          categories={pickable}
          units={units.data}
          packing={!raw}
          onClose={() => {
            setEditing(null);
          }}
          onSaved={() => {
            void invalidate();
          }}
        />
      )}
    </div>
  );
}

interface PackRow {
  unitId: string;
  quantity: string;
  isDefault: boolean;
}

interface MaterialForm {
  code: string;
  name: string;
  arabicName: string;
  categoryId: string;
  baseUnitId: string;
  minQuantity: string;
  unitWeight: string;
  notes: string;
  packagings: PackRow[];
  weighedWhenIssued: boolean;
}

function formFrom(
  material: MaterialDto | null,
  categories: { id: number }[],
): MaterialForm {
  if (material === null) {
    return {
      code: '',
      name: '',
      arabicName: '',
      // The tab already says which kind; with one category of it, nothing to choose.
      categoryId: categories.length === 1 ? String(categories[0]?.id ?? '') : '',
      baseUnitId: '',
      minQuantity: '0',
      unitWeight: '',
      notes: '',
      packagings: [],
      weighedWhenIssued: false,
    };
  }

  return {
    code: material.code,
    name: material.name,
    arabicName: material.arabicName ?? '',
    categoryId: String(material.categoryId),
    baseUnitId: String(material.baseUnitId),
    minQuantity: String(material.minQuantity),
    unitWeight: material.unitWeight === null ? '' : String(material.unitWeight),
    notes: material.notes ?? '',
    packagings: material.packagings.map((p) => ({
      unitId: String(p.unitId),
      quantity: String(p.quantityInBaseUnit),
      isDefault: p.isDefaultReceiving,
    })),
    weighedWhenIssued: material.weighedWhenIssued,
  };
}

interface MaterialDialogProps {
  material: MaterialDto | null;
  categories: { id: number; name: string }[];
  units: { id: number; name: string; symbol: string }[];
  /** A packing material, which goes out by its count or, the bags, by its weight. */
  packing: boolean;
  onClose: () => void;
  onSaved: () => void;
}

function MaterialDialog({
  material,
  categories,
  units,
  packing,
  onClose,
  onSaved,
}: MaterialDialogProps): ReactElement {
  const { t } = useTranslation();
  const [form, setForm] = useState<MaterialForm>(() => formFrom(material, categories));
  const [error, setError] = useState<string | null>(null);
  const [isSaving, setIsSaving] = useState(false);

  const baseUnitSymbol =
    units.find((u) => String(u.id) === form.baseUnitId)?.symbol ?? 'base unit';

  function set<K extends keyof MaterialForm>(key: K, value: MaterialForm[K]): void {
    setForm((current) => ({ ...current, [key]: value }));
  }

  /** The request when the form converts cleanly, or the message to show when not. */
  function buildRequest(): SaveMaterial | string {
    const categoryId = Number(form.categoryId);
    const baseUnitId = Number(form.baseUnitId);
    if (!Number.isInteger(categoryId) || categoryId <= 0) {
      return 'Choose a category.';
    }
    if (!Number.isInteger(baseUnitId) || baseUnitId <= 0) {
      return 'Choose a base unit.';
    }

    const minQuantity = Number(form.minQuantity === '' ? '0' : form.minQuantity);
    if (!Number.isFinite(minQuantity)) {
      return 'The minimum quantity must be a number.';
    }

    const unitWeight = form.unitWeight.trim() === '' ? null : Number(form.unitWeight);
    if (unitWeight !== null && !Number.isFinite(unitWeight)) {
      return 'The unit weight must be a number.';
    }

    const packagings = [];
    for (const row of form.packagings) {
      const unitId = Number(row.unitId);
      const quantity = Number(row.quantity);
      if (!Number.isInteger(unitId) || unitId <= 0) {
        return 'Choose a unit for every pack size.';
      }
      if (!Number.isFinite(quantity) || quantity <= 0) {
        return 'Every pack size needs a quantity above zero.';
      }
      packagings.push({
        unitId,
        quantityInBaseUnit: quantity,
        isDefaultReceiving: row.isDefault,
      });
    }

    return {
      code: form.code,
      name: form.name,
      arabicName: form.arabicName.trim() === '' ? null : form.arabicName.trim(),
      categoryId,
      baseUnitId,
      minQuantity,
      unitWeight,
      notes: form.notes.trim() === '' ? null : form.notes.trim(),
      packagings,
      // Raw material always goes out weighed; the setting is packing's (section 19.39).
      weighedWhenIssued: packing && form.weighedWhenIssued,
    };
  }

  async function save(): Promise<void> {
    const request = buildRequest();
    if (typeof request === 'string') {
      setError(request);
      return;
    }

    setError(null);
    setIsSaving(true);
    try {
      if (material === null) {
        await materialsApi.create(request);
      } else {
        await materialsApi.update(material.id, request);
      }
      onSaved();
      onClose();
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setIsSaving(false);
    }
  }

  return (
    <Modal
      title={material === null ? t('md.addMaterial') : t('md.editMaterial')}
      onClose={onClose}
    >
      <form
        onSubmit={(event) => {
          event.preventDefault();
          void save();
        }}
        noValidate
      >
        <div className="mb-4 grid grid-cols-2 gap-4">
          <div>
            <label className="field-label" htmlFor="mat-code">
              {t('field.code')}
            </label>
            <input
              id="mat-code"
              type="text"
              className="field-input"
              placeholder="ADC007"
              value={form.code}
              onChange={(e) => {
                set('code', e.target.value);
              }}
              disabled={isSaving}
              required
            />
          </div>
          <div>
            <label className="field-label" htmlFor="mat-name">
              {t('md.nameEnglish')}
            </label>
            <input
              id="mat-name"
              type="text"
              className="field-input"
              value={form.name}
              onChange={(e) => {
                set('name', e.target.value);
              }}
              disabled={isSaving}
              required
            />
          </div>
        </div>

        {/* The factory's own lists name each material in Arabic (section 19.50). */}
        <div className="mb-4">
          <label className="field-label" htmlFor="mat-name-ar">
            {t('md.arabicName')}{' '}
            <span className="font-normal text-ink-muted">(optional)</span>
          </label>
          <input
            id="mat-name-ar"
            type="text"
            dir="rtl"
            lang="ar"
            className="field-input"
            maxLength={150}
            value={form.arabicName}
            onChange={(e) => {
              set('arabicName', e.target.value);
            }}
            disabled={isSaving}
          />
        </div>

        <div className="mb-4 grid grid-cols-2 gap-4">
          <div>
            <label className="field-label" htmlFor="mat-category">
              {t('field.category')}
            </label>
            <select
              id="mat-category"
              className="field-input"
              value={form.categoryId}
              onChange={(e) => {
                set('categoryId', e.target.value);
              }}
              disabled={isSaving}
            >
              <option value="">{t('action.choose')}</option>
              {categories.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
            </select>
          </div>
          <div>
            <label className="field-label" htmlFor="mat-unit">
              {t('field.baseUnit')}
            </label>
            <select
              id="mat-unit"
              className="field-input"
              value={form.baseUnitId}
              onChange={(e) => {
                set('baseUnitId', e.target.value);
              }}
              disabled={isSaving}
            >
              <option value="">{t('action.choose')}</option>
              {units.map((u) => (
                <option key={u.id} value={u.id}>
                  {u.name} ({u.symbol})
                </option>
              ))}
            </select>
            <p className="mt-1 text-xs text-ink-muted">{t('md.countedInUnit')}</p>
          </div>
        </div>

        <div className="mb-4 grid grid-cols-2 gap-4">
          <div>
            <label className="field-label" htmlFor="mat-min">
              {t('md.minimumQuantity')}
            </label>
            <input
              id="mat-min"
              type="number"
              min="0"
              step="0.0001"
              className="field-input"
              value={form.minQuantity}
              onChange={(e) => {
                set('minQuantity', e.target.value);
              }}
              disabled={isSaving}
            />
            <p className="mt-1 text-xs text-ink-muted">{t('md.belowShowsLow')}</p>
          </div>
          <div>
            <label className="field-label" htmlFor="mat-weight">
              Unit weight ({baseUnitSymbol})
            </label>
            <input
              id="mat-weight"
              type="number"
              min="0"
              step="0.0001"
              className="field-input"
              placeholder={t('md.optional')}
              value={form.unitWeight}
              onChange={(e) => {
                set('unitWeight', e.target.value);
              }}
              disabled={isSaving}
            />
            <p className="mt-1 text-xs text-ink-muted">{t('md.pieceWeightNote')}</p>
          </div>
        </div>

        {/* Which of packing's two figures is required when it is issued (section 19.39). */}
        {packing && (
          <div className="mb-4">
            <label className="flex items-center gap-2 text-sm font-medium text-ink">
              <input
                type="checkbox"
                className="h-4 w-4"
                checked={form.weighedWhenIssued}
                onChange={(e) => {
                  set('weighedWhenIssued', e.target.checked);
                }}
                disabled={isSaving}
              />
              {t('materials.weighedWhenIssued')}
            </label>
            <p className="mt-1 text-xs text-ink-muted">
              {t('materials.weighedWhenIssuedHint')}
            </p>
          </div>
        )}

        <div className="mb-4">
          <label className="field-label" htmlFor="mat-notes">
            {t('field.notes')}
          </label>
          <input
            id="mat-notes"
            type="text"
            className="field-input"
            value={form.notes}
            onChange={(e) => {
              set('notes', e.target.value);
            }}
            disabled={isSaving}
          />
        </div>

        <fieldset className="mb-4 rounded-control border border-line p-4">
          <legend className="px-1 text-sm font-semibold text-ink-soft">
            {t('field.packSizes')}
          </legend>
          <p className="mb-3 text-xs text-ink-muted">{t('md.howItArrives')}</p>

          {form.packagings.map((row, index) => (
            <div key={`pack-${String(index)}`} className="mb-2 flex items-center gap-2">
              <select
                aria-label={t('md.packUnit')}
                className="field-input h-touch flex-1"
                value={row.unitId}
                onChange={(e) => {
                  const packagings = [...form.packagings];
                  packagings[index] = { ...row, unitId: e.target.value };
                  set('packagings', packagings);
                }}
                disabled={isSaving}
              >
                <option value="">Unit…</option>
                {units
                  .filter((u) => String(u.id) !== form.baseUnitId)
                  .map((u) => (
                    <option key={u.id} value={u.id}>
                      {u.name}
                    </option>
                  ))}
              </select>
              <span className="text-sm text-ink-muted">=</span>
              <input
                aria-label={t('md.quantityInBase')}
                type="number"
                min="0"
                step="0.0001"
                className="field-input h-touch w-28"
                value={row.quantity}
                onChange={(e) => {
                  const packagings = [...form.packagings];
                  packagings[index] = { ...row, quantity: e.target.value };
                  set('packagings', packagings);
                }}
                disabled={isSaving}
              />
              <span className="w-10 text-sm text-ink-muted">{baseUnitSymbol}</span>
              <label className="flex items-center gap-1.5 text-xs text-ink-soft">
                <input
                  type="checkbox"
                  checked={row.isDefault}
                  onChange={(e) => {
                    // Only one pack can be the default, so ticking one clears the rest.
                    set(
                      'packagings',
                      form.packagings.map((p, i) => ({
                        ...p,
                        isDefault: i === index ? e.target.checked : false,
                      })),
                    );
                  }}
                  disabled={isSaving}
                />
                default
              </label>
              <button
                type="button"
                aria-label={t('md.removePackSize')}
                className="grid size-9 shrink-0 place-items-center rounded-control text-ink-muted hover:bg-bad-soft hover:text-bad"
                onClick={() => {
                  set(
                    'packagings',
                    form.packagings.filter((_, i) => i !== index),
                  );
                }}
                disabled={isSaving}
              >
                ✕
              </button>
            </div>
          ))}

          <button
            type="button"
            className="mt-1 min-h-9 rounded-control border border-dashed border-line px-3 text-sm font-medium text-ink-soft hover:border-brand-200 hover:text-brand-700"
            onClick={() => {
              set('packagings', [
                ...form.packagings,
                { unitId: '', quantity: '', isDefault: false },
              ]);
            }}
            disabled={isSaving}
          >
            + Add pack size
          </button>
        </fieldset>

        {error !== null && (
          <p
            role="alert"
            className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
          >
            {error}
          </p>
        )}

        <button type="submit" className="btn-primary" disabled={isSaving}>
          {isSaving ? 'Saving…' : t('common.save')}
        </button>
      </form>
    </Modal>
  );
}
