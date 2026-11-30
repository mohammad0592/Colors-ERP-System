import { useEffect, type ReactElement, type ReactNode } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { Icon } from './Icon';

interface ModalProps {
  title: string;
  onClose: () => void;
  children: ReactNode;
  /** Room for a table of several columns, which the usual width would wrap. */
  wide?: boolean;
}

/** A centred dialog over a dimmed page. Closes on Escape or the backdrop. */
export function Modal({
  title,
  onClose,
  children,
  wide = false,
}: ModalProps): ReactElement {
  const { t } = useTranslation();
  useEffect(() => {
    function onKeyDown(event: KeyboardEvent): void {
      if (event.key === 'Escape') {
        onClose();
      }
    }

    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('keydown', onKeyDown);
    };
  }, [onClose]);

  return (
    <div className="fixed inset-0 z-50 grid place-items-center p-4">
      <button
        type="button"
        aria-label={t('common.close')}
        onClick={onClose}
        className="absolute inset-0 cursor-default bg-ink/50"
      />
      <div
        role="dialog"
        aria-modal="true"
        aria-label={title}
        className={[
          'relative max-h-[90dvh] w-full overflow-y-auto rounded-card bg-surface p-6 shadow-raised',
          wide ? 'max-w-4xl' : 'max-w-lg',
        ].join(' ')}
      >
        <div className="mb-5 flex items-center justify-between gap-4">
          <h2 className="text-lg font-bold text-ink">{title}</h2>
          <button
            type="button"
            aria-label={t('common.close')}
            onClick={onClose}
            className="grid size-touch place-items-center rounded-control text-ink-muted transition-colors hover:bg-canvas hover:text-ink"
          >
            <Icon name="close" />
          </button>
        </div>
        {children}
      </div>
    </div>
  );
}
