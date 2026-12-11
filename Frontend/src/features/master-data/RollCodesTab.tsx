import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { ConfirmDialog, type ConfirmRequest } from '../../components/ui/ConfirmDialog';
import { Modal } from '../../components/ui/Modal';
import { ApiError } from '../../lib/apiClient';
import { recipesApi } from '../recipes/api';
import { colorsApi, rollCodesApi, type RollGeneralCodeDto } from './api';
import { RowButton } from './LookupTab';

/**
 * The factory's general codes for kinds of roll — a main recipe in a colour: SHN03W a white
 * normal roll, SHAB04B a black absorbent one (specification section 19.55).
 *
 * Each roll is given its kind's code when it is logged and keeps it; the code is in the
 * system — the roll screens, the trace — and never on the roll's label. A kind with no code
 * here is still made, with none.
 */
export function RollCodesTab(): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [editing, setEditing] = useState<RollGeneralCodeDto | 'new' | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [confirm, setConfirm] = useState<ConfirmRequest | null>(null);

  const codes = useQuery({ queryKey: ['roll-codes'], queryFn: rollCodesApi.list });
  const families = useQuery({
    queryKey: ['recipe-families', 'all'],
    queryFn: () => recipesApi.families(true),
  });
  const colours = useQuery({
    queryKey: ['colors'],
    queryFn: () => colorsApi.list(true),
  });

  function invalidate(): void {
    void queryClient.invalidateQueries({ queryKey: ['roll-codes'] });
  }

  const remove = useMutation({
    mutationFn: (id: number) => rollCodesApi.remove(id),
    onSuccess: () => {
      setActionError(null);
    },
    onError: (caught) => {
      setActionError(
        caught instanceof ApiError ? caught.message : t('common.deleteFailed'),
      );
    },
    onSettled: invalidate,
  });

  if (codes.isPending || families.isPending || colours.isPending) {
    return <p className="p-6 text-ink-muted">{t('common.loading')}</p>;
  }

  if (codes.isError || families.isError || colours.isError) {
    return <p className="p-6 text-bad">{t('md.rollCodesFailed')}</p>;
  }

  return (
    <div>
      <div className="mb-4 flex items-center justify-between gap-3">
        <p className="text-sm text-ink-muted">{t('md.rollCodesHint')}</p>
        <button
          type="button"
          className="btn-primary h-touch w-auto shrink-0 px-5 text-base"
          onClick={() => {
            setEditing('new');
          }}
        >
          {t('md.addRollCode')}
        </button>
      </div>

      {actionError !== null && (
        <p
          role="alert"
          className="mb-4 rounded-control border border-s-4 border-bad/30 border-s-bad bg-bad-soft px-4 py-3 text-sm font-medium text-bad"
        >
          {actionError}
        </p>
      )}

      <div className="card overflow-x-auto">
        <table className="w-full text-start text-sm">
          <thead>
            <tr className="border-b border-line text-xs tracking-wider text-ink-muted uppercase">
              <th className="px-4 py-3 font-semibold">{t('md.rollCode')}</th>
              <th className="px-4 py-3 font-semibold">{t('term.recipe')}</th>
              <th className="px-4 py-3 font-semibold">{t('term.colour')}</th>
              <th className="px-4 py-3 font-semibold">{t('md.arabicName')}</th>
              <th className="px-4 py-3" />
            </tr>
          </thead>
          <tbody>
            {codes.data.map((code) => (
              <tr key={code.id} className="border-b border-line last:border-0">
                <td className="px-4 py-3 font-mono font-semibold text-ink">
                  {code.code}
                </td>
                <td className="px-4 py-3 text-ink-soft">{code.recipeFamilyName}</td>
                <td className="px-4 py-3 text-ink-soft">{code.colorName}</td>
                <td dir="rtl" lang="ar" className="px-4 py-3 text-start text-ink-soft">
                  {code.arabicName ?? '—'}
                </td>
                <td className="px-4 py-3">
                  <div className="flex justify-end gap-2">
                    <RowButton
                      label={t('action.edit')}
                      onClick={() => {
                        setEditing(code);
                      }}
                    />
                    <RowButton
                      label={t('action.delete')}
                      tone="danger"
                      onClick={() => {
                        setConfirm({
                          title: t('md.deleteRollCode'),
                          message: (
                            <>
                              <strong>{code.code}</strong> — {t('md.deleteRollCodeNote')}
                            </>
                          ),
                          confirmLabel: t('action.delete'),
                          onConfirm: () => {
                            remove.mutate(code.id);
                          },
                        });
                      }}
                    />
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {confirm !== null && (
        <ConfirmDialog
          request={confirm}
          onCancel={() => {
            setConfirm(null);
          }}
        />
      )}

      {editing !== null && (
        <RollCodeDialog
          code={editing === 'new' ? null : editing}
          families={families.data}
          colours={colours.data}
          onClose={() => {
            setEditing(null);
          }}
          onSaved={invalidate}
        />
      )}
    </div>
  );
}

interface Named {
  id: number;
  name: string;
}

function RollCodeDialog({
  code,
  families,
  colours,
  onClose,
  onSaved,
}: {
  code: RollGeneralCodeDto | null;
  families: Named[];
  colours: Named[];
  onClose: () => void;
  onSaved: () => void;
}): ReactElement {
  const { t } = useTranslation();
  const [familyId, setFamilyId] = useState(code?.recipeFamilyId ?? 0);
  const [colorId, setColorId] = useState(code?.colorId ?? 0);
  const [text, setText] = useState(code?.code ?? '');
  const [arabicName, setArabicName] = useState(code?.arabicName ?? '');
  const [error, setError] = useState<string | null>(null);
  const [isSaving, setIsSaving] = useState(false);

  async function save(): Promise<void> {
    setError(null);
    setIsSaving(true);
    try {
      const body = {
        recipeFamilyId: familyId,
        colorId,
        code: text,
        arabicName: arabicName.trim() === '' ? null : arabicName.trim(),
      };
      if (code === null) {
        await rollCodesApi.create(body);
      } else {
        await rollCodesApi.update(code.id, body);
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
      title={code === null ? t('md.addRollCode') : t('md.editRollCode')}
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
          <label className="field-label" htmlFor="pc-code">
            {t('md.rollCode')}
          </label>
          <input
            id="pc-code"
            className="field-input font-mono uppercase"
            value={text}
            maxLength={20}
            disabled={isSaving}
            onChange={(event) => {
              setText(event.target.value);
            }}
          />
        </div>

        <div className="grid gap-4 sm:grid-cols-2">
          <div className="mb-4">
            <label className="field-label" htmlFor="pc-product">
              {t('term.recipe')}
            </label>
            <select
              id="pc-product"
              className="field-input"
              value={familyId}
              disabled={isSaving}
              onChange={(event) => {
                setFamilyId(Number(event.target.value));
              }}
            >
              <option value={0}>{t('action.choose')}</option>
              {families.map((family) => (
                <option key={family.id} value={family.id}>
                  {family.name}
                </option>
              ))}
            </select>
          </div>

          <div className="mb-4">
            <label className="field-label" htmlFor="pc-colour">
              {t('term.colour')}
            </label>
            <select
              id="pc-colour"
              className="field-input"
              value={colorId}
              disabled={isSaving}
              onChange={(event) => {
                setColorId(Number(event.target.value));
              }}
            >
              <option value={0}>{t('action.choose')}</option>
              {colours.map((colour) => (
                <option key={colour.id} value={colour.id}>
                  {colour.name}
                </option>
              ))}
            </select>
          </div>
        </div>

        <div className="mb-4">
          <label className="field-label" htmlFor="pc-arabic">
            {t('md.arabicName')}{' '}
            <span className="font-normal text-ink-muted">(optional)</span>
          </label>
          <input
            id="pc-arabic"
            dir="rtl"
            lang="ar"
            className="field-input"
            maxLength={150}
            value={arabicName}
            disabled={isSaving}
            onChange={(event) => {
              setArabicName(event.target.value);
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

        <button type="submit" className="btn-primary" disabled={isSaving}>
          {isSaving ? t('common.saving') : t('common.save')}
        </button>
      </form>
    </Modal>
  );
}
