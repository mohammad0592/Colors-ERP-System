import {
  useEffect,
  useRef,
  useState,
  type KeyboardEvent as ReactKeyboardEvent,
  type ReactElement,
} from 'react';
import { createPortal } from 'react-dom';
import { Link } from 'react-router-dom';
import { Icon } from './Icon';

export interface RowAction {
  label: string;
  /** A page to go to, or something to do here. */
  to?: string;
  onSelect?: () => void;
  /** Takes something out of the store. Red, and last. */
  danger?: boolean;
}

const WIDTH = 208;

/**
 * What else can be done with a row (specification section 19.79). The thing done most has a
 * button of its own; three or four on every row are a wall of buttons, and push the figures
 * off the side of a tablet.
 *
 * Drawn over the page rather than in the row, where a table that scrolls would cut it off.
 */
export function RowMenu({
  label,
  actions,
}: {
  /** Whose actions they are, for a screen reader: every row has the same three dots. */
  label: string;
  actions: RowAction[];
}): ReactElement | null {
  const button = useRef<HTMLButtonElement>(null);
  const menu = useRef<HTMLDivElement>(null);
  const [place, setPlace] = useState<{ top: number; left: number } | null>(null);
  const isOpen = place !== null;

  useEffect(() => {
    if (!isOpen) {
      return;
    }
    menu.current
      ?.querySelector<HTMLElement>('[role=menuitem]')
      ?.focus({ preventScroll: true });

    function close(): void {
      setPlace(null);
    }
    function onPress(event: PointerEvent): void {
      const target = event.target as Node;
      if (
        menu.current?.contains(target) !== true &&
        button.current?.contains(target) !== true
      ) {
        close();
      }
    }
    // It is placed beside the button once, so it goes when the button moves.
    window.addEventListener('scroll', close, true);
    window.addEventListener('resize', close);
    document.addEventListener('pointerdown', onPress);
    return () => {
      window.removeEventListener('scroll', close, true);
      window.removeEventListener('resize', close);
      document.removeEventListener('pointerdown', onPress);
    };
  }, [isOpen]);

  if (actions.length === 0) {
    return null;
  }

  function toggle(): void {
    const at = button.current?.getBoundingClientRect();
    if (isOpen || at === undefined) {
      setPlace(null);
      return;
    }
    const height = actions.length * 44 + 10;
    const below = at.bottom + 4;
    const rtl = document.documentElement.dir === 'rtl';
    const left = rtl ? at.left : at.right - WIDTH;
    setPlace({
      top: below + height > window.innerHeight ? at.top - height - 4 : below,
      left: Math.max(8, Math.min(left, window.innerWidth - WIDTH - 8)),
    });
  }

  function onKeyDown(event: ReactKeyboardEvent): void {
    const items = [
      ...(menu.current?.querySelectorAll<HTMLElement>('[role=menuitem]') ?? []),
    ];
    const at = items.indexOf(document.activeElement as HTMLElement);
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      const step = event.key === 'ArrowDown' ? 1 : -1;
      items[(at + step + items.length) % items.length]?.focus();
    } else if (event.key === 'Escape' || event.key === 'Tab') {
      // Kept to itself: Escape would otherwise close the side panel under it as well.
      event.preventDefault();
      event.stopPropagation();
      setPlace(null);
      button.current?.focus();
    }
  }

  const item = (danger: boolean): string =>
    `flex min-h-touch w-full items-center px-4 text-start text-sm font-medium focus:outline-none ${
      danger
        ? 'text-bad-ink hover:bg-bad-soft focus:bg-bad-soft'
        : 'text-ink hover:bg-canvas focus:bg-canvas'
    }`;

  return (
    <>
      <button
        ref={button}
        type="button"
        aria-haspopup="menu"
        aria-expanded={isOpen}
        aria-label={label}
        className="grid size-9 shrink-0 place-items-center rounded-control text-ink-soft hover:bg-line/70 hover:text-ink aria-expanded:bg-line/70"
        onClick={toggle}
      >
        <svg
          viewBox="0 0 24 24"
          fill="currentColor"
          className="size-5"
          aria-hidden="true"
        >
          <circle cx="5" cy="12" r="1.8" />
          <circle cx="12" cy="12" r="1.8" />
          <circle cx="19" cy="12" r="1.8" />
        </svg>
      </button>
      {place !== null &&
        createPortal(
          <div
            ref={menu}
            role="menu"
            tabIndex={-1}
            aria-label={label}
            style={{ ...place, width: WIDTH }}
            className="fixed z-50 overflow-hidden rounded-control border border-line bg-surface py-1 shadow-raised"
            onKeyDown={onKeyDown}
          >
            {actions.map((action) =>
              action.to === undefined ? (
                <button
                  key={action.label}
                  type="button"
                  role="menuitem"
                  className={item(action.danger ?? false)}
                  onClick={() => {
                    setPlace(null);
                    action.onSelect?.();
                  }}
                >
                  {action.label}
                </button>
              ) : (
                <Link
                  key={action.label}
                  to={action.to}
                  role="menuitem"
                  className={item(false)}
                >
                  {action.label}
                </Link>
              ),
            )}
          </div>,
          document.body,
        )}
    </>
  );
}

/** The one thing done most with a row. */
export function RowButton({
  label,
  name,
  icon,
  onClick,
}: {
  label: string;
  /** Which row's, for a screen reader. */
  name?: string;
  icon?: string;
  onClick: () => void;
}): ReactElement {
  return (
    <button
      type="button"
      aria-label={name}
      className="inline-flex min-h-9 items-center gap-1.5 rounded-control border border-line bg-surface px-3 text-sm font-medium whitespace-nowrap text-ink-soft transition-colors hover:border-brand-200 hover:bg-brand-50 hover:text-brand-700"
      onClick={onClick}
    >
      {icon !== undefined && <Icon name={icon} className="size-4" />}
      {label}
    </button>
  );
}
