import { useState, type ReactElement, type ReactNode } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { PalletStatusBadge } from '../pallets/PalletStatusBadge';
import type { PalletStatus } from '../pallets/api';
import { describeMeasure } from '../material-issue/measure';
import { formatDate, formatMoment } from '../shifts/shiftFormat';
import { reportsApi, type ThermoShiftReportDto } from './api';

/**
 * The thermoforming line's report for one shift (specification section 13).
 *
 * Laid out for reading on a screen — figures first, then the rolls, the yield, the
 * pallets and the packaging. The Excel export is the factory's own paper form instead,
 * cell for cell, because that is what gets printed and filed — and on its second sheet
 * everything shown here that the form has no box for (section 19.58).
 *
 * Work that does not fit inside the shift is said where it shows (section 19.51): a roll
 * still forming at its end, carried on to the next shift or carried in from the last, and
 * a pallet built across shifts — each row this shift's part only — and pallets closed not
 * full, with who closed them. A box at the top lists what was left unfinished.
 */
export function ThermoShiftReport({
  report,
}: {
  report: ThermoShiftReportDto;
}): ReactElement {
  const { t } = useTranslation();
  const [exporting, setExporting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function exportExcel(): Promise<void> {
    setError(null);
    setExporting(true);
    try {
      await reportsApi.thermoShiftExcel(report);
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.message : t('msg.reportFailed'));
    } finally {
      setExporting(false);
    }
  }

  const counted = report.rolls.filter((roll) => roll.bagCount !== null);
  // What the shift did not finish, or took on from the one before (section 19.51).
  const rollsLeft = report.rolls.filter(
    (roll) => roll.carriedToShift !== null || roll.stillForming,
  );
  const rollsIn = report.rolls.filter((roll) => roll.carriedFromShift !== null);
  const palletsLeft = report.pallets.filter(
    (pallet) => pallet.carriedToShift !== null || pallet.stillBeingBuilt,
  );
  const palletsIn = report.pallets.filter((pallet) => pallet.carriedFromShift !== null);
  const closedNotFull = report.pallets.filter((pallet) => pallet.closedNotFull);
  const anyCarried =
    rollsLeft.length + rollsIn.length + palletsLeft.length + palletsIn.length > 0;

  return (
    <>
      <section className="card mb-4 flex flex-wrap items-center justify-between gap-4 p-5">
        <div>
          <h2 className="text-lg font-bold text-ink">
            {report.lineName} · {t('term.shift')} {report.shiftName} ·{' '}
            {formatDate(report.productionDate)}
          </h2>
          <p className="text-sm text-ink-muted">{report.status}</p>
        </div>
        <button
          type="button"
          className="btn-primary w-auto px-5"
          disabled={exporting}
          onClick={() => {
            void exportExcel();
          }}
        >
          {exporting ? t('thermoRpt.exporting') : t('thermoRpt.export')}
        </button>
      </section>

      {error !== null && (
        <p
          role="alert"
          className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
        >
          {error}
        </p>
      )}

      <section className="mb-6 grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <Figure label={t('thermoRpt.operator')} value={report.operatorName ?? '—'}>
          {report.operatorEmployeeNumber ?? t('thermoRpt.notSet')}
        </Figure>
        <Figure
          label={t('thermoRpt.hours')}
          value={`${report.productionStartTime ?? '—'} – ${report.productionEndTime ?? '—'}`}
        >
          {num(report.downtimeHours)} h {t('thermoRpt.down')} ·{' '}
          {num(report.actualProductionHours)} h {t('thermoRpt.producing')}
        </Figure>
        <Figure
          label={t('thermoRpt.electricity')}
          value={`${num(report.electricityUsed)} kWh`}
        >
          {num(report.electricityStartMeter)} → {num(report.electricityEndMeter)}
        </Figure>
        <Figure
          label={t('thermoRpt.machine')}
          value={`${num(report.machineSpeed)} · ${num(report.feedDistanceMm)} mm`}
        >
          {t('thermoRpt.speed')} · {t('thermoRpt.feed')} · {t('thermoRpt.cycle')}{' '}
          {num(report.cycleTimeSeconds)} s
        </Figure>
      </section>

      <section className="card mb-6 grid gap-4 p-5 sm:grid-cols-2">
        <People label={t('term.crew')} names={report.workers} />
        <People label={t('thermoRpt.trainees')} names={report.trainees} />
      </section>

      {anyCarried && (
        <Block title={t('thermoRpt.acrossShifts')}>
          <ul className="card divide-y divide-line text-sm">
            {rollsLeft.map((roll) => (
              <li key={`out-${roll.rollCode}`} className="px-4 py-2.5 text-ink-soft">
                <span className="font-mono font-semibold text-ink">{roll.rollCode}</span>{' '}
                {roll.carriedToShift !== null
                  ? `${t('thermoRpt.rollCarriedTo')} ${roll.carriedToShift}`
                  : t('thermoRpt.rollStillForming')}
                {roll.bagCount !== null &&
                  ` · ${String(roll.bagCount)} ${t('thermoRpt.bagsCountedHere')}`}
              </li>
            ))}
            {rollsIn.map((roll) => (
              <li key={`in-${roll.rollCode}`} className="px-4 py-2.5 text-ink-soft">
                <span className="font-mono font-semibold text-ink">{roll.rollCode}</span>{' '}
                {t('thermoRpt.rollCarriedFrom')} {roll.carriedFromShift}
              </li>
            ))}
            {palletsLeft.map((pallet) => (
              <li key={`pout-${pallet.barcode}`} className="px-4 py-2.5 text-ink-soft">
                <span className="font-mono font-semibold text-ink">{pallet.barcode}</span>{' '}
                {pallet.carriedToShift !== null
                  ? `${t('thermoRpt.palletCarriedTo')} ${pallet.carriedToShift}`
                  : t('thermoRpt.palletStillBuilding')}
                {` · ${String(pallet.bagsThisShift)} ${t('thermoRpt.bagsPutOnHere')}`}
              </li>
            ))}
            {palletsIn.map((pallet) => (
              <li key={`pin-${pallet.barcode}`} className="px-4 py-2.5 text-ink-soft">
                <span className="font-mono font-semibold text-ink">{pallet.barcode}</span>{' '}
                {t('thermoRpt.palletCarriedFrom')} {pallet.carriedFromShift}
              </li>
            ))}
          </ul>
          <p className="mt-2 text-xs text-ink-muted">{t('thermoRpt.acrossShiftsNote')}</p>
        </Block>
      )}

      <Block title={t('thermoRpt.rolls')}>
        {report.rolls.length === 0 ? (
          <Empty>{t('thermoRpt.noRolls')}</Empty>
        ) : (
          <Table
            head={[
              t('term.roll'),
              t('thermoRpt.weight'),
              t('thermoRpt.length'),
              t('thermoRpt.thickness'),
              t('thermoRpt.time'),
              t('term.product'),
              t('term.bags'),
              t('thermoRpt.plates'),
              t('thermoRpt.plateWeight'),
              t('thermoRpt.absorbency'),
              t('thermoRpt.bagWeight'),
              t('thermoRpt.recycled'),
              t('thermoRpt.madeOn'),
              t('thermoRpt.scrap'),
            ]}
            numericFrom={1}
            textColumns={[5, 12]}
          >
            {report.rolls.map((roll) => (
              <tr key={roll.rollCode} className="border-b border-line last:border-0">
                <td className="px-3 py-2 font-mono text-xs whitespace-nowrap text-ink">
                  {roll.rollCode}
                  <span className="ms-2 font-sans text-ink-muted">{roll.colorName}</span>
                  {/* A roll worked more than once is weighed once (section 19.23). */}
                  {roll.leftUnfinished && (
                    <span
                      title={roll.unfinishedReason ?? undefined}
                      className="ms-2 rounded-full bg-warn-soft px-2 py-0.5 font-sans text-xs font-semibold text-warn"
                    >
                      {t('thermo.notFinished')}
                    </span>
                  )}
                  {roll.workedBefore && (
                    <span className="ms-2 rounded-full bg-canvas px-2 py-0.5 font-sans text-xs font-semibold text-ink-soft">
                      {t('thermo.workedTwice')}
                    </span>
                  )}
                  {/* Formed across shifts: this row is this shift's part (19.51). */}
                  {roll.carriedToShift !== null ? (
                    <Badge tone="warn">
                      {t('thermoRpt.carriedTo')} {roll.carriedToShift}
                    </Badge>
                  ) : (
                    roll.stillForming && (
                      <Badge tone="warn">{t('thermoRpt.stillForming')}</Badge>
                    )
                  )}
                  {roll.carriedFromShift !== null && (
                    <Badge tone="info">
                      {t('thermoRpt.carriedFrom')} {roll.carriedFromShift}
                    </Badge>
                  )}
                  {roll.runBagCount !== null && (
                    <span className="block font-sans text-xs text-ink-muted">
                      {t('thermoRpt.rollBagsAll')} {roll.runBagCount}
                    </span>
                  )}
                </td>
                <Num value={roll.rollWeight} />
                <Num value={roll.rollLength} />
                <Num value={roll.averageThickness} />
                <Num value={roll.totalTimeMinutes} />
                <td className="px-3 py-2 text-ink-soft">{roll.productName ?? '—'}</td>
                {roll.bagCount === null ? (
                  <td
                    colSpan={6}
                    className="px-3 py-2 text-center text-xs text-ink-muted"
                  >
                    {t('thermoRpt.notCounted')}
                  </td>
                ) : (
                  <>
                    <Num value={roll.bagCount} />
                    <Num value={roll.pieceCount} />
                    <Num value={roll.pieceWeight} />
                    <Num value={roll.isAbsorbent ? roll.absorbentPercentage : null} />
                    <Num value={roll.bagWeight} />
                    <Num value={roll.recycledPercentage} />
                  </>
                )}
                <td className="px-3 py-2 text-center text-ink-soft">
                  {roll.rollShiftName}
                </td>
                <Num value={roll.scrapWeight} />
              </tr>
            ))}
            <tr className="bg-canvas font-semibold text-ink">
              <td className="px-3 py-2">{t('thermoRpt.total')}</td>
              <Num value={report.totalRollWeight} />
              <td colSpan={4} />
              <Num value={report.totalBagCount} />
              <Num value={report.totalPieceCount} />
              <td colSpan={5} />
              <Num
                value={
                  counted.length === 0
                    ? null
                    : round(
                        counted.reduce((sum, roll) => sum + (roll.scrapWeight ?? 0), 0),
                      )
                }
              />
            </tr>
          </Table>
        )}
      </Block>

      {report.products.length > 0 && (
        <Block title={t('thermoRpt.yield')}>
          <Table
            head={[
              t('term.product'),
              t('thermoRpt.code'),
              t('thermoRpt.rollsUsed'),
              t('thermoRpt.plates'),
              t('thermoRpt.productWeight'),
              t('thermoRpt.scrap'),
              t('thermoRpt.lossPct'),
            ]}
            numericFrom={2}
          >
            {report.products.map((product) => (
              <tr
                key={product.productName}
                className="border-b border-line last:border-0"
              >
                <td className="px-3 py-2 font-medium text-ink">{product.productName}</td>
                <td className="px-3 py-2 font-mono text-xs text-ink-soft">
                  {product.productCode}
                </td>
                <Num value={product.rollWeight} />
                <Num value={product.pieceCount} />
                <Num value={product.productWeight} />
                <Num value={product.scrapWeight} />
                <td className="px-3 py-2 text-end font-semibold text-ink tabular-nums">
                  {product.scrapPercentage === null
                    ? '—'
                    : `${String(product.scrapPercentage)}%`}
                </td>
              </tr>
            ))}
          </Table>
        </Block>
      )}

      <Block title={t('thermoRpt.pallets')}>
        {report.pallets.length === 0 ? (
          <Empty>{t('thermoRpt.noPallets')}</Empty>
        ) : (
          <Table
            head={[
              t('thermoRpt.pallet'),
              t('term.product'),
              t('thermoRpt.colour'),
              t('thermoRpt.bagsThisShift'),
              t('thermoRpt.plates'),
              t('thermoRpt.onPallet'),
              t('field.status'),
              t('thermoRpt.fromRolls'),
            ]}
            numericFrom={3}
            textColumns={[6, 7]}
          >
            {report.pallets.map((pallet) => (
              <tr
                key={pallet.palletNumber}
                className="border-b border-line last:border-0"
              >
                <td className="px-3 py-2 font-mono font-bold whitespace-nowrap text-ink">
                  {pallet.barcode}
                  {pallet.carriedFromShift !== null && (
                    <Badge tone="info">
                      {t('thermoRpt.carriedFrom')} {pallet.carriedFromShift}
                    </Badge>
                  )}
                  {pallet.carriedToShift !== null ? (
                    <Badge tone="warn">
                      {t('thermoRpt.carriedTo')} {pallet.carriedToShift}
                    </Badge>
                  ) : (
                    pallet.stillBeingBuilt && (
                      <Badge tone="warn">{t('thermoRpt.stillBuilding')}</Badge>
                    )
                  )}
                </td>
                <td className="px-3 py-2 text-ink-soft">{pallet.productName ?? '—'}</td>
                <td className="px-3 py-2 text-ink-soft">{pallet.colorName ?? '—'}</td>
                <Num value={pallet.bagsThisShift} />
                <Num value={pallet.piecesThisShift} />
                <Num value={pallet.bagCount} />
                <td className="px-3 py-2">
                  {/* The server sends the pallet's own status name, one of these. */}
                  <PalletStatusBadge status={pallet.status as PalletStatus} />
                </td>
                <td className="px-3 py-2 font-mono text-xs text-ink-muted">
                  {pallet.rollCodes.join(', ') || '—'}
                </td>
              </tr>
            ))}
            <tr className="bg-canvas font-semibold text-ink">
              <td className="px-3 py-2">{report.pallets.length}</td>
              <td colSpan={2} />
              <Num value={report.pallets.reduce((sum, p) => sum + p.bagsThisShift, 0)} />
              <Num
                value={report.pallets.reduce(
                  (sum, p) => sum + (p.piecesThisShift ?? 0),
                  0,
                )}
              />
              <td colSpan={3} />
            </tr>
          </Table>
        )}
      </Block>

      {/* Closed short of full (section 19.21): which, how full, who and when. */}
      {closedNotFull.length > 0 && (
        <Block title={t('thermoRpt.closedNotFull')}>
          <Table
            head={[
              t('thermoRpt.pallet'),
              t('term.product'),
              t('thermoRpt.onPallet'),
              t('thermoRpt.closedBy'),
              t('thermoRpt.closedAt'),
            ]}
            numericFrom={2}
            textColumns={[3, 4]}
          >
            {closedNotFull.map((pallet) => (
              <tr
                key={pallet.palletNumber}
                className="border-b border-line last:border-0"
              >
                <td className="px-3 py-2 font-mono font-bold text-ink">
                  {pallet.barcode}
                </td>
                <td className="px-3 py-2 text-ink-soft">
                  {pallet.productName ?? '—'} {pallet.colorName ?? ''}
                </td>
                <Num value={pallet.bagCount} />
                <td className="px-3 py-2 text-ink-soft">{pallet.closedByName ?? '—'}</td>
                <td className="px-3 py-2 whitespace-nowrap text-ink-soft">
                  {pallet.closedAt === null ? '—' : formatMoment(pallet.closedAt)}
                </td>
              </tr>
            ))}
          </Table>
        </Block>
      )}

      {/* What Inventory Manager - P issued the line this shift (section 19.38). */}
      <Block title={t('thermoRpt.packaging')}>
        {!report.packingIssued ? (
          <Empty>{t('thermoRpt.packagingNotRecorded')}</Empty>
        ) : (
          <Table
            head={[t('term.material'), t('field.out'), t('action.back'), t('field.used')]}
            numericFrom={1}
          >
            {report.packaging.map((line) => {
              // Its count and its weight side by side (section 19.39). Bags are kept in
              // kilograms and count in pieces; the rest count in their own unit. A ticket
              // from before both were kept shows its plain quantity.
              const pieces =
                line.unitSymbol === 'kg' ? t('issue.pieces') : line.unitSymbol;
              const shown = (
                count: number | null,
                weight: number | null,
                quantity: number,
              ): string =>
                count === null && weight === null
                  ? `${String(quantity)} ${line.unitSymbol}`
                  : describeMeasure(count, weight, pieces);
              return (
                <tr
                  key={line.materialName}
                  className="border-b border-line last:border-0"
                >
                  <td className="px-3 py-2 text-ink">{line.materialName}</td>
                  <Cell>{shown(line.issuedCount, line.issuedWeight, line.issued)}</Cell>
                  <Cell>
                    {shown(line.returnedCount, line.returnedWeight, line.returned)}
                  </Cell>
                  <Cell>{shown(line.usedCount, line.usedWeight, line.used)}</Cell>
                </tr>
              );
            })}
          </Table>
        )}
      </Block>

      {/* The line's shift report, written on its shift configuration (section 19.36). */}
      {report.notes !== null && (
        <Block title={t('shiftCfg.lineNotes')}>
          <p className="p-4 text-sm whitespace-pre-line text-ink-soft">{report.notes}</p>
        </Block>
      )}
    </>
  );
}

