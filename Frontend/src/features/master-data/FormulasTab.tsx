import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { recipesApi } from '../recipes/api';
import { formatMoment } from '../shifts/shiftFormat';
import { rollFormulasApi, type RollFormulaDto } from './api';
import { FormulaDialog, FormulaHistoryDialog } from './FormulaDialog';

/**
 * The roll formulas (specification section 19.52): what goes into the rolls of each main
 * recipe in each colour, as the factory writes it.
 *
 * Two stages. The mixture — GPPS (part of it recycled material, for white and black normal
 * rolls), the colourant and the additives — adds up to 100%, and 1000 kg of it makes 1000 kg
 * of rolls. The talc goes on top, so much on every 100 kg of mixture. The weight box works
 * the kilograms out for any mixture, so the formula can be read the way the mixer is filled.
 *
 * For reference: nothing calculates from it yet. A change writes a new version and keeps the
 * old one, so what the formula was on any day stays on record.
 */
export function FormulasTab(): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [familyId, setFamilyId] = useState<number | null>(null);
  const [weight, setWeight] = useState('1000');
  const [editing, setEditing] = useState<RollFormulaDto | 'new' | null>(null);
  const [history, setHistory] = useState<RollFormulaDto | null>(null);

  const families = useQuery({
    queryKey: ['recipe-families', 'active'],
    queryFn: () => recipesApi.families(false),
  });
  const formulas = useQuery({
    queryKey: ['roll-formulas'],
    queryFn: () => rollFormulasApi.current(),
  });

  const chosen = familyId ?? families.data?.[0]?.id ?? null;
  const shown = (formulas.data ?? []).filter((f) => f.recipeFamilyId === chosen);
  const mixture = Number(weight) > 0 ? Number(weight) : 0;

  if (formulas.isPending || families.isPending) {
    return <p className="p-6 text-ink-muted">{t('common.loading')}</p>;
  }

  return (
    <>
      <div className="mb-4 flex flex-wrap items-end justify-between gap-4">
        <div className="flex flex-wrap gap-2">
          {(families.data ?? []).map((family) => (
            <button
              key={family.id}
              type="button"
              onClick={() => {
                setFamilyId(family.id);
              }}
              className={[
                'min-h-9 rounded-full border px-4 text-sm font-medium transition-colors',
                chosen === family.id
                  ? 'border-brand-600 bg-brand-50 text-brand-700'
                  : 'border-line text-ink-soft hover:border-brand-200 hover:bg-brand-50',
              ].join(' ')}
            >
              {family.name}
            </button>
          ))}
        </div>

        <div className="flex items-end gap-3">
          <div>
            <label className="field-label" htmlFor="formula-weight">
              {t('formula.mixtureKg')}
            </label>
            <input
              id="formula-weight"
              type="number"
              min="0"
              step="1"
              className="field-input h-10 w-32 text-end"
              value={weight}
              onChange={(event) => {
                setWeight(event.target.value);
              }}
            />
          </div>
          <button
            type="button"
            className="btn-primary h-10 w-auto px-5"
            disabled={chosen === null}
            onClick={() => {
              setEditing('new');
            }}
          >
            {t('formula.newFormula')}
          </button>
        </div>
      </div>

      <p className="mb-4 text-sm text-ink-muted">{t('formula.explain')}</p>

      {shown.length === 0 && (
        <p className="card p-8 text-center text-ink-muted">{t('formula.none')}</p>
      )}

      <div className="grid gap-4 lg:grid-cols-2">
        {shown.map((formula) => (
          <FormulaCard
            key={formula.id}
            formula={formula}
            mixture={mixture}
            onEdit={() => {
              setEditing(formula);
            }}
            onHistory={() => {
              setHistory(formula);
            }}
          />
        ))}
      </div>

      {editing !== null && chosen !== null && (
        <FormulaDialog
          formula={editing === 'new' ? null : editing}
          recipeFamilyId={editing === 'new' ? chosen : editing.recipeFamilyId}
          takenColourIds={shown.map((f) => f.colorId)}
          onClose={() => {
            setEditing(null);
          }}
          onSaved={() => {
            void queryClient.invalidateQueries({ queryKey: ['roll-formulas'] });
            void queryClient.invalidateQueries({ queryKey: ['roll-formula-history'] });
          }}
        />
      )}

      {history !== null && (
        <FormulaHistoryDialog
          formula={history}
          onClose={() => {
            setHistory(null);
          }}
        />
      )}
    </>
  );
}

/**
 * One formula: the mixture with the resin at its head and its new/recycled split, what goes
 * on top, and the kilograms of each for the weight in the box.
 */
