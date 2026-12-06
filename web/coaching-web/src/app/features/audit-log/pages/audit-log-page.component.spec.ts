import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AuditDetail, AuditPage, emptyAuditFilters } from '../data/audit-log.models';
import { AuditLogStore } from '../data/audit-log.store';
import { AuditLogPageComponent } from './audit-log-page.component';

describe('Audit log viewer', () => {
  const entry: AuditDetail = { id: 'a1000000-0000-4000-8000-000000000001', service: 'identity', module: 'user-accounts', entityType: 'AppUser', recordId: 'user-1', reference: 'Administrator', action: 'Update', occurredAt: '2026-12-06T06:00:00Z', actorId: null, actorName: 'Administrator', actorRole: 'Admin', correlationId: 'request-1', changes: [{ field: 'PasswordHash', before: 'must-never-render-old', after: 'must-never-render-new', redacted: true }, { field: 'FullName', before: 'Old name', after: 'New name', redacted: false }] };
  const page: AuditPage = { items: [entry], totalCount: 1, page: 1, pageSize: 20, totalPages: 1 };
  let view: { allowed: ReturnType<typeof signal<boolean>>; filters: ReturnType<typeof signal<ReturnType<typeof emptyAuditFilters>>>; page: ReturnType<typeof signal<AuditPage | null>>; detail: ReturnType<typeof signal<AuditDetail | null>>; selected: ReturnType<typeof signal<AuditDetail | null>>; loading: ReturnType<typeof signal<boolean>>; failed: ReturnType<typeof signal<boolean>>; detailLoading: ReturnType<typeof signal<boolean>>; detailFailed: ReturnType<typeof signal<boolean>>; filterInvalid: ReturnType<typeof signal<boolean>>; refresh: jasmine.Spy; apply: jasmine.Spy; clear: jasmine.Spy; go: jasmine.Spy; open: jasmine.Spy; close: jasmine.Spy };
  beforeEach(() => {
    view = { allowed: signal(true), filters: signal(emptyAuditFilters()), page: signal(page), detail: signal(entry), selected: signal(entry), loading: signal(false), failed: signal(false), detailLoading: signal(false), detailFailed: signal(false), filterInvalid: signal(false), refresh: jasmine.createSpy('refresh'), apply: jasmine.createSpy('apply'), clear: jasmine.createSpy('clear'), go: jasmine.createSpy('go'), open: jasmine.createSpy('open'), close: jasmine.createSpy('close') };
    TestBed.configureTestingModule({ imports: [AuditLogPageComponent] });
    TestBed.overrideComponent(AuditLogPageComponent, { set: { providers: [{ provide: AuditLogStore, useValue: view }] } });
    TestBed.inject(I18nService).setLanguage('en');
  });
  afterEach(() => TestBed.inject(I18nService).setLanguage('en'));
  it('never renders supplied sensitive values and keeps the ordinary before/after change visible', () => {
    const fixture = TestBed.createComponent(AuditLogPageComponent); fixture.detectChanges(); const content = fixture.nativeElement.textContent as string;
    expect(content).not.toContain('must-never-render'); expect(content).toContain('Hidden for privacy'); expect(content).toContain('Old name'); expect(content).toContain('New name');
    expect(fixture.nativeElement.querySelectorAll('form').length).toBe(1); expect(content).toContain('UTC+06:00');
  });
  it('hides records and the selected change when audit access is denied', () => {
    view.allowed.set(false); const fixture = TestBed.createComponent(AuditLogPageComponent); fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('table')).toBeNull(); expect(fixture.nativeElement.textContent).toContain('You need Audit log View access');
  });
  it('translates page controls and actions to Bangla', () => {
    TestBed.inject(I18nService).setLanguage('bn'); const fixture = TestBed.createComponent(AuditLogPageComponent); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('অডিট লগ'); expect(fixture.nativeElement.textContent).toContain('পরিবর্তিত'); expect(fixture.nativeElement.textContent).toContain('গোপনীয়তার জন্য লুকানো');
  });
});
