import { CanDeactivateFn } from '@angular/router';
import type { UsersPageComponent } from './pages/users-page.component';
import { allowSessionExit } from '../../core/auth/session-exit.guard';
export const usersUnsavedGuard: CanDeactivateFn<UsersPageComponent> = (component) => allowSessionExit(component, ['user-accounts']);
