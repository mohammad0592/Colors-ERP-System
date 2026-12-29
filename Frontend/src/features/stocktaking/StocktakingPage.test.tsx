import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LanguageProvider } from '../../lib/i18n/LanguageProvider';
import type { StocktakeDto, StocktakeReviewDto, StocktakeScanDto } from './api';
import { StocktakingPage } from './StocktakingPage';

const api = vi.hoisted(() => ({
  list: vi.fn(),
  get: vi.fn(),
  start: vi.fn(),
  scan: vi.fn(),
  setWeight: vi.fn(),
  addContainer: vi.fn(),
  review: vi.fn(),
  scans: vi.fn(),
  removeScan: vi.fn(),
}));
vi.mock('./api', () => ({ stocktakeApi: api }));
vi.mock('../master-data/api', () => ({
  colorsApi: { list: () => Promise.resolve([{ id: 4, name: 'Black', code: 'B' }]) },
}));
vi.mock('../../hooks/useAuth', () => ({ useAuth: () => ({ hasRole: () => true }) }));
vi.mock('../labels/LabelPrintScreen', () => ({
  LabelPrintScreen: ({ headline }: { headline: string }) => <p>Label for {headline}</p>,
}));

const black: StocktakeScanDto = {
  id: 11,
  value: 'C012612260900',
  kind: 'Container',
  code: 'C012612260900',
  description: 'Recycled Granules – Black · Black',
  isRecount: false,
  recountOfPallet: null,
  scannedByName: 'Counter',
  scannedAt: '2026-12-27T09:00:00Z',
  systemWeight: 25.5,
  countedWeight: null,
  isNewContainer: false,
  product: 'Recycled Granules – Black',
  colour: 'Black',
  state: null,
};

const counting: StocktakeDto = {
  id: 3,
  number: 3,
  status: 'Counting',
  openedByName: 'Admin',
  openedAt: '2026-12-27T08:00:00Z',
  appliedByName: null,
  appliedAt: null,
  rollsScanned: 0,
  bagsScanned: 0,
  palletsScanned: 0,
  unknownScanned: 0,
  containersScanned: 0,
  countsRolls: true,
  countsBagsAndPallets: true,
  countsRecycle: true,
  recentScans: [],
  recounts: [],
  changes: [],
};

const review: StocktakeReviewDto = {
  stocktakeId: 3,
  number: 3,
  rollsExpected: 0,
  bagsExpected: 0,
  palletsExpected: 0,
  rollsScanned: 0,
  bagsScanned: 0,
  palletsScanned: 0,
  containersExpected: 2,
  containersScanned: 1,
  recycled: [
    { code: 'RECYCLE', name: 'Recycled Granules – Black', inStock: 125.5, counted: 24 },
  ],
  lines: [
    {
      key: 'Container-11',
      group: 'Weighed',
      kind: 'Container',
      code: 'C012612260900',
      description: 'Recycled Granules – Black · Black',
      was: '25.5 kg',
      now: '24 kg',
      canApply: true,
    },
    {
      key: 'Material-32',
      group: 'Missing',
      kind: 'Material',
      code: 'RECYCLE',
      description: 'Recycled Granules – Black · stock in no container',
      was: '100 kg',
      now: 'Taken off',
      canApply: true,
    },
  ],
};

async function show(): Promise<void> {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <LanguageProvider>
        <StocktakingPage />
      </LanguageProvider>
    </QueryClientProvider>,
  );
  await screen.findByLabelText(/Scan a roll, a loose bag, a pallet or a recycle/);
}

async function scan(code: string): Promise<void> {
  await userEvent.type(
    screen.getByLabelText(/Scan a roll, a loose bag, a pallet or a recycle/),
    `${code}{Enter}`,
  );
}

