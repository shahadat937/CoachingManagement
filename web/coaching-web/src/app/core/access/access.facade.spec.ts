import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthFacade } from '../auth/auth.facade';
import { AuthSession } from '../auth/auth.models';
import { AccessFacade } from './access.facade';

describe('Current feature permissions', () => {
  let access: AccessFacade;
  let http: HttpTestingController;
  let session: ReturnType<typeof signal<AuthSession | null>>;
  const user = (id: string, role = 'Staff'): AuthSession => ({ accessToken: id + '-token', expiresAt: '2099-01-01', user: { id, email: id + '@example.local', fullName: id, role } });
  beforeEach(() => {
    session = signal<AuthSession | null>(user('office'));
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), { provide: AuthFacade, useValue: { session } }] });
    access = TestBed.inject(AccessFacade); http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  it('fails closed until Identity returns a valid effective grant set', () => {
    expect(access.can('students.view')).toBeFalse();
    access.refresh().subscribe();
    http.expectOne('/api/access/me').flush({ role: 'Staff', baseRole: 'Staff', permissions: ['students.view'] });
    expect(access.can('students.view')).toBeTrue(); expect(access.can('students.edit')).toBeFalse();
  });
  it('deduplicates concurrent permission requests and replaces revoked grants', () => {
    access.refresh().subscribe(); access.refresh().subscribe();
    http.expectOne('/api/access/me').flush({ role: 'Staff', baseRole: 'Staff', permissions: ['students.view', 'students.edit'] });
    access.refresh().subscribe();
    http.expectOne('/api/access/me').flush({ role: 'Staff', baseRole: 'Staff', permissions: ['students.view'] });
    expect(access.can('students.view')).toBeTrue(); expect(access.can('students.edit')).toBeFalse();
  });
  it('does not reuse grants from another account or accept its delayed response', () => {
    access.refresh().subscribe(); const old = http.expectOne('/api/access/me');
    session.set(user('learner', 'Student'));
    expect(access.can('students.view')).toBeFalse();
    access.refresh().subscribe();
    http.expectOne('/api/access/me').flush({ role: 'Student', baseRole: 'Student', permissions: ['student-portal.view'] });
    old.flush({ role: 'Staff', baseRole: 'Staff', permissions: ['students.view'] });
    expect(access.can('student-portal.view')).toBeTrue(); expect(access.can('students.view')).toBeFalse();
    session.set(null); expect(access.can('student-portal.view')).toBeFalse();
  });
  it('clears previous permissions when the permission service is unavailable', () => {
    access.refresh().subscribe(); http.expectOne('/api/access/me').flush({ role: 'Staff', baseRole: 'Staff', permissions: ['students.view'] });
    access.refresh().subscribe({ error: () => undefined });
    http.expectOne('/api/access/me').flush({}, { status: 503, statusText: 'Unavailable' });
    expect(access.can('students.view')).toBeFalse(); expect(access.failed()).toBeTrue();
  });
  it('rejects malformed permissions instead of retaining an earlier grant', () => {
    access.refresh().subscribe({ error: () => undefined });
    http.expectOne('/api/access/me').flush({ role: 'Staff', baseRole: 'Staff', permissions: ['students.view', 1] });
    expect(access.can('students.view')).toBeFalse(); expect(access.failed()).toBeTrue();
  });
});
