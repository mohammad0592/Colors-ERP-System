import { useState, type ReactElement } from 'react';
import { Modal } from '../../components/ui/Modal';
import { PasswordInput } from '../../components/ui/PasswordInput';
import { useTranslation } from '../../hooks/useTranslation';
import { ApiError } from '../../lib/apiClient';
import { usersApi, type UserDto } from './api';

/**
 * Somebody's password (specification sections 3 and 19.70).
 *
 * The administrator does this face to face. There is no self-service reset: the factory
 * has no email, so the flow that normally carries a reset link does not exist.
 *
 * The password in use now cannot be shown, and the window says so. Only a one-way hash of
 * it is kept, so nobody who gets hold of the database — or of an administrator's account —
 * can read what people sign in with. What can be read is the new one: as it is typed, and
 * once more after it is saved, until the window is closed, so it can be told or written
 * down without doing it all again.
 *
 * Setting it also frees an account that wrong passwords had locked, because a forgotten
 * password is the usual reason it is locked in the first place.
 */
export function ResetPasswordDialog({
  user,
  onClose,
  onSaved,
}: {
  user: UserDto;
  onClose: () => void;
  onSaved: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const [password, setPassword] = useState('');
  const [saved, setSaved] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [isSaving, setIsSaving] = useState(false);

  async function save(): Promise<void> {
    setError(null);
    setIsSaving(true);
    try {
      await usersApi.resetPassword(user.id, password);
      setSaved(true);
      onSaved();
    } catch (caught) {
      setError(
        caught instanceof ApiError ? caught.message : t('common.somethingWentWrong'),
      );
    } finally {
      setIsSaving(false);
    }
  }

  return (
    <Modal title={`${t('users.password')} — ${user.fullName}`} onClose={onClose}>
      {saved ? (
        <>
          <div
            role="status"
            className="mb-4 rounded-control border border-s-4 border-ok/30 border-s-ok bg-ok-soft px-4 py-3"
          >
            <p className="text-sm font-medium text-ok">{t('users.passwordIsNow')}</p>
            <p dir="ltr" className="mt-1 font-mono text-lg font-bold break-all text-ink">
              {password}
            </p>
          </div>
          <p className="mb-4 text-sm text-ink-muted">{t('users.passwordTellNow')}</p>
          <button type="button" className="btn-primary" onClick={onClose}>
            {t('common.close')}
          </button>
        </>
      ) : (
        <form
          onSubmit={(event) => {
            event.preventDefault();
            void save();
          }}
          noValidate
        >
          <div className="mb-4">
            <label className="field-label" htmlFor="user-password-set">
              {t('users.password')}
            </label>
            <PasswordInput
              id="user-password-set"
              className="field-input"
              startVisible
              // The browser must not fill in, or offer to keep, somebody else's password.
              autoComplete="new-password"
              value={password}
              disabled={isSaving}
              onChange={(event) => {
                setPassword(event.target.value);
              }}
            />
            <p className="mt-1 text-xs text-ink-muted">{t('users.passwordRule')}</p>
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
            disabled={isSaving || password === ''}
          >
            {isSaving ? t('common.saving') : t('users.setIt')}
          </button>
          <p className="mt-2 text-xs text-ink-muted">{t('users.passwordHidden')}</p>
        </form>
      )}
    </Modal>
  );
}
