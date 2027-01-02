import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { ReactElement } from 'react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LanguageProvider } from '../../lib/i18n/LanguageProvider';
import { ExtruderPresetsPanel } from './ExtruderPresetsPanel';
import type { ExtruderPresetDto, ExtruderSetupDto } from './extruderSetupApi';
import { RollProductionPage } from './RollProductionPage';

const api = vi.hoisted(() => ({
  createRoll: vi.fn(),
  addPreset: vi.fn(),
  updatePreset: vi.fn(),
  removePreset: vi.fn(),
  setRecipe: vi.fn(),
  choosePreset: vi.fn(),
}));

/** What the made-up server holds. */
let now: ExtruderSetupDto | null;
let presets: ExtruderPresetDto[];

const recipes = [
  { id: 11, recipeNumber: 1, recipeFamilyId: 1, familyName: 'Normal', status: 'Current' },
  {
    id: 12,
    recipeNumber: 2,
    recipeFamilyId: 2,
    familyName: 'Absorbent',
    status: 'Current',
  },
];

vi.mock('../../hooks/useAuth', () => ({ useAuth: () => ({ hasRole: () => true }) }));
vi.mock('../master-data/api', () => ({
  colorsApi: {
    list: () => Promise.resolve([{ id: 5, name: 'White', code: 'W', isActive: true }]),
  },
}));
vi.mock('../recipes/api', () => ({
  recipesApi: {
    versions: () => Promise.resolve(recipes),
    families: () =>
      Promise.resolve([
        { id: 1, name: 'Normal' },
        { id: 2, name: 'Absorbent' },
      ]),
  },
}));
vi.mock('../shifts/api', () => ({
  shiftReportsApi: {
    list: () => Promise.resolve([{ id: 3 }]),
    get: () =>
      Promise.resolve({
        shiftName: 'A',
        productionDate: '2027-01-02',
        lines: [{ id: 7, makesRolls: true, productionLineName: 'Extruder' }],
      }),
  },
}));
vi.mock('./api', () => ({
  productionApi: {
    rolls: () => Promise.resolve([]),
    rollNumber: () => Promise.resolve({ nextNumber: 4 }),
    nextRollCode: () => Promise.resolve('04N'),
    createRoll: api.createRoll,
  },
}));
vi.mock('./extruderSetupApi', async (original) => ({
  ...(await original<object>()),
  extruderSetupApi: {
    presets: () => Promise.resolve([...presets]),
    lineSetup: () => Promise.resolve(line()),
    ...api,
  },
}));

function line(): object {
  return { shiftLineId: 7, now, changes: now === null ? [] : [now] };
}

function preset(id: number, recipeFamilyId: number, name: string): ExtruderPresetDto {
  return {
    id,
    recipeFamilyId,
    recipeFamilyName: recipeFamilyId === 1 ? 'Normal' : 'Absorbent',
    name,
    pressure: 120,
    averageHeat: 185.5,
    speed: 42,
    tensionSpeed: 18,
  };
}

function running(recipeVersionId: number, presetId: number | null): ExtruderSetupDto {
  const recipe = recipes.find((r) => r.id === recipeVersionId);
  const chosen = presets.find((p) => p.id === presetId);
  return {
    id: 1,
    recipeVersionId,
    recipeNumber: recipe?.recipeNumber ?? 0,
    recipeFamilyId: recipe?.recipeFamilyId ?? 0,
    recipeFamilyName: recipe?.familyName ?? '',
    presetId,
    presetName: chosen?.name ?? null,
    pressure: chosen?.pressure ?? null,
    averageHeat: chosen?.averageHeat ?? null,
    speed: chosen?.speed ?? null,
    tensionSpeed: chosen?.tensionSpeed ?? null,
    setByName: 'Operator',
    setAt: '2027-01-02T08:00:00Z',
  };
}

function open(page: ReactElement): ReturnType<typeof userEvent.setup> {
  render(
    <QueryClientProvider
      client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}
    >
      <LanguageProvider>
        <MemoryRouter>{page}</MemoryRouter>
      </LanguageProvider>
    </QueryClientProvider>,
  );
  return userEvent.setup();
}

const logButton = (): HTMLElement | null =>
  screen.queryByRole('button', { name: 'Log a roll' });

beforeEach(() => {
  localStorage.clear();
  localStorage.setItem('colors.language', 'en');
  now = null;
  presets = [preset(21, 1, 'Standard'), preset(22, 1, 'Slow')];
  Object.values(api).forEach((call) => call.mockReset());
  api.setRecipe.mockImplementation((_: number, id: number) => {
    now = running(id, null);
    return Promise.resolve(line());
  });
  api.choosePreset.mockImplementation((_: number, id: number) => {
    now = running(now?.recipeVersionId ?? 0, id);
    return Promise.resolve(line());
  });
  api.addPreset.mockImplementation((body: { recipeFamilyId: number; name: string }) => {
    const added = preset(30, body.recipeFamilyId, body.name);
    presets.push(added);
    return Promise.resolve(added);
  });
  api.removePreset.mockResolvedValue(true);
});

