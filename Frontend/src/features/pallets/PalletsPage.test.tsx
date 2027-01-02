import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LanguageProvider } from '../../lib/i18n/LanguageProvider';
import type { PalletBagDto, PalletDto, PalletStatus } from './api';
import { PalletsPage } from './PalletsPage';

const server = vi.hoisted(() => ({
  list: vi.fn(),
  get: vi.fn(),
  availableBags: vi.fn(),
  reverse: vi.fn(),
}));
const who = vi.hoisted(() => ({ role: 'ThermoOperator' }));
vi.mock('./api', async (original) => ({
  ...(await original<object>()),
  palletsApi: server,
}));
vi.mock('../master-data/api', () => ({
  productsApi: { list: () => Promise.resolve([]) },
  colorsApi: { list: () => Promise.resolve([]) },
}));
vi.mock('../shifts/api', () => ({
  shiftReportsApi: { list: () => Promise.resolve([]), get: vi.fn() },
}));
vi.mock('../../hooks/useAuth', () => ({
  useAuth: () => ({ hasRole: (...roles: string[]) => roles.includes(who.role) }),
}));

function bag(id: number, more: Partial<PalletBagDto> = {}): PalletBagDto {
  return {
    assignmentId: id,
    producedBagId: id,
    barcode: `B${String(id)}`,
    rollCode: 'R1',
    weight: 4,
    pieceCount: 500,
    assignedByName: 'Packer',
    assignedAt: '2027-01-02T08:00:00Z',
    isActive: true,
    reversedByName: null,
    reversedAt: null,
    reversalReason: null,
    dispatchedAt: null,
    ...more,
  };
}

function pallet(status: PalletStatus, bags: PalletBagDto[]): PalletDto {
  return {
    id: 1,
    palletNumber: 1,
    barcode: 'P1',
    shiftLineId: 1,
    productionLineName: 'Thermo',
    shiftName: 'A',
    productionDate: '2027-01-02',
    colorId: 1,
    colorName: 'White',
    productId: 1,
    productName: 'Plate',
    status,
    isOpen: status === 'Opened',
    bagCount: bags.length,
    pieceCount: 1000,
    weight: 8,
    capacity: 20,
    createdByName: 'Packer',
    createdAt: '2027-01-02T08:00:00Z',
    completedAt: null,
    closedAt: null,
    shippedAt: null,
    shippedByName: null,
    shippingReversedAt: null,
    shippingReversedByName: null,
    shippingReversalReason: null,
    cancelledAt: null,
    cancelledByName: null,
    cancellationReason: null,
    closedByName: null,
    notes: null,
    bags,
  };
}

async function openPallet(one: PalletDto): Promise<ReturnType<typeof userEvent.setup>> {
  server.list.mockResolvedValue({ items: [one], next: null, total: 1 });
  server.get.mockResolvedValue(one);
  const user = userEvent.setup();
  render(
    <QueryClientProvider
      client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}
    >
      <LanguageProvider>
        <MemoryRouter>
          <PalletsPage />
        </MemoryRouter>
      </LanguageProvider>
    </QueryClientProvider>,
  );
  await user.click(await screen.findByRole('button', { name: /P1/ }));
  await screen.findByRole('table', { name: 'What is on P1' });
  return user;
}

const takeOff = (code: string): HTMLElement | null =>
  screen.queryByRole('button', { name: `Take it off — ${code}` });

beforeEach(() => {
  who.role = 'ThermoOperator';
  window.scrollTo = vi.fn() as typeof window.scrollTo;
  server.availableBags.mockResolvedValue([]);
  server.reverse.mockReset();
});

describe('taking a bag off a pallet (sections 19.40 and 19.83)', () => {
  it.each<PalletStatus>(['Opened', 'Completed', 'ClosedNotFull', 'PartlyDispatched'])(
    'lets the thermo operator do it himself, with a reason, on a pallet that is %s',
    async (status) => {
      const one = pallet(status, [bag(1), bag(2)]);
      server.reverse.mockResolvedValue(one);
      const user = await openPallet(one);

      await user.click(takeOff('B2') ?? document.body);
      const confirm = screen.getByRole('button', { name: 'Take it off' });
      expect(confirm).toHaveProperty('disabled', true);
      await user.type(screen.getByLabelText('Why is it coming off?'), 'wrong pallet');
      await user.click(confirm);

      await waitFor(() => {
        expect(server.reverse).toHaveBeenCalledWith(2, 'wrong pallet');
      });
    },
  );

  it('does not offer it for a bag already off, or one that has been dispatched', async () => {
    await openPallet(
      pallet('PartlyDispatched', [
        bag(1, { isActive: false, reversedByName: 'Packer', reversalReason: 'wrong' }),
        bag(2, { dispatchedAt: '2027-01-02T09:00:00Z' }),
        bag(3),
      ]),
    );
    expect(takeOff('B1')).toBeNull();
    expect(takeOff('B2')).toBeNull();
    expect(takeOff('B3')).not.toBeNull();
  });

  it('does not offer it once the pallet has left', async () => {
    await openPallet(pallet('Shipped', [bag(1)]));
    expect(takeOff('B1')).toBeNull();
  });

  it('does not offer it to somebody who neither packs nor supervises', async () => {
    who.role = 'RecyclerOperator';
    await openPallet(pallet('Opened', [bag(1)]));
    expect(takeOff('B1')).toBeNull();
  });
});
