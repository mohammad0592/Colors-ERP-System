import type { MaterialPeriodDto, MaterialStockDto, StockBalanceDto } from './api';

/**
 * Which materials the store's table shows (specification section 19.78). All of them are on
 * the screen already, so this is worked out here rather than asked of the server again.
 */

/**
 * How a material stands. `moved` and `still` are about the days chosen, and mean nothing
 * without them.
 */
export type Level = 'some' | 'low' | 'none' | 'moved' | 'still';

export const LEVELS: readonly Level[] = ['some', 'low', 'none', 'moved', 'still'];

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
): MaterialRow[] {
  const wanted = search.trim().toLowerCase();
  return rows.filter(
    ({ stock }) =>
      (categoryId === '' || String(stock.categoryId) === categoryId) &&
      (wanted === '' ||
        stock.name.toLowerCase().includes(wanted) ||
        stock.code.toLowerCase().includes(wanted)),
  );
}

export function isAt(level: Level, { stock, balance }: MaterialRow): boolean {
  switch (level) {
    case 'some':
      return stock.currentQuantity > 0;
    case 'low':
      return stock.isBelowMinimum;
    case 'none':
      return stock.currentQuantity <= 0;
    case 'moved':
      return balance !== null && balance.movements > 0;
    case 'still':
      return balance?.movements === 0;
  }
}
