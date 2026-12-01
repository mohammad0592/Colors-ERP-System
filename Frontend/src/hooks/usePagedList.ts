import { keepPreviousData, useInfiniteQuery, type QueryKey } from '@tanstack/react-query';
import { useCallback } from 'react';
import type { Page } from '../lib/paging';

export interface PagedList<T, P extends Page<T>> {
  /** Every row loaded so far, page after page, in the list's order. */
  items: T[];
  /** Every row the filters match, loaded or not. Null until the first page arrives. */
  total: number | null;
  /** The first page, for anything else the server sends with it (a list's totals). */
  firstPage: P | null;
  isPending: boolean;
  isError: boolean;
  hasMore: boolean;
  isLoadingMore: boolean;
  loadMore: () => void;
}

/**
 * A list read a page at a time as it is scrolled (specification section 19.41).
 *
 * The key names the list and its filters: change a filter and the list starts again from
 * its first page, rather than mixing pages read under two different filters. Invalidating
 * any key it starts with — `['pallets']` — reloads it like any other query.
 */
export function usePagedList<T, P extends Page<T> = Page<T>>(
  key: QueryKey,
  readPage: (after: string | null) => Promise<P>,
  options: { enabled?: boolean } = {},
): PagedList<T, P> {
  const query = useInfiniteQuery({
    queryKey: key,
    queryFn: ({ pageParam }) => readPage(pageParam),
    initialPageParam: null as string | null,
    getNextPageParam: (last) => last.next,
    enabled: options.enabled ?? true,
    // While a new filter's first page comes, the rows already on screen stay there rather
    // than the list emptying and the search box losing its place.
    placeholderData: keepPreviousData,
  });

  const pages = query.data?.pages ?? [];
  const { hasNextPage, isFetchingNextPage, fetchNextPage } = query;

  // The same function from render to render while nothing about loading changes, so the
  // marker at the bottom of the list is not set up again each time the list redraws.
  const loadMore = useCallback(() => {
    // Never two requests for the same page: the marker at the bottom can be seen again
    // before the first answer has come back.
    if (hasNextPage && !isFetchingNextPage) {
      void fetchNextPage();
    }
  }, [hasNextPage, isFetchingNextPage, fetchNextPage]);

  return {
    items: pages.flatMap((page) => page.items),
    total: pages[0]?.total ?? null,
    firstPage: pages[0] ?? null,
    isPending: query.isPending,
    isError: query.isError,
    hasMore: hasNextPage,
    isLoadingMore: isFetchingNextPage,
    loadMore,
  };
}
