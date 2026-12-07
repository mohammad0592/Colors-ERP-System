import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { Modal } from '../../components/ui/Modal';
import { ApiError } from '../../lib/apiClient';
import type { MaterialStockDto } from '../inventory/api';
import type { ShiftReportSummaryDto } from '../shifts/api';
import { formatDate } from '../shifts/shiftFormat';
import { materialIssueApi, type IssueTicketDto, type MeasuredLine } from './api';
import { ContainerPicker, type PickedContainer } from './ContainerPicker';
import { figure } from './measure';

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
  /** The materials this storekeeper deals with — raw, packing, or both. */
  stock: MaterialStockDto[];
  /** Which kinds of ticket this person may issue (section 19.38). */
  canRaw: boolean;
  canPacking: boolean;
  onClose: () => void;
  onCreated: (ticket: IssueTicketDto) => void;
}

/**
 * Issuing material (specification sections 7 and 19.38).
 *
 * One kind a ticket: raw material, weighed, to a line that mixes it; or packing to any
 * line. A storekeeper holding both roles picks which; one holding one gets his own.
 *
 * Packing has two figures, the count and the weight (section 19.39): the bags must be
 * weighed, everything else counted, and the other figure is kept beside it when given.
 * The required one is what leaves the store.
 *
 * Every quantity typed here leaves the store the moment the ticket is saved, so the
 * stock figure is true while the shift is still running rather than corrected
 * afterwards. The store balance is shown beside each material, because issuing more
 * than there is should be obvious before the button is pressed, not after.
 */
