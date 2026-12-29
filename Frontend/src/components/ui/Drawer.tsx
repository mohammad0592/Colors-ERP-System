import { useEffect, useRef, type ReactElement, type ReactNode } from 'react';
import { useTranslation } from '../../hooks/useTranslation';
import { Icon } from './Icon';

/**
 * A panel from the side of the page, about one row of the list (specification section 19.79).
 *
 * The list stays behind it where it was, so closing it carries on from the same row. Opened
 * under the list instead, it is off the bottom of the screen and looks as if nothing happened.
 */
export function Drawer({
  title,
  subtitle,
  onClose,
  children,
}: {
  title: string;
  subtitle?: ReactNode;
  onClose: () => void;
  children: ReactNode;
}): ReactElement {
  const { t } = useTranslation();
  const panel = useRef<HTMLDivElement>(null);

  // Goes back to the row it was opened from.
  useEffect(() => {
    const before = document.activeElement;
    panel.current?.focus();
    const { overflow } = document.body.style;
    document.body.style.overflow = 'hidden';
    return () => {
      document.body.style.overflow = overflow;
      if (before instanceof HTMLElement) {
        before.focus();
      }
    };
  }, []);

  useEffect(() => {
    function onKeyDown(event: KeyboardEvent): void {
      // A question asked over the panel is closed first, by itself.
      const open = document.querySelectorAll('[role=dialog]');
      if (event.key === 'Escape' && open[open.length - 1] === panel.current) {
        onClose();
      }
    }
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('keydown', onKeyDown);
    };
  }, [onClose]);

  return (
    <div className="fixed inset-0 z-40">
      <button
        type="button"
        tabIndex={-1}
        aria-hidden="true"
        onClick={onClose}
        className="absolute inset-0 cursor-default bg-ink/50"
      />
      <div
        ref={panel}
        role="dialog"
        aria-modal="true"
        aria-label={title}
        tabIndex={-1}
        className="absolute inset-y-0 end-0 flex w-full max-w-2xl flex-col bg-canvas shadow-raised focus:outline-none"
      >
        <div className="flex items-start justify-between gap-4 border-b border-line bg-surface px-4 py-4 sm:px-6">
          <div className="min-w-0">
            <h2 className="text-xl font-bold text-ink">{title}</h2>
            {subtitle !== undefined && (
              <div className="mt-0.5 text-sm text-ink-soft">{subtitle}</div>
            )}
          </div>
          <button
            type="button"
            aria-label={t('common.close')}
            onClick={onClose}
            className="grid size-touch shrink-0 place-items-center rounded-control text-ink-soft hover:bg-canvas hover:text-ink"
          >
            <Icon name="close" />
          </button>
        </div>
        <div className="grow overflow-y-auto p-4 sm:p-6">{children}</div>
      </div>
    </div>
  );
}
