import { useEffect, useState, type ReactElement } from 'react';
import { ConfirmDialog, type ConfirmRequest } from '../../components/ui/ConfirmDialog';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import type { MaterialStockDto } from '../inventory/api';
import { recyclerApi } from '../recycler/api';
import { whereItIs } from '../recycler/whereItIs';
import { formatDate } from '../shifts/shiftFormat';
import { materialIssueApi, type IssueTicketDto, type MeasuredLine } from './api';
import { ContainerPicker, type PickedContainer } from './ContainerPicker';
import { figure } from './measure';

interface DraftTicketPanelProps {
  ticket: IssueTicketDto;
  /** The materials this storekeeper deals with — raw, packing, or both. */
  stock: MaterialStockDto[];
  onClose: () => void;
  /** Saved or issued: the ticket as it now is. */
  onChanged: (ticket: IssueTicketDto) => void;
  onDeleted: () => void;
}

/**
 * A ticket started but not yet issued, filled in on the page (specification section 19.53).
 *
 * It lists the materials picked when it was started (section 19.59), not the whole store; a
 * material forgotten then can be added here, and one not needed after all taken off.
 *
 * It already has its number, its kind and its line. The storekeeper types what is going
 * out — raw material weighed, packing counted and weighed (section 19.39), recycled
 * material scanned container by container (section 19.48) — and can save it as he goes:
 * "Save" keeps what is typed and touches nothing. "Issue" is the moment the material leaves
 * the store: every check of issuing is made then, and the ticket is ready to be handled.
 * The store balance stands beside each material, so issuing more than there is shows
 * before the button is pressed.
 */
