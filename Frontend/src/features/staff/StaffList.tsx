import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { ConfirmDialog, type ConfirmRequest } from '../../components/ui/ConfirmDialog';
import { Modal } from '../../components/ui/Modal';
import { ShowDeleted } from '../../components/ui/ShowDeleted';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { staffApi, type StaffMemberDto } from './api';

/**
 * Workers — people with no account — on the Users screen (specification section 19.19):
 * add one, correct a name or number, or delete one.
 *
 * Deleting (section 19.70) erases a worker no shift names; the shifts one has worked go on
 * naming him, so he only leaves the lists, and can be shown and restored.
 */
export function StaffList(): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [editing, setEditing] = useState<StaffMemberDto | 'new' | null>(null);

  const staff = useQuery({
    queryKey: ['staff', 'all'],
    queryFn: () => staffApi.list(true),
  });

  const [showDeleted, setShowDeleted] = useState(false);
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);
  const refresh = (): void => {
    void queryClient.invalidateQueries({ queryKey: ['staff'] });
  };
  const act = useMutation({
    mutationFn: (action: () => Promise<unknown>) => action(),
    onSuccess: refresh,
  });
  const deleted = staff.data?.filter((member) => !member.isActive) ?? [];
  const listed = staff.data?.filter((member) => member.isActive || showDeleted) ?? [];

  return (
    <section className="mt-8">
      <div className="mb-3 flex flex-wrap items-end justify-between gap-3">
        <div>
          <h2 className="text-lg font-bold text-ink">{t('staff.listTitle')}</h2>
          <p className="text-sm text-ink-muted">{t('staff.listNote')}</p>
        </div>
        <button
          type="button"
          className="btn-primary w-auto px-5"
          onClick={() => {
            setEditing('new');
          }}
        >
          {t('staff.addNew')}
        </button>
      </div>

      {staff.isPending && <p className="p-6 text-ink-muted">{t('common.loading')}</p>}
      {staff.isError && <p className="p-6 text-bad">{t('staff.loadFailed')}</p>}

      {staff.data !== undefined && (
        <div className="card overflow-x-auto">
          <table className="w-full text-start text-sm">
            <thead>
              <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
                <th className="px-4 py-3 font-semibold">{t('field.employeeNumber')}</th>
                <th className="px-4 py-3 font-semibold">{t('field.name')}</th>
                <th className="px-4 py-3" />
              </tr>
            </thead>
            <tbody>
              {listed.length === 0 && (
                <tr>
                  <td colSpan={3} className="px-4 py-8 text-center text-ink-muted">
                    {t('staff.none')}
                  </td>
                </tr>
              )}
              {listed.map((member) => (
                <tr
                  key={member.id}
                  className={[
                    'border-b border-line last:border-0',
                    member.isActive ? '' : 'text-ink-muted',
                  ].join(' ')}
                >
                  <td className="px-4 py-3 font-mono font-semibold text-ink">
                    {member.employeeNumber ?? '—'}
                  </td>
                  <td className="px-4 py-3">
                    <span className={member.isActive ? 'text-ink' : ''}>
                      {member.fullName}
                    </span>
                    {!member.isActive && (
                      <span className="ms-2 rounded-full bg-canvas px-2 py-0.5 text-xs font-semibold text-ink-muted">
                        {t('people.deleted')}
                      </span>
                    )}
                  </td>
                  <td className="px-4 py-3">
                    <div className="flex flex-wrap justify-end gap-2">
                      {member.isActive ? (
                        <>
                          <button
                            type="button"
                            className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                            onClick={() => {
                              setEditing(member);
                            }}
                          >
                            {t('action.edit')}
                          </button>
                          <button
                            type="button"
                            className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-bad/40 hover:bg-bad-soft hover:text-bad"
                            disabled={act.isPending}
                            onClick={() => {
                              setConfirm({
                                title: `${t('people.delete')} — ${member.fullName}`,
                                message: t('people.deleteNote'),
                                confirmLabel: t('people.delete'),
                                tone: 'danger',
                                onConfirm: () => {
                                  act.mutate(() => staffApi.remove(member.id));
                                },
                              });
                            }}
                          >
                            {t('people.delete')}
                          </button>
                        </>
                      ) : (
                        <button
                          type="button"
                          className="min-h-9 rounded-control border border-line px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
                          disabled={act.isPending}
                          onClick={() => {
                            act.mutate(() =>
                              staffApi.update(member.id, { ...member, isActive: true }),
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

      {act.isError && (
        <p role="alert" className="mt-2 text-sm font-medium text-bad">
          {act.error instanceof ApiError
            ? act.error.message
            : t('common.somethingWentWrong')}
        </p>
      )}
      <ShowDeleted count={deleted.length} shown={showDeleted} onChange={setShowDeleted} />

      {confirm !== null && (
        <ConfirmDialog
          request={confirm}
          onCancel={() => {
            setConfirm(null);
          }}
        />
      )}

      {editing !== null && (
        <StaffDialog
          member={editing === 'new' ? null : editing}
          onClose={() => {
            setEditing(null);
          }}
          onSaved={refresh}
        />
      )}
    </section>
  );
}

function StaffDialog({
  member,
  onClose,
  onSaved,
}: {
  member: StaffMemberDto | null;
  onClose: () => void;
  onSaved: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const [fullName, setFullName] = useState(member?.fullName ?? '');
  const [number, setNumber] = useState(member?.employeeNumber ?? '');
  const [error, setError] = useState<string | null>(null);
  const [isSaving, setIsSaving] = useState(false);

  async function save(): Promise<void> {
    setError(null);
    setIsSaving(true);
    try {
      const body = {
        fullName: fullName.trim(),
        employeeNumber: number.trim() === '' ? null : number.trim(),
        isActive: member?.isActive ?? true,
      };
      if (member === null) {
        await staffApi.create(body);
      } else {
        await staffApi.update(member.id, body);
      }
      onSaved();
      onClose();
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setIsSaving(false);
    }
  }

  return (
    <Modal
      title={
        member === null ? t('staff.addNew') : `${t('action.edit')} — ${member.fullName}`
      }
      onClose={onClose}
    >
      <form
        onSubmit={(event) => {
          event.preventDefault();
          void save();
        }}
        noValidate
      >
        <div className="mb-4">
          <label className="field-label" htmlFor="staff-name">
            {t('field.name')}
          </label>
          <input
            id="staff-name"
            className="field-input"
            maxLength={100}
            value={fullName}
            disabled={isSaving}
            onChange={(event) => {
              setFullName(event.target.value);
            }}
          />
        </div>

        <div className="mb-4">
          <label className="field-label" htmlFor="staff-number">
            {t('staff.numberOptional')}
          </label>
          <input
            id="staff-number"
            className="field-input font-mono"
            maxLength={20}
            value={number}
            disabled={isSaving}
            onChange={(event) => {
              setNumber(event.target.value);
            }}
          />
        </div>

        {error !== null && (
          <p
            role="alert"
            className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
          >
            {error}
          </p>
        )}

        <button
          type="submit"
          className="btn-primary"
          disabled={isSaving || fullName.trim() === ''}
        >
          {isSaving ? t('common.saving') : t('common.save')}
        </button>
      </form>
    </Modal>
  );
}
