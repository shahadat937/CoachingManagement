import { CanDeactivateFn } from '@angular/router';
import type { OrganogramPageComponent } from './pages/organogram-page.component';
import { allowSessionExit } from '../../core/auth/session-exit.guard';

export const organogramUnsavedGuard: CanDeactivateFn<OrganogramPageComponent> = (component) => allowSessionExit(component, ['organogram']);
