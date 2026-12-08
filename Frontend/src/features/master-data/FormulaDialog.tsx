import { useQuery } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { Modal } from '../../components/ui/Modal';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { formatMoment } from '../shifts/shiftFormat';
import {
  colorsApi,
  materialCategoriesApi,
  materialsApi,
  rollFormulasApi,
  type RollFormulaDto,
} from './api';

interface Row {
  materialId: number;
  percentage: string;
  addedOnTop: boolean;
  isResin: boolean;
}

/**
 * Writing a roll formula, or changing one (specification section 19.52). Saving writes a new
 * version; the one before is kept. The mixture's shares must add up to 100% before it saves —
 * the total is shown as it is typed — and what goes on top is the kilograms on every 100 kg
 * of mixture.
 */
export function FormulaDialog({
  formula,
  recipeFamilyId,
  takenColourIds,
  onClose,
  onSaved,
}: {
  /** Null for a new formula. */
  formula: RollFormulaDto | null;
  recipeFamilyId: number;
  /** Colours of this main recipe that already have a formula — a new one is for another. */
  takenColourIds: number[];
  onClose: () => void;
  onSaved: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const [colorId, setColorId] = useState(formula?.colorId ?? 0);
  // Empty for a change too: a new version says why it changed, not what the last one said.
  const [notes, setNotes] = useState('');
  const [rows, setRows] = useState<Row[]>(
    formula?.ingredients.map((i) => ({
      materialId: i.materialId,
      percentage: String(i.percentage),
      addedOnTop: i.addedOnTop,
      isResin: i.isResin,
    })) ?? [{ materialId: 0, percentage: '', addedOnTop: false, isResin: true }],
  );
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  const colours = useQuery({
    queryKey: ['colors', 'active'],
    queryFn: () => colorsApi.list(false),
  });
  const materials = useQuery({
    queryKey: ['materials', 'active'],
    queryFn: () => materialsApi.list(false),
  });
  const categories = useQuery({
    queryKey: ['material-categories'],
    queryFn: () => materialCategoriesApi.list(false),
  });

  // Raw material only: what goes into a roll is what is issued for the mix.
  const rawCategories = new Set(
    (categories.data ?? []).filter((c) => c.issuedOnTickets).map((c) => c.id),
  );
  const raw = (materials.data ?? []).filter((m) => rawCategories.has(m.categoryId));
  const colourChoices = (colours.data ?? []).filter(
    (c) => formula !== null || !takenColourIds.includes(c.id),
  );

  const mixtureTotal = rows
    .filter((r) => !r.addedOnTop)
    .reduce((sum, r) => sum + (Number(r.percentage) || 0), 0);
  const whole = Math.abs(mixtureTotal - 100) <= 0.001;

  function update(index: number, change: Partial<Row>): void {
    setRows((current) =>
      current.map((row, i) => (i === index ? { ...row, ...change } : row)),
    );
  }

  async function save(): Promise<void> {
    setError(null);
    setSaving(true);
    try {
      await rollFormulasApi.save({
        recipeFamilyId,
        colorId,
        notes: notes.trim() === '' ? null : notes.trim(),
        ingredients: rows
          .filter((r) => r.materialId !== 0)
          .map((r) => ({
            materialId: r.materialId,
            percentage: Number(r.percentage) || 0,
            addedOnTop: r.addedOnTop,
            isResin: r.isResin && !r.addedOnTop,
          })),
      });
      onSaved();
      onClose();
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setSaving(false);
    }
  }

  return (
    <Modal
      title={
        formula === null
          ? t('formula.newFormula')
          : `${t('formula.change')} — ${formula.recipeFamilyName} · ${formula.colorName}`
      }
      onClose={onClose}
      wide
    >
      {formula === null && (
        <div className="mb-4 max-w-xs">
          <label className="field-label" htmlFor="formula-colour">
            {t('term.colour')}
          </label>
          <select
            id="formula-colour"
            className="field-input"
            value={colorId}
            disabled={saving}
            onChange={(event) => {
              setColorId(Number(event.target.value));
            }}
          >
            <option value={0}>{t('action.choose')}</option>
            {colourChoices.map((colour) => (
              <option key={colour.id} value={colour.id}>
                {colour.name}
              </option>
            ))}
          </select>
        </div>
      )}

      <table className="mb-2 w-full text-start text-sm">
        <thead>
          <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
            <th className="py-2 pe-2 text-start font-semibold">{t('term.material')}</th>
            <th className="px-2 py-2 text-end font-semibold">{t('formula.share')}</th>
            <th className="px-2 py-2 text-center font-semibold">{t('formula.onTop')}</th>
            <th className="px-2 py-2 text-center font-semibold">{t('formula.resin')}</th>
            <th className="py-2" />
          </tr>
        </thead>
        <tbody>
          {rows.map((row, index) => (
            <tr key={index} className="border-b border-line">
              <td className="py-1.5 pe-2">
                <select
                  aria-label={t('term.material')}
                  className="field-input h-9 py-0"
                  value={row.materialId}
                  disabled={saving}
                  onChange={(event) => {
                    update(index, { materialId: Number(event.target.value) });
                  }}
                >
                  <option value={0}>{t('action.choose')}</option>
                  {raw.map((m) => (
                    <option key={m.id} value={m.id}>
                      {m.code} — {m.name}
                    </option>
                  ))}
                </select>
              </td>
              <td className="px-2 py-1.5 text-end">
                <input
                  type="number"
                  step="0.001"
                  min="0"
                  aria-label={t('formula.share')}
                  className="field-input h-9 w-28 py-0 text-end"
                  value={row.percentage}
                  disabled={saving}
                  onChange={(event) => {
                    update(index, { percentage: event.target.value });
                  }}
                />
              </td>
              <td className="px-2 py-1.5 text-center">
                <input
                  type="checkbox"
                  aria-label={t('formula.onTop')}
                  className="h-4 w-4"
                  checked={row.addedOnTop}
                  disabled={saving}
                  onChange={(event) => {
                    update(index, { addedOnTop: event.target.checked });
                  }}
                />
              </td>
              <td className="px-2 py-1.5 text-center">
                <input
                  type="checkbox"
                  aria-label={t('formula.resin')}
                  className="h-4 w-4"
                  checked={row.isResin && !row.addedOnTop}
                  disabled={saving || row.addedOnTop}
                  onChange={(event) => {
                    update(index, { isResin: event.target.checked });
                  }}
                />
              </td>
              <td className="py-1.5 ps-2 text-end">
                <button
                  type="button"
                  aria-label={t('formula.removeMaterial')}
                  className="px-2 text-ink-muted hover:text-bad"
                  disabled={saving}
                  onClick={() => {
                    setRows((current) => current.filter((_, i) => i !== index));
                  }}
                >
                  ×
                </button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>

      <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
        <button
          type="button"
          className="text-sm font-medium text-brand-700 hover:underline"
          disabled={saving}
          onClick={() => {
            setRows((current) => [
              ...current,
              { materialId: 0, percentage: '', addedOnTop: false, isResin: false },
            ]);
          }}
        >
          + {t('formula.addMaterial')}
        </button>
        <p className={`text-sm font-semibold ${whole ? 'text-ok' : 'text-warn'}`}>
          {t('formula.mixture')}: {Math.round(mixtureTotal * 1000) / 1000}%{' '}
          {!whole && <span className="font-normal">— {t('formula.mustBe100')}</span>}
        </p>
      </div>

      <p className="mb-4 text-xs text-ink-muted">{t('formula.editExplain')}</p>

      <div className="mb-4">
        <label className="field-label" htmlFor="formula-notes">
          {t('field.note')} <span className="font-normal text-ink-muted">(optional)</span>
        </label>
        <input
          id="formula-notes"
          className="field-input"
          maxLength={300}
          value={notes}
          disabled={saving}
          onChange={(event) => {
            setNotes(event.target.value);
          }}
        />
      </div>

      {error !== null && (
        <p
          role="alert"
          className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
        >
          {error}
        </p>
      )}

      <button
        type="button"
        className="btn-primary w-auto px-6"
        disabled={saving || colorId === 0 || !whole}
        onClick={() => {
          void save();
        }}
      >
        {saving ? 'Saving…' : t('formula.save')}
      </button>
    </Modal>
  );
}

/** Every version of a formula, newest first — what it was on any day. */
export function FormulaHistoryDialog({
  formula,
  onClose,
}: {
  formula: RollFormulaDto;
  onClose: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const history = useQuery({
    queryKey: ['roll-formula-history', formula.recipeFamilyId, formula.colorId],
    queryFn: () => rollFormulasApi.history(formula.recipeFamilyId, formula.colorId),
  });

  return (
    <Modal
      title={`${t('formula.history')} — ${formula.recipeFamilyName} · ${formula.colorName}`}
      onClose={onClose}
      wide
    >
      {(history.data ?? []).map((version) => (
        <section key={version.id} className="mb-4 rounded-control border border-line p-3">
          <p className="mb-2 text-sm font-semibold text-ink">
            {t('formula.version')} {version.versionNumber}
            {version.isCurrent && (
              <span className="ms-2 rounded-full bg-ok-soft px-2 py-0.5 text-xs text-ok">
                {t('formula.current')}
              </span>
            )}
            <span className="ms-2 font-normal text-ink-muted">
              {version.createdByName}, {formatMoment(version.createdAt)}
            </span>
          </p>
          <p className="text-sm text-ink-soft">
            {version.ingredients
              .map(
                (i) =>
                  `${i.materialCode} ${String(i.percentage)}${i.addedOnTop ? ` kg/100 kg` : '%'}`,
              )
              .join(' · ')}
          </p>
          {version.notes !== null && (
            <p className="mt-1 text-xs text-ink-muted">{version.notes}</p>
          )}
        </section>
      ))}
    </Modal>
  );
}
