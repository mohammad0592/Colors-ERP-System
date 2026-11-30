import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { ConfirmDialog, type ConfirmRequest } from '../../components/ui/ConfirmDialog';
import { Modal } from '../../components/ui/Modal';
import { ReasonDialog } from '../../components/ui/ReasonDialog';
import { ApiError } from '../../lib/apiClient';
import {
  materialIssueApi,
  type IssueTicketDto,
  type IssueTicketLineDto,
  type MeasuredLine,
} from './api';
import { formatDate } from '../shifts/shiftFormat';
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

  const typed: MeasuredLine[] = ticket.isPacking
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
        .map((line) => ({
          materialId: line.materialId,
          quantity: figure(returns[line.materialId]) ?? 0,
        }))
        .filter((line) => line.quantity > 0);

  /** A piece of this material: its own unit when counted, "pcs" when kept in kg. */
  function pieceUnit(line: IssueTicketLineDto): string {
    return line.weighedWhenIssued ? t('issue.pieces') : line.baseUnitSymbol;
  }

  async function run(action: () => Promise<IssueTicketDto>): Promise<void> {
    setError(null);
    setIsSaving(true);
    try {
      onChanged(await action());
      setReturns({});
      setReturnCounts({});
      setReturnWeights({});
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setIsSaving(false);
    }
  }

  const totalIssued = ticket.lines.reduce((sum, l) => sum + l.issuedQuantity, 0);
  const totalUsed = ticket.lines.reduce((sum, l) => sum + l.netUsed, 0);

  return (
    // Wide, so out, back and used each stay on one line and the two return boxes of a
    // packing line sit side by side, each under its own heading.
    <Modal title={`Ticket ${String(ticket.ticketNumber)}`} onClose={onClose} wide>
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
                    <td className="py-2 ps-3">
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
                setConfirm({
                  title: `Close ticket ${String(ticket.ticketNumber)}?`,
                  message: (
                    <>
                      {t('issue.notBackCountsAs')} <strong>used</strong>
                      {ticket.isPacking
                        ? '.'
                        : ` — ${String(totalUsed)} of ${String(totalIssued)} issued.`}
                      <br />
                      <br />
                      {t('issue.figuresFixed')}
                    </>
                  ),
                  confirmLabel: t('issue.closeTicket'),
                  tone: 'primary',
                  onConfirm: () => {
                    void run(() => materialIssueApi.close(ticket.id));
                  },
                });
              }}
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
            onChanged(await materialIssueApi.cancel(ticket.id, reason));
          }}
          onClose={() => {
            setCancelling(false);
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
    </Modal>
  );
}
