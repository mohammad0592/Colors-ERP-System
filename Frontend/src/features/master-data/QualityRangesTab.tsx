import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { qualityApi, type QualityRangeDto } from '../quality/api';

/**
 * What one piece of each product should weigh, for Quality Control (specification
 * section 19.46).
 *
 * One row a product, each saved on its own. A sample of a product with no range cannot
 * be judged, so Quality Control is told to have it set here first. Changing a range
 * changes how the next samples are judged; the ones already taken keep the range they
 * were judged by.
 */
export function QualityRangesTab(): ReactElement {
  const { t } = useTranslation();
  const ranges = useQuery({
    queryKey: ['quality-ranges'],
    queryFn: () => qualityApi.ranges(),
  });

  if (ranges.isPending) {
    return <p className="p-6 text-ink-muted">{t('common.loading')}</p>;
  }

  if (ranges.isError) {
    return <p className="p-6 text-bad">{t('quality.rangesLoadFailed')}</p>;
  }

  return (
    <div className="card overflow-x-auto p-5">
      <p className="mb-4 max-w-3xl text-sm text-ink-muted">
        {t('quality.rangesExplain')}
      </p>
      <table className="w-full text-start text-sm">
        <thead>
          <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
            <th className="py-2 pe-3 font-semibold">{t('term.product')}</th>
            <th className="px-3 py-2 font-semibold">{t('quality.minG')}</th>
            <th className="px-3 py-2 font-semibold">{t('quality.maxG')}</th>
            <th className="py-2 ps-3" />
          </tr>
        </thead>
        <tbody>
          {ranges.data.map((range) => (
            <RangeRow key={range.productId} range={range} />
          ))}
        </tbody>
      </table>
    </div>
  );
}

function RangeRow({ range }: { range: QualityRangeDto }): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [min, setMin] = useState(
    range.minPieceWeight === null ? '' : String(range.minPieceWeight),
  );
  const [max, setMax] = useState(
    range.maxPieceWeight === null ? '' : String(range.maxPieceWeight),
  );
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);
  const [isSaving, setIsSaving] = useState(false);

  const changed =
    min !== (range.minPieceWeight === null ? '' : String(range.minPieceWeight)) ||
    max !== (range.maxPieceWeight === null ? '' : String(range.maxPieceWeight));

  async function save(): Promise<void> {
    setError(null);
    setSaved(false);
    setIsSaving(true);
    try {
      // Both boxes empty clears the range; anything else is sent for the server to check.
      const toNumber = (text: string): number | null =>
        text.trim() === '' ? null : Number(text);
      await qualityApi.saveRange(range.productId, toNumber(min), toNumber(max));
      setSaved(true);
      void queryClient.invalidateQueries({ queryKey: ['quality-ranges'] });
      void queryClient.invalidateQueries({ queryKey: ['quality-board'] });
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setIsSaving(false);
    }
  }

  return (
    <tr className="border-b border-line align-top last:border-0">
      <td className={`py-3 pe-3 ${range.isActive ? 'text-ink' : 'text-ink-muted'}`}>
        <span className="font-medium">{range.productName}</span>
        {range.arabicName !== null && (
          <span className="block text-xs text-ink-muted" dir="rtl">
            {range.arabicName}
          </span>
        )}
        {!range.isActive && (
          <span className="block text-xs">{t('quality.inactive')}</span>
        )}
        {error !== null && (
          <span role="alert" className="mt-1 block text-xs font-medium text-bad">
            {error}
          </span>
        )}
      </td>
      <td className="px-3 py-3">
        <input
          type="number"
          inputMode="decimal"
          step="0.01"
          min="0"
          aria-label={`${t('quality.minG')} — ${range.productName}`}
          className="field-input h-10 w-28 py-0 text-end"
          value={min}
          disabled={isSaving}
          onChange={(event) => {
            setMin(event.target.value);
            setSaved(false);
          }}
        />
      </td>
      <td className="px-3 py-3">
        <input
          type="number"
          inputMode="decimal"
          step="0.01"
          min="0"
          aria-label={`${t('quality.maxG')} — ${range.productName}`}
          className="field-input h-10 w-28 py-0 text-end"
          value={max}
          disabled={isSaving}
          onChange={(event) => {
            setMax(event.target.value);
            setSaved(false);
          }}
        />
      </td>
      <td className="py-3 ps-3 text-end whitespace-nowrap">
        {saved && !changed ? (
          <span className="text-sm font-medium text-ok">{t('quality.rangeSaved')}</span>
        ) : (
          <button
            type="button"
            className="min-h-10 rounded-control border border-line px-4 text-sm font-semibold text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700 disabled:opacity-50"
            disabled={isSaving || !changed}
            onClick={() => {
              void save();
            }}
          >
            {t('common.save')}
          </button>
        )}
      </td>
    </tr>
  );
}
