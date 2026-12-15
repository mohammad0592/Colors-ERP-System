import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LanguageProvider } from '../../lib/i18n/LanguageProvider';
import type { MonthlyFilter, MonthlyReportDto } from './api';
import { MonthlyReport } from './MonthlyReport';

const monthly = vi.fn<(filter: MonthlyFilter) => Promise<MonthlyReportDto>>();
const monthlyExcel = vi.fn<(filter: MonthlyFilter) => Promise<void>>();
vi.mock('./api', () => ({
  reportsApi: {
    monthly: (filter: MonthlyFilter) => monthly(filter),
    monthlyExcel: (filter: MonthlyFilter) => monthlyExcel(filter),
  },
}));

const report: MonthlyReportDto = {
  month: '2026-12-01',
  sections: [
    {
      kind: 'Roll',
      rows: [
        {
          code: 'SHN03W',
          productName: null,
          typeName: 'Normal',
          colorName: 'White',
          count: 3,
          weight: 190,
          unweighed: 1,
          plates: null,
        },
      ],
      totalCount: 3,
      totalWeight: 190,
      totalUnweighed: 1,
      totalPlates: null,
    },
    {
      kind: 'Bag',
      rows: [
        {
          code: 'AB500B',
          productName: 'Absorbent Big Plate',
          typeName: 'Absorbent',
          colorName: 'Black',
          count: 8,
          weight: 48,
          unweighed: 0,
          plates: 4000,
        },
      ],
      totalCount: 8,
      totalWeight: 48,
      totalUnweighed: 0,
      totalPlates: 4000,
    },
    {
      kind: 'Pallet',
      rows: [],
      totalCount: 0,
      totalWeight: 0,
      totalUnweighed: 0,
      totalPlates: null,
    },
  ],
  colours: [{ id: 4, name: 'White' }],
  types: [{ id: 2, name: 'Normal' }],
};

describe('the monthly report (section 19.69)', () => {
  beforeEach(() => {
    localStorage.setItem('colors.language', 'en');
    monthly.mockReset().mockResolvedValue(report);
    monthlyExcel.mockReset().mockResolvedValue(undefined);
    render(
      <QueryClientProvider client={new QueryClient()}>
        <LanguageProvider>
          <MonthlyReport />
        </LanguageProvider>
      </QueryClientProvider>,
    );
  });

  it('shows each general code with its weight, and says what is not weighed yet', async () => {
    const row = (await screen.findByText('SHN03W')).closest('tr');
    expect(row).not.toBeNull();
    expect(within(row as HTMLElement).getByText('190')).toBeInTheDocument();
    expect(within(row as HTMLElement).getByText(/not weighed yet/)).toBeInTheDocument();
    expect(screen.getByText('Nothing was made in this month.')).toBeInTheDocument();
  });

  it('counts each thing by its own name, and the plates beside the bags only', async () => {
    const bag = (await screen.findByText('AB500B')).closest('tr');
    expect(within(bag as HTMLElement).getByText('4,000')).toBeInTheDocument();
    expect(screen.getByText('Number of Rolls')).toBeInTheDocument();
    expect(screen.getByText('Number of Bags')).toBeInTheDocument();
    expect(screen.getAllByText('Number of Plates')).toHaveLength(1);
  });

  it('exports exactly what it is filtered to', async () => {
    await screen.findByText('SHN03W');
    await userEvent.selectOptions(screen.getByLabelText('Category'), 'Roll');
    await userEvent.selectOptions(screen.getByLabelText('Type'), 'Normal');
    await userEvent.selectOptions(screen.getByLabelText('Colour'), 'White');

    const chosen = { kind: 'Roll', typeId: 2, colorId: 4 };
    await waitFor(() => {
      expect(monthly).toHaveBeenLastCalledWith(expect.objectContaining(chosen));
    });

    await userEvent.click(screen.getByRole('button', { name: /excel/i }));
    expect(monthlyExcel).toHaveBeenCalledWith(expect.objectContaining(chosen));
  });
});