function num(value: number | null): string {
  return value === null ? '—' : value.toLocaleString('en-GB');
}

function round(value: number): number {
  return Math.round(value * 1000) / 1000;
}

function Figure({
  label,
  value,
  children,
}: {
  label: string;
  value: string;
  children: ReactNode;
}): ReactElement {
  return (
    <div className="card p-4">
      <p className="text-xs font-semibold tracking-wider text-ink-muted uppercase">
        {label}
      </p>
      <p className="mt-1 text-xl font-bold text-ink">{value}</p>
      <p className="mt-1 text-xs text-ink-muted">{children}</p>
    </div>
  );
}

function People({ label, names }: { label: string; names: string[] }): ReactElement {
  return (
    <div>
      <p className="mb-2 text-xs font-semibold tracking-wider text-ink-muted uppercase">
        {label}
      </p>
      {names.length === 0 ? (
        <p className="text-sm text-ink-muted">—</p>
      ) : (
        <div className="flex flex-wrap gap-1.5">
          {names.map((name) => (
            <span
              key={name}
              className="rounded-full bg-canvas px-2.5 py-1 text-sm font-medium text-ink-soft"
            >
              {name}
            </span>
          ))}
        </div>
      )}
    </div>
  );
}

function Block({
  title,
  children,
}: {
  title: string;
  children: ReactNode;
}): ReactElement {
  return (
    <section className="mb-6">
      <h3 className="mb-2 text-sm font-bold tracking-wider text-ink-muted uppercase">
        {title}
      </h3>
      <div className="card overflow-x-auto">{children}</div>
    </section>
  );
}

