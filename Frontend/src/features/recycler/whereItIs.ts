import type { useTranslation } from '../../hooks/useTranslation';
import type { RecycledContainerDto } from './api';

/** Where a container is when nothing of it is in the store (section 19.82). */
export function whereItIs(
  container: RecycledContainerDto,
  t: ReturnType<typeof useTranslation>['t'],
): string {
  if (container.relabelledAs !== null) {
    return `${t('recycler.nowLabelled')} ${container.relabelledAs}`;
  }
  return container.outOnTicket === null
    ? t('recycler.empty')
    : `${t('recycler.outOnTicket')} ${String(container.outOnTicket)}`;
}
