import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { LanguageProvider } from '../../lib/i18n/LanguageProvider';
import type { MaterialStockDto } from './api';
import { InventoryPage } from './InventoryPage';

const store = vi.hoisted(() => ({
  stock: vi.fn(),
  period: vi.fn(),
  history: vi.fn(),
  movements: vi.fn(),
  movementChoices: vi.fn(),
}));
const made = vi.hoisted(() => ({ list: vi.fn(), summary: vi.fn(), choices: vi.fn() }));
vi.mock('./api', () => ({ inventoryApi: store }));
vi.mock('../labels/api', async (original) => ({
  ...(await original<object>()),
  producedStockApi: made,
}));
vi.mock('../../hooks/useAuth', () => ({ useAuth: () => ({ hasRole: () => true }) }));

function material(id: number, more: Partial<MaterialStockDto>): MaterialStockDto {
  return {
    materialId: id,
    code: `RM${String(id)}`,
    name: `Material ${String(id)}`,
    categoryName: 'Polymer',
    categoryId: 1,
    issuedOnTickets: true,
    baseUnitName: 'Kilogram',
    baseUnitSymbol: 'kg',
    currentQuantity: 100,
    minQuantity: 10,
    isBelowMinimum: false,
    lastUpdated: null,
    weighedWhenIssued: false,
    isRecycled: false,
    inContainers: null,
    containers: null,
    recycledColorId: null,
    ...more,
  };
}

const none = { opening: 100, in: 0, out: 0, closing: 100, movements: 0 };

function Address(): React.ReactElement {
  return <output aria-label="address">{useLocation().search}</output>;
}

function open(at = '/inventory'): ReturnType<typeof userEvent.setup> {
  render(
    <QueryClientProvider
      client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}
    >
      <LanguageProvider>
        <MemoryRouter initialEntries={[at]}>
          <InventoryPage />
          <Address />
        </MemoryRouter>
      </LanguageProvider>
    </QueryClientProvider>,
  );
  return userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
}

const address = (): string => screen.getByLabelText('address').textContent;
const names = async (): Promise<string[]> =>
  within(await screen.findByRole('table', { name: 'Materials' }))
    .getAllByRole('row')
    .slice(1)
    .map((row) => within(row).getAllByRole('cell')[0]?.textContent ?? '');

beforeEach(() => {
  vi.useFakeTimers({ now: new Date(2026, 11, 29, 10), shouldAdvanceTime: true });
  Element.prototype.scrollIntoView = vi.fn();
  store.stock.mockResolvedValue([
    material(1, { name: 'GPPS' }),
    material(2, {
      name: 'Talc',
      categoryId: 2,
      categoryName: 'Additive',
      currentQuantity: 4,
      isBelowMinimum: true,
    }),
    material(3, {
      name: 'White Masterbatch',
      categoryId: 2,
      categoryName: 'Additive',
      currentQuantity: 0,
    }),
    material(9, { name: 'Large Bags', issuedOnTickets: false }),
  ]);
  store.period.mockResolvedValue([
    {
      materialId: 1,
      balance: { opening: 60, in: 540, out: 500, closing: 100, movements: 4 },
    },
    { materialId: 2, balance: none },
    { materialId: 3, balance: none },
  ]);
  store.history.mockResolvedValue([
    {
      period: '2026-12',
      balance: { opening: 60, in: 540, out: 500, closing: 100, movements: 4 },
    },
    {
      period: '2026-11',
      balance: { opening: 80, in: 0, out: 20, closing: 60, movements: 1 },
    },
  ]);
  store.movements.mockResolvedValue({ items: [], next: null, total: 0 });
  store.movementChoices.mockResolvedValue({
    types: [{ id: 1, name: 'Receive' }],
    users: [{ id: 7, name: 'Storekeeper' }],
    firstYear: 2025,
  });
  made.list.mockResolvedValue({ items: [], next: null, total: 0 });
  made.choices.mockResolvedValue({
    statuses: ['Available', 'Needs test'],
    types: [{ id: 3, name: 'Absorbent' }],
    colours: [{ id: 5, name: 'Black' }],
    shifts: [{ id: 1, name: 'A' }],
    firstYear: 2026,
  });
  const totals = {
    count: 40,
    weight: 4000,
    length: 0,
    pieces: 0,
    bags: 0,
    unweighed: 2,
  };
  made.summary.mockResolvedValue({
    totals,
    groups: [
      { key: '3', name: 'Absorbent', totals: { ...totals, count: 30 } },
      { key: '4', name: 'Normal', totals: { ...totals, count: 10 } },
    ],
  });
});

