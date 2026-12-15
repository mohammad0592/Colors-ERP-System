import type { ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';

/**
 * Under a list of people: how many were deleted but are still named by a record, and the
 * way to see them and bring one back (specification section 19.70). Nothing when there are
 * none, which is the usual case.
 */
export function ShowDeleted({
  count,
  shown,
  onChange,
}: {
  count: number;
  shown: boolean;
  onChange: (shown: boolean) => void;
}): ReactElement | null {
  const { t } = useTranslation();
  if (count === 0) {
    return null;
  }
  return (
    <button
      type="button"
      className="mt-2 text-sm font-medium text-ink-muted hover:text-ink hover:underline"
      onClick={() => {
        onChange(!shown);
      }}
    >
      {shown ? t('people.hideDeleted') : `${t('people.showDeleted')} (${String(count)})`}
    </button>
  );
}
