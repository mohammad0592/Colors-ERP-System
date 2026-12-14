import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { LoadMore } from '../../components/ui/LoadMore';
import { PageHeader } from '../../components/ui/PageHeader';
import { useAuth } from '../../hooks/useAuth';
import { usePagedList } from '../../hooks/usePagedList';
import { ApiError } from '../../lib/apiClient';
import { RoleNames } from '../../lib/roles';
import { inventoryApi } from '../inventory/api';
import { shiftReportsApi } from '../shifts/api';
import { formatDate } from '../shifts/shiftFormat';
import {
  materialIssueApi,
  type IssueTicketDto,
  type IssueTicketSummaryDto,
  type TicketScope,
} from './api';
import { DraftTicketPanel } from './DraftTicketPanel';
import { IssueTicketDialog } from './IssueTicketDialog';
import { NewTicketDialog } from './NewTicketDialog';

/**
 * Material issue and return (specification sections 7 and 19.38).
 *
 * Two kinds of ticket, the same steps. Raw material from Inventory Manager - R, weighed out
 * and weighed back — the heart of the waste control. Packing from Inventory Manager - P,
 * counted out and counted back, and shown on the line's Packaging screen and its report.
 * Each storekeeper sees his own kind; one holding both sees both. A ticket left open is
 * what stops its shift from closing, so the open ones lead.
 */
