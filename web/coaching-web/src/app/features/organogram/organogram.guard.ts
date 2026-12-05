import { CanDeactivateFn } from '@angular/router';
import type { OrganogramPageComponent } from './pages/organogram-page.component';

export const organogramUnsavedGuard: CanDeactivateFn<OrganogramPageComponent> = (component) => component.canLeavePage();
