import type { ReactElement, ReactNode } from 'react';

export type Tone = 'ok' | 'info' | 'warn' | 'bad' | 'neutral';

const TONES: Record<Tone, string> = {
  ok: 'bg-ok-soft text-ok-ink',
  info: 'bg-brand-100 text-brand-800',
  warn: 'bg-warn-soft text-warn-ink',
  bad: 'bg-bad-soft text-bad-ink',
  neutral: 'bg-line text-ink-soft',
};

/** What state something is in. The word says it; the colour only helps to find it. */
export function StatusBadge({
  tone,
  children,
}: {
  tone: Tone;
  children: ReactNode;
}): ReactElement {
  return (
    <span
      className={`inline-block rounded-full px-2.5 py-0.5 text-xs font-semibold whitespace-nowrap ${TONES[tone]}`}
    >
      {children}
    </span>
  );
}