export function NewTicketDialog({
  openLines,
  linesLoading,
  linesFailed,
  shifts,
  stock,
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
  const materials = stock.filter((material) => material.issuedOnTickets !== packing);
  const [chosenLineId, setShiftLineId] = useState(() => lineChoices[0]?.shiftLineId ?? 0);
  // Switching between raw and packing can take the chosen line off the list.
  const shiftLineId = lineChoices.some((line) => line.shiftLineId === chosenLineId)
    ? chosenLineId
    : (lineChoices[0]?.shiftLineId ?? 0);
  const [notes, setNotes] = useState('');
  const [quantities, setQuantities] = useState<Record<number, string>>({});
  const [counts, setCounts] = useState<Record<number, string>>({});
  const [weights, setWeights] = useState<Record<number, string>>({});
  // Recycled material's containers, each scanned (section 19.48).
  const [picked, setPicked] = useState<PickedContainer[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [isSaving, setIsSaving] = useState(false);

  // Only the kind being issued: a figure typed before switching stays behind.
  const lines: MeasuredLine[] = packing
    ? materials
        .map((material) => ({
          materialId: material.materialId,
          // The server moves the store by the material's required figure.
          quantity: 0,
          count: figure(counts[material.materialId]),
          weight: figure(weights[material.materialId]),
        }))
        .filter((line) => line.count !== null || line.weight !== null)
    : materials
        .map((material) =>
          material.isRecycled
            ? {
                materialId: material.materialId,
                // The server takes the containers' total; this is only for the button.
                quantity: picked.reduce((sum, p) => sum + (Number(p.weight) || 0), 0),
                containers: picked.map((p) => ({
                  containerId: p.container.id,
                  weight: Number(p.weight) || 0,
                })),
              }
            : {
                materialId: material.materialId,
                quantity: figure(quantities[material.materialId]) ?? 0,
              },
        )
        .filter((line) => line.quantity > 0);

  async function save(): Promise<void> {
    setError(null);
    setIsSaving(true);
    try {
      const ticket = await materialIssueApi.create({
        shiftLineId,
        notes: notes.trim() === '' ? null : notes.trim(),
        lines,
      });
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
          void save();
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

        <p className="field-label">
          {packing ? t('issue.goingOutCounted') : t('issue.goingOutWeighed')}
        </p>
        <p className="mb-2 text-xs text-ink-muted">
          {packing ? t('issue.packingOnly') : t('issue.rawOnly')}
        </p>
        {packing && (
          <p className="mb-2 text-xs text-ink-muted">{t('issue.packingMeasureHint')}</p>
        )}
        <div className="mb-4 max-h-72 overflow-y-auto rounded-control border border-line">
          <table className="w-full text-start text-sm">
            {packing && (
              <thead>
                <tr className="border-b border-line text-xs text-ink-muted">
                  <th className="px-3 py-2 text-start font-semibold">
                    {t('term.material')}
                  </th>
                  <th className="px-1 py-2 text-end font-semibold">{t('issue.count')}</th>
                  <th className="px-1 py-2 pe-3 text-end font-semibold">
                    {t('issue.weightKg')}
                  </th>
                </tr>
              </thead>
            )}
            <tbody>
              {packing &&
                materials.map((material) => (
                  <tr
                    key={material.materialId}
                    className="border-b border-line last:border-0"
                  >
                    <td className="px-3 py-2">
                      <span className="font-medium text-ink">{material.name}</span>
                      <span className="ms-2 text-xs text-ink-muted">
                        {material.currentQuantity} {material.baseUnitSymbol} in store ·{' '}
                        {material.weighedWhenIssued
                          ? t('issue.byWeight')
                          : t('issue.byCount')}
                      </span>
                    </td>
                    <td className="px-1 py-2 text-end">
                      <input
                        type="number"
                        step="1"
                        min="0"
                        aria-label={`Count of ${material.name}`}
                        aria-required={!material.weighedWhenIssued}
                        placeholder={
                          material.weighedWhenIssued ? undefined : t('issue.required')
                        }
                        className="field-input h-9 w-24 px-2 py-0 text-end placeholder:text-xs"
                        value={counts[material.materialId] ?? ''}
                        disabled={isSaving}
                        onChange={(event) => {
                          setCounts((current) => ({
                            ...current,
                            [material.materialId]: event.target.value,
                          }));
                        }}
                      />
                    </td>
                    <td className="px-1 py-2 pe-3 text-end">
                      <input
                        type="number"
                        step="0.001"
                        min="0"
                        aria-label={`Weight of ${material.name}`}
                        aria-required={material.weighedWhenIssued}
                        placeholder={
                          material.weighedWhenIssued ? t('issue.required') : undefined
                        }
                        className="field-input h-9 w-24 px-2 py-0 text-end placeholder:text-xs"
                        value={weights[material.materialId] ?? ''}
                        disabled={isSaving}
                        onChange={(event) => {
                          setWeights((current) => ({
                            ...current,
                            [material.materialId]: event.target.value,
                          }));
                        }}
                      />
                    </td>
                  </tr>
                ))}
              {!packing &&
                materials.map((material) =>
                  material.isRecycled ? (
                    <tr
                      key={material.materialId}
                      className="border-b border-line last:border-0"
                    >
                      <td className="px-3 py-2" colSpan={2}>
                        <span className="font-medium text-ink">{material.name}</span>
                        <span className="ms-2 text-xs text-ink-muted">
                          {material.currentQuantity} {material.baseUnitSymbol} in store ·{' '}
                          {t('issue.byContainer')}
                        </span>
                        <ContainerPicker
                          picked={picked}
                          disabled={isSaving}
                          onChange={setPicked}
                        />
                      </td>
                    </tr>
                  ) : (
                    <tr
                      key={material.materialId}
                      className="border-b border-line last:border-0"
                    >
                      <td className="px-3 py-2">
                        <span className="font-medium text-ink">{material.name}</span>
                        <span className="ms-2 text-xs text-ink-muted">
                          {material.currentQuantity} {material.baseUnitSymbol} in store
                        </span>
                      </td>
                      <td className="px-3 py-2 text-end">
                        <input
                          type="number"
                          step="0.001"
                          min="0"
                          aria-label={`Weight of ${material.name}`}
                          className="field-input h-9 w-28 py-0 text-end"
                          value={quantities[material.materialId] ?? ''}
                          disabled={isSaving}
                          onChange={(event) => {
                            setQuantities((current) => ({
                              ...current,
                              [material.materialId]: event.target.value,
                            }));
                          }}
                        />
                      </td>
                    </tr>
                  ),
                )}
            </tbody>
          </table>
        </div>

        <div className="mb-4">
          <label className="field-label" htmlFor="ticket-notes">
            {t('field.note')}{' '}
            <span className="font-normal text-ink-muted">(optional)</span>
          </label>
          <input
            id="ticket-notes"
            className="field-input"
            maxLength={300}
            value={notes}
            disabled={isSaving}
            placeholder={packing ? undefined : t('issue.whichMix')}
            onChange={(event) => {
              setNotes(event.target.value);
            }}
          />
        </div>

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
          disabled={isSaving || lines.length === 0}
        >
          {isSaving
            ? 'Issuing…'
            : `Issue ${String(lines.length)} material${lines.length === 1 ? '' : 's'}`}
        </button>
      </form>
    </Modal>
  );
}
