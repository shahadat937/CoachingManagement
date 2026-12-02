import { CanDeactivateFn } from '@angular/router';
import type { FinancePageComponent } from './pages/finance-page.component';

export const financeUnsavedGuard: CanDeactivateFn<FinancePageComponent> = (component) => component.canLeavePage();
