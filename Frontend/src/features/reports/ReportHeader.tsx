import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';

/** What a report is of, and the button that saves it as an Excel file. */
export function ReportHeader({
  title,
  subtitle,
  onExport,
}: {
  title: string;
  subtitle?: string;
  onExport: () => Promise<void>;
}): ReactElement {
  const { t } = useTranslation();
  const [exporting, setExporting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function exportExcel(): Promise<void> {
    setError(null);
    setExporting(true);
    try {
      await onExport();
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.message : t('msg.reportFailed'));
    } finally {
      setExporting(false);
    }
  }

  return (
    <>
      <section className="card mb-4 flex flex-wrap items-center justify-between gap-4 p-5">
        <div>
          <h2 className="text-lg font-bold text-ink">{title}</h2>
          {subtitle !== undefined && <p className="text-sm text-ink-muted">{subtitle}</p>}
        </div>
        <button
          type="button"
          className="btn-primary w-auto px-5"
          disabled={exporting}
          onClick={() => {
            void exportExcel();
          }}
        >
          {exporting ? t('thermoRpt.exporting') : t('thermoRpt.export')}
        </button>
      </section>

      {error !== null && (
        <p
          role="alert"
          className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
        >
          {error}
        </p>
      )}
    </>
  );
}
