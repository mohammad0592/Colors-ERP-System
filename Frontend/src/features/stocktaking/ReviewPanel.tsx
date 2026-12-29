import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { ConfirmDialog, type ConfirmRequest } from '../../components/ui/ConfirmDialog';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import type { TranslationKey } from '../../lib/i18n/en';
import {
  stocktakeApi,
  type ReviewGroup,
  type StocktakeDto,
  type StocktakeReviewLineDto,
} from './api';
import { choiceWords } from './choices';
import { inOrder, kindWord } from './counted';

const GROUPS: { group: ReviewGroup; title: TranslationKey; note: TranslationKey }[] = [
  {
    group: 'Missing',
    title: 'stocktake.group.missing',
    note: 'stocktake.group.missingNote',
  },
  { group: 'Found', title: 'stocktake.group.found', note: 'stocktake.group.foundNote' },
  { group: 'Moved', title: 'stocktake.group.moved', note: 'stocktake.group.movedNote' },
  {
    group: 'Weighed',
    title: 'stocktake.group.weighed',
    note: 'stocktake.group.weighedNote',
  },
  {
    group: 'Attention',
    title: 'stocktake.group.attention',
    note: 'stocktake.group.attentionNote',
  },
  {
    group: 'Unknown',
    title: 'stocktake.group.unknown',
    note: 'stocktake.group.unknownNote',
  },
];

/** The same groups once applied: what was done, not what is about to be. */
const CHANGED: { group: ReviewGroup; title: TranslationKey }[] = [
  { group: 'Missing', title: 'stocktake.changed.missing' },
  { group: 'Found', title: 'stocktake.changed.found' },
  { group: 'Moved', title: 'stocktake.changed.moved' },
  { group: 'Weighed', title: 'stocktake.changed.weighed' },
];

