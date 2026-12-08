import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { Modal } from '../../components/ui/Modal';
import { ApiError } from '../../lib/apiClient';
import type { ShiftReportSummaryDto } from '../shifts/api';
import { formatDate } from '../shifts/shiftFormat';
import { materialIssueApi, type IssueTicketDto } from './api';

interface OpenLine {
  shiftLineId: number;
  takesRawMaterial: boolean;
  label: string;
}

interface NewTicketDialogProps {
  /** Only lines of shifts that are still open — material cannot go to a finished one. */
  openLines: OpenLine[];
  /** The open shift is being asked for again, as the dialog opens. */
  linesLoading: boolean;
  linesFailed: boolean;
  shifts: ShiftReportSummaryDto[];
  /** Which kinds of ticket this person may issue (section 19.38). */
  canRaw: boolean;
  canPacking: boolean;
  onClose: () => void;
  onCreated: (ticket: IssueTicketDto) => void;
}

/**
 * Starting a ticket (specification sections 7, 19.38 and 19.53): which kind, and which line
 * it is for — nothing more. The ticket is given its number and opens on the page, empty, to
 * be filled in and issued; nothing leaves the store until it is.
 *
 * One kind a ticket: raw material to a line that mixes it, or packing to any line. A
 * storekeeper holding both roles picks which; one holding one gets his own.
 */
export function NewTicketDialog({
  openLines,
  linesLoading,
  linesFailed,
  shifts,
  canRaw,
  canPacking,
  onClose,
  onCreated,
}: NewTicketDialogProps): ReactElement {
  const { t } = useTranslation();
  // Someone holding both roles starts on raw material, unless the open shift has no
  // line that takes it — a shift without the extruder — when packing is all there is to
  // issue. Worked out afresh until he picks, since the lines may still be loading.
  const [pickedPacking, setPacking] = useState<boolean | null>(null);
  const noRawLine =
    openLines.length > 0 && !openLines.some((line) => line.takesRawMaterial);
  const packing = !canRaw || (pickedPacking ?? (canPacking && noRawLine));
  const lineChoices = openLines.filter((line) => packing || line.takesRawMaterial);
  const [chosenLineId, setShiftLineId] = useState(() => lineChoices[0]?.shiftLineId ?? 0);
  // Switching between raw and packing can take the chosen line off the list.
  const shiftLineId = lineChoices.some((line) => line.shiftLineId === chosenLineId)
    ? chosenLineId
    : (lineChoices[0]?.shiftLineId ?? 0);
  const [error, setError] = useState<string | null>(null);
  const [isSaving, setIsSaving] = useState(false);

  async function start(): Promise<void> {
    setError(null);
    setIsSaving(true);
    try {
      const ticket = await materialIssueApi.start({ shiftLineId, isPacking: packing });
      onCreated(ticket);
      onClose();
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setIsSaving(false);
    }
  }

  /**
   * Why there is no line to issue to, in the storekeeper's terms. "No shift is open" is
   * said only when that is true: a shift that is open but has no line for this kind, or
   * has not loaded yet, says so instead.
   */
  function nothingToIssueTo(): ReactElement {
    if (linesLoading) {
      return <p className="text-sm text-ink-muted">{t('issue.findingShift')}</p>;
    }
    if (linesFailed) {
      return <p className="text-sm text-bad">{t('issue.shiftNotLoaded')}</p>;
    }
    if (openLines.length > 0) {
      // Open, with lines, but none that takes raw material.
      return (
        <p className="text-sm leading-relaxed text-ink-soft">
          {canPacking ? t('issue.noRawLineTryPacking') : t('issue.noRawLine')}
        </p>
      );
    }
    if (shifts[0]?.status === 'Open') {
      return (
        <p className="text-sm leading-relaxed text-ink-soft">
          {t('issue.shiftHasNoLines')}
        </p>
      );
    }
    return (
      <>
        <p className="text-sm leading-relaxed text-ink-soft">{t('issue.noShift')}</p>
        {shifts.length > 0 && (
          <p className="mt-3 text-sm text-ink-muted">
            The most recent shift was {formatDate(shifts[0]?.productionDate ?? '')}, and
            it is {shifts[0]?.status.toLowerCase()}.
          </p>
        )}
      </>
    );
  }

  // The Raw/Packing choice stays on screen when the chosen kind has no line, so someone
  // holding both roles can still switch to the kind that does.
  const kindChoice = canRaw && canPacking && (
    <div className="mb-4 flex gap-2">
      {[false, true].map((isPacking) => (
        <button
          key={String(isPacking)}
          type="button"
          disabled={isSaving}
          onClick={() => {
            setPacking(isPacking);
          }}
          className={[
            'min-h-9 flex-1 rounded-control border px-3 text-sm font-medium transition-colors',
            packing === isPacking
              ? 'border-brand-600 bg-brand-50 text-brand-700'
              : 'border-line text-ink-soft hover:border-brand-200 hover:bg-brand-50',
          ].join(' ')}
        >
          {isPacking ? t('issue.kindPacking') : t('issue.kindRaw')}
        </button>
      ))}
    </div>
  );

  if (lineChoices.length === 0) {
    return (
      <Modal title={t('action.issueMaterial')} onClose={onClose}>
        {kindChoice}
        {nothingToIssueTo()}
      </Modal>
    );
  }

  return (
    <Modal title={t('action.issueMaterial')} onClose={onClose}>
      <form
        onSubmit={(event) => {
          event.preventDefault();
          void start();
        }}
        noValidate
      >
        {/* Both roles: say which storekeeper's ticket this is. */}
        {kindChoice}

        <div className="mb-4">
          <label className="field-label" htmlFor="ticket-line">
            {t('field.goingTo')}
          </label>
          <select
            id="ticket-line"
            className="field-input"
            value={shiftLineId}
            disabled={isSaving}
            onChange={(event) => {
              setShiftLineId(Number(event.target.value));
            }}
          >
            {lineChoices.map((line) => (
              <option key={line.shiftLineId} value={line.shiftLineId}>
                {line.label}
              </option>
            ))}
          </select>
        </div>

        <p className="mb-4 text-sm text-ink-muted">{t('issue.startExplain')}</p>

        {error !== null && (
          <p
            role="alert"
            className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
          >
            {error}
          </p>
        )}

        <button
          type="submit"
          className="btn-primary"
          disabled={isSaving || shiftLineId === 0}
        >
          {isSaving ? 'Starting…' : t('issue.startTicket')}
        </button>
      </form>
    </Modal>
  );
}
