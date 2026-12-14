import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { ReactElement } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LanguageProvider } from '../../lib/i18n/LanguageProvider';
import type { RollDto } from './api';
import { EditRollFiguresDialog } from './EditRollFiguresDialog';

// The roll comes from the server; here it is whatever each test says it is.
const roll = vi.fn<() => Promise<RollDto>>();
vi.mock('./api', () => ({
  productionApi: {
    roll: () => roll(),
    measureRoll: vi.fn(),
    saveTest: vi.fn(),
  },
}));

function aRoll(overrides: Partial<RollDto>): RollDto {
  return {
    id: 7,
    rollCode: '07ABS1412260800-Blue',
    barcode: '07ABS1412260800-BLUE',
    rollNumber: 7,
    productionDate: '2026-12-14',
    batchId: 1,
    batchNumber: 1,
    recipeVersionId: 1,
    recipeNumber: 3,
    recipeFamilyName: 'Absorbent',
    colorId: 1,
    colorName: 'Blue',
    productId: null,
    productName: null,
    minThickness: null,
    maxThickness: null,
    status: 'Available',
    needsTest: false,
    needsMeasure: false,
    producedByName: 'EXT001',
    producedAt: '2026-12-14T08:00:00Z',
    weight: 96.5,
    length: 1200,
    measuredByName: null,
    measuredAt: null,
    notes: null,
    testReport: null,
    removedAt: null,
    removedByName: null,
    removalReason: null,
    generalCode: 'SHAB04BLUE',
    isAbsorbent: true,
    ...overrides,
  };
}

function shown(): ReactElement {
  return (
    <QueryClientProvider client={new QueryClient()}>
      <LanguageProvider>
        <EditRollFiguresDialog
          rollId={7}
          rollCode="07ABS1412260800-Blue"
          onClose={vi.fn()}
        />
      </LanguageProvider>
    </QueryClientProvider>
  );
}

describe("the administrator's Edit window on a roll (section 19.63)", () => {
  beforeEach(() => {
    localStorage.setItem('colors.language', 'en');
    roll.mockReset();
  });

  it('opens on the measurements, filled in, and has the roll test beside them', async () => {
    roll.mockResolvedValue(aRoll({}));
    render(shown());

    expect(await screen.findByLabelText('Weight (kg)')).toHaveValue(96.5);

    await userEvent.click(screen.getByRole('button', { name: 'Roll test' }));
    // The test's own boxes, the absorbency with them on an absorbent roll.
    expect(screen.getByLabelText('Piece weight before water (g)')).toBeInTheDocument();
  });

  it('keeps the test of a roll taken out of the thermo unfinished', async () => {
    roll.mockResolvedValue(aRoll({ status: 'NotCompleted' }));
    render(shown());

    await userEvent.click(await screen.findByRole('button', { name: 'Roll test' }));
    expect(screen.getByText(/Its test is part of that run/)).toBeInTheDocument();
    expect(screen.queryByLabelText('Piece weight before water (g)')).toBeNull();
  });
});
