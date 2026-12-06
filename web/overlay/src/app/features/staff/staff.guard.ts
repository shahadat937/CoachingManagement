import { CanDeactivateFn } from '@angular/router';
import type { StaffPageComponent } from './pages/staff-page.component';
import { allowSessionExit } from '../../core/auth/session-exit.guard';

export const staffUnsavedGuard: CanDeactivateFn<StaffPageComponent> = (component) => allowSessionExit(component, ['employees', 'payroll']);
