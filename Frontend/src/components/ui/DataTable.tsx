import type { ReactElement, ReactNode } from 'react';
import { Icon } from './Icon';

export type SortOrder = 'asc' | 'desc';

export interface Column {
  /** What the column is. For one of buttons it is only read out, not shown. */
  label: string;
  /** Figures: against the end, so that their digits line up. */
  end?: boolean;
  hidden?: boolean;
  /** Present on a column the list can be put in order by. `null` is not by this one now. */
  sort?: { order: SortOrder | null; onSort: () => void };
}

/**
 * A list of records: a table where there is room, cards where there is not (specification
 * section 19.79; how is in `index.css`).
 *
 * The roles are written out although a table has them already. Drawn as cards it is no
 * longer laid out as a table, and some browsers then stop telling a screen reader it is one.
 */
export function DataTable({
  label,
  columns,
  stacks = true,
  footer,
  children,
}: {
  label: string;
  columns: Column[];
  /** False keeps a small table of figures a table, however narrow. */
  stacks?: boolean;
  footer?: ReactNode;
  children: ReactNode;
}): ReactElement {
  return (
    <div className="data-table-frame">
      <table
        role="table"
        aria-label={label}
        className={stacks ? 'data-table stacks' : 'data-table'}
      >
        <thead role="rowgroup">
          <tr role="row">
            {columns.map((column) => (
              <Heading key={column.label} column={column} />
            ))}
          </tr>
        </thead>
        <tbody role="rowgroup">{children}</tbody>
        {footer !== undefined && <tfoot role="rowgroup">{footer}</tfoot>}
      </table>
    </div>
  );
}

function Heading({ column }: { column: Column }): ReactElement {
  const { label, end = false, hidden = false, sort } = column;
  const order = sort?.order ?? null;
  return (
    <th
      role="columnheader"
      scope="col"
      className={end ? 'cell-end' : undefined}
      aria-sort={
        order === null ? undefined : order === 'asc' ? 'ascending' : 'descending'
      }
    >
      {sort === undefined ? (
        <span className={hidden ? 'sr-only' : undefined}>{label}</span>
      ) : (
        <button
          type="button"
          className={`-my-1 inline-flex min-h-8 items-center gap-1 hover:text-ink ${end ? 'flex-row-reverse' : ''} ${order === null ? '' : 'text-brand-700'}`}
          onClick={sort.onSort}
        >
          {label}
          {/* Its place is kept while empty, so the headings do not shift when pressed. */}
          <span className={order === null ? 'invisible' : undefined}>
            <Icon name={order === 'asc' ? 'arrowUp' : 'arrowDown'} className="size-3.5" />
          </span>
        </button>
      )}
    </th>
  );
}

export function Row({
  chosen = false,
  children,
}: {
  chosen?: boolean;
  children: ReactNode;
}): ReactElement {
  return (
    <tr role="row" data-chosen={chosen}>
      {children}
    </tr>
  );
}

export function Cell({
  label,
  end = false,
  wide = false,
  none = false,
  className = '',
  children,
}: {
  /** What this is, said beside it on a card. Leave out where it speaks for itself. */
  label?: string;
  end?: boolean;
  /** The whole width of a card: what the record is, and its buttons. */
  wide?: boolean;
  /** There is nothing to say: a dash in a table, left out of a card. */
  none?: boolean;
  className?: string;
  children?: ReactNode;
}): ReactElement {
  return (
    <td
      role="cell"
      data-label={label}
      className={[
        end ? 'cell-end' : '',
        wide ? 'cell-wide' : '',
        none ? 'cell-none' : '',
        className,
      ]
        .filter((name) => name !== '')
        .join(' ')}
    >
      {none ? '—' : children}
    </td>
  );
}

/** Where the rows will be while they are read, so the page does not jump when they come. */
export function TableSkeleton({ label }: { label: string }): ReactElement {
  return (
    <div role="status" aria-label={label} className="animate-pulse">
      {[0, 1, 2, 3, 4].map((row) => (
        <div
          key={row}
          className="flex items-center gap-6 border-b border-line px-4 py-5 last:border-0"
        >
          <span className="h-3 w-1/3 rounded-full bg-line" />
          <span className="h-3 w-1/5 rounded-full bg-line" />
          <span className="ms-auto h-3 w-1/6 rounded-full bg-line" />
        </div>
      ))}
    </div>
  );
}

/** Nothing to list: why, and what to do about it. */
export function EmptyState({
  icon = 'search',
  text,
  failed = false,
  action,
}: {
  icon?: string;
  text: string;
  failed?: boolean;
  action?: { label: string; onPress: () => void } | undefined;
}): ReactElement {
  return (
    <div
      role={failed ? 'alert' : undefined}
      className="flex flex-col items-center gap-3 px-6 py-12 text-center"
    >
      <span
        className={`grid size-12 place-items-center rounded-full ${failed ? 'bg-bad-soft text-bad-ink' : 'bg-canvas text-ink-soft'}`}
      >
        <Icon name={failed ? 'warning' : icon} />
      </span>
      <p className="max-w-sm text-sm text-ink-soft">{text}</p>
      {action !== undefined && (
        <button
          type="button"
          className="min-h-touch rounded-control border border-line px-4 text-sm font-semibold text-brand-700 hover:bg-brand-50"
          onClick={action.onPress}
        >
          {action.label}
        </button>
      )}
    </div>
  );
}