function FormulaCard({
  formula,
  mixture,
  onEdit,
  onHistory,
}: {
  formula: RollFormulaDto;
  mixture: number;
  onEdit: () => void;
  onHistory: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const inMix = formula.ingredients.filter((i) => !i.addedOnTop);
  const onTop = formula.ingredients.filter((i) => i.addedOnTop);
  const resin = inMix.filter((i) => i.isResin);
  const resinTotal = resin.reduce((sum, i) => sum + i.percentage, 0);

  return (
    <section className="card p-5">
      <div className="mb-3 flex flex-wrap items-start justify-between gap-2 border-b border-line pb-3">
        <div>
          <h3 className="text-lg font-bold text-ink">
            {formula.recipeFamilyName} · {formula.colorName}
          </h3>
          <p className="text-xs text-ink-muted">
            {t('formula.version')} {formula.versionNumber} · {formula.createdByName},{' '}
            {formatMoment(formula.createdAt)}
          </p>
        </div>
        <div className="flex gap-2">
          {formula.versionNumber > 1 && (
            <button
              type="button"
              className="min-h-9 rounded-control border border-line px-3 text-sm font-medium text-ink-soft hover:bg-canvas"
              onClick={onHistory}
            >
              {t('formula.history')}
            </button>
          )}
          <button
            type="button"
            className="min-h-9 rounded-control border border-line px-3 text-sm font-medium text-ink-soft hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
            onClick={onEdit}
          >
            {t('formula.change')}
          </button>
        </div>
      </div>

      {/* The resin as the factory says it: GPPS 98.5% — 75% new, 25% recycled. */}
      {resin.length > 1 && (
        <p className="mb-2 rounded-control bg-canvas px-3 py-2 text-xs text-ink-soft">
          {t('formula.resin')} {round(resinTotal)}% —{' '}
          {resin
            .map(
              (i) =>
                `${i.materialName} ${String(round((i.percentage / resinTotal) * 100))}%`,
            )
            .join(' · ')}
        </p>
      )}

      <table className="w-full text-start text-sm">
        <thead>
          <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
            <th className="py-2 pe-3 text-start font-semibold">{t('term.material')}</th>
            <th className="px-3 py-2 text-end font-semibold">%</th>
            <th className="py-2 ps-3 text-end font-semibold">kg</th>
          </tr>
        </thead>
        <tbody>
          {inMix.map((i) => (
            <tr key={i.materialId} className="border-b border-line">
              <td className="py-1.5 pe-3 text-ink">
                <span className="me-2 font-mono text-xs text-ink-muted">
                  {i.materialCode}
                </span>
                {i.materialName}
                {/* From containers of the formula's own colour (section 19.48). */}
                {i.isRecycled && (
                  <span className="ms-2 rounded-full bg-canvas px-2 py-0.5 text-xs text-ink-soft">
                    {formula.colorName}
                  </span>
                )}
              </td>
              <td className="px-3 py-1.5 text-end tabular-nums text-ink">
                {i.percentage}
              </td>
              <td className="py-1.5 ps-3 text-end tabular-nums text-ink-soft">
                {round((mixture * i.percentage) / 100)}
              </td>
            </tr>
          ))}
          <tr className="border-b-2 border-line font-semibold">
            <td className="py-1.5 pe-3 text-ink">{t('formula.mixture')}</td>
            <td className="px-3 py-1.5 text-end tabular-nums">
              {round(inMix.reduce((sum, i) => sum + i.percentage, 0))}
            </td>
            <td className="py-1.5 ps-3 text-end tabular-nums">{round(mixture)}</td>
          </tr>
          {onTop.map((i) => (
            <tr key={i.materialId} className="border-b border-line last:border-0">
              <td className="py-1.5 pe-3 text-ink">
                <span className="me-2 font-mono text-xs text-ink-muted">
                  {i.materialCode}
                </span>
                {i.materialName}
                <span className="ms-2 text-xs text-ink-muted">
                  {t('formula.onTopPer100')} {i.percentage} kg
                </span>
              </td>
              <td className="px-3 py-1.5 text-end text-xs text-ink-muted">
                {t('formula.onTop')}
              </td>
              <td className="py-1.5 ps-3 text-end tabular-nums text-ink-soft">
                {round((mixture * i.percentage) / 100)}
              </td>
            </tr>
          ))}
        </tbody>
      </table>

      {formula.notes !== null && (
        <p className="mt-2 text-xs text-ink-muted">{formula.notes}</p>
      )}
    </section>
  );
}

function round(value: number): number {
  return Math.round(value * 1000) / 1000;
}