describe('the recipe on the extruder (section 19.80)', () => {
  it('comes first, then its preset, and only then a roll', async () => {
    const user = open(<RollProductionPage />);
    const recipe = await screen.findByLabelText('1. Recipe on the machine');
    await waitFor(() => {
      expect(recipe).toBeEnabled();
    });
    const settings = screen.getByLabelText('2. Settings preset');
    expect(settings).toBeDisabled();
    expect(logButton()).not.toBeInTheDocument();

    await user.selectOptions(recipe, '1 — Normal');
    expect(await screen.findByText(/Now choose the settings preset/)).toBeInTheDocument();
    expect(logButton()).not.toBeInTheDocument();

    // Its own presets, with what the chosen one sets.
    await user.selectOptions(settings, 'Slow');
    expect(api.choosePreset).toHaveBeenCalledWith(7, 22);
    expect(await screen.findByText('185.5')).toBeInTheDocument();

    // The roll takes the recipe; the window does not ask for it again.
    api.createRoll.mockResolvedValue({ rollCode: '04N', needsMeasure: true });
    await user.click(await screen.findByRole('button', { name: 'Log a roll' }));
    const dialog = screen.getByRole('dialog');
    expect(within(dialog).queryByLabelText('Recipe')).not.toBeInTheDocument();
    expect(within(dialog).getByText('1 — Normal')).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Log the roll' }));
    expect(api.createRoll).toHaveBeenCalledWith(
      expect.objectContaining({ shiftLineId: 7, recipeVersionId: 11, colorId: 5 }),
    );
  });

  it('asks before changing, and a recipe with no preset needs one added', async () => {
    now = running(11, 21);
    const user = open(<RollProductionPage />);
    expect(await screen.findByRole('button', { name: 'Log a roll' })).toBeInTheDocument();

    await user.selectOptions(
      screen.getByLabelText('1. Recipe on the machine'),
      '2 — Absorbent',
    );
    expect(api.setRecipe).not.toHaveBeenCalled();
    await user.click(screen.getByRole('button', { name: 'Change the recipe' }));

    expect(
      await screen.findByText(/This recipe has no settings preset yet/),
    ).toBeInTheDocument();
    expect(logButton()).not.toBeInTheDocument();

    // Added from here, it goes straight on the machine.
    await user.click(screen.getByRole('button', { name: 'Add a preset' }));
    const dialog = screen.getByRole('dialog', { name: 'Add a preset — Absorbent' });
    await user.type(within(dialog).getByLabelText('Name of the preset'), 'Standard');
    await user.type(within(dialog).getByLabelText('Pressure'), '120');
    await user.click(within(dialog).getByRole('button', { name: 'Save the preset' }));
    expect(api.addPreset).toHaveBeenCalledWith({
      recipeFamilyId: 2,
      name: 'Standard',
      pressure: 120,
      averageHeat: null,
      speed: null,
      tensionSpeed: null,
    });
    await waitFor(() => {
      expect(api.choosePreset).toHaveBeenCalledWith(7, 30);
    });
    expect(await screen.findByRole('button', { name: 'Log a roll' })).toBeInTheDocument();
  });
});

describe('the list of presets (section 19.80)', () => {
  it('has every recipe, its presets, and which is on the machine', async () => {
    now = running(11, 21);
    const user = open(<ExtruderPresetsPanel shiftLineId={7} canEdit />);

    const normal = await screen.findByRole('region', { name: 'Normal' });
    expect(within(normal).getAllByRole('row')).toHaveLength(3);
    expect(
      await within(normal).findByRole('row', { name: /Standard On the machine now/ }),
    ).toBeInTheDocument();
    const absorbent = screen.getByRole('region', { name: 'Absorbent' });
    expect(within(absorbent).getByText(/No preset yet/)).toBeInTheDocument();

    api.updatePreset.mockResolvedValue(preset(22, 1, 'Slow'));
    await user.click(screen.getByRole('button', { name: 'Edit — Slow' }));
    const speed = screen.getByLabelText('Speed');
    expect(speed).toHaveValue(42);
    await user.clear(speed);
    await user.type(speed, '30');
    await user.click(screen.getByRole('button', { name: 'Save the preset' }));
    expect(api.updatePreset).toHaveBeenCalledWith(
      22,
      expect.objectContaining({ name: 'Slow', speed: 30, averageHeat: 185.5 }),
    );

    // Asked before it goes.
    await user.click(screen.getByRole('button', { name: 'More actions — Slow' }));
    await user.click(screen.getByRole('menuitem', { name: 'Remove' }));
    expect(api.removePreset).not.toHaveBeenCalled();
    await user.click(screen.getByRole('button', { name: 'Remove' }));
    expect(api.removePreset).toHaveBeenCalledWith(22);
  });

  it('is only read by somebody who may not set the machine', async () => {
    open(<ExtruderPresetsPanel shiftLineId={null} canEdit={false} />);
    expect(await screen.findByText('Standard')).toBeInTheDocument();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
  });
});
