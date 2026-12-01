import { useEffect, useRef, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';

interface LoadMoreProps {
  hasMore: boolean;
  isLoadingMore: boolean;
  onLoadMore: () => void;
  /** How many rows are on screen and how many there are, for the line under the list. */
  shown: number;
  total: number | null;
}

/**
 * The bottom of a list read a page at a time (specification section 19.41).
 *
 * The next page is asked for when this line comes near the screen — a screen's height
 * before it is reached, so on a tablet the rows are usually there by the time the finger
 * gets to them. A browser that cannot watch for that gets a button instead, so the rest
 * of the list is never out of reach.
 */
export function LoadMore({
  hasMore,
  isLoadingMore,
  onLoadMore,
  shown,
  total,
}: LoadMoreProps): ReactElement {
  const { t } = useTranslation();
  const marker = useRef<HTMLDivElement | null>(null);
  const canWatch = typeof IntersectionObserver !== 'undefined';

  useEffect(() => {
    const element = marker.current;
    if (!canWatch || element === null || !hasMore) {
      return;
    }

    const watcher = new IntersectionObserver(
      (entries) => {
        if (entries.some((entry) => entry.isIntersecting)) {
          onLoadMore();
        }
      },
      { rootMargin: '600px 0px' },
    );
    watcher.observe(element);
    return () => {
      watcher.disconnect();
    };
  }, [canWatch, hasMore, onLoadMore]);

  return (
    <div
      ref={marker}
      className="flex flex-col items-center gap-2 py-4 text-xs text-ink-muted"
      aria-live="polite"
    >
      {isLoadingMore && <span>{t('list.loadingMore')}</span>}
      {!isLoadingMore && hasMore && !canWatch && (
        <button
          type="button"
          className="min-h-9 rounded-control border border-line px-4 text-sm font-medium text-ink-soft hover:bg-canvas"
          onClick={onLoadMore}
        >
          {t('list.loadMore')}
        </button>
      )}
      {total !== null && shown > 0 && (
        <span>
          {shown} / {total} {t('list.shown')}
        </span>
      )}
    </div>
  );
}
