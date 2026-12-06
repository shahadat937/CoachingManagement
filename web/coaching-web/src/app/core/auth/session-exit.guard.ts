import { inject } from '@angular/core';
import { AuthFacade } from './auth.facade';

/** A signed-out or revoked session must always be able to reach sign-in. */
export function allowSessionExit(component: { canLeavePage(): boolean }): boolean {
  return inject(AuthFacade).session() === null || component.canLeavePage();
}