export function MaterialIssuePage(): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const { hasRole, user } = useAuth();
  // Raw tickets are the raw storekeeper's, packing tickets the packing storekeeper's
  // (sections 19.37 and 19.38). Each may also cancel his own mistake (section 19.27).
  // The line operators issue too, to their own line only (section 19.60): the extruder
  // operator raw material and packing, the thermo operator packing.
  const storekeeper = hasRole(
    RoleNames.Administrator,
    RoleNames.InventoryManagerR,
    RoleNames.InventoryManagerP,
  );
  const canRaw = hasRole(
    RoleNames.Administrator,
    RoleNames.InventoryManagerR,
    RoleNames.ExtruderOperator,
  );
  const canPacking = hasRole(
    RoleNames.Administrator,
    RoleNames.InventoryManagerP,
    RoleNames.ExtruderOperator,
    RoleNames.ThermoOperator,
  );
  const operatorOnly = !storekeeper;
  const canIssue = canRaw || canPacking;
  const scope: TicketScope =
    canRaw && canPacking ? 'All' : canRaw ? 'RawOnly' : 'PackingOnly';

  const [openOnly, setOpenOnly] = useState(true);
  const [creating, setCreating] = useState(false);
  const [viewing, setViewing] = useState<IssueTicketDto | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  // A page at a time as it is scrolled (section 19.41).
  const tickets = usePagedList<IssueTicketSummaryDto>(
    ['issue-tickets', openOnly, scope],
    (after) => materialIssueApi.list(openOnly, scope, after),
  );

  const shifts = useQuery({
    queryKey: ['shift-reports', 'all', false],
    queryFn: () => shiftReportsApi.list(undefined, false),
  });

  const stock = useQuery({
    queryKey: ['inventory', false],
    queryFn: () => inventoryApi.stock(false),
  });

  // Only lines of shifts that are still open — material issued to a finished shift
  // could never be returned against it.
  //
  // Never served from the cache. A shift can open while this screen stands open — the
  // schedule opens it on its own — and a list kept from before then said "no shift is
  // open" to a storekeeper looking at an open one. It is asked again each time the
  // dialog opens.
  const openShifts = useQuery({
    queryKey: ['shift-reports', 'open-detail'],
    queryFn: async () => {
      const open = await shiftReportsApi.list(undefined, true);
      return Promise.all(open.map((s) => shiftReportsApi.get(s.id)));
    },
    staleTime: 0,
  });

  // Every line of the open shift. Raw material goes only to the lines that take it —
  // a tick box in Master Data, not a rule about a line's name (section 4); packing may go
  // to any line. The dialog keeps to the right ones for the kind being issued.
  //
  // An operator sees only the line he is set on for the shift — the thermo operator never
  // sees the extruder (section 19.60). The server refuses any other line anyway.
  const openLines = (openShifts.data ?? []).flatMap((shift) =>
    shift.lines
      .filter((line) => !operatorOnly || line.operatorUserId === user?.id)
      .map((line) => ({
        shiftLineId: line.id,
        takesRawMaterial: line.takesRawMaterial,
        label: `${line.productionLineName} — shift ${shift.shiftName}, ${formatDate(shift.productionDate)}`,
      })),
  );

  function invalidate(): void {
    void queryClient.invalidateQueries({ queryKey: ['issue-tickets'] });
    void queryClient.invalidateQueries({ queryKey: ['inventory'] });
    // Issuing and returning both post movements, so the history is stale too.
    void queryClient.invalidateQueries({ queryKey: ['inventory-movements'] });
  }

  // A ticket opens on the page, above the list (section 19.53), so the page is brought up
  // to it.
  function show(ticket: IssueTicketDto | null): void {
    setViewing(ticket);
    if (ticket !== null) {
      window.scrollTo({ top: 0, behavior: 'smooth' });
    }
  }

  const open = useMutation({
    mutationFn: (id: number) => materialIssueApi.get(id),
    onSuccess: (full) => {
      setActionError(null);
      show(full);
    },
    onError: (caught) => {
      setActionError(
        caught instanceof ApiError ? caught.message : t('common.somethingWrong'),
      );
    },
  });

  if (tickets.isPending || shifts.isPending || stock.isPending) {
    return <p className="p-6 text-ink-muted">{t('common.loading')}</p>;
  }

  if (tickets.isError || shifts.isError || stock.isError) {
    return <p className="p-6 text-bad">{t('issue.loadFailed')}</p>;
  }

  return (
    <>
      <PageHeader
        title={t('page.issue.title')}
        subtitle={t('page.issue.subtitle')}
        actions={
          canIssue ? (
            <button
              type="button"
              className="btn-primary h-touch w-auto px-5 text-base"
              onClick={() => {
                void openShifts.refetch();
                void shifts.refetch();
                setCreating(true);
              }}
            >
              {t('action.issueMaterial')}
            </button>
          ) : undefined
        }
      />

      {viewing !== null &&
        (viewing.isDraft ? (
          <DraftTicketPanel
            key={viewing.id}
            ticket={viewing}
            // The server sends each storekeeper only his own kind of material.
            stock={stock.data}
            onClose={() => {
              setViewing(null);
            }}
            onChanged={(ticket) => {
              setViewing(ticket);
              invalidate();
            }}
            onDeleted={() => {
              setViewing(null);
              invalidate();
            }}
          />
        ) : (
          <IssueTicketDialog
            key={viewing.id}
            ticket={viewing}
            canIssue={viewing.isPacking ? canPacking : canRaw}
            canCancel={viewing.isPacking ? canPacking : canRaw}
            onClose={() => {
              setViewing(null);
            }}
            onChanged={(ticket) => {
              setViewing(ticket);
              invalidate();
            }}
          />
        ))}

      <section className="mb-6 flex flex-wrap gap-2">
        <Chip
          label={t('issue.openTickets')}
          active={openOnly}
          onClick={() => {
            setOpenOnly(true);
          }}
        />
        <Chip
          label={t('issue.allTickets')}
          active={!openOnly}
          onClick={() => {
            setOpenOnly(false);
          }}
        />
      </section>

      {actionError !== null && (
        <p
          role="alert"
          className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
        >
          {actionError}
        </p>
      )}

      <div className="card overflow-x-auto">
        <table className="w-full text-start text-sm">
          <thead>
            <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
              <th className="px-4 py-3 font-semibold">{t('term.ticket')}</th>
              <th className="px-4 py-3 font-semibold">{t('issue.kind')}</th>
              <th className="px-4 py-3 font-semibold">{t('field.goingTo')}</th>
              <th className="px-4 py-3 font-semibold">{t('term.shift')}</th>
              <th className="px-4 py-3 font-semibold">{t('field.status')}</th>
              <th className="px-4 py-3 font-semibold">{t('term.materials')}</th>
              <th className="px-4 py-3 text-end font-semibold">{t('field.out')}</th>
              <th className="px-4 py-3 text-end font-semibold">{t('action.back')}</th>
              <th className="px-4 py-3 text-end font-semibold">{t('field.used')}</th>
              <th className="px-4 py-3" />
            </tr>
          </thead>
          <tbody>
            {tickets.items.length === 0 && (
              <tr>
                <td colSpan={10} className="px-4 py-8 text-center text-ink-muted">
                  {openOnly ? t('issue.nothingOutstanding') : t('issue.noTickets')}
                </td>
              </tr>
            )}
            {tickets.items.map((ticket) => (
              <tr key={ticket.id} className="border-b border-line last:border-0">
                <td className="px-4 py-3 font-bold text-ink">{ticket.ticketNumber}</td>
                <td className="px-4 py-3">
                  <KindBadge isPacking={ticket.isPacking} />
                </td>
                <td className="px-4 py-3 text-ink-soft">{ticket.productionLineName}</td>
                <td className="px-4 py-3 text-ink-soft">
                  {ticket.shiftName} · {formatDate(ticket.productionDate)}
                </td>
                <td className="px-4 py-3">
                  <span
                    className={[
                      'rounded-full px-2.5 py-0.5 text-xs font-semibold',
                      ticket.status === 'Draft'
                        ? 'bg-brand-50 text-brand-700'
                        : ticket.isOpen
                          ? 'bg-warn-soft text-warn'
                          : 'bg-line text-ink-muted',
                    ].join(' ')}
                  >
                    {ticket.status === 'Draft' ? t('issue.draft') : ticket.status}
                  </span>
                </td>
                <td className="px-4 py-3 text-ink-soft">{ticket.lineCount}</td>
                {/* Packing mixes pieces and kilograms (section 19.39), so a total
                    across it means nothing; its figures are on the ticket itself. */}
                <td className="px-4 py-3 text-end tabular-nums text-ink-soft">
                  {ticket.isPacking ? '—' : ticket.totalIssued}
                </td>
                <td className="px-4 py-3 text-end tabular-nums text-ink-soft">
                  {ticket.isPacking ? '—' : ticket.totalReturned}
                </td>
                <td className="px-4 py-3 text-end font-semibold tabular-nums text-ink">
                  {ticket.isPacking ? '—' : ticket.totalIssued - ticket.totalReturned}
                </td>
                <td className="px-4 py-3">
                  <div className="flex justify-end">
                    <button
                      type="button"
                      className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                      onClick={() => {
                        open.mutate(ticket.id);
                      }}
                    >
                      {ticket.status === 'Draft' &&
                      (ticket.isPacking ? canPacking : canRaw)
                        ? t('issue.fillIn')
                        : ticket.isOpen && (ticket.isPacking ? canPacking : canRaw)
                          ? ticket.isPacking
                            ? t('issue.countBackIn')
                            : t('issue.weighBackIn')
                          : t('common.view')}
                    </button>
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <LoadMore
        hasMore={tickets.hasMore}
        isLoadingMore={tickets.isLoadingMore}
        onLoadMore={tickets.loadMore}
        shown={tickets.items.length}
        total={tickets.total}
      />

      {creating && (
        <NewTicketDialog
          openLines={openLines}
          operatorOnly={operatorOnly}
          stock={stock.data}
          linesLoading={openShifts.isFetching}
          linesFailed={openShifts.isError}
          shifts={shifts.data}
          canRaw={canRaw}
          canPacking={canPacking}
          onClose={() => {
            setCreating(false);
          }}
          onCreated={(ticket) => {
            invalidate();
            show(ticket);
          }}
        />
      )}
    </>
  );
}

/** Raw material or packing — whose ticket it is (section 19.38). */
function KindBadge({ isPacking }: { isPacking: boolean }): ReactElement {
  const { t } = useTranslation();
  return (
    <span
      className={[
        'rounded-full px-2.5 py-0.5 text-xs font-semibold',
        isPacking ? 'bg-brand-50 text-brand-700' : 'bg-canvas text-ink-soft',
      ].join(' ')}
    >
      {isPacking ? t('issue.kindPacking') : t('issue.kindRaw')}
    </span>
  );
}

function Chip({
  label,
  active,
  onClick,
}: {
  label: string;
  active: boolean;
  onClick: () => void;
}): ReactElement {
  return (
    <button
      type="button"
      onClick={onClick}
      className={[
        'min-h-9 rounded-full border px-4 text-sm font-medium transition-colors',
        active
          ? 'border-brand-600 bg-brand-50 text-brand-700'
          : 'border-line text-ink-soft hover:border-brand-200 hover:bg-brand-50',
      ].join(' ')}
    >
      {label}
    </button>
  );
}
