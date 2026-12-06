import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthFacade } from '../auth/auth.facade';
import { AuthSession } from '../auth/auth.models';
import { AccessFacade } from '../access/access.facade';
import { NotificationsFacade } from './notifications.facade';
import { AppNotification, NotificationPage, notificationTarget } from './notifications.models';

describe('Personal notification state', () => {
  let facade: NotificationsFacade;
  let http: HttpTestingController;
  let session: ReturnType<typeof signal<AuthSession | null>>;
  let permissions: ReturnType<typeof signal<string[]>>;
  const id = 'a1000000-0000-4000-8000-000000000001';
  const row: AppNotification = { id, kind: 'student.created', reference: 'ST-001', createdAt: '2026-12-06T06:00:00Z', isRead: false, readAt: null, targetType: 'student', targetId: id };
  const page = (items = [row], size = 5, number = 1): NotificationPage => ({ items, totalCount: items.length, page: number, pageSize: size, totalPages: 1, unreadCount: 1, snapshot: 'server-cutoff-1' });
  const countRequest = () => http.expectOne('/api/notifications/unread-count');
  const listRequest = (size = 5) => http.expectOne((request) => request.url === '/api/notifications' && request.params.get('pageSize') === String(size));

  beforeEach(() => {
    session = signal<AuthSession | null>({ accessToken: 'first-token', expiresAt: '2099-01-01', user: { id: 'first', email: 'first@test.local', fullName: 'First', role: 'CustomStaff', baseRole: 'Staff' } });
    permissions = signal(['students.view']);
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(),
      { provide: AuthFacade, useValue: { session } },
      { provide: AccessFacade, useValue: { permissions, currentSnapshot: () => ({ baseRole: session()?.user.baseRole }), can: (permission: string | readonly string[]) => typeof permission === 'string' ? permissions().includes(permission) : permission.some((value) => permissions().includes(value)) } },
    ] });
    facade = TestBed.inject(NotificationsFacade); http = TestBed.inject(HttpTestingController);
    TestBed.flushEffects(); countRequest().flush({ unreadCount: 0 });
  });
  afterEach(() => http.verify());

  it('keeps unread state unknown on failure instead of displaying a fabricated count', () => {
    facade.refreshCount(); countRequest().flush({ unreadCount: 3 }); expect(facade.unreadCount()).toBe(3);
    facade.refreshCount(); countRequest().flush({}, { status: 503, statusText: 'Unavailable' });
    expect(facade.unreadCount()).toBeNull(); expect(facade.countFailed()).toBeTrue();
  });

  it('hides the previous inbox synchronously and cancels delayed requests on account changes', () => {
    facade.loadRecent(); listRequest().flush(page()); expect(facade.recent()?.items).toEqual([row]);
    facade.refreshCount(); const old = countRequest();
    session.update((value) => ({ ...value!, accessToken: 'other-token', user: { ...value!.user, id: 'other' } }));
    expect(facade.recent()).toBeNull(); expect(facade.unreadCount()).toBeNull();
    TestBed.flushEffects(); expect(old.cancelled).toBeTrue(); countRequest().flush({ unreadCount: 2 });
    expect(facade.unreadCount()).toBe(2); expect(facade.recent()).toBeNull();
    session.set(null); expect(facade.unreadCount()).toBeNull(); TestBed.flushEffects();
  });

  it('removes retained rows on permission revocation and refuses to mutate a retained item', () => {
    facade.loadRecent(); listRequest().flush(page()); permissions.set([]);
    expect(facade.recent()).toBeNull(); let result = true;
    facade.setRead(row, true).subscribe((value) => result = value);
    expect(result).toBeFalse(); http.expectNone('/api/notifications/' + id + '/read');
    TestBed.flushEffects(); countRequest().flush({ unreadCount: 0 });
  });

  it('keeps recent and full-inbox pagination separate', () => {
    facade.loadInbox(2, true); const inbox = listRequest(10); expect(inbox.request.params.get('page')).toBe('2'); expect(inbox.request.params.get('unreadOnly')).toBe('true');
    inbox.flush({ ...page([row], 10, 2), totalCount: 12, totalPages: 2 });
    facade.loadRecent(false); listRequest().flush(page());
    expect(facade.inbox()?.page).toBe(2); expect(facade.inbox()?.pageSize).toBe(10); expect(facade.recent()?.pageSize).toBe(5);
  });

  it('confirms a read mutation before reloading its visible list and unread count', () => {
    facade.loadRecent(); listRequest().flush(page()); let saved = false;
    facade.setRead(row, true).subscribe((value) => saved = value);
    const mutation = http.expectOne('/api/notifications/' + id + '/read');
    expect(mutation.request.method).toBe('PATCH'); expect(mutation.request.body).toEqual({ isRead: true }); expect(facade.busy()).toBeTrue();
    mutation.flush(null, { status: 204, statusText: 'No Content' });
    expect(saved).toBeTrue(); expect(facade.busy()).toBeFalse(); expect(facade.unreadCount()).toBeNull();
    countRequest().flush({ unreadCount: 0 }); listRequest().flush(page([{ ...row, isRead: true, readAt: '2026-12-06T06:01:00Z' }]));
    expect(facade.recent()?.items[0].isRead).toBeTrue(); expect(facade.unreadCount()).toBe(0);
  });

  it('keeps failed read mutations visible and permits a safe retry', () => {
    facade.loadRecent(); listRequest().flush(page()); let saved = true;
    facade.setRead(row, true).subscribe((value) => saved = value);
    http.expectOne('/api/notifications/' + id + '/read').flush({}, { status: 503, statusText: 'Unavailable' });
    expect(saved).toBeFalse(); expect(facade.busy()).toBeFalse(); expect(facade.mutationFailed()).toBeTrue(); expect(facade.recent()?.items[0].isRead).toBeFalse();
    countRequest().flush({ unreadCount: 1 });
  });

  it('marks all read using the server list snapshot and rejects unrecognized cutoffs', () => {
    facade.loadRecent(); listRequest().flush(page());
    facade.readAll('invented-client-clock').subscribe(); http.expectNone('/api/notifications/read-all');
    facade.readAll('server-cutoff-1').subscribe(); const mutation = http.expectOne('/api/notifications/read-all');
    expect(mutation.request.body).toEqual({ through: 'server-cutoff-1' });
    mutation.flush(null, { status: 204, statusText: 'No Content' }); countRequest().flush({ unreadCount: 0 }); listRequest().flush(page([{ ...row, isRead: true }]));
  });

  it('does not let an older count response overwrite a successful mutation refresh', () => {
    facade.loadRecent(); listRequest().flush(page()); facade.refreshCount(); const old = countRequest();
    facade.setRead(row, true).subscribe(); http.expectOne('/api/notifications/' + id + '/read').flush(null, { status: 204, statusText: 'No Content' });
    const latest = countRequest(); latest.flush({ unreadCount: 0 }); old.flush({ unreadCount: 7 }); listRequest().flush(page([{ ...row, isRead: true }]));
    expect(facade.unreadCount()).toBe(0);
  });

  it('only maps allowlisted record routes with current permissions and preserves Student scope', () => {
    const can = (permission: string | readonly string[]) => typeof permission === 'string' ? ['students.view', 'student-portal.view'].includes(permission) : permission.includes('students.view');
    expect(notificationTarget(row, can, 'Staff')?.queryParams).toEqual({ studentId: id });
    expect(notificationTarget(row, can, 'Student')).toBeNull();
    expect(notificationTarget({ ...row, targetType: 'https://elsewhere.invalid' }, can, 'Staff')).toBeNull();
    expect(notificationTarget({ ...row, targetId: 'javascript:alert(1)' }, can, 'Staff')).toBeNull();
    expect(notificationTarget({ ...row, targetType: 'portal', targetId: null }, can, 'Student')?.commands).toEqual(['/portal']);
  });
});
