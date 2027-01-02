import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LanguageProvider } from '../../lib/i18n/LanguageProvider';
import type { IssueTicketDto, IssueTicketLineDto } from './api';
import { IssueTicketDialog } from './IssueTicketDialog';

const { edit, close, recordReturns } = vi.hoisted(() => ({
  edit: vi.fn(),
  close: vi.fn(),
  recordReturns: vi.fn(),
}));
vi.mock('./api', () => ({ materialIssueApi: { edit, close, recordReturns } }));
vi.mock('../labels/LabelPrintScreen', () => ({
  LabelPrintScreen: ({ barcodes }: { barcodes: string[] }) => (
    <p>Printing {barcodes.join(', ')}</p>
  ),
}));
vi.mock('../recycler/api', () => {
  const container = (
    id: number,
    remainingWeight: number,
    outOnTicket: number | null = null,
  ): object => ({
    id,
    barcode: `RC${String(id)}`,
    colorName: 'White',
    remainingWeight,
    isEmpty: remainingWeight === 0,
    materialId: 9,
    outOnTicket,
    relabelledAs: null,
  });
  return {
    recyclerApi: {
      byCode: (code: string) =>
        Promise.resolve(
          code === 'RC31'
            ? container(31, 0, 12)
            : code === 'RC32'
              ? container(32, 8)
              : container(33, 0, 15),
        ),
    },
  };
});

function line(id: number, more: Partial<IssueTicketLineDto>): IssueTicketLineDto {
  return {
    id,
    materialId: id,
    materialCode: `RM${String(id)}`,
    materialName: `Material ${String(id)}`,
    baseUnitSymbol: 'kg',
    issuedQuantity: 100,
    returnedQuantity: 0,
    netUsed: 100,
    issuedCount: null,
    issuedWeight: null,
    returnedCount: null,
    returnedWeight: null,
    weighedWhenIssued: false,
    isRecycled: false,
    takenFrom: null,
    leftoverInto: null,
    recycledColorId: null,
    ...more,
  };
}

function ticket(more: Partial<IssueTicketDto>): IssueTicketDto {
  return {
    id: 4,
    ticketNumber: 12,
    shiftLineId: 7,
    productionLineName: 'Extruder',
    shiftName: 'A',
    productionDate: '2027-01-02',
    status: 'Open',
    isOpen: true,
    issuedByName: 'Store',
    closedByName: null,
    createdAt: '2027-01-02T08:00:00Z',
    closedAt: null,
    notes: null,
    lines: [],
    cancellationReason: null,
    isPacking: false,
    isDraft: false,
    draftLines: null,
    editedByName: null,
    editedAt: null,
    ...more,
  };
}

const onChanged = vi.fn();

function show(
  shown: IssueTicketDto,
  canIssue = true,
): ReturnType<typeof userEvent.setup> {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <LanguageProvider>
        <IssueTicketDialog
          ticket={shown}
          canIssue={canIssue}
          canCancel={canIssue}
          onClose={vi.fn()}
          onChanged={onChanged}
        />
      </LanguageProvider>
    </QueryClientProvider>,
  );
  return userEvent.setup();
}

const editButton = (): HTMLElement | null =>
  screen.queryByRole('button', { name: 'Edit' });

