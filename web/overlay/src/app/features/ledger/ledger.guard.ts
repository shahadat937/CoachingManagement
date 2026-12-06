import { CanDeactivateFn } from '@angular/router';
import { allowSessionExit } from '../../core/auth/session-exit.guard';
export const ledgerUnsavedGuard: CanDeactivateFn<{ canLeavePage(): boolean }> = (component) => allowSessionExit(component);
