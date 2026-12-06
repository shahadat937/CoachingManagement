import { CanDeactivateFn } from '@angular/router';
import type { FinancePageComponent } from './pages/finance-page.component';
import { allowSessionExit } from '../../core/auth/session-exit.guard';

export const financeUnsavedGuard: CanDeactivateFn<FinancePageComponent> = (component) => allowSessionExit(component, ['fee-collections']);
