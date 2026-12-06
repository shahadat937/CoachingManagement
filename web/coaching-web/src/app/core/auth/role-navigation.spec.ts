import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { AuthFacade } from './auth.facade';
import { homeGuard } from './home.guard';
import { roleGuard } from './role.guard';

describe('Role-specific navigation', () => {
  let role: ReturnType<typeof signal<string>>;
  let router: Router;
  beforeEach(() => {
    role = signal('Student');
    TestBed.configureTestingModule({ providers: [provideRouter([]), { provide: AuthFacade, useValue: {
      session: () => ({ user: { role: role() } }), isAuthenticated: () => true,
    } }] });
    router = TestBed.inject(Router);
  });

  it('sends Students to their personal portal rather than the management dashboard', () => {
    const result = TestBed.runInInjectionContext(() => homeGuard({ queryParams: {} } as ActivatedRouteSnapshot, {} as RouterStateSnapshot));
    expect(router.serializeUrl(result as UrlTree)).toBe('/portal');
  });

  it('keeps the dashboard available for office staff and existing teaching roles', () => {
    for (const value of ['Staff', 'Teacher', 'Admin', 'Accountant']) {
      role.set(value);
      expect(TestBed.runInInjectionContext(() => homeGuard({ queryParams: {} } as ActivatedRouteSnapshot, {} as RouterStateSnapshot))).toBeTrue();
    }
  });

  it('denies Student access to management routes and returns to the owner portal', () => {
    const result = TestBed.runInInjectionContext(() => roleGuard({ data: { roles: ['Admin', 'Teacher', 'Staff'] } } as unknown as ActivatedRouteSnapshot, {} as RouterStateSnapshot));
    expect(router.serializeUrl(result as UrlTree)).toBe('/portal?notice=access-restricted');
  });

  it('allows Staff fee operations while denying payroll and organization ledger routes', () => {
    role.set('Staff');
    expect(TestBed.runInInjectionContext(() => roleGuard({ data: { roles: ['Admin', 'Accountant', 'Staff'] } } as unknown as ActivatedRouteSnapshot, {} as RouterStateSnapshot))).toBeTrue();
    const result = TestBed.runInInjectionContext(() => roleGuard({ data: { roles: ['Admin', 'Accountant'] } } as unknown as ActivatedRouteSnapshot, {} as RouterStateSnapshot));
    expect(router.serializeUrl(result as UrlTree)).toBe('/dashboard?notice=access-restricted');
  });
});
