import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LanguageProvider } from '../../lib/i18n/LanguageProvider';
import type {
  ReportStocktakeDto,
  StocktakeAmountDto,
  StocktakeReportDto,
  StocktakeReportFilter,
  StocktakeReportRollDto,
} from './api';
import { StocktakeReport } from './StocktakeReport';

const api = vi.hoisted(() => ({
  stocktakes: vi.fn(),
  setStocktakeDeported: vi.fn(),
  stocktake: vi.fn(),
  stocktakeExcel: vi.fn(),
}));
vi.mock('./api', () => ({ reportsApi: api }));

const listed = (
  stocktakeId: number,
  appliedAt: string,
  over: Partial<ReportStocktakeDto> = {},
): ReportStocktakeDto => ({
  stocktakeId,
  number: stocktakeId,
  appliedAt,
  isFinished: true,
  deportedAt: null,
  deportedByName: null,
  ...over,
});

const amount = (rolls: number, weight: number, unweighed = 0): StocktakeAmountDto => ({
  rolls,
  weight,
  length: rolls * 1000,
  unweighed,
});

const roll = (
  rollCode: string,
  over: Partial<StocktakeReportRollDto>,
): StocktakeReportRollDto => ({
  rollCode,
  generalCode: 'RN-W',
  recipeNumber: 1,
  typeName: 'Normal',
  colorName: 'White',
  productionDate: '2026-12-20',
  shiftName: 'A',
  weight: 90,
  length: 1000,
  plateWeight: 4,
  averageThickness: 2.9,
  absorbencyPercentage: null,
  result: 'Counted',
  was: 'InStock',
  countedByName: 'Counter',
  countedAt: '2026-12-29T09:00:00',
  statusNow: 'Available',
  notes: null,
  ...over,
});

const report = (id: number): StocktakeReportDto => ({
  stocktakeId: id,
  number: id,
  openedByName: 'Opener',
  openedAt: '2026-12-29T08:00:00',
  appliedByName: 'Applier',
  appliedAt: '2026-12-29T10:00:00',
  before: amount(3, 275),
  takenOut: amount(1, 95),
  putBack: amount(1, 80),
  stayed: amount(3, 260, 1),
  notCounted: 1,
  sections: [
    {
      part: 'TakenOut',
      rolls: [
        roll('05N-White', {
          result: 'TakenOut',
          weight: 95,
          countedByName: null,
          countedAt: null,
          statusNow: 'WrittenOff',
        }),
      ],
      total: amount(1, 95),
    },
    {
      part: 'Stayed',
      rolls: [
        roll('06N-White', { was: 'PartUsed' }),
        roll('07N-White', { result: 'PutBack', was: 'Formed', weight: 80 }),
        roll('08N-White', {
          result: 'NotCounted',
          weight: null,
          countedByName: null,
          countedAt: null,
        }),
      ],
      total: amount(3, 260, 1),
    },
  ],
  kinds: [
    {
      code: 'RN-W',
      typeName: 'Normal',
      colorName: 'White',
      before: amount(3, 275),
      takenOut: amount(1, 95),
      putBack: amount(1, 80),
      stayed: amount(3, 260),
    },
  ],
  colours: [{ id: 4, name: 'White' }],
  types: [{ id: 2, name: 'Normal' }],
});

const open = (): void => {
  render(
    <QueryClientProvider
      client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}
    >
      <LanguageProvider>
        <StocktakeReport />
      </LanguageProvider>
    </QueryClientProvider>,
  );
};
const everything: StocktakeReportFilter = { part: null, typeId: null, colorId: null };

