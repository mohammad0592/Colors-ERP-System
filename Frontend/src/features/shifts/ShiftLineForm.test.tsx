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
  extruderSettings: {
    pressure: null,
    averageHeat: null,
    speed: null,
    tensionSpeed: null,
  },
  needsExtruderSettings: true,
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

describe("the extruder's machine settings (section 19.74)", () => {
  beforeEach(() => {
    localStorage.setItem('colors.language', 'en');
    updateLine.mockReset().mockResolvedValue({});
  });

  it('asks for all four, and sends them with the line', async () => {
    show(extruder);
    expect(
      screen.getByText(/No roll can be logged on this shift until/),
    ).toBeInTheDocument();
    await userEvent.type(screen.getByLabelText('Pressure *'), '120');
    await userEvent.type(screen.getByLabelText('Average heat *'), '185.5');
    await userEvent.type(screen.getByLabelText('Speed *'), '42');
    await userEvent.type(screen.getByLabelText('Tension speed *'), '18');
    await userEvent.click(screen.getByRole('button', { name: 'Save Extruder' }));

    expect(updateLine).toHaveBeenCalledWith(
      3,
      7,
      expect.objectContaining({
        extruderSettings: {
          pressure: 120,
          averageHeat: 185.5,
          speed: 42,
          tensionSpeed: 18,
        },
      }),
    );
  });

  it('will not save one that was emptied, since the server would keep it', async () => {
    show({
      ...extruder,
      extruderSettings: {
        pressure: 120,
        averageHeat: 185.5,
        speed: 42,
        tensionSpeed: 18,
      },
      needsExtruderSettings: false,
    });
    await userEvent.clear(screen.getByLabelText('Speed *'));
    await userEvent.click(screen.getByRole('button', { name: 'Save Extruder' }));

    expect(screen.getByRole('alert')).toHaveTextContent(/cannot be left empty/);
    expect(updateLine).not.toHaveBeenCalled();
  });

  it('is not on a line that makes no rolls', async () => {
    show({
      ...extruder,
      productionLineName: 'Recycler',
      makesRolls: false,
      recycles: true,
      extruderSettings: null,
      needsExtruderSettings: false,
    });
    expect(screen.queryByLabelText('Pressure *')).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Save Recycler' }));
    expect(updateLine).toHaveBeenCalledWith(
      3,
      7,
      expect.objectContaining({ extruderSettings: null }),
    );
  });
});