/** The differences, grouped, each ticked to be applied unless taken out. */
export function ReviewPanel({
  stocktake,
  onApplied,
  onBack,
}: {
  stocktake: StocktakeDto;
  onApplied: () => void;
  onBack: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const review = useQuery({
    queryKey: ['stocktake-review', stocktake.id],
    queryFn: () => stocktakeApi.review(stocktake.id),
    staleTime: 0,
  });
  // Left out of applying: unticked.
  const [left, setLeft] = useState<Set<string>>(() => new Set());
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [applying, setApplying] = useState(false);

  if (review.isPending) {
    return <p className="text-ink-muted">{t('stocktake.working')}</p>;
  }

  if (review.isError) {
    return <p className="text-bad">{t('stocktake.loadFailed')}</p>;
  }

  const data = review.data;
  const applicable = data.lines.filter((l) => l.canApply);
  const going = applicable.filter((l) => !left.has(l.key)).length;
  const notCounted = choiceWords(stocktake, t, false);

  async function apply(): Promise<void> {
    setError(null);
    setApplying(true);
    try {
      await stocktakeApi.apply(stocktake.id, [...left]);
      onApplied();
      await queryClient.invalidateQueries({ queryKey: ['stocktake', stocktake.id] });
      await queryClient.invalidateQueries({ queryKey: ['stocktakes'] });
      // Statuses changed across the stock lists.
      void queryClient.invalidateQueries({ queryKey: ['produced-stock'] });
      for (const key of [
        'inventory',
        'inventory-movements',
        'recycled-stock',
        'recycled-containers',
      ]) {
        void queryClient.invalidateQueries({ queryKey: [key] });
      }
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setApplying(false);
    }
  }

  function toggle(lines: StocktakeReviewLineDto[], on: boolean): void {
    setLeft((current) => {
      const next = new Set(current);
      for (const line of lines) {
        if (on) {
          next.delete(line.key);
        } else {
          next.add(line.key);
        }
      }
      return next;
    });
  }

  return (
    <>
      <div className="mb-5 grid grid-cols-2 gap-3 sm:grid-cols-4">
        {stocktake.countsRolls && (
          <Count
            label={t('term.rolls')}
            value={data.rollsScanned}
            of={data.rollsExpected}
          />
        )}
        {stocktake.countsBagsAndPallets && (
          <>
            <Count
              label={t('term.bags')}
              value={data.bagsScanned}
              of={data.bagsExpected}
            />
            <Count
              label={t('stocktake.pallets')}
              value={data.palletsScanned}
              of={data.palletsExpected}
            />
          </>
        )}
        {stocktake.countsRecycle && (
          <Count
            label={t('stocktake.containers')}
            value={data.containersScanned}
            of={data.containersExpected}
          />
        )}
      </div>
      <p className="mb-5 text-xs text-ink-muted">{t('stocktake.expectedNote')}</p>

      {notCounted !== '' && (
        <p className="mb-5 rounded-control border border-line bg-canvas px-4 py-3 text-sm text-ink-soft">
          {t('stocktake.notCounted')}{' '}
          <span className="font-semibold text-ink">{notCounted}</span>.{' '}
          {t('stocktake.notCountedNote')}
        </p>
      )}

      {data.recycled.length > 0 && (
        <section className="mb-6">
          <h3 className="mb-1 text-sm font-bold text-ink">
            {t('recycler.recycledMaterial')}
          </h3>
          <p className="mb-2 text-xs text-ink-muted">{t('stocktake.recycledNote')}</p>
          <div className="overflow-x-auto rounded-control border border-line">
            <table className="w-full text-start text-sm">
              <thead>
                <tr className="border-b border-line text-xs text-ink-muted">
                  <th className="px-3 py-2 text-start font-semibold">
                    {t('term.material')}
                  </th>
                  <th className="px-3 py-2 text-end font-semibold">
                    {t('stocktake.inInventory')}
                  </th>
                  <th className="px-3 py-2 text-end font-semibold">
                    {t('stocktake.inCounted')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {data.recycled.map((material) => (
                  <tr key={material.code} className="border-b border-line last:border-0">
                    <td className="px-3 py-2 text-ink-soft">
                      <span className="font-mono text-xs font-semibold text-ink">
                        {material.code}
                      </span>{' '}
                      {material.name}
                    </td>
                    <td className="px-3 py-2 text-end text-ink-muted tabular-nums">
                      {material.inStock} kg
                    </td>
                    <td className="px-3 py-2 text-end font-semibold text-ink tabular-nums">
                      {material.counted} kg
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}

      {data.lines.length === 0 && (
        <p className="mb-5 rounded-control border border-s-4 border-ok/30 border-s-ok bg-ok-soft px-4 py-3 text-sm font-medium text-ok">
          {t('stocktake.noDifferences')}
        </p>
      )}

      {GROUPS.map(({ group, title, note }) => {
        const lines = inOrder(data.lines.filter((l) => l.group === group));
        if (lines.length === 0) {
          return null;
        }
        const ticks = lines.filter((l) => l.canApply);
        return (
          <section key={group} className="mb-6">
            <div className="mb-1 flex flex-wrap items-center gap-3">
              <h3 className="text-sm font-bold text-ink">
                {t(title)} <span className="text-ink-muted">({lines.length})</span>
              </h3>
              {ticks.length > 0 && (
                <>
                  <button
                    type="button"
                    className="text-xs font-medium text-brand-700 hover:underline"
                    onClick={() => {
                      toggle(ticks, true);
                    }}
                  >
                    {t('stocktake.tickAll')}
                  </button>
                  <button
                    type="button"
                    className="text-xs font-medium text-ink-muted hover:underline"
                    onClick={() => {
                      toggle(ticks, false);
                    }}
                  >
                    {t('stocktake.untickAll')}
                  </button>
                </>
              )}
            </div>
            <p className="mb-2 text-xs text-ink-muted">{t(note)}</p>
            <div className="overflow-x-auto rounded-control border border-line">
              <table className="w-full text-start text-sm">
                <tbody>
                  {lines.map((line, index) => (
                    <tr
                      key={`${line.key}-${String(index)}`}
                      className="border-b border-line last:border-0"
                    >
                      <td className="w-10 px-3 py-2">
                        {line.canApply && (
                          <input
                            type="checkbox"
                            className="h-4 w-4"
                            aria-label={line.code}
                            checked={!left.has(line.key)}
                            onChange={(event) => {
                              toggle([line], event.target.checked);
                            }}
                          />
                        )}
                      </td>
                      <td className="px-3 py-2 text-xs font-semibold whitespace-nowrap text-ink-muted">
                        {kindWord(line.kind, t)}
                      </td>
                      <td className="px-3 py-2 font-mono text-xs font-semibold whitespace-nowrap text-ink">
                        {line.code}
                      </td>
                      <td className="px-3 py-2 text-ink-soft">{line.description}</td>
                      <td className="px-3 py-2 whitespace-nowrap text-ink-muted">
                        {line.was} →{' '}
                        <span className="font-medium text-ink">{line.now}</span>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>
        );
      })}

      {error !== null && <Alert>{error}</Alert>}

      <div className="flex flex-wrap items-center gap-3">
        <button
          type="button"
          className="btn-primary w-auto px-6"
          disabled={applying}
          onClick={() => {
            setConfirm({
              title: `${t('stocktake.apply')} ${String(stocktake.number)}?`,
              message: `${String(going)} ${t('stocktake.applyNote')}`,
              confirmLabel: t('stocktake.apply'),
              tone: 'primary',
              onConfirm: () => {
                void apply();
              },
            });
          }}
        >
          {applying ? t('common.saving') : `${t('stocktake.apply')} (${String(going)})`}
        </button>
        <button
          type="button"
          className="min-h-touch rounded-control border border-line px-5 text-sm font-semibold text-ink-soft hover:bg-canvas"
          onClick={() => {
            void stocktakeApi.excel(stocktake);
          }}
        >
          {t('stocktake.excel')}
        </button>
        <button
          type="button"
          className="min-h-touch rounded-control border border-line px-5 text-sm font-semibold text-ink-soft hover:bg-canvas"
          onClick={onBack}
        >
          {t('stocktake.backToCounting')}
        </button>
      </div>

      {confirm !== null && (
        <ConfirmDialog
          request={confirm}
          onCancel={() => {
            setConfirm(null);
          }}
        />
      )}
    </>
  );
}

/** What an applied stocktake changed, kept to look back on. */
export function AppliedPanel({
  stocktake,
  isAdmin,
}: {
  stocktake: StocktakeDto;
  isAdmin: boolean;
}): ReactElement {
  const { t } = useTranslation();
  return (
    <>
      <div className="mb-3 flex flex-wrap items-center justify-between gap-3">
        <p className="text-sm text-ink-soft">
          {stocktake.changes.length} {t('stocktake.changesMade')}
        </p>
        {isAdmin && (
          <button
            type="button"
            className="min-h-9 rounded-control border border-line px-4 text-sm font-semibold text-ink-soft hover:bg-canvas"
            onClick={() => {
              void stocktakeApi.excel(stocktake);
            }}
          >
            {t('stocktake.excel')}
          </button>
        )}
      </div>
      {CHANGED.map(({ group, title }) => {
        const changes = inOrder(stocktake.changes.filter((c) => c.group === group));
        return changes.length === 0 ? null : (
          <section key={group} className="mb-5 last:mb-0">
            <h3 className="mb-2 text-sm font-bold text-ink">
              {t(title)} <span className="text-ink-muted">({changes.length})</span>
            </h3>
            <div className="overflow-x-auto rounded-control border border-line">
              <table className="w-full text-start text-sm">
                <tbody>
                  {changes.map((change, index) => (
                    <tr
                      key={`${change.code}-${String(index)}`}
                      className="border-b border-line last:border-0"
                    >
                      <td className="px-3 py-2 text-xs font-semibold whitespace-nowrap text-ink-muted">
                        {kindWord(change.kind, t)}
                      </td>
                      <td className="px-3 py-2 font-mono text-xs font-semibold whitespace-nowrap text-ink">
                        {change.code}
                      </td>
                      <td className="px-3 py-2 text-ink-soft">{change.description}</td>
                      <td className="px-3 py-2 whitespace-nowrap text-ink-muted">
                        {change.was} →{' '}
                        <span className="font-medium text-ink">{change.now}</span>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>
        );
      })}
    </>
  );
}

function Count({
  label,
  value,
  of,
}: {
  label: string;
  value: number;
  of: number;
}): ReactElement {
  return (
    <div className="rounded-control bg-canvas p-3">
      <p className="text-xs font-medium text-ink-muted">{label}</p>
      <p className="mt-1 text-xl font-bold text-ink">
        {value}
        <span className="text-sm font-medium text-ink-muted"> / {of}</span>
      </p>
    </div>
  );
}

function Alert({ children }: { children: string }): ReactElement {
  return (
    <p
      role="alert"
      className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
    >
      {children}
    </p>
  );
}
