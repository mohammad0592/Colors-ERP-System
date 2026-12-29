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