describe('counting recycle containers in a stocktake (section 19.75)', () => {
  beforeEach(() => {
    localStorage.setItem('colors.language', 'en');
    Object.values(api).forEach((call) => call.mockReset());
    api.list.mockResolvedValue([
      { ...counting, scanCount: 0, appliedByName: null, appliedAt: null },
    ]);
    api.get.mockResolvedValue(counting);
    api.scans.mockResolvedValue([]);
    api.scan.mockResolvedValue(black);
    api.review.mockResolvedValue(review);
  });

  it('counts a scanned container, and takes its weight when it is different', async () => {
    api.setWeight.mockResolvedValue({ ...black, countedWeight: 24 });
    await show();
    await scan('C012612260900');

    expect(await screen.findByText('25.5 kg')).toBeInTheDocument();
    expect(screen.getByText(/It is counted already/)).toBeInTheDocument();
    await userEvent.type(screen.getByLabelText('What it weighed (kg)'), '24');
    await userEvent.click(screen.getByRole('button', { name: 'Save the weight' }));

    expect(api.setWeight).toHaveBeenCalledWith(3, 11, 24);
    await waitFor(() => {
      expect(screen.getByRole('status')).toHaveTextContent('25.5 → 24 kg');
    });
  });

  it('says an empty container has to be weighed', async () => {
    api.scan.mockResolvedValue({ ...black, systemWeight: 0 });
    await show();
    await scan('C012612260900');

    expect(await screen.findByText(/Weigh it, or it is not counted/)).toBeInTheDocument();
  });

  it('gives a container with no label a code, and opens its label', async () => {
    api.addContainer.mockResolvedValue({
      ...black,
      id: 12,
      code: 'C022712261000',
      systemWeight: null,
      countedWeight: 95,
      isNewContainer: true,
    });
    await show();
    await userEvent.click(
      screen.getByRole('button', { name: 'Container with no label' }),
    );
    const dialog = screen.getByRole('dialog');
    const add = within(dialog).getByRole('button', {
      name: 'Count it and print its label',
    });
    expect(add).toBeDisabled();
    await within(dialog).findByRole('option', { name: 'Black' });
    await userEvent.selectOptions(within(dialog).getByLabelText('Colour'), 'Black');
    await userEvent.type(within(dialog).getByLabelText('Weight (kg)'), '95');
    await userEvent.click(add);

    expect(api.addContainer).toHaveBeenCalledWith(3, { colorId: 4, weight: 95 });
    expect(await screen.findByText('Label for C022712261000')).toBeInTheDocument();
  });

  it('shows what Inventory says beside what the counted containers hold', async () => {
    await show();
    await userEvent.click(screen.getByRole('button', { name: 'Review differences' }));

    expect(await screen.findByText('125.5 kg')).toBeInTheDocument();
    expect(screen.getByText('In the counted containers')).toBeInTheDocument();
    expect(screen.getByText(/Weighed — another weight/)).toBeInTheDocument();
    expect(screen.getByText(/stock in no container/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Apply stocktake (2)' })).toBeEnabled();
  });
});

describe('choosing what a stocktake counts (section 19.76)', () => {
  const recycleOnly: StocktakeDto = {
    ...counting,
    countsRolls: false,
    countsBagsAndPallets: false,
  };

  function open(): void {
    render(
      <QueryClientProvider client={new QueryClient()}>
        <LanguageProvider>
          <StocktakingPage />
        </LanguageProvider>
      </QueryClientProvider>,
    );
  }

  beforeEach(() => {
    localStorage.setItem('colors.language', 'en');
    Object.values(api).forEach((call) => call.mockReset());
    api.get.mockResolvedValue(recycleOnly);
    api.scans.mockResolvedValue([]);
    api.review.mockResolvedValue({ ...review, lines: [] });
  });

  it('starts nothing until something is chosen, then only what is', async () => {
    api.list.mockResolvedValue([]);
    api.start.mockResolvedValue(recycleOnly);
    open();
    await userEvent.click(
      await screen.findByRole('button', { name: 'Start a stocktake' }),
    );
    const dialog = screen.getByRole('dialog');
    const begin = within(dialog).getByRole('button', { name: 'Start counting' });
    expect(within(dialog).getAllByRole('checkbox')).toHaveLength(3);
    expect(begin).toBeDisabled();

    await userEvent.click(within(dialog).getByRole('checkbox', { name: 'Recycle' }));
    await userEvent.click(begin);

    expect(api.start).toHaveBeenCalledWith({
      countsRolls: false,
      countsBagsAndPallets: false,
      countsRecycle: true,
    });
    expect(await screen.findByLabelText('Scan only: Recycle')).toBeInTheDocument();
  });

  it('shows only what is counted, and says the rest is not changed', async () => {
    api.list.mockResolvedValue([{ ...recycleOnly, scanCount: 0 }]);
    open();
    await screen.findByLabelText('Scan only: Recycle');
    expect(screen.queryByText('Pallets')).not.toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: 'Recount a pallet' }),
    ).not.toBeInTheDocument();
    expect(
      screen.getByRole('button', { name: 'Container with no label' }),
    ).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Review differences' }));
    expect(await screen.findByText('Rolls · Bags and pallets')).toBeInTheDocument();
    expect(screen.getByText(/Their stock will not be changed/)).toBeInTheDocument();
  });
});

