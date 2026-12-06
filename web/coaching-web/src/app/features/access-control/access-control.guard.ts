import { CanDeactivateFn } from '@angular/router';
import { allowSessionExit } from '../../core/auth/session-exit.guard';
import type { AccessControlPageComponent } from './pages/access-control-page.component';

export const accessControlUnsavedGuard: CanDeactivateFn<AccessControlPageComponent> = (component) => allowSessionExit(component);
