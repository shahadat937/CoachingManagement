import { accessRefreshGuard } from '../access/access-refresh.guard';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';
import { AuthFacade } from './auth.facade';
import { AccessFacade } from '../access/access.facade';
import { createAccessStub } from '../access/access.testing';
import { homeGuard } from './home.guard';
import { roleGuard } from './role.guard';

describe('Dynamic feature navigation', () => {
  let role: ReturnType<typeof signal<string>>;
  let access: ReturnType<typeof createAccessStub>;
  let router: Router;
  beforeEach(() => {
    role = signal('Student'); access = createAccessStub(role);
    TestBed.configureTestingModule({ providers: [provideRouter([]), { provide: AccessFacade, useValue: access }, { provide: AuthFacade, useValue: {
      session: () => ({ user: { role: role() } }), isAuthenticated: () => true,
    } }] });
    router = TestBed.inject(Router);
  });
  function activate(permission: string | string[], baseRole?: string) {
    const result = TestBed.runInInjectionContext(() => roleGuard({ data: { permission, baseRole } } as unknown as ActivatedRouteSnapshot, {} as RouterStateSnapshot));
    return firstValueFrom(result as Observable<boolean | UrlTree>);
  }
  it('opens the own-record portal for Student base roles with portal access', async () => {
    const result = TestBed.runInInjectionContext(() => homeGuard({ queryParams: {} } as ActivatedRouteSnapshot, {} as RouterStateSnapshot));
    expect(router.serializeUrl(await firstValueFrom(result as Observable<UrlTree>))).toBe('/portal');
  });
  it('keeps a neutral dashboard reachable when Student portal access is disabled', async () => {
    access.overrides.set([]);
    const result = TestBed.runInInjectionContext(() => homeGuard({ queryParams: {} } as ActivatedRouteSnapshot, {} as RouterStateSnapshot));
    expect(await firstValueFrom(result as Observable<boolean>)).toBeTrue();
    expect(router.serializeUrl(await activate('student-portal.view', 'Student') as UrlTree)).toBe('/dashboard?notice=access-restricted');
  });
  it('allows a custom role by effective permission rather than its role name', async () => {
    role.set('Reception Assistant'); access.overrides.set(['students.view']);
    expect(await activate('students.view')).toBeTrue();
    expect(router.serializeUrl(await activate('exams.view') as UrlTree)).toBe('/dashboard?notice=access-restricted');
  });
  it('removes route access when the current grant set changes', async () => {
    role.set('Staff'); access.overrides.set(['fee-collections.view']);
    expect(await activate('fee-collections.view')).toBeTrue(); access.overrides.set([]);
    expect(router.serializeUrl(await activate('fee-collections.view') as UrlTree)).toBe('/dashboard?notice=access-restricted');
  });
  it('does not grant an administrator the student ownership portal', async () => {
    role.set('Admin');
    expect(router.serializeUrl(await activate('student-portal.view', 'Student') as UrlTree)).toBe('/dashboard?notice=access-restricted');
  });
  it('allows the shared staff route with a payroll-only permission', async () => {
    role.set('Payroll Reader'); access.overrides.set(['payroll.view']);
    expect(await activate(['employees.view', 'payroll.view'])).toBeTrue();
    expect(router.serializeUrl(await activate('user-accounts.view') as UrlTree)).toBe('/dashboard?notice=access-restricted');
  });
  it('rechecks the inherited permission when moving between already-loaded module children', async () => {
    role.set('Staff'); access.overrides.set([]);
    const route = { pathFromRoot: [{ data: {} }, { data: { permission: 'student-attendance.view' } }, { data: {} }] } as unknown as ActivatedRouteSnapshot;
    const result = TestBed.runInInjectionContext(() => accessRefreshGuard(route, {} as RouterStateSnapshot));
    expect(router.serializeUrl(await firstValueFrom(result as Observable<UrlTree>))).toBe('/dashboard?notice=access-restricted');
  });

});