function Empty({ children }: { children: ReactNode }): ReactElement {
  return <p className="p-6 text-center text-sm text-ink-muted">{children}</p>;
}

/**
 * A table whose numeric columns line up on the right. `numericFrom` is the first column
 * that holds numbers; `textColumns` are the exceptions after it.
 */
function Table({
  head,
  numericFrom,
  textColumns = [],
  children,
}: {
  head: string[];
  numericFrom: number;
  textColumns?: number[];
  children: ReactNode;
}): ReactElement {
  return (
    <table className="w-full text-start text-sm">
      <thead>
        <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
          {head.map((label, index) => (
            <th
              key={label}
              className={[
                'px-3 py-2.5 font-semibold whitespace-nowrap',
                index >= numericFrom && !textColumns.includes(index)
                  ? 'text-end'
                  : 'text-start',
              ].join(' ')}
            >
              {label}
            </th>
          ))}
        </tr>
      </thead>
      <tbody>{children}</tbody>
    </table>
  );
}

function Cell({ children }: { children: ReactNode }): ReactElement {
  return (
    <td className="px-3 py-2 text-end whitespace-nowrap text-ink-soft tabular-nums">
      {children}
    </td>
  );
}

/** A mark beside a roll or pallet: where it came from or went (section 19.51). */
function Badge({
  tone,
  children,
}: {
  tone: 'warn' | 'info';
  children: ReactNode;
}): ReactElement {
  return (
    <span
      className={[
        'ms-2 rounded-full px-2 py-0.5 font-sans text-xs font-semibold whitespace-nowrap',
        tone === 'warn' ? 'bg-warn-soft text-warn' : 'bg-brand-50 text-brand-700',
      ].join(' ')}
    >
      {children}
    </span>
  );
}

function Num({ value }: { value: number | null }): ReactElement {
  return (
    <td className="px-3 py-2 text-end whitespace-nowrap text-ink-soft tabular-nums">
      {num(value)}
    </td>
  );
}