describe('the stocktake report (section 19.84)', () => {
  beforeEach(() => {
    localStorage.setItem('colors.language', 'en');
    api.stocktakes
      .mockReset()
      .mockResolvedValue([
        listed(3, '2026-12-29T10:00:00'),
        listed(1, '2026-11-02T10:00:00'),
      ]);
    api.stocktake
      .mockReset()
      .mockImplementation((id: number) => Promise.resolve(report(id)));
    api.stocktakeExcel.mockReset().mockResolvedValue(undefined);
    api.setStocktakeDeported.mockReset().mockImplementation((id: number) =>
      Promise.resolve(
        listed(id, '2026-12-29T10:00:00', {
          deportedAt: '2026-12-30T09:00:00',
          deportedByName: 'Ahmad',
        }),
      ),
    );
  });

  it('opens the newest, with the rolls taken out apart from the ones that stayed', async () => {
    open();
    const out = within(await screen.findByRole('table', { name: 'Taken out' }));
    expect(out.getByText('05N-White')).toBeInTheDocument();
    expect(out.queryByText('06N-White')).toBeNull();

    const stayed = within(screen.getByRole('table', { name: 'Stayed in the inventory' }));
    expect(stayed.getByText('part used')).toBeInTheDocument();
    expect(stayed.getByText('was Processed')).toBeInTheDocument();
    expect(stayed.getByText('Not counted, kept')).toBeInTheDocument();
    expect(api.stocktake).toHaveBeenCalledWith(3, everything);
  });

  it('adds up the weight before, taken out, put back and left', async () => {
    open();
    for (const [label, weight] of [
      ['In the inventory before', '275 kg'],
      ['Taken out', '95 kg'],
      ['Put back', '80 kg'],
      ['Stayed in the inventory', '260 kg'],
    ] as const) {
      expect(await screen.findByRole('group', { name: label })).toHaveTextContent(weight);
    }
    const left = screen.getByRole('group', { name: 'Stayed in the inventory' });
    expect(left).toHaveTextContent('1 not counted');
    // A weight that is short of a roll says so.
    expect(left).toHaveTextContent('1 not weighed yet');
  });

  it('asks the server for what the filters say, and the file for the same', async () => {
    const user = userEvent.setup();
    open();
    await screen.findByRole('option', { name: 'White' });
    await user.selectOptions(screen.getByLabelText('Show'), 'Taken out');
    await user.selectOptions(screen.getByLabelText('Type'), 'Normal');
    await user.selectOptions(screen.getByLabelText('Colour'), 'White');

    const wanted = { part: 'TakenOut', typeId: 2, colorId: 4 };
    await waitFor(() => {
      expect(api.stocktake).toHaveBeenLastCalledWith(3, wanted);
    });
    await user.click(await screen.findByRole('button', { name: /Excel/ }));
    expect(api.stocktakeExcel).toHaveBeenCalledWith(
      expect.objectContaining({ stocktakeId: 3 }),
      wanted,
    );
  });

  it('opens another from the list or the calendar', async () => {
    const user = userEvent.setup();
    open();
    await user.click(
      await screen.findByRole('button', { name: 'Stocktake 1 · Monday · 02/11/2026' }),
    );
    await waitFor(() => {
      expect(api.stocktake).toHaveBeenLastCalledWith(1, everything);
    });
    await user.click(screen.getByRole('button', { name: 'Later month' }));
    await user.click(screen.getByRole('button', { name: 'Tuesday 29/12/2026' }));
    expect(
      await screen.findByRole('heading', { name: 'Stocktake report · Stocktake 3' }),
    ).toBeInTheDocument();
  });

  it('is marked Deported, and stays open when the filter takes its row away', async () => {
    const user = userEvent.setup();
    open();
    await user.click(await screen.findByRole('button', { name: 'Not deported' }));
    await user.click(screen.getByRole('checkbox', { name: /Stocktake 3/ }));

    await waitFor(() => {
      expect(screen.queryByRole('checkbox', { name: /Stocktake 3/ })).toBeNull();
    });
    expect(api.setStocktakeDeported).toHaveBeenCalledWith(3, true);
    expect(
      screen.getByRole('heading', { name: 'Stocktake report · Stocktake 3' }),
    ).toBeInTheDocument();
  });

  it('says so when no stocktake has been applied', async () => {
    api.stocktakes.mockResolvedValue([]);
    open();
    expect(await screen.findByText(/No stocktake that counted the rolls/)).toBeVisible();
    expect(api.stocktake).not.toHaveBeenCalled();
  });
});
