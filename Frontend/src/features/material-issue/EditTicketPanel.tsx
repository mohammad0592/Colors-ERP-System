import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { formatDate } from '../shifts/shiftFormat';
import {
  materialIssueApi,
  type EditTicketLine,
  type IssueTicketDto,
  type IssueTicketLineDto,
} from './api';
import { ContainerPicker, type PickedContainer } from './ContainerPicker';
import { describeMeasure, figure } from './measure';

interface EditTicketPanelProps {
  ticket: IssueTicketDto;
  onCancel: () => void;
  onSaved: (ticket: IssueTicketDto) => void;
}

/** What is typed for one material: what went out, and all that came back. */
interface Typed {
  out: string;
  outCount: string;
  outWeight: string;
  back: string;
  backCount: string;
  backWeight: string;
}

const text = (value: number | null): string =>
  value === null || value === 0 ? '' : String(value);

function asRecorded(line: IssueTicketLineDto): Typed {
  return {
    out: text(line.issuedQuantity),
    outCount: text(line.issuedCount),
    outWeight: text(line.issuedWeight),
    back: text(line.returnedQuantity),
    backCount: text(line.returnedCount),
    backWeight: text(line.returnedWeight),
  };
}

/**
 * The figures of an issued ticket, put right (specification section 19.81).
 *
 * The same table as the ticket, with its figures open. The store moves by the difference
 * when it is saved. Only the materials changed are sent, and what came back only where that
 * was changed: a leftover weighed in on another tablet while this is open is not wiped out.
 *
 * Recycled material goes out in its containers, each whole (section 19.82), so what is
 * changed is which containers. What came back of it is in a container with its own label,
 * whose weight is put right at the recycler.
 */
