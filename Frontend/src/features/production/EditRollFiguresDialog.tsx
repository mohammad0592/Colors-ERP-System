import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type ReactElement } from 'react';
import { Modal } from '../../components/ui/Modal';
import { useTranslation } from '../../hooks/useTranslation';
import { productionApi } from './api';
import { MeasureRollForm } from './MeasureRollDialog';
import { RollTestForm } from './RollTestDialog';

interface EditRollFiguresDialogProps {
  rollId: number;
  rollCode: string;
  onClose: () => void;
}

/**
 * A roll's figures, put right from Inventory by the administrator (specification sections
 * 19.62 and 19.63): its weight and length, and its roll test — the plate, the four
 * thicknesses, and the absorbency on an absorbent roll.
 *
 * The same two forms as Roll Production and Roll Tests, one tab each, so a roll is
 * corrected in one place without going to the extruder's screens. Each tab saves on its
 * own and the window stays open, so both can be put right in one go.
 *
 * The test can be changed while the roll waits for it or is available; a roll taken out of
 * the thermo unfinished keeps its test, as the thermo was fed on those figures, though its
 * weight may still be set.
 */
export function EditRollFiguresDialog({
  rollId,
  rollCode,
  onClose,
}: EditRollFiguresDialogProps): ReactElement {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [tab, setTab] = useState<'measure' | 'test'>('measure');
  const [saved, setSaved] = useState(false);

  const roll = useQuery({
    queryKey: ['roll', rollId],
    queryFn: () => productionApi.roll(rollId),
  });

  function refresh(): void {
    setSaved(true);
    void queryClient.invalidateQueries({ queryKey: ['produced-stock'] });
    void queryClient.invalidateQueries({ queryKey: ['rolls'] });
    void queryClient.invalidateQueries({ queryKey: ['roll', rollId] });
  }

  // A form closes its window when it has saved; here the window stays, so both tabs can
  // be done in one visit.
  const stay = (): void => undefined;

  return (
    <Modal title={`${t('stock.edit')} — ${rollCode}`} onClose={onClose}>
      {roll.isPending ? (
        <p className="text-ink-muted">{t('common.loading')}</p>
      ) : roll.isError ? (
        <p className="text-bad">{t('rolls.loadFailed')}</p>
      ) : (
        <>
          <div className="mb-4 flex gap-2">
            {(['measure', 'test'] as const).map((key) => (
              <button
                key={key}
                type="button"
                onClick={() => {
                  setTab(key);
                  setSaved(false);
                }}
                className={[
                  'min-h-9 flex-1 rounded-control border px-3 text-sm font-medium transition-colors',
                  tab === key
                    ? 'border-brand-600 bg-brand-50 text-brand-700'
                    : 'border-line text-ink-soft hover:border-brand-200 hover:bg-brand-50',
                ].join(' ')}
              >
                {key === 'measure' ? t('stock.measurements') : t('rolls.testTitle')}
              </button>
            ))}
          </div>

          {saved && (
            <p
              role="status"
              className="mb-4 rounded-control border border-s-4 border-ok/30 border-s-ok bg-ok-soft px-4 py-3 text-sm font-medium text-ok"
            >
              {t('stock.figuresSaved')}
            </p>
          )}

          {tab === 'measure' && (
            <MeasureRollForm
              key={`measure-${String(roll.dataUpdatedAt)}`}
              roll={roll.data}
              onClose={stay}
              onSaved={refresh}
            />
          )}

          {tab === 'test' &&
            (roll.data.status === 'NeedsTest' || roll.data.status === 'Available' ? (
              <RollTestForm
                key={`test-${String(roll.dataUpdatedAt)}`}
                roll={roll.data}
                isAbsorbent={roll.data.isAbsorbent}
                onClose={stay}
                onSaved={refresh}
              />
            ) : (
              <p className="text-sm text-ink-muted">{t('stock.testLocked')}</p>
            ))}
        </>
      )}
    </Modal>
  );
}
