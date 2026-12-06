import { inject } from '@angular/core';
import { CanActivateChildFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AccessFacade } from './access.facade';
import { AuthFacade } from '../auth/auth.facade';

/** Recheck grants on child navigation, including transitions within a loaded module. */
export const accessRefreshGuard: CanActivateChildFn = (route) => {
  const access = inject(AccessFacade), auth = inject(AuthFacade), router = inject(Router);
  if (!auth.isAuthenticated()) return router.createUrlTree(['/login']);
  const protectedRoute = route.pathFromRoot.slice().reverse().find((entry) => entry.data['permission']);
  const permission = protectedRoute?.data['permission'] as string | string[] | undefined;
  const requiredBase = protectedRoute?.data['baseRole'] as string | undefined;
  const denied = () => {
    if (!auth.isAuthenticated()) return router.createUrlTree(['/login']);
    const home = access.currentSnapshot()?.baseRole === 'Student' && access.can('student-portal.view')
      && permission !== 'student-portal.view' ? '/portal' : '/dashboard';
    return router.createUrlTree([home], { queryParams: { notice: 'access-restricted' } });
  };
  return access.refresh().pipe(
    map((snapshot) => (!permission || access.can(permission)) && (!requiredBase || snapshot.baseRole === requiredBase) ? true : denied()),
    catchError(() => of(permission ? denied() : auth.isAuthenticated() ? true : router.createUrlTree(['/login']))),
  );
};