export function EditTicketPanel({
  ticket,
  onCancel,
  onSaved,
}: EditTicketPanelProps): ReactElement {
  const { t } = useTranslation();
  const packing = ticket.isPacking;
  const [typed, setTyped] = useState<Partial<Record<number, Typed>>>({});
  const [picked, setPicked] = useState<Partial<Record<number, PickedContainer[]>>>({});
  const [notes, setNotes] = useState(ticket.notes ?? '');
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  const typedFor = (line: IssueTicketLineDto): Typed =>
    typed[line.materialId] ?? asRecorded(line);

  /** What went out in each of this ticket's containers. */
  const ownOf = (line: IssueTicketLineDto): Record<number, number> =>
    Object.fromEntries((line.takenFrom ?? []).map((c) => [c.containerId, c.weight]));

  const pickedFor = (line: IssueTicketLineDto): PickedContainer[] =>
    picked[line.materialId] ??
    (line.takenFrom ?? []).map((c) => ({
      id: c.containerId,
      barcode: c.barcode,
      colorName: c.colorName,
      weight: c.weight,
      isBack: (c.returnedWeight ?? null) !== null,
    }));

  function type(line: IssueTicketLineDto, change: Partial<Typed>): void {
    setTyped((current) => ({
      ...current,
      [line.materialId]: { ...(current[line.materialId] ?? asRecorded(line)), ...change },
    }));
  }

  /** The material as it should have been, or null where nothing on it was changed. */
  function changeOf(line: IssueTicketLineDto): EditTicketLine | null {
    if (line.isRecycled) {
      const now = pickedFor(line).map((p) => ({ containerId: p.id, weight: p.weight }));
      const before = line.takenFrom ?? [];
      const same =
        now.length === before.length &&
        now.every((c) => before.some((b) => b.containerId === c.containerId));
      return same
        ? null
        : { materialId: line.materialId, quantity: 0, containers: now, back: null };
    }

    const now = typedFor(line);
    const was = asRecorded(line);
    const differs = (...keys: (keyof Typed)[]): boolean =>
      keys.some((key) => (figure(now[key]) ?? 0) !== (figure(was[key]) ?? 0));
    const backChanged = differs('back', 'backCount', 'backWeight');
    if (!backChanged && !differs('out', 'outCount', 'outWeight')) {
      return null;
    }
    return {
      materialId: line.materialId,
      // Packing moves the store by its required figure, which the server picks.
      quantity: packing ? 0 : (figure(now.out) ?? 0),
      count: packing ? figure(now.outCount) : null,
      weight: packing ? figure(now.outWeight) : null,
      back: backChanged
        ? {
            quantity: packing ? 0 : (figure(now.back) ?? 0),
            count: packing ? figure(now.backCount) : null,
            weight: packing ? figure(now.backWeight) : null,
          }
        : null,
    };
  }

  const changes = ticket.lines.map(changeOf).filter((change) => change !== null);
  const noted = notes.trim() === '' ? null : notes.trim();
  const nothingChanged = changes.length === 0 && noted === ticket.notes;

  async function save(): Promise<void> {
    setError(null);
    setSaving(true);
    try {
      onSaved(await materialIssueApi.edit(ticket.id, { notes: noted, lines: changes }));
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
      setSaving(false);
    }
  }

  /** One box of the table. */
  function box(
    line: IssueTicketLineDto,
    key: keyof Typed,
    label: string,
    unit: string,
    required = false,
  ): ReactElement {
    return (
      <span className="flex items-center justify-end gap-1 sm:gap-1.5">
        <input
          type="number"
          step={key === 'outCount' || key === 'backCount' ? '1' : '0.001'}
          min="0"
          aria-label={`${label} — ${line.materialName}`}
          placeholder={required ? t('issue.required') : undefined}
          className="field-input h-9 w-16 px-2 py-0 text-end sm:w-24 placeholder:text-xs"
          value={typedFor(line)[key]}
          disabled={saving}
          onChange={(event) => {
            type(line, { [key]: event.target.value });
          }}
        />
        <span className="w-7 text-start text-xs text-ink-muted">{unit}</span>
      </span>
    );
  }

  return (
    <section className="card mb-6 border-brand-200 p-5">
      <div className="mb-4 border-b border-line pb-3">
        <h2 className="text-lg font-bold text-ink">
          {t('issue.editTicket')} {ticket.ticketNumber}
        </h2>
        <p className="text-sm text-ink-muted">
          {packing ? t('issue.kindPacking') : t('issue.kindRaw')} ·{' '}
          {ticket.productionLineName} · {ticket.shiftName} ·{' '}
          {formatDate(ticket.productionDate)}
        </p>
        <p className="mt-2 text-sm text-ink-soft">{t('issue.editExplain')}</p>
      </div>

      <form
        onSubmit={(event) => {
          event.preventDefault();
          void save();
        }}
      >
        <div className="mb-4 overflow-x-auto">
          <table className="w-full text-start text-sm">
            <thead>
              <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                <th className="py-2 pe-3 text-start font-semibold">
                  {t('term.material')}
                </th>
                <th className="px-3 py-2 text-end font-semibold">{t('field.out')}</th>
                <th className="py-2 ps-3 text-end font-semibold">{t('action.back')}</th>
              </tr>
            </thead>
            <tbody>
              {ticket.lines.map((line) => {
                const unit = line.weighedWhenIssued
                  ? t('issue.pieces')
                  : line.baseUnitSymbol;
                return (
                  <tr
                    key={line.id}
                    className="border-b border-line align-top last:border-0"
                  >
                    <td
                      className="py-2 pe-3 font-medium text-ink"
                      colSpan={line.isRecycled ? 2 : 1}
                    >
                      {line.materialName}
                      <span className="ms-2 font-mono text-xs font-normal text-ink-muted">
                        {line.materialCode}
                      </span>
                      {line.isRecycled && (
                        <ContainerPicker
                          materialId={line.materialId}
                          picked={pickedFor(line)}
                          own={ownOf(line)}
                          disabled={saving}
                          onChange={(now) => {
                            setPicked((current) => ({
                              ...current,
                              [line.materialId]: now,
                            }));
                          }}
                        />
                      )}
                    </td>
                    {!line.isRecycled && (
                      <td className="px-1.5 py-2 sm:px-3">
                        {packing ? (
                          <span className="flex flex-col gap-1.5">
                            {box(
                              line,
                              'outCount',
                              t('issue.countOut'),
                              unit,
                              !line.weighedWhenIssued,
                            )}
                            {box(
                              line,
                              'outWeight',
                              t('issue.weightOut'),
                              'kg',
                              line.weighedWhenIssued,
                            )}
                          </span>
                        ) : (
                          box(line, 'out', t('field.out'), line.baseUnitSymbol, true)
                        )}
                      </td>
                    )}
                    <td className="py-2 ps-1.5 sm:ps-3">
                      {line.isRecycled ? (
                        <span className="block text-end text-ink-soft tabular-nums">
                          {describeMeasure(null, line.returnedQuantity, '')}
                          {line.returnedQuantity > 0 && (
                            <span className="block text-xs text-ink-muted">
                              {t('issue.backInItsContainer')}
                            </span>
                          )}
                        </span>
                      ) : packing ? (
                        <span className="flex flex-col gap-1.5">
                          {box(line, 'backCount', t('issue.countBack'), unit)}
                          {box(line, 'backWeight', t('issue.weightBack'), 'kg')}
                        </span>
                      ) : (
                        box(line, 'back', t('action.back'), line.baseUnitSymbol)
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>

        <div className="mb-4 max-w-xl">
          <label className="field-label" htmlFor={`edit-notes-${String(ticket.id)}`}>
            {t('field.note')}
          </label>
          <input
            id={`edit-notes-${String(ticket.id)}`}
            className="field-input"
            maxLength={300}
            value={notes}
            disabled={saving}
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

        <div className="flex flex-wrap items-center gap-3">
          <button
            type="submit"
            className="btn-primary w-auto px-6"
            disabled={saving || nothingChanged}
          >
            {t('users.saveChanges')}
          </button>
          <button
            type="button"
            className="min-h-touch rounded-control border border-line px-5 text-sm font-semibold text-ink-soft transition-colors hover:bg-canvas"
            disabled={saving}
            onClick={onCancel}
          >
            {t('common.cancel')}
          </button>
        </div>
      </form>
    </section>
  );
}
