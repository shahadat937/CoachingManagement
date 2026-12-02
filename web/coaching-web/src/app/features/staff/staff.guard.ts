import { CanDeactivateFn } from '@angular/router';
import type { StaffPageComponent } from './pages/staff-page.component';

export const staffUnsavedGuard: CanDeactivateFn<StaffPageComponent> = (component) => component.canLeavePage();
