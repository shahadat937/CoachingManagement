import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { I18nService } from '../i18n/i18n.service';
import { NotificationBellComponent } from './notification-bell.component';
import { NotificationsFacade } from './notifications.facade';
import { NotificationsPresenter } from './notifications.presenter';
import { AppNotification, NotificationPage } from './notifications.models';

describe('Notification bell', () => {
  let fixture: ComponentFixture<NotificationBellComponent>;
  let service: Record<string, any>;
  const row: AppNotification = { id: 'a1000000-0000-4000-8000-000000000001', kind: 'student.created', reference: 'ST-001', createdAt: '2026-12-06T06:00:00Z', isRead: false, readAt: null, targetType: 'student', targetId: 'a1000000-0000-4000-8000-000000000001' };
  const page: NotificationPage = { items: [row], totalCount: 1, page: 1, pageSize: 5, totalPages: 1, unreadCount: 1, snapshot: 'server-snapshot' };
  beforeEach(async () => {
    localStorage.removeItem('coaching-hub.language');
    service = { scope: signal('first'), unreadCount: signal<number | null>(0), recent: signal<NotificationPage | null>(page),
      countFailed: signal(false), recentLoading: signal(false), recentFailed: signal(false), busy: signal(false), mutationFailed: signal(false),
      refreshCount: jasmine.createSpy('refreshCount'), loadRecent: jasmine.createSpy('loadRecent'), clearMutationError: jasmine.createSpy('clearMutationError'),
      setRead: jasmine.createSpy('setRead').and.returnValue(of(true)), readAll: jasmine.createSpy('readAll').and.returnValue(of(true)),
    };
    const i18nProvider = { title: () => 'New student enrolled', date: () => '6 Dec 2026', target: () => ({ commands: ['/students'] }), open: jasmine.createSpy('open'), get i18n() { return TestBed.inject(I18nService); } };
    await TestBed.configureTestingModule({ imports: [NotificationBellComponent], providers: [provideRouter([]),
      { provide: NotificationsFacade, useValue: service }, { provide: NotificationsPresenter, useValue: i18nProvider },
    ] }).compileComponents();
    fixture = TestBed.createComponent(NotificationBellComponent); fixture.detectChanges();
  });
  afterEach(() => localStorage.removeItem('coaching-hub.language'));

  it('shows no fake unread dot and uses the actual unread count', () => {
    expect(fixture.nativeElement.querySelector('.badge')).toBeNull();
    service['unreadCount'].set(3); fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.badge').textContent).toContain('3');
    expect(fixture.nativeElement.querySelector('.bell').getAttribute('aria-label')).toContain('3 unread');
    service['unreadCount'].set(120); fixture.detectChanges(); expect(fixture.nativeElement.querySelector('.badge').textContent).toContain('99+');
  });

  it('opens the inbox preview, changes its filter, and uses the current server cutoff', () => {
    fixture.nativeElement.querySelector('.bell').click(); fixture.detectChanges();
    expect(service['loadRecent']).toHaveBeenCalledWith(false); expect(fixture.nativeElement.querySelector('.bell').getAttribute('aria-expanded')).toBe('true');
    expect(fixture.nativeElement.querySelector('a').getAttribute('href')).toBe('/notifications');
    fixture.componentInstance.filter(true); expect(service['loadRecent']).toHaveBeenCalledWith(true);
    fixture.componentInstance.readAll(); expect(service['readAll']).toHaveBeenCalledWith('server-snapshot');
  });

  it('closes when Escape is pressed or the current account changes', () => {
    fixture.componentInstance.toggle(); fixture.detectChanges();
    fixture.componentInstance.escape(new KeyboardEvent('keydown', { key: 'Escape' })); fixture.detectChanges(); expect(fixture.componentInstance.opened()).toBeFalse();
    fixture.componentInstance.toggle(); service['scope'].set('other'); fixture.detectChanges(); expect(fixture.componentInstance.opened()).toBeFalse();
  });

  it('keeps a failed read visible instead of navigating away', () => {
    service['setRead'].and.returnValue(of(false)); fixture.componentInstance.toggle(); fixture.componentInstance.select(row);
    expect(TestBed.inject(NotificationsPresenter).open).not.toHaveBeenCalled(); expect(fixture.componentInstance.opened()).toBeTrue();
  });

  it('renders notification controls in Bangla', () => {
    TestBed.inject(I18nService).setLanguage('bn'); fixture.componentInstance.toggle(); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('সব পঠিত করুন');
    expect(fixture.nativeElement.textContent).toContain('সব নোটিফিকেশন দেখুন');
  });
});
