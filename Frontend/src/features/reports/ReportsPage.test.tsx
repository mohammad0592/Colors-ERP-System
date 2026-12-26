import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LanguageProvider } from '../../lib/i18n/LanguageProvider';
import type { ReportShiftDto } from './api';
import { ReportsPage } from './ReportsPage';

const api = vi.hoisted(() => ({
  shifts: vi.fn(),
  setShiftDeported: vi.fn(),
  extruderShift: vi.fn(),
  thermoShift: vi.fn(),
}));
vi.mock('./api', () => ({ reportsApi: api }));
// What a report itself shows has its own tests; here only which one is open matters.
vi.mock('./ExtruderShiftReport', () => ({
  ExtruderShiftReport: ({ report }: { report: { id: number } }) => (
    <p>Extruder report {report.id}</p>
  ),
}));
vi.mock('./ThermoShiftReport', () => ({
  ThermoShiftReport: ({ report }: { report: { id: number } }) => (
    <p>Thermo report {report.id}</p>
  ),
}));

function shift(
  shiftReportId: number,
  productionDate: string,
  shiftName: string,
  over: Partial<ReportShiftDto> = {},
): ReportShiftDto {
  return {
    shiftReportId,
    productionDate,
    shiftName,
    isFinished: true,
    deportedAt: null,
    deportedByName: null,
    ...over,
  };
}

const deported = { deportedAt: '2026-12-26T09:00:00Z', deportedByName: 'Ahmad' };

describe('choosing a report (section 19.73)', () => {
  beforeEach(() => {
    localStorage.setItem('colors.language', 'en');
    api.shifts
      .mockReset()
      .mockImplementation((report: string) =>
        Promise.resolve(
          report === 'Extruder'
            ? [
                shift(5, '2026-12-27', 'A', { isFinished: false }),
                shift(4, '2026-12-24', 'B'),
                shift(3, '2026-12-24', 'A', deported),
                shift(1, '2026-10-05', 'A'),
              ]
            : [shift(4, '2026-12-24', 'B')],
        ),
      );
    api.setShiftDeported
      .mockReset()
      .mockImplementation((_: string, id: number, on: boolean) =>
        Promise.resolve(shift(id, '2026-12-24', 'B', on ? deported : {})),
      );
    const read = (id: number): Promise<{ id: number }> => Promise.resolve({ id });
    api.extruderShift.mockReset().mockImplementation(read);
    api.thermoShift.mockReset().mockImplementation(read);
    render(
      <QueryClientProvider client={new QueryClient()}>
        <LanguageProvider>
          <ReportsPage />
        </LanguageProvider>
      </QueryClientProvider>,
    );
  });

  const listed = (): string[] =>
    within(screen.getByRole('list'))
      .getAllByRole('button')
      .map((button) => button.textContent);

  it('names each shift by its day, date and shift, and opens the newest', async () => {
    expect(await screen.findByText('Extruder report 5')).toBeInTheDocument();
    expect(listed()).toEqual([
      'Sunday · 27/12/2026 · Shift A',
      'Thursday · 24/12/2026 · Shift B',
      expect.stringContaining('Thursday · 24/12/2026 · Shift A'),
      'Monday · 05/10/2026 · Shift A',
    ]);
  });

  it('offers on the calendar only the days the line worked', async () => {
    await screen.findByText('Extruder report 5');
    expect(screen.getByRole('button', { name: 'Friday 25/12/2026' })).toBeDisabled();

    await userEvent.click(screen.getByRole('button', { name: 'Thursday 24/12/2026' }));
    expect(await screen.findByText('Extruder report 4')).toBeInTheDocument();

    // November had no shift, so one step back is October.
    await userEvent.click(screen.getByRole('button', { name: 'Earlier month' }));
    await userEvent.click(screen.getByRole('button', { name: 'Monday 05/10/2026' }));
    expect(await screen.findByText('Extruder report 1')).toBeInTheDocument();
  });

  it('opens another shift when the other line did not work on this one', async () => {
    await screen.findByText('Extruder report 5');
    await userEvent.click(
      screen.getByRole('button', { name: 'Thermoforming shift report' }),
    );
    expect(await screen.findByText('Thermo report 4')).toBeInTheDocument();
    expect(listed()).toEqual(['Thursday · 24/12/2026 · Shift B']);
  });

  it('filters by Deported, on the calendar as in the list', async () => {
    await screen.findByText('Extruder report 5');
    await userEvent.click(screen.getByRole('button', { name: 'Deported' }));
    // With who deported it, and when.
    expect(listed()).toEqual([
      expect.stringMatching(/^Thursday · 24\/12\/2026 · Shift AAhmad · 26\/12\/2026/),
    ]);
    expect(await screen.findByText('Extruder report 3')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Sunday 27/12/2026' })).toBeDisabled();
  });

  it('marks a report, and keeps it open though the filter takes its row away', async () => {
    await screen.findByText('Extruder report 5');
    // Still running: its figures can change, so it cannot be ticked.
    expect(screen.getByRole('checkbox', { name: /27\/12\/2026/ })).toBeDisabled();

    await userEvent.click(screen.getByRole('button', { name: 'Not deported' }));
    await userEvent.click(screen.getByRole('button', { name: /24\/12\/2026 · Shift B/ }));
    await userEvent.click(
      screen.getByRole('checkbox', { name: /24\/12\/2026 · Shift B/ }),
    );

    expect(api.setShiftDeported).toHaveBeenCalledWith('Extruder', 4, true);
    await waitFor(() => {
      expect(listed()).not.toContain('Thursday · 24/12/2026 · Shift B');
    });
    expect(screen.getByText('Extruder report 4')).toBeInTheDocument();
  });

  it('says why when a mark could not be saved', async () => {
    api.setShiftDeported.mockRejectedValueOnce(new Error('no network'));
    await screen.findByText('Extruder report 5');
    await userEvent.click(
      screen.getByRole('checkbox', { name: /24\/12\/2026 · Shift B/ }),
    );
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Could not save the Deported mark.',
    );
  });
});
