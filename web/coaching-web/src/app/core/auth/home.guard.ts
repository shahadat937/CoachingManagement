import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AccessFacade } from '../access/access.facade';

/** A neutral dashboard remains reachable when a role has no assigned feature. */
export const homeGuard: CanActivateFn = (route) => {
  const access = inject(AccessFacade), router = inject(Router);
  return access.ensureLoaded().pipe(
    map(() => access.currentSnapshot()?.baseRole === 'Student' && access.can('student-portal.view')
      ? router.createUrlTree(['/portal'], { queryParams: route.queryParams }) : true),
    catchError(() => of(true)),
  );
};