afterEach(() => {
  vi.useRealTimers();
});

/** A card over the list, by what it says: "Below minimum: 1". */
const card = (name: string): HTMLElement => screen.getByRole('button', { name });
/** One on a wide page and one on a phone, only ever one of them shown. */
function clearFilters(): HTMLElement {
  const [first] = screen.getAllByRole('button', { name: 'Clear filters' });
  if (first === undefined) throw new Error('No button to clear the filters.');
  return first;
}

describe('the materials in Inventory', () => {
  it('are searched, and narrowed by category and by how much is left', async () => {
    const user = open();
    expect(await names()).toEqual([
      'GPPSRM1',
      'TalcLowRM2',
      'White MasterbatchNone leftRM3',
    ]);
    expect(card('Below minimum: 1')).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Category'), 'Additive');
    expect(await names()).toEqual(['TalcLowRM2', 'White MasterbatchNone leftRM3']);

    await user.click(card('None left: 1'));
    expect(await names()).toEqual(['White MasterbatchNone leftRM3']);

    // One taken off by itself, then the rest.
    await user.click(screen.getByRole('button', { name: 'Take off: None left' }));
    expect(await names()).toHaveLength(2);
    await user.click(clearFilters());
    expect(await names()).toHaveLength(3);

    await user.type(screen.getByLabelText('Search material or code'), 'gpp');
    await waitFor(async () => {
      expect(await names()).toEqual(['GPPSRM1']);
    });
  });

  it('are put in order by a heading, turned round, and put back', async () => {
    const user = open();
    await names();
    const heading = screen.getByRole('button', { name: 'In stock' });

    await user.click(heading);
    expect((await names()).map((name) => name.slice(0, 4))).toEqual([
      'GPPS',
      'Talc',
      'Whit',
    ]);
    expect(screen.getByRole('columnheader', { name: 'In stock' })).toHaveAttribute(
      'aria-sort',
      'descending',
    );
    await user.click(heading);
    expect((await names())[0]).toMatch(/^White/);
    await user.click(heading);
    expect(address()).toBe('');
  });

  it('say what each did in the month chosen, and which did not move', async () => {
    const user = open();
    await names();
    await user.click(screen.getByRole('button', { name: 'Month' }));

    const row = await screen.findByRole('row', { name: /GPPS/ });
    expect(await within(row).findByText('+540')).toBeInTheDocument();
    expect(within(row).getByText('−500')).toBeInTheDocument();
    // This month ends on what is there now, so it is not said twice.
    expect(within(row).queryByText(/^Now/)).not.toBeInTheDocument();
    expect(store.period).toHaveBeenLastCalledWith('RawOnly', '2026-12-01', '2026-12-31');

    await user.selectOptions(screen.getByLabelText('Moved or not'), 'Did not move');
    expect(await names()).toHaveLength(2);

    // Back a month; there is none after this one.
    expect(screen.getByRole('button', { name: 'The one after' })).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'The one before' }));
    expect(store.period).toHaveBeenLastCalledWith('RawOnly', '2026-11-01', '2026-11-30');
    expect((await screen.findAllByText(/^Now/)).length).toBeGreaterThan(0);

    // Without days nothing "did not move", so that filter does nothing.
    await user.click(screen.getByRole('button', { name: 'All time' }));
    expect(await names()).toHaveLength(3);
  });

  it('open one at the side, month by month, and a month shows its movements', async () => {
    const user = open('/inventory?period=month.2026-12');
    await names();
    await user.click(screen.getByRole('button', { name: 'History — GPPS' }));

    const panel = await screen.findByRole('dialog', { name: 'GPPS' });
    // The whole year, to compare the month with.
    await waitFor(() => {
      expect(store.history).toHaveBeenLastCalledWith(
        1,
        false,
        '2026-01-01',
        '2026-12-31',
      );
    });
    await user.click(await within(panel).findByRole('button', { name: 'November 2026' }));
    await waitFor(() => {
      expect(store.movements).toHaveBeenLastCalledWith(
        expect.objectContaining({ materialId: 1, from: '2026-11-01', to: '2026-11-30' }),
        null,
      );
    });

    await user.keyboard('{Escape}');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(address()).toBe('?period=month.2026-11');
  });

  it('show their movements, by material, type and person', async () => {
    const user = open('/inventory?q=gpps');
    await user.click(await screen.findByRole('button', { name: 'Movements' }));
    await screen.findByRole('option', { name: 'Receive' });
    await user.selectOptions(screen.getByLabelText('Movement'), 'Receive');
    await user.selectOptions(screen.getByLabelText('By'), 'Storekeeper');
    await waitFor(() => {
      expect(store.movements).toHaveBeenLastCalledWith(
        expect.objectContaining({
          scope: 'RawOnly',
          search: 'gpps',
          movementTypeId: '1',
          userId: '7',
        }),
        null,
      );
    });
  });

  it('keep the stock count in the menu at the end of the row', async () => {
    const user = open();
    await names();
    await user.click(screen.getByRole('button', { name: 'More actions — Talc' }));
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('menu')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'More actions — Talc' }));
    await user.click(screen.getByRole('menuitem', { name: 'Stock count' }));
    expect(screen.getByRole('dialog')).toHaveTextContent('Talc');
  });
});

