import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AuthFacade } from './auth.facade';
import { AccessFacade } from '../access/access.facade';

export const roleGuard: CanActivateFn = (route) => {
  const auth = inject(AuthFacade), access = inject(AccessFacade), router = inject(Router);
  if (!auth.isAuthenticated()) return router.createUrlTree(['/login']);
  return access.ensureLoaded().pipe(
    map((loaded) => {
      const snapshot = access.currentSnapshot();
      if (!loaded || !snapshot) return router.createUrlTree(['/dashboard'], { queryParams: { notice: 'access-restricted' } });
      const permission = route.data['permission'] as string | string[] | undefined;
      const baseRole = route.data['baseRole'] as string | undefined;
      if ((!permission || access.can(permission)) && (!baseRole || snapshot.baseRole === baseRole)) return true;
      const home = snapshot.baseRole === 'Student' && access.can('student-portal.view') && permission !== 'student-portal.view' ? '/portal' : '/dashboard';
      return router.createUrlTree([home], { queryParams: { notice: 'access-restricted' } });
    }),
    catchError(() => of(router.createUrlTree(['/dashboard'], { queryParams: { notice: 'access-restricted' } }))),
  );
};
