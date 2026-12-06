import { inject } from '@angular/core';
import { AuthFacade } from './auth.facade';
import { AccessFacade } from '../access/access.facade';
import { I18nService } from '../i18n/i18n.service';

/** A signed-out or revoked session must always be able to reach sign-in. */
export function allowSessionExit(component: { canLeavePage(): boolean }, features?: readonly string[]): boolean {
  if (inject(AuthFacade).session() === null || component.canLeavePage()) return true;
  if (!features?.length) return false;
  const access = inject(AccessFacade);
  const editor = component as unknown as Record<string, unknown>;
  const pending = ['busy', 'saving', 'savingOpening', 'uncertain', 'openingUncertain', 'prepareUncertain', 'paymentUncertain', 'voidUncertain', 'scheduleUncertain']
    .some((key) => typeof editor[key] === 'function' && (editor[key] as () => boolean)());
  const hasRestrictedWrites = features.some((feature) => (feature === 'ledger' ? ['edit'] : ['create', 'edit', 'status']).some((action) => !access.can(feature + '.' + action)));
  if (!pending && hasRestrictedWrites && (access.currentSnapshot() !== null || access.failed())) {
    return window.confirm(inject(I18nService).t('accessControl.confirmDiscard'));
  }
  return false;
}
