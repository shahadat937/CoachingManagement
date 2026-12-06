import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { AccessFacade } from '../access/access.facade';
import { AuthFacade } from '../auth/auth.facade';
import { AuthSession } from '../auth/auth.models';
import { I18nService } from '../i18n/i18n.service';
import { GlobalSearchComponent } from './global-search.component';
import { GlobalSearchItem, GlobalSearchResponse } from './global-search.models';

describe('Global workspace search', () => {
  let fixture: ComponentFixture<GlobalSearchComponent>;
  let component: GlobalSearchComponent;
  let http: HttpTestingController;
  let navigate: jasmine.Spy;
  let grants: ReturnType<typeof signal<string[]>>;
  let session: ReturnType<typeof signal<AuthSession | null>>;
  const id = 'f55e3f98-b0b8-4ce2-a398-b5786a42bc89';
  const student: GlobalSearchItem = { id, type: 'student', title: 'Aarif Ahmed', subtitle: 'DEMO-ST-0001' };
  const response = (query: string, items = [student]): GlobalSearchResponse => ({ query, groups: [{ key: 'students', items }], unavailableSources: [] });
  const request = () => http.expectOne((entry) => entry.url === '/api/search');
  const search = (query = 'DEMO-ST-0001') => { component.changeQuery(query); tick(300); return request(); };

  beforeEach(async () => {
    localStorage.removeItem('coaching-hub.language');
    grants = signal(['students.view']);
    session = signal<AuthSession | null>({ accessToken: 'office-token', expiresAt: '2099-01-01', user: { id: 'office', email: 'office@example.local', fullName: 'Office user', role: 'Staff' } });
    const can = (permission: string | readonly string[]): boolean => typeof permission === 'string' ? grants().includes(permission) : permission.some((entry) => grants().includes(entry));
    await TestBed.configureTestingModule({
      imports: [GlobalSearchComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: AuthFacade, useValue: { session } },
        { provide: AccessFacade, useValue: { can, permissions: grants, currentSnapshot: () => ({ role: session()?.user.role, baseRole: session()?.user.baseRole ?? session()?.user.role, permissions: grants() }) } },
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.returnValue(Promise.resolve(true));
    TestBed.inject(I18nService).setLanguage('en');
    fixture = TestBed.createComponent(GlobalSearchComponent); component = fixture.componentInstance; fixture.detectChanges();
  });
  afterEach(() => { http.verify(); localStorage.removeItem('coaching-hub.language'); });

  it('debounces typing and searches a complete student number with a bounded limit', fakeAsync(() => {
    component.changeQuery('D'); tick(300); http.expectNone('/api/search');
    component.changeQuery('DEMO-ST-'); tick(200); component.changeQuery(' DEMO-ST-0001 '); tick(299);
    http.expectNone((entry) => entry.url === '/api/search'); tick(1);
    const pending = request();
    expect(pending.request.params.get('q')).toBe('DEMO-ST-0001'); expect(pending.request.params.get('limit')).toBe('5');
    pending.flush(response('DEMO-ST-0001')); fixture.detectChanges();
    expect(component.items()).toEqual([student]); expect(fixture.nativeElement.textContent).toContain('Aarif Ahmed');
  }));

  it('cancels an older request and clears its visible results as soon as the query changes', fakeAsync(() => {
    const old = search('Aarif'); component.changeQuery('Afsana');
    expect(old.cancelled).toBeTrue(); expect(component.items()).toEqual([]);
    tick(300); request().flush(response('Afsana', [{ ...student, title: 'Afsana Ahmed' }]));
    expect(component.items()[0].title).toBe('Afsana Ahmed');
    component.changeQuery('New search'); expect(component.items()).toEqual([]);
    component.close();
  }));

  it('removes private search state and cancels pending work when the account changes', fakeAsync(() => {
    const old = search('Aarif');
    session.set({ ...session()!, accessToken: 'other-token', user: { ...session()!.user, id: 'other' } }); fixture.detectChanges();
    expect(old.cancelled).toBeTrue(); expect(component.query()).toBe(''); expect(component.items()).toEqual([]); expect(component.opened()).toBeFalse();
    session.set(null); fixture.detectChanges(); expect(component.canSearch()).toBeFalse();
  }));

  it('hides revoked results immediately and refuses navigation with a retained result object', fakeAsync(() => {
    search().flush(response('DEMO-ST-0001'));
    const retained = component.items()[0]; grants.set([]);
    expect(component.items()).toEqual([]); component.choose(retained); fixture.detectChanges();
    expect(navigate).not.toHaveBeenCalled(); expect(component.query()).toBe('');
  }));

  it('filters unexpected groups, source names, record types, and unsafe identifiers', fakeAsync(() => {
    search().flush({ query: 'DEMO-ST-0001', groups: [
      { key: 'students', items: [student, { ...student, id: 'https://elsewhere.invalid', title: 'Unsafe' }, { ...student, type: 'user', title: 'Wrong type' }] },
      { key: 'users', items: [{ ...student, type: 'user', title: 'Private account' }] },
    ], unavailableSources: ['students', 'users', 'unexpected'] }); fixture.detectChanges();
    expect(component.items()).toEqual([student]); expect(component.unavailable()).toEqual(['students']);
    expect(fixture.nativeElement.textContent).not.toContain('Private account'); expect(fixture.nativeElement.textContent).not.toContain('Unsafe');
  }));

  it('keeps Student searches within their personal portal', fakeAsync(() => {
    session.update((value) => ({ ...value!, user: { ...value!.user, role: 'LearnerPortal', baseRole: 'Student' } })); grants.set(['student-portal.view']); fixture.detectChanges();
    const own = { ...student, type: 'own-student' };
    search('Aarif').flush({ query: 'Aarif', groups: [{ key: 'students', items: [student] }, { key: 'portal', items: [own] }], unavailableSources: [] });
    expect(component.items().length).toBe(1); component.choose(component.items()[0]);
    expect(navigate).toHaveBeenCalledWith(['/portal'], { queryParams: { searchSelection: jasmine.any(Number) } });
  }));

  it('shows failures and retries the same query without restoring stale results', fakeAsync(() => {
    search('Aarif').flush({}, { status: 503, statusText: 'Unavailable' }); fixture.detectChanges();
    expect(component.failed()).toBeTrue(); expect(component.items()).toEqual([]);
    component.retry(); tick(0); request().flush(response('Aarif')); expect(component.failed()).toBeFalse(); expect(component.items().length).toBe(1);
  }));

  it('distinguishes a partial outage from an empty successful search', fakeAsync(() => {
    search('Aarif').flush({ query: 'Aarif', groups: [], unavailableSources: ['students'] }); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('temporarily unavailable'); expect(fixture.nativeElement.textContent).not.toContain('No matching records');
    search('Nobody').flush(response('Nobody', [])); fixture.detectChanges(); expect(fixture.nativeElement.textContent).toContain('No matching records');
  }));

  it('rejects malformed response data and cannot use an old query response', fakeAsync(() => {
    search('Aarif').flush(response('Different query')); expect(component.failed()).toBeTrue(); expect(component.items()).toEqual([]);
    search('Aarif').flush(response('Aarif', [{ ...student, subtitle: 'a'.repeat(300) }]));
    expect(component.failed()).toBeFalse(); expect(component.items()[0].subtitle?.length).toBe(300);
  }));

  it('supports keyboard selection and uses a fresh selection token when reopening the same result', fakeAsync(() => {
    search().flush(response('DEMO-ST-0001')); fixture.detectChanges();
    component.keydown(new KeyboardEvent('keydown', { key: 'ArrowDown' })); expect(component.active()).toBe(0);
    component.keydown(new KeyboardEvent('keydown', { key: 'Enter', isComposing: true })); expect(navigate).not.toHaveBeenCalled();
    component.keydown(new KeyboardEvent('keydown', { key: 'Enter' }));
    expect(navigate).toHaveBeenCalledWith(['/students'], { queryParams: { studentId: id, searchSelection: jasmine.any(Number) } });
    const first = navigate.calls.mostRecent().args[1].queryParams.searchSelection;
    component.focus(); component.choose(component.items()[0]);
    expect(navigate.calls.mostRecent().args[1].queryParams.searchSelection).not.toBe(first);
    component.keydown(new KeyboardEvent('keydown', { key: 'Escape' })); expect(component.opened()).toBeFalse();
  }));

  it('opens through the mobile button and Ctrl K shortcut', () => {
    (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('.mobile-trigger')!.click(); fixture.detectChanges();
    expect(component.opened()).toBeTrue(); expect(fixture.nativeElement.querySelector('.field.is-open')).not.toBeNull();
    component.close();
    const event = new KeyboardEvent('keydown', { key: 'k', ctrlKey: true, cancelable: true }); document.dispatchEvent(event); fixture.detectChanges();
    expect(event.defaultPrevented).toBeTrue(); expect(component.opened()).toBeTrue();
  });

  it('supports Bangla search terms and localized search feedback', fakeAsync(() => {
    TestBed.inject(I18nService).setLanguage('bn');
    search('আরিফ').flush(response('আরিফ', [{ ...student, title: 'আরিফ আহমেদ' }])); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('আরিফ আহমেদ'); expect(fixture.nativeElement.textContent).toContain('শিক্ষার্থী');
  }));
});