describe('the counted stock (section 19.77)', () => {
  function scanned(
    id: number,
    kind: StocktakeScanDto['kind'],
    code: string,
    product: string | null,
    colour: string | null,
    more: Partial<StocktakeScanDto> = {},
  ): StocktakeScanDto {
    return {
      ...black,
      id,
      kind,
      value: code,
      code,
      product,
      colour,
      systemWeight: null,
      state: kind === 'Roll' ? 'Available' : null,
      ...more,
    };
  }

  // In the order they were scanned, which is no order at all.
  const counted = [
    scanned(1, 'Roll', '100N2612260900-White', 'Normal', 'White'),
    scanned(2, 'Bag', 'B0122612260900', 'Big Plate', 'Black'),
    scanned(3, 'Roll', '09N2612260700-Black', 'Normal', 'Black'),
    scanned(4, 'Roll', '99N2612260800-White', 'Normal', 'White', {
      scannedByName: 'Second counter',
    }),
    scanned(5, null, 'TORN-LABEL', null, null),
    scanned(6, 'Container', 'C012612260900', 'Recycled Granules', 'Black', {
      systemWeight: 25.5,
      countedWeight: 24,
    }),
    scanned(7, 'Pallet', 'P0012612260900', 'Big Plate', 'Black'),
  ];

  async function open(): Promise<HTMLElement> {
    render(
      <QueryClientProvider client={new QueryClient()}>
        <LanguageProvider>
          <StocktakingPage />
        </LanguageProvider>
      </QueryClientProvider>,
    );
    const stock = await screen.findByRole('region', { name: 'Counted stock' });
    await within(stock).findByText('100N2612260900-White');
    return stock;
  }

  const codes = (table: HTMLElement): (string | null)[] =>
    within(table)
      .getAllByText(/^[0-9A-Z]+\d{10}/)
      .map((cell) => cell.textContent);

  beforeEach(() => {
    localStorage.setItem('colors.language', 'en');
    window.scrollTo = vi.fn();
    Object.values(api).forEach((call) => call.mockReset());
    api.list.mockResolvedValue([{ ...counting, scanCount: counted.length }]);
    api.get.mockResolvedValue({ ...counting, rollsScanned: 3, bagsScanned: 1 });
    api.scans.mockResolvedValue(counted);
    api.removeScan.mockResolvedValue(undefined);
  });

  it('puts each kind together, each type in it, and those by number', async () => {
    const stock = await open();

    expect(
      within(stock)
        .getAllByRole('table')
        .map((table) => table.getAttribute('aria-label')),
    ).toEqual(['Rolls', 'Bags', 'Pallets', 'Recycle containers', 'Unknown labels']);
    const rolls = within(stock).getByRole('table', { name: 'Rolls' });
    // Roll 99 before roll 100, though "1" is written before "9".
    expect(codes(rolls)).toEqual([
      '09N2612260700-Black',
      '99N2612260800-White',
      '100N2612260900-White',
    ]);
    expect(
      within(rolls)
        .getAllByRole('rowheader')
        .map((header) => header.textContent),
    ).toEqual(['Normal · Black1', 'Normal · White2']);
    expect(within(stock).getByText('25.5 → 24 kg')).toBeInTheDocument();
  });

  it('filters by kind, number, colour and who counted it, and clears', async () => {
    const stock = await open();

    await userEvent.click(within(stock).getByRole('button', { name: 'Rolls 3' }));
    expect(within(stock).getAllByRole('table')).toHaveLength(1);
    await userEvent.selectOptions(within(stock).getByLabelText('Colour'), 'White');
    expect(codes(within(stock).getByRole('table'))).toHaveLength(2);
    await userEvent.selectOptions(
      within(stock).getByLabelText('Counted by'),
      'Second counter',
    );
    expect(codes(within(stock).getByRole('table'))).toEqual(['99N2612260800-White']);
    await userEvent.type(within(stock).getByRole('searchbox'), 'nothing like it');
    expect(within(stock).getByText(/matches these filters/)).toBeInTheDocument();

    await userEvent.click(within(stock).getByRole('button', { name: 'Clear filters' }));
    expect(within(stock).getAllByRole('table')).toHaveLength(5);
  });

  it('deletes nothing until it is confirmed', async () => {
    const stock = await open();
    const press = (): Promise<void> =>
      userEvent.click(
        within(stock).getByRole('button', { name: 'Delete P0012612260900' }),
      );

    await press();
    let dialog = screen.getByRole('alertdialog');
    expect(dialog).toHaveTextContent('Delete P0012612260900?');
    expect(dialog).toHaveTextContent('The pallet and the bags on it');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    expect(api.removeScan).not.toHaveBeenCalled();

    await press();
    dialog = screen.getByRole('alertdialog');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Delete' }));
    expect(api.removeScan).toHaveBeenCalledExactlyOnceWith(3, 7);
    expect(await screen.findByRole('status')).toHaveTextContent(
      'P0012612260900 deleted from this stocktake',
    );
  });

  it('says so when it could not be deleted', async () => {
    api.removeScan.mockRejectedValue(new Error('offline'));
    const stock = await open();
    await userEvent.click(
      within(stock).getByRole('button', { name: 'Delete B0122612260900' }),
    );
    await userEvent.click(
      within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Delete' }),
    );
    expect(await screen.findByRole('status')).toHaveTextContent('Could not delete.');
  });

  it('shows what an applied stocktake counted, with nothing to delete', async () => {
    const applied = { ...counting, status: 'Applied' as const, rollsScanned: 3 };
    api.list.mockResolvedValue([{ ...applied, scanCount: counted.length }]);
    api.get.mockResolvedValue({
      ...applied,
      changes: [
        {
          group: 'Missing',
          kind: 'Roll',
          code: '12N2612260900-White',
          description: 'Normal',
          was: 'Available',
          now: 'Written off',
        },
      ],
    });
    render(
      <QueryClientProvider client={new QueryClient()}>
        <LanguageProvider>
          <StocktakingPage />
        </LanguageProvider>
      </QueryClientProvider>,
    );
    await userEvent.click(await screen.findByRole('button', { name: 'View' }));

    expect(await screen.findByText('99N2612260800-White')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Written off (1)' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Delete/ })).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: /All stocktakes/ }));
    expect(await screen.findByText('Stocktakes')).toBeInTheDocument();
  });
});
