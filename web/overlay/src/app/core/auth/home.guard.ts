import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthFacade } from './auth.facade';

/** Student sessions land in their own portal instead of the management dashboard. */
export const homeGuard: CanActivateFn = (route) => {
  const auth = inject(AuthFacade);
  return auth.session()?.user.role === 'Student'
    ? inject(Router).createUrlTree(['/portal'], { queryParams: route.queryParams })
    : true;
};
