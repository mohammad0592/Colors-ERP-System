import { Fragment, useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { ConfirmDialog, type ConfirmRequest } from '../../components/ui/ConfirmDialog';
import { ReasonDialog } from '../../components/ui/ReasonDialog';
import { ApiError } from '../../lib/apiClient';
import {
  materialIssueApi,
  type ContainerLeft,
  type IssueTicketDto,
  type IssueTicketLineDto,
  type MeasuredLine,
  type TicketContainerDto,
} from './api';
import { EditTicketPanel } from './EditTicketPanel';
import { LabelPrintScreen } from '../labels/LabelPrintScreen';
import { formatDate, formatMoment } from '../shifts/shiftFormat';
import { describeMeasure, figure, usedOf } from './measure';

interface IssueTicketDialogProps {
  ticket: IssueTicketDto;
  canIssue: boolean;
  /** Cancelling a ticket issued by mistake (section 19.27). */
  canCancel: boolean;
  onClose: () => void;
  onChanged: (ticket: IssueTicketDto) => void;
}

/**
 * One ticket: what went out, what came back, and what that means was used.
 *
 * Raw material's returns are typed as **weights**, one per material, because that is what
 * the storekeeper reads off the scale. Packing's come back as a count and a weight, the
 * material's required one at least, as it went out (section 19.39). Nobody types "net
 * used" — it is the subtraction, and a typed number could disagree with the figures it
 * comes from.
 *
 * Recycled material went out in whole containers, so what comes back is asked of each of
 * them (section 19.82), and the ticket is not closed until each has been answered for. One
 * with something left gets a new code, and its label opens to be printed there and then.
 */
export function IssueTicketDialog({
  ticket,
  canIssue,
  canCancel,
  onClose,
  onChanged,
}: IssueTicketDialogProps): ReactElement {
  const { t } = useTranslation();
  const [returns, setReturns] = useState<Record<number, string>>({});
  // Packing comes back by its count and its weight, as it went out (section 19.39).
  const [returnCounts, setReturnCounts] = useState<Record<number, string>>({});
  const [returnWeights, setReturnWeights] = useState<Record<number, string>>({});
  const [error, setError] = useState<string | null>(null);
  const [isSaving, setIsSaving] = useState(false);
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);
  const [cancelling, setCancelling] = useState(false);
  const [editing, setEditing] = useState(false);
  // What is left in each recycled container, by container (section 19.82).
  const [left, setLeft] = useState<Record<number, string>>({});
  const [printing, setPrinting] = useState<string[] | null>(null);

  /** Recycled containers still at the extruder, of one line or of the whole ticket. */
  const stillOut = (lines: IssueTicketLineDto[]): TicketContainerDto[] =>
    lines.flatMap((line) =>
      (line.takenFrom ?? []).filter((c) => (c.returnedWeight ?? null) === null),
    );
  /** Those somebody has answered for. Zero is an answer: it came back empty. */
  const answered = (lines: IssueTicketLineDto[]): ContainerLeft[] =>
    stillOut(lines).flatMap((c) => {
      const said = (left[c.containerId] ?? '').trim();
      return said === '' ? [] : [{ containerId: c.containerId, weight: Number(said) }];
    });

  // Everything but recycled material.
  const loose: MeasuredLine[] = ticket.isPacking
    ? ticket.lines
        .map((line) => ({
          materialId: line.materialId,
          // The server takes back the material's required figure.
          quantity: 0,
          count: figure(returnCounts[line.materialId]),
          weight: figure(returnWeights[line.materialId]),
        }))
        .filter((line) => line.count !== null || line.weight !== null)
    : ticket.lines
        .filter((line) => !line.isRecycled)
        .map((line) => ({
          materialId: line.materialId,
          quantity: figure(returns[line.materialId]) ?? 0,
        }))
        .filter((line) => line.quantity > 0);
  const typed: MeasuredLine[] = [
    ...loose,
    ...ticket.lines
      .map((line) => ({
        materialId: line.materialId,
        quantity: 0,
        containers: answered([line]),
      }))
      .filter((line) => line.containers.length > 0),
  ];

  /** A piece of this material: its own unit when counted, "pcs" when kept in kg. */
  function pieceUnit(line: IssueTicketLineDto): string {
    return line.weighedWhenIssued ? t('issue.pieces') : line.baseUnitSymbol;
  }

  function clearLoose(): void {
    setReturns({});
    setReturnCounts({});
    setReturnWeights({});
  }

  /**
   * Closes the ticket with everything typed on it. What is typed as come back and not yet
   * recorded would otherwise be counted as used, by somebody who can see it on the screen.
   */
  async function close(): Promise<IssueTicketDto> {
    if (loose.length > 0) {
      onChanged(await materialIssueApi.recordReturns(ticket.id, loose));
      // Recorded now: if closing is refused, pressing again must not record it twice.
      clearLoose();
    }
    return materialIssueApi.close(ticket.id, answered(ticket.lines));
  }

  function askToClose(): void {
    setError(null);
    const said = answered(ticket.lines);
    const notSaid = stillOut(ticket.lines).filter(
      (c) => !said.some((s) => s.containerId === c.containerId),
    );
    if (notSaid.length > 0) {
      setError(`${t('issue.sayWhatIsLeft')} ${notSaid.map((c) => c.barcode).join(', ')}`);
      return;
    }

    setConfirm({
      title: `Close ticket ${String(ticket.ticketNumber)}?`,
      message: (
        <>
          {t('issue.notBackCountsAs')} <strong>used</strong>.
          {loose.length > 0 && <> {t('issue.recordedToo')}</>}
          {said.length > 0 && (
            <ul className="mt-3 space-y-1">
              {stillOut(ticket.lines).map((c) => {
                const weight =
                  said.find((s) => s.containerId === c.containerId)?.weight ?? 0;
                return (
                  <li key={c.containerId}>
                    <span className="font-mono font-semibold">{c.barcode}</span>:{' '}
                    {weight > 0
                      ? `${String(weight)} kg — ${t('issue.getsNewLabel')}`
                      : t('recycler.empty')}
                  </li>
                );
              })}
            </ul>
          )}
          <br />
          {t('issue.figuresFixed')}
        </>
      ),
      confirmLabel: t('issue.closeTicket'),
      tone: 'primary',
      onConfirm: () => {
        void run(close);
      },
    });
  }

  async function run(action: () => Promise<IssueTicketDto>): Promise<void> {
    setError(null);
    setIsSaving(true);
    try {
      const before = new Set(
        ticket.lines.flatMap((l) => (l.leftoverInto ?? []).map((c) => c.containerId)),
      );
      const changed = await action();
      onChanged(changed);
      // A leftover that went into a new container needs its label, now (19.48).
      const fresh = changed.lines
        .flatMap((l) => l.leftoverInto ?? [])
        .filter((c) => !before.has(c.containerId))
        .map((c) => c.barcode);
      if (fresh.length > 0) {
        setPrinting(fresh);
      }
      clearLoose();
      setLeft({});
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setIsSaving(false);
    }
  }

  /**
   * Recycled material: the line, and under it each container it went out in, whole — what
   * came back in it, or the box to say what is left.
   */
  function recycledRows(line: IssueTicketLineDto): ReactElement {
    const asking = ticket.isOpen && canIssue;
    // From before containers were weighed back one by one: tied to none of them.
    const untied = (line.leftoverInto ?? []).filter(
      (c) => !(line.takenFrom ?? []).some((o) => o.leftoverContainerId === c.containerId),
    );
    const labelButton = (code: string): ReactElement => (
      <button
        key={code}
        type="button"
        className="min-h-9 font-mono text-xs text-brand-700 underline"
        onClick={() => {
          setPrinting([code]);
        }}
      >
        {code}
      </button>
    );

    return (
      <Fragment key={line.id}>
        <tr>
          <td className="pt-2 pe-3 font-medium text-ink">
            {line.materialName}
            <span className="ms-2 font-mono text-xs text-ink-muted">
              {line.materialCode}
            </span>
            {untied.length > 0 && (
              <span className="block text-xs font-normal text-ink-muted">
                {t('issue.leftoverInto')} {untied.map((c) => labelButton(c.barcode))}
              </span>
            )}
          </td>
          <td className="px-3 pt-2 text-end whitespace-nowrap tabular-nums text-ink-soft">
            {line.issuedQuantity}
          </td>
          <td className="px-3 pt-2 text-end whitespace-nowrap tabular-nums text-ink-soft">
            {line.returnedQuantity}
          </td>
          <td className="px-3 pt-2 text-end font-semibold whitespace-nowrap tabular-nums text-ink">
            {line.netUsed} <span className="text-ink-muted">{line.baseUnitSymbol}</span>
          </td>
          {asking && <td />}
        </tr>
        {(line.takenFrom ?? []).map((c, index, all) => {
          const back = c.returnedWeight ?? null;
          return (
            <tr
              key={c.containerId}
              className={
                index === all.length - 1 ? 'border-b border-line last:border-0' : ''
              }
            >
              <td className="py-1.5 ps-3 pe-3 text-xs text-ink-soft sm:ps-5">
                <span className="font-mono font-semibold text-ink">{c.barcode}</span>{' '}
                <span className="whitespace-nowrap">· {c.colorName ?? '—'}</span>
                {back === null && ticket.isOpen && (
                  <span className="block font-medium text-warn">
                    {t('issue.stillOut')}
                  </span>
                )}
                {c.leftoverBarcode != null && (
                  <span className="block">
                    {t('recycler.nowLabelled')} {labelButton(c.leftoverBarcode)}
                  </span>
                )}
              </td>
              <td className="px-3 py-1.5 text-end text-xs tabular-nums text-ink-soft">
                {c.weight}
              </td>
              {asking && back === null ? (
                // Where the eye is, and on a phone not off the edge of the table: the ticket
                // cannot be closed until this box is filled.
                <td colSpan={3} className="py-1.5 text-start sm:text-end">
                  <input
                    type="number"
                    inputMode="decimal"
                    step="0.001"
                    min="0"
                    max={c.weight}
                    aria-label={`${t('issue.leftIn')} ${c.barcode}`}
                    placeholder={t('issue.zeroIfEmpty')}
                    className="field-input h-9 w-28 px-2 py-0 text-end placeholder:text-xs"
                    value={left[c.containerId] ?? ''}
                    disabled={isSaving}
                    onChange={(event) => {
                      setLeft((current) => ({
                        ...current,
                        [c.containerId]: event.target.value,
                      }));
                    }}
                  />
                </td>
              ) : (
                <>
                  <td className="px-3 py-1.5 text-end text-xs tabular-nums text-ink-soft">
                    {back === null ? '—' : back === 0 ? t('issue.cameBackEmpty') : back}
                  </td>
                  <td className="px-3 py-1.5 text-end text-xs tabular-nums text-ink-soft">
                    {back === null ? '—' : Math.round((c.weight - back) * 1000) / 1000}
                  </td>
                  {asking && <td />}
                </>
              )}
            </tr>
          );
        })}
      </Fragment>
    );
  }

  const totalIssued = ticket.lines.reduce((sum, l) => sum + l.issuedQuantity, 0);
  const totalUsed = ticket.lines.reduce((sum, l) => sum + l.netUsed, 0);

  if (editing) {
    return (
      <EditTicketPanel
        ticket={ticket}
        onCancel={() => {
          setEditing(false);
        }}
        onSaved={(saved) => {
          setEditing(false);
          onChanged(saved);
        }}
      />
    );
  }

  return (
    // On the page, above the list, rather than in a pop-up (section 19.53): the ticket is
    // the work in hand, and the list stays below it.
    <section className="card mb-6 border-brand-200 p-5">
      <div className="mb-3 flex items-start justify-between gap-3">
        <h2 className="text-lg font-bold text-ink">
          {t('term.ticket')} {ticket.ticketNumber}
        </h2>
        <button
          type="button"
          className="text-sm font-medium text-ink-muted hover:text-ink"
          onClick={onClose}
        >
          {t('common.close')}
        </button>
      </div>
      <div className="mb-5 flex flex-wrap items-center gap-x-3 gap-y-1 border-b border-line pb-4 text-sm text-ink-muted">
        <span
          className={[
            'rounded-full px-2.5 py-0.5 text-xs font-semibold',
            ticket.isOpen ? 'bg-warn-soft text-warn' : 'bg-line text-ink-muted',
          ].join(' ')}
        >
          {ticket.status}
        </span>
        <span className="font-medium text-ink-soft">
          {ticket.isPacking ? t('issue.kindPacking') : t('issue.kindRaw')}
        </span>
        <span>
          · {ticket.productionLineName} · shift {ticket.shiftName} ·{' '}
          {formatDate(ticket.productionDate)}
        </span>
        <span>· issued by {ticket.issuedByName}</span>
        {ticket.editedByName !== null && ticket.editedAt !== null && (
          <span>
            · {t('issue.editedBy')} {ticket.editedByName}, {formatMoment(ticket.editedAt)}
          </span>
        )}
      </div>

      {ticket.cancellationReason !== null && (
        <p className="mb-4 rounded-control border border-line bg-canvas px-4 py-3 text-sm text-ink-soft">
          <strong>{t('correct.ticketCancelled')}</strong> — {ticket.closedByName}:{' '}
          {ticket.cancellationReason}
        </p>
      )}

      {ticket.notes !== null && (
        <p className="mb-4 rounded-control bg-canvas px-4 py-3 text-sm text-ink-soft">
          {ticket.notes}
        </p>
      )}

      <div className="mb-4 overflow-x-auto">
        <table className="w-full text-start text-sm">
          <thead>
            <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
              <th className="py-2 pe-3 text-start font-semibold">{t('term.material')}</th>
              <th className="px-3 py-2 text-end font-semibold">{t('field.out')}</th>
              <th className="px-3 py-2 text-end font-semibold">{t('action.back')}</th>
              <th className="px-3 py-2 text-end font-semibold">{t('field.used')}</th>
              {ticket.isOpen && canIssue && ticket.isPacking && (
                <>
                  <th className="px-2 py-2 text-end font-semibold whitespace-nowrap">
                    {t('issue.countBack')}
                  </th>
                  <th className="py-2 ps-2 text-end font-semibold whitespace-nowrap">
                    {t('issue.weightBack')}
                  </th>
                </>
              )}
              {ticket.isOpen && canIssue && !ticket.isPacking && (
                <th className="py-2 ps-3 text-end font-semibold">
                  {t('issue.weighBackIn')}
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {ticket.lines.map((line) => {
              if (line.isRecycled) {
                return recycledRows(line);
              }
              const outstanding = line.issuedQuantity - line.returnedQuantity;
              if (ticket.isPacking) {
                return (
                  <tr key={line.id} className="border-b border-line last:border-0">
                    <td className="py-2 pe-3 font-medium text-ink">
                      {line.materialName}
                      <span className="block text-xs font-normal text-ink-muted">
                        <span className="font-mono">{line.materialCode}</span> ·{' '}
                        {line.weighedWhenIssued
                          ? t('issue.byWeight')
                          : t('issue.byCount')}
                      </span>
                    </td>
                    <td className="px-3 py-2 text-end whitespace-nowrap tabular-nums text-ink-soft">
                      {describeMeasure(
                        line.issuedCount,
                        line.issuedWeight,
                        pieceUnit(line),
                      )}
                    </td>
                    <td className="px-3 py-2 text-end whitespace-nowrap tabular-nums text-ink-soft">
                      {describeMeasure(
                        line.returnedCount,
                        line.returnedWeight,
                        pieceUnit(line),
                      )}
                    </td>
                    <td className="px-3 py-2 text-end font-semibold whitespace-nowrap tabular-nums text-ink">
                      {describeMeasure(
                        usedOf(line.issuedCount, line.returnedCount),
                        usedOf(line.issuedWeight, line.returnedWeight),
                        pieceUnit(line),
                      )}
                    </td>
                    {ticket.isOpen && canIssue && (
                      <>
                        <td className="px-2 py-2 text-end">
                          <input
                            type="number"
                            step="1"
                            min="0"
                            aria-label={`Count back of ${line.materialName}`}
                            placeholder={
                              line.weighedWhenIssued ? undefined : t('issue.required')
                            }
                            className="field-input h-9 w-24 px-2 py-0 text-end placeholder:text-xs"
                            value={returnCounts[line.materialId] ?? ''}
                            disabled={isSaving || outstanding <= 0}
                            onChange={(event) => {
                              setReturnCounts((current) => ({
                                ...current,
                                [line.materialId]: event.target.value,
                              }));
                            }}
                          />
                        </td>
                        <td className="py-2 ps-2 text-end">
                          <input
                            type="number"
                            step="0.001"
                            min="0"
                            aria-label={`Weight back of ${line.materialName}`}
                            placeholder={
                              line.weighedWhenIssued ? t('issue.required') : undefined
                            }
                            className="field-input h-9 w-24 px-2 py-0 text-end placeholder:text-xs"
                            value={returnWeights[line.materialId] ?? ''}
                            disabled={isSaving || outstanding <= 0}
                            onChange={(event) => {
                              setReturnWeights((current) => ({
                                ...current,
                                [line.materialId]: event.target.value,
                              }));
                            }}
                          />
                        </td>
                      </>
                    )}
                  </tr>
                );
              }
              return (
                <tr key={line.id} className="border-b border-line last:border-0">
                  <td className="py-2 pe-3 font-medium text-ink">
                    {line.materialName}
                    <span className="ms-2 font-mono text-xs text-ink-muted">
                      {line.materialCode}
                    </span>
                  </td>
                  <td className="px-3 py-2 text-end whitespace-nowrap tabular-nums text-ink-soft">
                    {line.issuedQuantity}
                  </td>
                  <td className="px-3 py-2 text-end whitespace-nowrap tabular-nums text-ink-soft">
                    {line.returnedQuantity}
                  </td>
                  <td className="px-3 py-2 text-end font-semibold whitespace-nowrap tabular-nums text-ink">
                    {line.netUsed}{' '}
                    <span className="text-ink-muted">{line.baseUnitSymbol}</span>
                  </td>
                  {ticket.isOpen && canIssue && (
                    <td className="py-2 ps-3 text-end">
                      <input
                        type="number"
                        step="0.001"
                        min="0"
                        max={outstanding}
                        aria-label={`Leftover of ${line.materialName}`}
                        className="field-input h-9 w-28 py-0 text-end"
                        value={returns[line.materialId] ?? ''}
                        disabled={isSaving || outstanding <= 0}
                        onChange={(event) => {
                          setReturns((current) => ({
                            ...current,
                            [line.materialId]: event.target.value,
                          }));
                        }}
                      />
                    </td>
                  )}
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>

      {/* Packing mixes pieces and kilograms, so a total across it would mean nothing. */}
      {!ticket.isPacking && (
        <div className="mb-4 rounded-control bg-canvas px-4 py-3">
          <div className="flex items-baseline justify-between gap-3">
            <span className="text-sm font-medium text-ink-soft">
              Used so far, of {totalIssued} issued
            </span>
            <span className="text-lg font-bold text-ink">{totalUsed}</span>
          </div>
        </div>
      )}

      {ticket.isOpen && canIssue && stillOut(ticket.lines).length > 0 && (
        <p className="mb-4 text-xs text-ink-muted">{t('issue.newLabelHint')}</p>
      )}

      {error !== null && (
        <p
          role="alert"
          className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
        >
          {error}
        </p>
      )}

      {ticket.isOpen && (canIssue || canCancel) && (
        <div className="flex flex-wrap items-center gap-3">
          {canIssue && (
            <button
              type="button"
              className="btn-primary w-auto px-6"
              disabled={isSaving || typed.length === 0}
              onClick={() => {
                void run(() => materialIssueApi.recordReturns(ticket.id, typed));
              }}
            >
              {isSaving ? 'Saving…' : t('issue.recordWhatCameBack')}
            </button>
          )}

          {canIssue && (
            <button
              type="button"
              className="min-h-touch rounded-control border border-line px-5 text-sm font-semibold text-ink-soft transition-colors hover:bg-canvas"
              disabled={isSaving}
              onClick={() => {
                setError(null);
                setEditing(true);
              }}
            >
              {t('action.edit')}
            </button>
          )}

          {canIssue && (
            <button
              type="button"
              className="min-h-touch rounded-control border border-line px-5 text-sm font-semibold text-ink-soft transition-colors hover:bg-canvas"
              disabled={isSaving}
              onClick={askToClose}
            >
              {t('issue.closeTicket')}
            </button>
          )}

          {canCancel && (
            <button
              type="button"
              className="ms-auto min-h-touch rounded-control border border-line px-5 text-sm font-semibold text-ink-soft transition-colors hover:border-bad/40 hover:bg-bad-soft hover:text-bad"
              disabled={isSaving}
              onClick={() => {
                setCancelling(true);
              }}
            >
              {t('correct.cancelTicket')}
            </button>
          )}
        </div>
      )}

      {cancelling && (
        <ReasonDialog
          title={`${t('correct.cancelTicket')} — ${String(ticket.ticketNumber)}`}
          explanation={t('correct.cancelTicketExplain')}
          question={t('correct.why')}
          confirmLabel={t('correct.cancelTicket')}
          onConfirm={async (reason) => {
            const undone = await materialIssueApi.cancel(ticket.id, reason);
            onChanged(undone);
            // A container given a new label while the ticket was open is full again, and
            // the weight on that label is no longer what is in it.
            const again = undone.lines
              .flatMap((l) => l.takenFrom ?? [])
              .flatMap((c) => (c.leftoverBarcode == null ? [] : [c.leftoverBarcode]));
            if (again.length > 0) {
              setPrinting(again);
            }
          }}
          onClose={() => {
            setCancelling(false);
          }}
        />
      )}

      {printing !== null && (
        <LabelPrintScreen
          barcodes={printing}
          headline={printing.join(', ')}
          onClose={() => {
            setPrinting(null);
          }}
        />
      )}

      {confirm !== null && (
        <ConfirmDialog
          request={confirm}
          onCancel={() => {
            setConfirm(null);
          }}
        />
      )}
    </section>
  );
}