describe('putting an issued ticket right (section 19.81)', () => {
  beforeEach(() => {
    localStorage.setItem('colors.language', 'en');
    onChanged.mockReset();
    edit.mockReset();
  });

  it('sends only what was changed, and what came back only if that was', async () => {
    const saved = ticket({ notes: 'saved' });
    edit.mockResolvedValue(saved);
    const user = show(
      ticket({
        lines: [
          line(1, { returnedQuantity: 10 }),
          line(2, {}),
          line(3, { returnedQuantity: 30 }),
        ],
      }),
    );
    await user.click(screen.getByRole('button', { name: 'Edit' }));

    const save = screen.getByRole('button', { name: 'Save the changes' });
    expect(save).toBeDisabled();
    const out = screen.getByLabelText('Out — Material 1');
    expect(out).toHaveValue(100);
    await user.clear(out);
    await user.type(out, '80.5');
    await user.clear(screen.getByLabelText('Back — Material 3'));
    await user.click(save);

    expect(edit).toHaveBeenCalledWith(4, {
      notes: null,
      lines: [
        { materialId: 1, quantity: 80.5, count: null, weight: null, back: null },
        {
          materialId: 3,
          quantity: 100,
          count: null,
          weight: null,
          back: { quantity: 0, count: null, weight: null },
        },
      ],
    });
    expect(onChanged).toHaveBeenCalledWith(saved);
    // Back on the ticket.
    expect(editButton()).toBeInTheDocument();
  });

  it('puts packing right by its count and its weight, and keeps what was typed when refused', async () => {
    edit.mockRejectedValue(new Error('no'));
    const user = show(
      ticket({
        isPacking: true,
        lines: [
          line(1, {
            issuedQuantity: 7,
            issuedCount: 7,
            issuedWeight: 2,
            baseUnitSymbol: 'pcs',
          }),
        ],
      }),
    );
    await user.click(screen.getByRole('button', { name: 'Edit' }));
    const count = screen.getByLabelText('Count out — Material 1');
    await user.clear(count);
    await user.type(count, '6');
    await user.click(screen.getByRole('button', { name: 'Save the changes' }));

    expect(edit).toHaveBeenCalledWith(4, {
      notes: null,
      lines: [{ materialId: 1, quantity: 0, count: 6, weight: 2, back: null }],
    });
    expect(await screen.findByRole('alert')).toBeInTheDocument();
    expect(count).toHaveValue(6);
    expect(onChanged).not.toHaveBeenCalled();
  });

  it('changes recycled material by its containers, each whole', async () => {
    edit.mockResolvedValue(ticket({}));
    const user = show(
      ticket({
        lines: [
          line(9, {
            isRecycled: true,
            issuedQuantity: 40,
            takenFrom: [
              { containerId: 31, barcode: 'RC31', colorName: 'White', weight: 25 },
              {
                containerId: 30,
                barcode: 'RC30',
                colorName: 'White',
                weight: 15,
                returnedWeight: 4,
              },
            ],
          }),
        ],
      }),
    );
    await user.click(screen.getByRole('button', { name: 'Edit' }));
    expect(screen.getByRole('button', { name: 'Save the changes' })).toBeDisabled();
    // Weighed back in: used from, so it stays.
    expect(
      screen.queryByRole('button', { name: 'Take off the ticket RC30' }),
    ).not.toBeInTheDocument();

    // Taken off and scanned again, it is this ticket's own and has what went out in it.
    await user.click(screen.getByRole('button', { name: 'Take off the ticket RC31' }));
    const scan = screen.getByLabelText('Scan a container, or type its code');
    await user.type(scan, 'RC31{Enter}');
    expect(await screen.findByText('25 kg')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save the changes' })).toBeDisabled();

    // One on another ticket says where it is.
    await user.type(scan, 'RC33{Enter}');
    expect(await screen.findByText('RC33: Out on ticket 15')).toBeInTheDocument();
    await user.clear(scan);
    await user.type(scan, 'RC32{Enter}');
    expect(await screen.findByText('48 kg')).toBeInTheDocument();
    // Scanning does not save the ticket.
    expect(edit).not.toHaveBeenCalled();

    await user.click(screen.getByRole('button', { name: 'Save the changes' }));
    expect(edit).toHaveBeenCalledWith(4, {
      notes: null,
      lines: [
        {
          materialId: 9,
          quantity: 0,
          containers: [
            { containerId: 30, weight: 15 },
            { containerId: 31, weight: 25 },
            { containerId: 32, weight: 8 },
          ],
          back: null,
        },
      ],
    });
  });

  it('is offered on an open ticket only, to somebody who may issue it', () => {
    show(ticket({ isOpen: false, status: 'Closed', lines: [line(1, {})] }));
    expect(editButton()).not.toBeInTheDocument();
    show(ticket({ lines: [line(1, {})] }), false);
    expect(editButton()).not.toBeInTheDocument();
  });

  it('says who put it right', () => {
    show(ticket({ editedByName: 'Huda', editedAt: '2027-01-02T09:00:00Z' }));
    expect(screen.getByText(/edited by Huda/)).toBeInTheDocument();
  });
});

describe('recycled containers coming back (section 19.82)', () => {
  const out = [
    { containerId: 31, barcode: 'RC31', colorName: 'White', weight: 30 },
    { containerId: 32, barcode: 'RC32', colorName: 'White', weight: 20 },
  ];
  const withContainers = (more: Partial<IssueTicketLineDto> = {}): IssueTicketDto =>
    ticket({
      lines: [
        line(1, {}),
        line(9, { isRecycled: true, issuedQuantity: 50, takenFrom: out, ...more }),
      ],
    });
  // The dialog's own, once it is open: it comes after the page's.
  const closeButton = (): HTMLElement =>
    screen.getAllByRole('button', { name: 'Close ticket' }).at(-1) ?? document.body;

  beforeEach(() => {
    localStorage.setItem('colors.language', 'en');
    onChanged.mockReset();
    close.mockReset();
    recordReturns.mockReset();
  });

  it('does not close until every container is answered for, then prints the new label', async () => {
    const closed = withContainers({
      takenFrom: [
        {
          ...out[0],
          returnedWeight: 8,
          leftoverContainerId: 40,
          leftoverBarcode: 'RC40',
        },
        { ...out[1], returnedWeight: 0 },
      ] as IssueTicketLineDto['takenFrom'],
      leftoverInto: [{ containerId: 40, barcode: 'RC40', colorName: 'White', weight: 8 }],
    });
    close.mockResolvedValue(closed);
    recordReturns.mockResolvedValue(withContainers());
    const user = show(withContainers());

    await user.type(screen.getByLabelText('Left in RC31'), '8');
    await user.click(closeButton());
    // The one forgotten is named, and nothing is closed.
    expect(screen.getByRole('alert')).toHaveTextContent(/RC32$/);
    expect(screen.queryByText(/gets a new label/)).not.toBeInTheDocument();

    await user.type(screen.getByLabelText('Left in RC32'), '0');
    // Typed beside them and not recorded yet: closing records it, not counts it as used.
    await user.type(screen.getByLabelText('Leftover of Material 1'), '12');
    await user.click(closeButton());
    expect(screen.getByText(/8 kg — gets a new label/)).toBeInTheDocument();
    await user.click(closeButton());

    expect(await screen.findByText('Printing RC40')).toBeInTheDocument();
    expect(recordReturns).toHaveBeenCalledWith(4, [{ materialId: 1, quantity: 12 }]);
    expect(close).toHaveBeenCalledWith(4, [
      { containerId: 31, weight: 8 },
      { containerId: 32, weight: 0 },
    ]);
    expect(onChanged).toHaveBeenLastCalledWith(closed);
  });

  it('weighs one back while the others are still out', async () => {
    recordReturns.mockResolvedValue(withContainers());
    const user = show(withContainers());
    await user.type(screen.getByLabelText('Left in RC32'), '0');
    await user.click(screen.getByRole('button', { name: 'Record what came back' }));
    expect(recordReturns).toHaveBeenCalledWith(4, [
      { materialId: 9, quantity: 0, containers: [{ containerId: 32, weight: 0 }] },
    ]);
  });
});
