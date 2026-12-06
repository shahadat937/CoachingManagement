import { CanDeactivateFn } from '@angular/router';
import { allowSessionExit } from '../../core/auth/session-exit.guard';
export const ledgerUnsavedGuard: CanDeactivateFn<{ canLeavePage(): boolean }> = (component, route) => allowSessionExit(component, [String(route.data['permission'] ?? '').replace(/\.view$/, '')]);
