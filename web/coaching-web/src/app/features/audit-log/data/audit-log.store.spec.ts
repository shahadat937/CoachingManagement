import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed, fakeAsync, tick } from '@angular/core/testing';
import { AccessFacade } from '../../../core/access/access.facade';
import { AuthFacade } from '../../../core/auth/auth.facade';
import { AuthSession } from '../../../core/auth/auth.models';
import { AuditLogStore } from './audit-log.store';
import { AuditDetail, AuditPage, AuditRow, auditFiltersValid, emptyAuditFilters } from './audit-log.models';

describe('Audit log access and history', () => {
  let store: AuditLogStore;
  let http: HttpTestingController;
  let session: ReturnType<typeof signal<AuthSession | null>>;
  let permissions: ReturnType<typeof signal<string[]>>;
  const id = 'a1000000-0000-4000-8000-000000000001';
  const row: AuditRow = { id, service: 'students', module: 'students', entityType: 'Student', recordId: id, reference: 'ST-001', action: 'Update', occurredAt: '2026-12-06T06:00:00Z', actorId: id, actorName: 'Administrator', actorRole: 'Admin', correlationId: 'request-1' };
  const page = (items = [row], number = 1, totalCount = items.length): AuditPage => ({ items, totalCount, page: number, pageSize: 20, totalPages: Math.ceil(totalCount / 20) });
  const detail = (changes: AuditDetail['changes'] = [{ field: 'FullName', before: 'Old name', after: 'New name', redacted: false }]): AuditDetail => ({ ...row, changes });
  const list = () => http.expectOne((request) => request.url === '/api/audit-logs');
  const readDetail = () => http.expectOne('/api/audit-logs/' + id);
  beforeEach(() => {
    session = signal<AuthSession | null>({ accessToken: 'first-token', expiresAt: '2099-01-01', user: { id: 'first', email: 'first@test.local', fullName: 'First', role: 'Admin', baseRole: 'Admin' } });
    permissions = signal(['audit-log.view']);
    TestBed.configureTestingModule({ providers: [AuditLogStore, provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthFacade, useValue: { session } },
      { provide: AccessFacade, useValue: { permissions, currentSnapshot: () => ({ baseRole: session()?.user.baseRole }), can: (permission: string) => permissions().includes(permission) } },
    ] });
    store = TestBed.inject(AuditLogStore); http = TestBed.inject(HttpTestingController); TestBed.flushEffects();
  });
  afterEach(() => http.verify());

  it('requests only selected filters, trims searches, and resets pagination when filtering', () => {
    list().flush(page([row], 1, 40)); store.go(2); const second = list(); expect(second.request.params.get('page')).toBe('2'); second.flush(page([row], 2, 40));
    store.filters.set({ from: '2026-12-01', to: '2026-12-06', module: 'students', action: 'Update', search: '  ST-001  ', pageSize: 50 }); store.apply();
    const request = list(); expect(request.request.params.keys().sort()).toEqual(['action', 'from', 'module', 'page', 'pageSize', 'search', 'to']);
    expect(request.request.params.get('search')).toBe('ST-001'); expect(request.request.params.get('page')).toBe('1'); expect(request.request.params.get('pageSize')).toBe('50');
    expect(request.request.method).toBe('GET'); request.flush({ ...page(), pageSize: 50 });
    store.clear(); const cleared = list(); expect(cleared.request.params.keys().sort()).toEqual(['page', 'pageSize']); cleared.flush(page());
  });
  it('validates calendar dates and reversed ranges before sending a request', () => {
    list().flush(page()); store.filters.update((value) => ({ ...value, from: '2026-12-06', to: '2026-12-01' })); store.apply();
    expect(store.filterInvalid()).toBeTrue(); http.expectNone((request) => request.url === '/api/audit-logs');
    expect(auditFiltersValid({ ...emptyAuditFilters(), from: '2026-02-30' })).toBeFalse();
    expect(auditFiltersValid({ ...emptyAuditFilters(), from: '0001-01-02', to: '9999-12-30' })).toBeTrue();
  });
  it('hides retained history immediately on account or token changes and cancels late responses', () => {
    list().flush(page()); store.open(row); readDetail().flush(detail()); expect(store.detail()?.changes.length).toBe(1);
    store.refresh(); const pending = list(); session.update((value) => ({ ...value!, accessToken: 'different-token' }));
    expect(store.page()).toBeNull(); expect(store.detail()).toBeNull(); expect(store.selected()).toBeNull();
    TestBed.flushEffects(); expect(pending.cancelled).toBeTrue(); list().flush(page([])); expect(store.page()?.items.length).toBe(0);
  });
  it('clears sensitive details and stops requests when view access is revoked', () => {
    list().flush(page()); store.open(row); const pending = readDetail(); permissions.set([]);
    expect(store.page()).toBeNull(); expect(store.selected()).toBeNull(); TestBed.flushEffects(); expect(pending.cancelled).toBeTrue();
    store.open(row); store.refresh(); http.expectNone((request) => request.url.startsWith('/api/audit-logs')); expect(store.allowed()).toBeFalse();
  });
  it('fails closed for Student profiles even if a malformed grant reaches the browser', () => {
    list().flush(page()); session.update((value) => ({ ...value!, user: { ...value!.user, role: 'Student', baseRole: 'Student' } })); TestBed.flushEffects();
    expect(store.allowed()).toBeFalse(); store.refresh(); http.expectNone((request) => request.url.startsWith('/api/audit-logs'));
  });
  it('loads details only for visible record IDs and refuses mismatched detail responses', () => {
    list().flush(page()); store.open({ ...row, id: 'javascript:bad' }); http.expectNone((request) => request.url.includes('javascript'));
    store.open(row); readDetail().flush({ ...detail(), id: 'a1000000-0000-4000-8000-000000000002' }); expect(store.detail()).toBeNull(); expect(store.detailFailed()).toBeTrue();
    store.open(row); readDetail().flush(detail([{ field: 'PasswordHash', before: null, after: null, redacted: true }])); expect(store.detail()?.changes[0].redacted).toBeTrue();
    store.close(); expect(store.selected()).toBeNull(); expect(store.detail()).toBeNull();
  });
  it('discards older detail responses when another selection replaces them', () => {
    list().flush(page()); store.open(row); const older = readDetail(); store.open(row); const newer = readDetail();
    newer.flush(detail()); older.flush(detail([{ field: 'Old', before: null, after: 'stale', redacted: false }])); expect(store.detail()?.changes[0].field).toBe('FullName');
  });
  it('shows a retryable list failure and handles malformed responses without fabricated rows', () => {
    list().flush({}, { status: 503, statusText: 'Unavailable' }); expect(store.failed()).toBeTrue(); expect(store.page()).toBeNull();
    store.refresh(); list().flush({ items: null }); expect(store.failed()).toBeTrue(); store.refresh(); list().flush(page()); expect(store.failed()).toBeFalse();
  });
  it('clears all data and locks the viewer when the server denies a detail read', () => {
    list().flush(page()); store.open(row); readDetail().flush({}, { status: 403, statusText: 'Forbidden' });
    expect(store.allowed()).toBeFalse(); expect(store.page()).toBeNull(); expect(store.detail()).toBeNull(); store.refresh(); http.expectNone((request) => request.url.startsWith('/api/audit-logs'));
  });
  it('times out slow reads and allows retry', fakeAsync(() => {
    list().flush(page()); store.refresh(); const pending = list(); tick(15_001); expect(pending.cancelled).toBeTrue(); expect(store.failed()).toBeTrue(); expect(store.loading()).toBeFalse();
    store.refresh(); list().flush(page()); expect(store.page()?.items.length).toBe(1);
  }));
});
