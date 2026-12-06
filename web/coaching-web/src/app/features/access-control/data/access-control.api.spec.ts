import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AccessControlApi } from './access-control.api';

describe('AccessControlApi', () => {
  let api: AccessControlApi;
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(AccessControlApi); http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());
  it('loads the server feature catalog and role definitions', () => {
    api.directory().subscribe((directory) => expect(directory.roles[0].name).toBe('Receptionist'));
    const request = http.expectOne('/api/access/roles');
    expect(request.request.method).toBe('GET');
    request.flush({ features: [], roles: [{ name: 'Receptionist' }] });
  });
  it('creates custom roles without client-supplied administrator or user identity', () => {
    const body = { name: 'Receptionist', baseRole: 'Guardian' as const, permissions: ['students.view'] };
    api.create(body).subscribe();
    const request = http.expectOne('/api/access/roles');
    expect(request.request.method).toBe('POST'); expect(request.request.body).toEqual(body);
    request.flush({ name: 'Receptionist' });
  });
  it('sends the selected role revision when saving permissions or status', () => {
    const body = { revision: 4, permissions: ['students.view', 'students.create'], isActive: false };
    api.update('Office-Team', body).subscribe();
    const request = http.expectOne('/api/access/roles/Office-Team');
    expect(request.request.method).toBe('PUT'); expect(request.request.body).toEqual(body);
    request.flush({ name: 'Office-Team' });
  });
});
