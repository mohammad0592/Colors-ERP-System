import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { PageHeader } from '../../components/ui/PageHeader';
import { useAuth } from '../../hooks/useAuth';
import { RoleNames } from '../../lib/roles';
import { LabelPrintScreen } from '../labels/LabelPrintScreen';
import { formatDate } from '../shifts/shiftFormat';
import { thermoApi, type ThermoRunDto, type ThermoRunSummaryDto } from './api';
import { CorrectCountsDialog } from './CorrectCountsDialog';
import { ThermoTestDialog } from './ThermoTestDialog';

/**
 * The thermo's counting form (specification sections 9 and 19.35).
 *
 * A roll is on this list from the moment it goes into the machine. Bags come off while it
 * forms, so they are entered as they are packed — as often as the men like, each entry
 * adding to the total — and once more after the roll comes out, which closes the count.
 * Until then the bags made so far are real: they have labels and can go on a pallet.
 */
export function ThermoTestsPage(): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const { hasRole } = useAuth();
  const canTest = hasRole(RoleNames.Administrator, RoleNames.ThermoOperator);

  const [waitingOnly, setWaitingOnly] = useState(true);
  const [counting, setCounting] = useState<ThermoRunSummaryDto | null>(null);
  // Saved counts that were wrong (19.27): the operator who typed them puts them right
  // himself, as the supervisor can (19.43).
  const canCorrect = hasRole(
    RoleNames.Administrator,
    RoleNames.Supervisor,
    RoleNames.ThermoOperator,
  );
  const [correcting, setCorrecting] = useState<ThermoRunSummaryDto | null>(null);
  const [justSaved, setJustSaved] = useState<{ run: ThermoRunDto; added: number } | null>(
    null,
  );

  // Entering bags is what creates them, so their labels come up straight after — this
  // entry's only, as one job. Going to look each one up in a list of five hundred is not
  // a thing anybody would do.
  const [printing, setPrinting] = useState<{
    barcodes: string[];
    headline?: string;
  } | null>(null);

  const runs = useQuery({
    queryKey: ['thermo-runs', 'tests', waitingOnly],
    // Same shape as the roll tests: the queue crosses shifts, the list does not.
    queryFn: () => thermoApi.runs(waitingOnly, !waitingOnly),
  });

  function invalidate(): void {
    void queryClient.invalidateQueries({ queryKey: ['thermo-runs'] });
    void queryClient.invalidateQueries({ queryKey: ['thermo-available-rolls'] });
  }

  if (runs.isPending) {
    return <p className="p-6 text-ink-muted">{t('common.loading')}</p>;
  }

  if (runs.isError) {
    return <p className="p-6 text-bad">{t('thermo.loadFailedRuns')}</p>;
  }

  // Every run whose count is still open: the ones in the machine take bags as they come
  // off, the ones out of it wait for their last entry.
  const rows = runs.data;
  const waiting = rows.filter((run) => run.needsTest).length;

  // Only the runs that can say what they lost — a roll that was never weighed has no
  // waste figure, and counting it as zero would flatter the total.
  const weighed = rows.filter(
    (run) => run.scrapWeight !== null && run.rollWeight !== null && run.rollWeight > 0,
  );

  const totals =
    weighed.length === 0
      ? null
      : {
          runs: weighed.length,
          rollKg: weighed.reduce((sum, run) => sum + (run.rollWeight ?? 0), 0),
          scrapKg: weighed.reduce((sum, run) => sum + (run.scrapWeight ?? 0), 0),
        };

  // Now that a running roll stays on the list, the table is only empty when there is
  // genuinely nothing — so two sentences cover it.
  const emptyMessage = waitingOnly ? t('thermo.allCounted') : t('thermo.noneFormed');

  return (
    <>
      <PageHeader
        title={t('page.thermoTests.title')}
        subtitle={t('page.thermoTests.subtitle')}
      />

      <section className="mb-6 flex flex-wrap gap-2">
        <Chip
          label={`Waiting to be counted${waitingOnly ? ` (${String(waiting)})` : ''}`}
          active={waitingOnly}
          onClick={() => {
            setWaitingOnly(true);
          }}
        />
        <Chip
          label={t('common.thisShift')}
          active={!waitingOnly}
          onClick={() => {
            setWaitingOnly(false);
          }}
        />
      </section>

      {justSaved !== null && (
        <p className="mb-4 rounded-control border border-s-4 border-ok/30 border-s-ok bg-ok-soft px-4 py-3 text-sm font-medium text-ok">
          {t('term.roll')} <strong className="font-mono">{justSaved.run.rollCode}</strong>
          : {justSaved.added} bag{justSaved.added === 1 ? '' : 's'} added —{' '}
          {justSaved.run.bags.length} of {justSaved.run.testReport?.productName} so far,{' '}
          {justSaved.run.testReport?.pieceCount.toLocaleString('en-GB')} pieces.
          {justSaved.run.testReport?.countClosedAt !== null &&
            ` ${t('thermo.countClosedNow')}`}
        </p>
      )}

      <div className="card overflow-x-auto">
        <table className="w-full text-start text-sm">
          <thead>
            <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
              <th className="px-4 py-3 font-semibold">{t('term.roll')}</th>
              <th className="px-4 py-3 font-semibold">{t('term.colourRecipe')}</th>
              <th className="px-4 py-3 font-semibold">{t('term.shift')}</th>
              <th className="px-4 py-3 text-end font-semibold">{t('field.minutes')}</th>
              <th className="px-4 py-3 font-semibold">{t('term.product')}</th>
              <th className="px-4 py-3 text-end font-semibold">{t('term.bags')}</th>
              <th className="px-4 py-3 text-end font-semibold">{t('field.pieces')}</th>
              <th className="px-4 py-3 text-end font-semibold">{t('thermo.waste')}</th>
              <th className="px-4 py-3" />
            </tr>
          </thead>
          <tbody>
            {rows.length === 0 && (
              <tr>
                <td colSpan={9} className="px-4 py-8 text-center text-ink-muted">
                  {emptyMessage}
                </td>
              </tr>
            )}
            {rows.map((run) => (
              <tr key={run.id} className="border-b border-line last:border-0">
                <td className="px-4 py-3 font-mono font-semibold text-ink">
                  {run.rollCode}
                  {/* Counted the same way; the roll went back to stock (section 19.23). */}
                  {run.leftUnfinished && (
                    <span className="ms-2 rounded-full bg-warn-soft px-2 py-0.5 font-sans text-xs font-semibold text-warn">
                      {t('thermo.notFinished')}
                    </span>
                  )}
                </td>
                <td className="px-4 py-3 text-ink-soft">
                  {run.colorName}
                  <span className="ms-2 text-xs text-ink-muted">
                    {run.recipeNumber} {run.recipeFamilyName}
                  </span>
                  {run.isAbsorbent && (
                    <span className="ms-2 rounded-full bg-brand-50 px-2 py-0.5 text-xs font-semibold text-brand-700">
                      {t('thermo.abs')}
                    </span>
                  )}
                </td>
                <td className="px-4 py-3 whitespace-nowrap text-ink-soft">
                  {run.shiftName} · {formatDate(run.productionDate)}
                </td>
                <td className="px-4 py-3 text-end tabular-nums text-ink-soft">
                  {run.totalTimeMinutes ?? '—'}
                </td>
                <td className="px-4 py-3 text-ink-soft">{run.productName ?? '—'}</td>
                <td className="px-4 py-3 text-end tabular-nums text-ink-soft">
                  {run.bagCount ?? '—'}
                </td>
                <td className="px-4 py-3 text-end tabular-nums text-ink-soft">
                  {run.pieceCount?.toLocaleString('en-GB') ?? '—'}
                </td>
                <td className="px-4 py-3 text-end">
                  <Waste kg={run.scrapWeight} rollKg={run.rollWeight} />
                </td>
                <td className="px-4 py-3">
                  <div className="flex justify-end gap-2">
                    {/* Counted so far is enough to correct: the bags exist. */}
                    {run.bagCount !== null && canCorrect && (
                      <button
                        type="button"
                        className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                        onClick={() => {
                          setCorrecting(run);
                        }}
                      >
                        {t('correct.correct')}
                      </button>
                    )}
                    {/* In the machine, bags as they come off; out of it, the last
                        entry, which closes the count (section 19.35). */}
                    {run.needsTest && canTest && (
                      <button
                        type="button"
                        className="min-h-9 rounded-control border border-brand-600 bg-brand-600 px-3 text-sm font-medium whitespace-nowrap text-white transition-colors hover:bg-brand-700"
                        onClick={() => {
                          setCounting(run);
                        }}
                      >
                        {run.isFinished ? t('thermo.lastBags') : t('thermo.addBags')}
                      </button>
                    )}
                    {/* Bags exist, so their labels can be printed again. A torn label
                        must not mean entering the bags again. */}
                    {(run.bagCount ?? 0) > 0 && (
                      <button
                        type="button"
                        className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                        onClick={() => {
                          void thermoApi.run(run.id).then((full) => {
                            setPrinting({ barcodes: full.bags.map((b) => b.barcode) });
                          });
                        }}
                      >
                        {t('thermo.labels')}
                      </button>
                    )}
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
          {/* The shift's own total, so the scrap figure does not have to be added up by
              hand off the rows. Only the runs that can say what they lost are in it —
              a roll that was never weighed is left out rather than counted as nothing
              (specification section 9). */}
          {totals !== null && (
            <tfoot>
              <tr className="border-t-2 border-line font-semibold">
                <td className="px-4 py-3 text-ink" colSpan={7}>
                  {totals.runs} run{totals.runs === 1 ? '' : 's'} counted ·{' '}
                  {totals.rollKg.toFixed(1)} kg of rolls formed
                </td>
                <td className="px-4 py-3 text-end tabular-nums text-ink">
                  {totals.scrapKg.toFixed(1)} kg
                  <span className="ms-2 text-xs font-normal text-ink-muted">
                    {((totals.scrapKg / totals.rollKg) * 100).toFixed(1)}%
                  </span>
                </td>
                <td className="px-4 py-3" />
              </tr>
            </tfoot>
          )}
        </table>
      </div>

      {printing !== null && (
        <LabelPrintScreen
          barcodes={printing.barcodes}
          {...(printing.headline === undefined ? {} : { headline: printing.headline })}
          onClose={() => {
            setPrinting(null);
          }}
        />
      )}

      {correcting !== null && (
        <CorrectCountsDialog
          runId={correcting.id}
          rollCode={correcting.rollCode}
          onClose={() => {
            setCorrecting(null);
          }}
          onCorrected={(run, newBarcodes) => {
            invalidate();
            // Bags the correction made need labels, as any new bag does.
            if (newBarcodes.length > 0) {
              setPrinting({
                barcodes: newBarcodes,
                headline: `${String(newBarcodes.length)} ${t('correct.newBagsLabels')} ${run.rollCode}.`,
              });
            }
          }}
        />
      )}

      {counting !== null && (
        <ThermoTestDialog
          run={counting}
          onClose={() => {
            setCounting(null);
          }}
          onSaved={(run, newBarcodes) => {
            setJustSaved({ run, added: newBarcodes.length });
            // A last entry of nothing makes no bags, and so no labels.
            if (newBarcodes.length > 0) {
              setPrinting({
                barcodes: newBarcodes,
                headline:
                  `${String(newBarcodes.length)} new bag` +
                  `${newBarcodes.length === 1 ? '' : 's'} from roll ${run.rollCode}. ` +
                  'Print the labels and stick one on each.',
              });
            }
            invalidate();
          }}
        />
      )}
    </>
  );
}

/**
 * What the run threw away: the roll's weight less the weight of the plates it made
 * (specification section 9).
 *
 * The percentage is a share of the <b>roll</b> — how much of the material never became
 * product. Not to be confused with the recycler's loss, which is a share of the scrap
 * that went into the grinder. Both are named wherever they are shown.
 *
 * A dash, never a zero, until the roll has been weighed and the run counted.
 */
function Waste({
  kg,
  rollKg,
}: {
  kg: number | null;
  rollKg: number | null;
}): ReactElement {
  if (kg === null || rollKg === null || rollKg <= 0) {
    return <span className="text-ink-muted">—</span>;
  }

  return (
    <span className="tabular-nums text-ink-soft">
      {kg.toFixed(1)} kg
      <span className="ms-1 text-xs text-ink-muted">
        {((kg / rollKg) * 100).toFixed(0)}%
      </span>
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