describe('the rolls, bags and pallets in Inventory', () => {
  it('keep the filters in the address, and the days from tab to tab', async () => {
    const user = open('/inventory?tab=Roll&period=year.2026&colour=5');
    await waitFor(() => {
      expect(made.list).toHaveBeenLastCalledWith(
        expect.objectContaining({
          kind: 'Roll',
          colorId: '5',
          from: '2026-01-01',
          to: '2026-12-31',
        }),
        false,
        null,
      );
    });
    const figures = screen.getByRole('region', { name: 'Altogether' });
    expect(await within(figures).findByText('40')).toBeInTheDocument();
    expect(within(figures).getByText('Not weighed')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Bags' }));
    expect(address()).toBe('?tab=Bag&period=year.2026');
  });

  it('show the totals by type, and a type pressed opens its list', async () => {
    const user = open('/inventory?tab=Roll');
    await user.click(await screen.findByRole('button', { name: 'Totals' }));

    const row = await screen.findByRole('row', { name: /Absorbent/ });
    expect(within(row).getByText('75%')).toBeInTheDocument();
    await user.click(within(row).getByRole('button', { name: 'Absorbent' }));

    await waitFor(() => {
      expect(made.list).toHaveBeenLastCalledWith(
        expect.objectContaining({ typeId: '3' }),
        false,
        null,
      );
    });
    expect(screen.queryByRole('table', { name: 'Totals' })).not.toBeInTheDocument();
  });

  it('ask the age only of what is still in the warehouse', async () => {
    const user = open('/inventory?tab=Bag');
    await user.selectOptions(await screen.findByLabelText('Age'), '61-90 days');
    await waitFor(() => {
      expect(made.list).toHaveBeenLastCalledWith(
        expect.objectContaining({ age: '61-90', inStoreOnly: true, status: '' }),
        false,
        null,
      );
    });
    expect(screen.getByLabelText('Status')).toHaveDisplayValue('In the warehouse now');

    await user.click(clearFilters());
    expect(address()).toBe('?tab=Bag');
  });

  it('give each its label, its history and what can be done with it', async () => {
    made.list.mockResolvedValue({
      items: [
        {
          kind: 'Bag',
          id: 9,
          barcode: 'B0092912260900',
          code: 'AB500B',
          description: 'Big Plate · Black',
          status: 'Available',
          isAvailable: true,
          whereabouts: 'Shift A',
          weight: 4.2,
          length: null,
          pieceCount: 500,
          productionDate: '2026-12-29',
          createdAt: '2026-12-29T09:00:00Z',
          generalCode: null,
        },
      ],
      next: null,
      total: 1,
    });
    const user = open('/inventory?tab=Bag');
    expect(await screen.findByRole('link', { name: 'B0092912260900' })).toHaveAttribute(
      'href',
      '/trace?code=B0092912260900',
    );
    expect(
      screen.getByRole('button', { name: 'Label — B0092912260900' }),
    ).toBeInTheDocument();
    await user.click(
      screen.getByRole('button', { name: 'More actions — B0092912260900' }),
    );
    expect(screen.getAllByRole('menuitem').map((action) => action.textContent)).toEqual([
      'Trace',
      'Defective',
    ]);
  });
});
