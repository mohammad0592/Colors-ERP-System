import type { SortOrder } from '../../components/ui/DataTable';
import type { MaterialPeriodDto, MaterialStockDto, StockBalanceDto } from './api';

/**
 * Which materials the store's table shows, and in what order (specification sections 19.78
 * and 19.79). All of them are on the screen already, so this is worked out here rather than
 * asked of the server again.
 */

/** How much there is of a material now. */
export type Level = 'some' | 'low' | 'none';

export const LEVELS: readonly Level[] = ['some', 'low', 'none'];

export interface MaterialRow {
  stock: MaterialStockDto;
  /** Over the days chosen; null while there are none, or they are still being read. */
  balance: StockBalanceDto | null;
}

export function rowsOf(
  stock: MaterialStockDto[],
  period: MaterialPeriodDto[] | undefined,
): MaterialRow[] {
  const balances = new Map((period ?? []).map((row) => [row.materialId, row.balance]));
  return stock.map((row) => ({
    stock: row,
    balance: balances.get(row.materialId) ?? null,
  }));
}

export function matching(
  rows: MaterialRow[],
  search: string,
  categoryId: string,
  /** "yes" for what moved in the days chosen, "no" for what did not, empty for both. */
  moved: string,
): MaterialRow[] {
  const wanted = search.trim().toLowerCase();
  return rows.filter(
    ({ stock, balance }) =>
      (categoryId === '' || String(stock.categoryId) === categoryId) &&
      (wanted === '' ||
        stock.name.toLowerCase().includes(wanted) ||
        stock.code.toLowerCase().includes(wanted)) &&
      (moved === '' || (balance !== null && balance.movements > 0 === (moved === 'yes'))),
  );
}

export function isAt(level: Level, { stock }: MaterialRow): boolean {
  switch (level) {
    case 'some':
      return stock.currentQuantity > 0;
    case 'low':
      return stock.isBelowMinimum;
    case 'none':
      return stock.currentQuantity <= 0;
  }
}

/** What the table can be put in order by. */
export type SortKey = 'name' | 'stock' | 'opening' | 'in' | 'out' | 'closing';

export interface Sort {
  by: SortKey;
  order: SortOrder;
}

const KEYS: readonly string[] = ['name', 'stock', 'opening', 'in', 'out', 'closing'];

/** Read from the address: "stock.desc". Anything else is the store's own order. */
export function parseSort(text: string): Sort | null {
  const [by = '', order] = text.split('.');
  return KEYS.includes(by) && (order === 'asc' || order === 'desc')
    ? { by: by as SortKey, order }
    : null;
}

/**
 * What pressing a heading asks for. The first press gives what is usually wanted — names
 * from A, figures from the most — the second turns it round, and the third puts back the
 * store's own order.
 */
export function nextSort(now: Sort | null, by: SortKey): Sort | null {
  const first: SortOrder = by === 'name' ? 'asc' : 'desc';
  if (now?.by !== by) return { by, order: first };
  return now.order === first ? { by, order: first === 'asc' ? 'desc' : 'asc' } : null;
}

export function sorted(rows: MaterialRow[], sort: Sort | null): MaterialRow[] {
  if (sort === null) return rows;
  const way = sort.order === 'asc' ? 1 : -1;
  const value = ({ stock, balance }: MaterialRow): number =>
    sort.by === 'name' || sort.by === 'stock'
      ? stock.currentQuantity
      : (balance?.[sort.by] ?? 0);
  return [...rows].sort((a, b) =>
    sort.by === 'name'
      ? way * a.stock.name.localeCompare(b.stock.name)
      : way * (value(a) - value(b)),
  );
}
