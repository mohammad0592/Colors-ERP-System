import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LanguageProvider } from '../../lib/i18n/LanguageProvider';
import type { ShiftLineDto } from './api';
import { ShiftLineForm } from './ShiftLineForm';

const updateLine = vi.hoisted(() => vi.fn());
vi.mock('./api', () => ({ shiftReportsApi: { updateLine } }));
vi.mock('./StaffEditor', () => ({ StaffEditor: () => null }));

const extruder: ShiftLineDto = {
  id: 7,
  productionLineId: 1,
  productionLineName: 'Extruder',
  recordsMachineSettings: false,
  makesRolls: true,
  formsBags: false,
  takesRawMaterial: true,
  recycles: false,
  operatorRole: 'ExtruderOperator',
  operatorUserId: 1,
  operatorName: 'Operator',
  productionStartTime: null,
  productionEndTime: null,
  downtimeHours: null,
  actualProductionHours: null,
  machineSpeed: null,
  feedDistanceMm: null,
  cycleTimeSeconds: null,
  notes: null,
  isStartingShift: false,
  workers: [],
  doneAt: null,
  doneByName: null,
};

function show(line: ShiftLineDto): void {
  render(
    <LanguageProvider>
      <ShiftLineForm
        reportId={3}
        line={line}
        people={[]}
        locked={false}
        onSaved={vi.fn()}
      />
    </LanguageProvider>,
  );
}

describe("the extruder's part of a shift", () => {
  beforeEach(() => {
    localStorage.setItem('colors.language', 'en');
    updateLine.mockReset().mockResolvedValue({});
  });

  it('is saved without machine settings, which are presets now (section 19.80)', async () => {
    show(extruder);
    expect(screen.queryByLabelText(/Pressure/)).not.toBeInTheDocument();
    await userEvent.type(screen.getByLabelText('Downtime (hours)'), '0.5');
    await userEvent.click(screen.getByRole('button', { name: 'Save Extruder' }));
    expect(updateLine).toHaveBeenCalledWith(
      3,
      7,
      expect.objectContaining({ downtimeHours: 0.5, machineSpeed: null }),
    );
  });
});
