import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SystemAccessApi } from './system-access.api';

describe('SystemAccessApi', () => {
  let api: SystemAccessApi;
  let http: HttpTestingController;
  beforeEach(() => { TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] }); api = TestBed.inject(SystemAccessApi); http = TestBed.inject(HttpTestingController); });
  afterEach(() => http.verify());
  it('keeps server role and active-state filters on the admin account list', () => {
    api.list({ search: 'Student', role: 'Student', isActive: false }).subscribe();
    const request = http.expectOne((item) => item.url === '/api/users');
    expect(request.request.params.get('search')).toBe('Student'); expect(request.request.params.get('role')).toBe('Student'); expect(request.request.params.get('isActive')).toBe('false'); request.flush([]);
  });
  it('asks Identity for eligible profile references without sending a chosen student target', () => {
    api.profiles('Student', 'ST-0001').subscribe();
    const request = http.expectOne((item) => item.url === '/api/users/profiles');
    expect(request.request.params.keys().sort()).toEqual(['role', 'search']); request.flush([]);
  });
});
