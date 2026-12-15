import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { useAuth } from '../../hooks/useAuth';
import { useTranslation } from '../../hooks/useTranslation';
import { ConfirmDialog, type ConfirmRequest } from '../../components/ui/ConfirmDialog';
import { PageHeader } from '../../components/ui/PageHeader';
import { ShowDeleted } from '../../components/ui/ShowDeleted';
import { ApiError } from '../../lib/apiClient';
import { labelForRole } from '../../lib/roles';
import { StaffList } from '../staff/StaffList';
import { usersApi, type UserDto } from './api';
import { ResetPasswordDialog } from './ResetPasswordDialog';
import { UserDialog } from './UserDialog';

/**
 * Users and roles (specification section 3).
 *
 * The administrator's screen: add a worker, change what he may do, set a new password
 * when one is forgotten.
 *
 * Deleting (section 19.70) erases an account no record names. The shifts, rolls and pallets
 * a person recorded name them for ever, so one who has recorded anything leaves the list and
 * can no longer sign in, and keeps the history; they can be shown and restored.
 */
export function UsersPage(): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [editing, setEditing] = useState<UserDto | null>(null);
  const [adding, setAdding] = useState(false);
  const [resetting, setResetting] = useState<UserDto | null>(null);
  const [showDeleted, setShowDeleted] = useState(false);
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);
  const { user: me } = useAuth();
  const [actionError, setActionError] = useState<string | null>(null);

  const users = useQuery({
    queryKey: ['users'],
    queryFn: () => usersApi.list(),
  });

  function invalidate(): void {
    void queryClient.invalidateQueries({ queryKey: ['users'] });
    // Every screen that names somebody reads the same people.
    void queryClient.invalidateQueries({ queryKey: ['people'] });
  }

  // Letting back in, deleting and restoring: one press each, and the list read again.
  const act = useMutation({
    mutationFn: (action: () => Promise<unknown>) => action(),
    onSuccess: () => {
      setActionError(null);
      invalidate();
    },
    onError: (caught: unknown) => {
      setActionError(
        caught instanceof ApiError ? caught.message : t('common.somethingWrong'),
      );
    },
  });

  const deleted = users.data?.filter((user) => !user.isActive) ?? [];
  const listed = users.data?.filter((user) => user.isActive || showDeleted) ?? [];

  return (
    <>
      <PageHeader
        title={t('page.users.title')}
        subtitle={t('page.users.subtitle')}
        actions={
          <button
            type="button"
            className="btn-primary"
            onClick={() => {
              setAdding(true);
            }}
          >
            {t('action.addWorker')}
          </button>
        }
      />

      {actionError !== null && (
        <p
          role="alert"
          className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
        >
          {actionError}
        </p>
      )}

      {users.isPending && <p className="p-6 text-ink-muted">{t('common.loading')}</p>}
      {users.isError && <p className="p-6 text-bad">{t('users.loadFailed')}</p>}

      {users.data !== undefined && (
        <div className="card overflow-x-auto">
          <table className="w-full text-start text-sm">
            <thead>
              <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                <th className="px-4 py-3 font-semibold">{t('field.employeeNumber')}</th>
                <th className="px-4 py-3 font-semibold">{t('field.name')}</th>
                <th className="px-4 py-3 font-semibold">{t('field.whatHeMayDo')}</th>
                <th className="px-4 py-3" />
              </tr>
            </thead>
            <tbody>
              {listed.map((user) => (
                <tr
                  key={user.id}
                  className={[
                    'border-b border-line last:border-0',
                    user.isActive ? '' : 'text-ink-muted',
                  ].join(' ')}
                >
                  <td className="px-4 py-3 font-mono font-semibold text-ink">
                    {user.employeeNumber}
                  </td>
                  <td className="px-4 py-3">
                    <span className={user.isActive ? 'text-ink' : ''}>
                      {user.fullName}
                    </span>
                    {!user.isActive && (
                      <span className="ms-2 rounded-full bg-canvas px-2 py-0.5 text-xs font-semibold text-ink-muted">
                        {t('people.deleted')}
                      </span>
                    )}
                    {user.isLockedOut && (
                      <span className="ms-2 rounded-full bg-warn-soft px-2 py-0.5 text-xs font-semibold text-warn">
                        locked out
                      </span>
                    )}
                  </td>
                  <td className="px-4 py-3">
                    {user.roles.length === 0 ? (
                      <span className="text-ink-muted">nothing yet</span>
                    ) : (
                      <span className="flex flex-wrap gap-1">
                        {user.roles.map((role) => (
                          <span
                            key={role}
                            className="rounded-full bg-canvas px-2 py-0.5 text-xs font-medium text-ink-soft"
                          >
                            {labelForRole(role)}
                          </span>
                        ))}
                      </span>
                    )}
                  </td>
                  <td className="px-4 py-3">
                    <div className="flex flex-wrap justify-end gap-2">
                      {user.isLockedOut && (
                        <button
                          type="button"
                          className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                          disabled={act.isPending}
                          onClick={() => {
                            act.mutate(() => usersApi.unlock(user.id));
                          }}
                        >
                          {t('users.letBackIn')}
                        </button>
                      )}
                      {user.isActive ? (
                        <>
                          <button
                            type="button"
                            className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                            onClick={() => {
                              setResetting(user);
                            }}
                          >
                            {t('users.password')}
                          </button>
                          <button
                            type="button"
                            className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                            onClick={() => {
                              setEditing(user);
                            }}
                          >
                            {t('action.edit')}
                          </button>
                          {/* Nobody deletes the account he is signed in with. */}
                          {user.id !== me?.id && (
                            <button
                              type="button"
                              className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-bad/40 hover:bg-bad-soft hover:text-bad"
                              disabled={act.isPending}
                              onClick={() => {
                                setConfirm({
                                  title: `${t('people.delete')} — ${user.fullName}`,
                                  message: t('people.deleteNote'),
                                  confirmLabel: t('people.delete'),
                                  tone: 'danger',
                                  onConfirm: () => {
                                    act.mutate(() => usersApi.remove(user.id));
                                  },
                                });
                              }}
                            >
                              {t('people.delete')}
                            </button>
                          )}
                        </>
                      ) : (
                        <button
                          type="button"
                          className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                          disabled={act.isPending}
                          onClick={() => {
                            act.mutate(() =>
                              usersApi.update(user.id, { ...user, isActive: true }),
                            );
                          }}
                        >
                          {t('people.restore')}
                        </button>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <ShowDeleted count={deleted.length} shown={showDeleted} onChange={setShowDeleted} />

      {(adding || editing !== null) && (
        <UserDialog
          user={editing}
          onClose={() => {
            setAdding(false);
            setEditing(null);
          }}
          onSaved={invalidate}
        />
      )}

      {/* Staff who work the floor without an account (section 19.19). */}
      <StaffList />

      {confirm !== null && (
        <ConfirmDialog
          request={confirm}
          onCancel={() => {
            setConfirm(null);
          }}
        />
      )}

      {resetting !== null && (
        <ResetPasswordDialog
          user={resetting}
          onClose={() => {
            setResetting(null);
          }}
          onSaved={invalidate}
        />
      )}
    </>
  );
}