export function DraftTicketPanel({
  ticket,
  stock,
  onClose,
  onChanged,
  onDeleted,
}: DraftTicketPanelProps): ReactElement {
  const { t } = useTranslation();
  const packing = ticket.isPacking;
  const ofKind = stock.filter((material) => material.issuedOnTickets !== packing);
  const drafted = ticket.draftLines ?? [];
  // The materials on this ticket, kept in the store's own order.
  const [chosen, setChosen] = useState<number[]>(() =>
    drafted.map((line) => line.materialId),
  );
  const materials = ofKind.filter((material) => chosen.includes(material.materialId));
  const addable = ofKind.filter((material) => !chosen.includes(material.materialId));

  const typed = (value: number | null | undefined): string =>
    value === null || value === undefined || value === 0 ? '' : String(value);

  const [notes, setNotes] = useState(ticket.notes ?? '');
  const [quantities, setQuantities] = useState<Record<number, string>>(() =>
    Object.fromEntries(drafted.map((l) => [l.materialId, typed(l.quantity)])),
  );
  const [counts, setCounts] = useState<Record<number, string>>(() =>
    Object.fromEntries(drafted.map((l) => [l.materialId, typed(l.count)])),
  );
  const [weights, setWeights] = useState<Record<number, string>>(() =>
    Object.fromEntries(drafted.map((l) => [l.materialId, typed(l.weight)])),
  );
  // By material: white and black recycle are two, each with its own containers (19.72).
  const [picked, setPicked] = useState<Partial<Record<number, PickedContainer[]>>>({});
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);

  // The containers kept on the draft are named by id; their codes and what is in them now
  // are asked again, so the list reads as it did when it was saved.
  const savedKey = drafted
    .flatMap((line) =>
      line.containers.map((c) => `${String(line.materialId)}:${String(c.containerId)}`),
    )
    .join(';');
  useEffect(() => {
    if (savedKey === '') {
      return;
    }
    let live = true;
    void Promise.all(
      savedKey.split(';').map(async (pair) => {
        const [materialId, id] = pair.split(':');
        return {
          materialId: Number(materialId),
          container: await recyclerApi.byId(Number(id)),
        };
      }),
    ).then((found) => {
      if (live) {
        const byItsMaterial: Partial<Record<number, PickedContainer[]>> = {};
        for (const { materialId, container } of found) {
          (byItsMaterial[materialId] ??= []).push({
            id: container.id,
            barcode: container.barcode ?? '—',
            colorName: container.colorName,
            weight: container.remainingWeight,
            // Issued on another ticket since the draft was saved.
            gone: container.isEmpty ? whereItIs(container, t) : null,
          });
        }
        setPicked(byItsMaterial);
      }
    });
    return () => {
      live = false;
    };
  }, [savedKey, t]);

  const pickedFor = (materialId: number): PickedContainer[] => picked[materialId] ?? [];

  // Every material on the ticket, typed or not: saved as it stands, so one picked but not
  // yet weighed is still on the draft when it is opened again.
  const onTicket: MeasuredLine[] = packing
    ? materials.map((material) => ({
        materialId: material.materialId,
        quantity: 0,
        count: figure(counts[material.materialId]),
        weight: figure(weights[material.materialId]),
      }))
    : materials.map((material) =>
        material.isRecycled
          ? {
              materialId: material.materialId,
              quantity: pickedFor(material.materialId).reduce(
                (sum, p) => sum + p.weight,
                0,
              ),
              containers: pickedFor(material.materialId).map((p) => ({
                containerId: p.id,
                weight: p.weight,
              })),
            }
          : {
              materialId: material.materialId,
              quantity: figure(quantities[material.materialId]) ?? 0,
            },
      );
  // What goes out when it is issued: only the materials with a figure. A container scanned
  // is always sent, empty now or not: left out quietly, nobody would know it did not go.
  const lines = onTicket.filter((line) =>
    packing
      ? line.count !== null || line.weight !== null
      : line.quantity > 0 || (line.containers ?? []).length > 0,
  );

  const body = (all: boolean): { notes: string | null; lines: MeasuredLine[] } => ({
    notes: notes.trim() === '' ? null : notes.trim(),
    lines: all ? onTicket : lines,
  });

  /** Off the ticket, and what was typed for it with it. */
  function remove(materialId: number): void {
    setChosen((current) => current.filter((id) => id !== materialId));
    const without = <T,>(current: Record<number, T>): Record<number, T> =>
      Object.fromEntries(
        Object.entries(current).filter(([id]) => Number(id) !== materialId),
      );
    setQuantities(without);
    setCounts(without);
    setWeights(without);
    setPicked(without);
  }

  async function run(action: () => Promise<void>): Promise<void> {
    setError(null);
    setSaving(true);
    try {
      await action();
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setSaving(false);
    }
  }

  return (
    <section className="card mb-6 border-brand-200 p-5">
      <div className="mb-4 flex flex-wrap items-start justify-between gap-3 border-b border-line pb-3">
        <div>
          <h2 className="text-lg font-bold text-ink">
            {t('term.ticket')} {ticket.ticketNumber}
            <span className="ms-2 rounded-full bg-brand-50 px-2.5 py-0.5 text-xs font-semibold text-brand-700">
              {t('issue.draft')}
            </span>
          </h2>
          <p className="text-sm text-ink-muted">
            {packing ? t('issue.kindPacking') : t('issue.kindRaw')} ·{' '}
            {ticket.productionLineName} · shift {ticket.shiftName} ·{' '}
            {formatDate(ticket.productionDate)}
          </p>
        </div>
        <button
          type="button"
          className="text-sm font-medium text-ink-muted hover:text-ink"
          onClick={onClose}
        >
          {t('common.close')}
        </button>
      </div>

      {lines.length === 0 && (
        <p className="mb-4 rounded-control border border-s-4 border-warn/30 border-s-warn bg-warn-soft px-4 py-3 text-sm text-warn">
          {t('issue.draftEmpty')}
        </p>
      )}

      <p className="field-label">
        {packing ? t('issue.goingOutCounted') : t('issue.goingOutWeighed')}
      </p>
      {packing && (
        <p className="mb-2 text-xs text-ink-muted">{t('issue.packingMeasureHint')}</p>
      )}

      <div className="mb-4 overflow-x-auto rounded-control border border-line">
        <table className="w-full text-start text-sm">
          <thead>
            <tr className="border-b border-line text-xs text-ink-muted">
              <th className="px-3 py-2 text-start font-semibold">{t('term.material')}</th>
              {packing ? (
                <>
                  <th className="px-2 py-2 text-end font-semibold">{t('issue.count')}</th>
                  <th className="px-2 py-2 pe-3 text-end font-semibold">
                    {t('issue.weightKg')}
                  </th>
                </>
              ) : (
                <th className="px-3 py-2 text-end font-semibold">
                  {t('issue.weightKg')}
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {materials.map((material) => (
              <tr
                key={material.materialId}
                className="border-b border-line last:border-0"
              >
                <td
                  className="px-3 py-2"
                  colSpan={!packing && material.isRecycled ? 2 : 1}
                >
                  <button
                    type="button"
                    aria-label={`${t('issue.removeMaterial')} ${material.name}`}
                    title={t('issue.removeMaterial')}
                    className="me-2 rounded px-1.5 text-ink-muted hover:bg-bad-soft hover:text-bad"
                    disabled={saving}
                    onClick={() => {
                      remove(material.materialId);
                    }}
                  >
                    ×
                  </button>
                  <span className="font-medium text-ink">{material.name}</span>
                  <span className="ms-2 text-xs text-ink-muted">
                    {material.currentQuantity} {material.baseUnitSymbol}{' '}
                    {t('issue.inStore')}
                    {packing &&
                      ` · ${material.weighedWhenIssued ? t('issue.byWeight') : t('issue.byCount')}`}
                    {!packing && material.isRecycled && ` · ${t('issue.byContainer')}`}
                  </span>
                  {!packing && material.isRecycled && (
                    <ContainerPicker
                      materialId={material.materialId}
                      picked={pickedFor(material.materialId)}
                      disabled={saving}
                      onChange={(containers) => {
                        setPicked((current) => ({
                          ...current,
                          [material.materialId]: containers,
                        }));
                      }}
                    />
                  )}
                </td>
                {packing && (
                  <>
                    <td className="px-2 py-2 text-end">
                      <input
                        type="number"
                        step="1"
                        min="0"
                        aria-label={`Count of ${material.name}`}
                        placeholder={
                          material.weighedWhenIssued ? undefined : t('issue.required')
                        }
                        className="field-input h-9 w-24 px-2 py-0 text-end placeholder:text-xs"
                        value={counts[material.materialId] ?? ''}
                        disabled={saving}
                        onChange={(event) => {
                          setCounts((current) => ({
                            ...current,
                            [material.materialId]: event.target.value,
                          }));
                        }}
                      />
                    </td>
                    <td className="px-2 py-2 pe-3 text-end">
                      <input
                        type="number"
                        step="0.001"
                        min="0"
                        aria-label={`Weight of ${material.name}`}
                        placeholder={
                          material.weighedWhenIssued ? t('issue.required') : undefined
                        }
                        className="field-input h-9 w-24 px-2 py-0 text-end placeholder:text-xs"
                        value={weights[material.materialId] ?? ''}
                        disabled={saving}
                        onChange={(event) => {
                          setWeights((current) => ({
                            ...current,
                            [material.materialId]: event.target.value,
                          }));
                        }}
                      />
                    </td>
                  </>
                )}
                {!packing && !material.isRecycled && (
                  <td className="px-3 py-2 text-end">
                    <input
                      type="number"
                      step="0.001"
                      min="0"
                      aria-label={`Weight of ${material.name}`}
                      className="field-input h-9 w-28 py-0 text-end"
                      value={quantities[material.materialId] ?? ''}
                      disabled={saving}
                      onChange={(event) => {
                        setQuantities((current) => ({
                          ...current,
                          [material.materialId]: event.target.value,
                        }));
                      }}
                    />
                  </td>
                )}
              </tr>
            ))}
            {materials.length === 0 && (
              <tr>
                <td colSpan={3} className="px-3 py-4 text-center text-sm text-ink-muted">
                  {t('issue.noMaterialsOnTicket')}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </div>

      {/* A material forgotten when the ticket was started (section 19.59). */}
      {addable.length > 0 && (
        <div className="mb-4 max-w-xl">
          <label className="field-label" htmlFor={`ticket-add-${String(ticket.id)}`}>
            {t('issue.addMaterial')}
          </label>
          <select
            id={`ticket-add-${String(ticket.id)}`}
            className="field-input"
            value=""
            disabled={saving}
            onChange={(event) => {
              const id = Number(event.target.value);
              if (id > 0) {
                setChosen((current) => [...current, id]);
              }
            }}
          >
            <option value="">{t('action.choose')}</option>
            {addable.map((material) => (
              <option key={material.materialId} value={material.materialId}>
                {material.name} — {material.currentQuantity} {material.baseUnitSymbol}{' '}
                {t('issue.inStore')}
              </option>
            ))}
          </select>
        </div>
      )}

      <div className="mb-4 max-w-xl">
        <label className="field-label" htmlFor={`ticket-notes-${String(ticket.id)}`}>
          {t('field.note')} <span className="font-normal text-ink-muted">(optional)</span>
        </label>
        <input
          id={`ticket-notes-${String(ticket.id)}`}
          className="field-input"
          maxLength={300}
          value={notes}
          disabled={saving}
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

      <div className="flex flex-wrap items-center gap-3">
        <button
          type="button"
          className="btn-primary w-auto px-6"
          disabled={saving || lines.length === 0}
          onClick={() => {
            setConfirm({
              title: `${t('issue.issueTicket')} ${String(ticket.ticketNumber)}?`,
              message: t('issue.issueExplain'),
              confirmLabel: t('issue.issueTicket'),
              tone: 'primary',
              onConfirm: () => {
                void run(async () => {
                  onChanged(await materialIssueApi.issue(ticket.id, body(false)));
                });
              },
            });
          }}
        >
          {t('issue.issueTicket')}
        </button>
        <button
          type="button"
          className="min-h-touch rounded-control border border-line px-5 text-sm font-semibold text-ink-soft transition-colors hover:bg-canvas"
          disabled={saving}
          onClick={() => {
            void run(async () => {
              onChanged(await materialIssueApi.saveDraft(ticket.id, body(true)));
            });
          }}
        >
          {saving ? 'Saving…' : t('issue.saveDraft')}
        </button>
        <button
          type="button"
          className="ms-auto min-h-touch rounded-control border border-line px-5 text-sm font-semibold text-ink-soft transition-colors hover:border-bad/40 hover:bg-bad-soft hover:text-bad"
          disabled={saving}
          onClick={() => {
            setConfirm({
              title: `${t('issue.deleteDraft')} ${String(ticket.ticketNumber)}?`,
              message: t('issue.deleteDraftExplain'),
              confirmLabel: t('issue.deleteDraft'),
              tone: 'danger',
              onConfirm: () => {
                void run(async () => {
                  await materialIssueApi.deleteDraft(ticket.id);
                  onDeleted();
                });
              },
            });
          }}
        >
          {t('issue.deleteDraft')}
        </button>
      </div>
      <p className="mt-2 text-xs text-ink-muted">{t('issue.draftNote')}</p>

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
