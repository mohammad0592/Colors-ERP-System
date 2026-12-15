import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import {
  render,
  screen,
  waitFor,
  within,
  type BoundFunctions,
  type queries,
} from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LanguageProvider } from '../../lib/i18n/LanguageProvider';
import { AuthContext, type AuthContextValue } from '../auth/authContext';
import type { UserDto } from './api';
import { UsersPage } from './UsersPage';

const api = vi.hoisted(() => ({
  list: vi.fn(),
  create: vi.fn(),
  update: vi.fn(),
  remove: vi.fn(),
  resetPassword: vi.fn(),
  unlock: vi.fn(),
}));
vi.mock('./api', () => ({ usersApi: api }));

const staff = vi.hoisted(() => ({
  list: vi.fn(),
  create: vi.fn(),
  update: vi.fn(),
  remove: vi.fn(),
}));
vi.mock('../staff/api', () => ({ staffApi: staff }));

function person(id: number, fullName: string, isActive = true): UserDto {
  return {
    id,
    employeeNumber: `EMP${String(id)}`,
    fullName,
    isActive,
    createdAt: '2026-01-01T00:00:00Z',
    roles: [],
    isLockedOut: false,
    lockedOutUntil: null,
  };
}

function show(): void {
  // Only who is signed in matters to this screen.
  const auth = { user: { id: 1 } } as unknown as AuthContextValue;
  render(
    <LanguageProvider>
      <QueryClientProvider client={new QueryClient()}>
        <AuthContext.Provider value={auth}>
          <UsersPage />
        </AuthContext.Provider>
      </QueryClientProvider>
    </LanguageProvider>,
  );
}

async function rowOf(name: string): Promise<BoundFunctions<typeof queries>> {
  const row = (await screen.findByText(name)).closest('tr');
  if (row === null) {
    throw new Error(`${name} is not in a table.`);
  }
  return within(row);
}

describe('the Users screen (section 19.70)', () => {
  beforeEach(() => {
    vi.resetAllMocks();
    localStorage.setItem('colors.language', 'en');
    api.list.mockResolvedValue([
      person(1, 'The Administrator'),
      person(2, 'Ahmad'),
      person(3, 'Gone Before', false),
    ]);
    staff.list.mockResolvedValue([
      { id: 9, fullName: 'Floor Worker', employeeNumber: null, isActive: true },
    ]);
  });

  it('deletes somebody only after asking, and never the one signed in', async () => {
    show();
    const ahmad = await rowOf('Ahmad');
    expect(
      (await rowOf('The Administrator')).queryByRole('button', { name: 'Delete' }),
    ).toBeNull();

    await userEvent.click(ahmad.getByRole('button', { name: 'Delete' }));
    expect(api.remove).not.toHaveBeenCalled();
    await userEvent.click(
      within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Delete' }),
    );
    await waitFor(() => {
      expect(api.remove).toHaveBeenCalledWith(2);
    });
  });

  it('hides the deleted until asked, and restores one', async () => {
    show();
    await screen.findByText('Ahmad');
    expect(screen.queryByText('Gone Before')).toBeNull();

    await userEvent.click(
      screen.getByRole('button', { name: 'Show deleted people (1)' }),
    );
    await userEvent.click(
      (await rowOf('Gone Before')).getByRole('button', { name: 'Restore' }),
    );
    await waitFor(() => {
      expect(api.update).toHaveBeenCalledWith(
        3,
        expect.objectContaining({ employeeNumber: 'EMP3', isActive: true }),
      );
    });
  });

  it('has no "still works here" box on a user or a worker', async () => {
    show();
    for (const name of ['Ahmad', 'Floor Worker']) {
      await userEvent.click((await rowOf(name)).getByRole('button', { name: 'Edit' }));
      expect(screen.queryByText('Still works here')).toBeNull();
      await userEvent.keyboard('{Escape}');
    }
  });

  it('deletes a worker the same way', async () => {
    show();
    await userEvent.click(
      (await rowOf('Floor Worker')).getByRole('button', { name: 'Delete' }),
    );
    await userEvent.click(
      within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Delete' }),
    );
    await waitFor(() => {
      expect(staff.remove).toHaveBeenCalledWith(9);
    });
  });

  it('says the current password cannot be shown, and shows the new one once set', async () => {
    api.resetPassword.mockResolvedValue(person(2, 'Ahmad'));
    show();
    await userEvent.click(
      (await rowOf('Ahmad')).getByRole('button', { name: 'Password' }),
    );
    expect(screen.getByText(/current password cannot be shown/)).toBeTruthy();

    const box = screen.getByLabelText('Password');
    // Readable as it is typed: it is being set to be told to somebody.
    expect(box.getAttribute('type')).toBe('text');
    await userEvent.type(box, 'example123');
    await userEvent.click(screen.getByRole('button', { name: 'Set it' }));

    expect((await screen.findByRole('status')).textContent).toContain('example123');
    expect(api.resetPassword).toHaveBeenCalledWith(2, 'example123');
  });
});
