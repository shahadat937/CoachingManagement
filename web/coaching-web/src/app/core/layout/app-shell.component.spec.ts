import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { AccessFacade } from '../access/access.facade';
import { createAccessStub } from '../access/access.testing';
import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthFacade } from '../auth/auth.facade';
import { AuthSession } from '../auth/auth.models';
import { AppShellComponent } from './app-shell.component';

@Component({ standalone: true, template: '' })
class NavigationTargetComponent {}

describe('Module navigation', () => {
  let fixture: ComponentFixture<AppShellComponent>;
  let router: Router;
  let session: ReturnType<typeof signal<AuthSession | null>>;
  let root: HTMLElement;

  beforeEach(async () => {
    localStorage.removeItem('coaching-hub.language');
    session = signal<AuthSession | null>({
      accessToken: 'test-token', expiresAt: '2099-01-01T00:00:00Z',
      user: { id: 'test-admin', email: 'test@example.local', fullName: 'Test Admin', role: 'Admin' },
    });
    await TestBed.configureTestingModule({
      imports: [AppShellComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: AccessFacade, useValue: createAccessStub(() => session()?.user.role ?? 'Admin') },
        provideRouter([{ path: '**', component: NavigationTargetComponent }]),
        { provide: AuthFacade, useValue: { session, logout: jasmine.createSpy('logout') } },
      ],
    }).compileComponents();
    router = TestBed.inject(Router);
    fixture = TestBed.createComponent(AppShellComponent);
    root = fixture.nativeElement;
    await navigate('/dashboard');
  });

  afterEach(() => localStorage.removeItem('coaching-hub.language'));

  async function navigate(url: string): Promise<void> {
    await router.navigateByUrl(url);
    fixture.detectChanges();
  }

  function moduleButton(id: string): HTMLButtonElement {
    return root.querySelector<HTMLButtonElement>(`button[aria-controls="nav-module-${id}"]`)!;
  }

  function activePaths(): string[] {
    return Array.from(root.querySelectorAll<HTMLAnchorElement>('nav a[aria-current="page"]'))
      .map((link) => link.getAttribute('href')!);
  }

  it('lets users expand and collapse a module with its disclosure button', () => {
    const button = moduleButton('academic');
    const links = root.querySelector<HTMLElement>('#nav-module-academic')!;
    expect(button.getAttribute('aria-expanded')).toBe('false');
    expect(links.hidden).toBeTrue();
    button.click();
    fixture.detectChanges();
    expect(button.getAttribute('aria-expanded')).toBe('true');
    expect(links.hidden).toBeFalse();
    expect(links.querySelector('a[href="/exams"]')).not.toBeNull();
    button.click();
    fixture.detectChanges();
    expect(links.hidden).toBeTrue();
  });

  it('opens the teacher module on deep links and highlights only teacher attendance', async () => {
    await navigate('/staff/attendance?month=2026-12');
    expect(moduleButton('staff').getAttribute('aria-expanded')).toBe('true');
    expect(activePaths()).toEqual(['/staff/attendance']);
    expect(root.querySelector('nav a[href="/staff"]')?.classList.contains('is-active')).toBeFalse();
  });

  it('reopens the attendance module for monthly history without also selecting the daily register', async () => {
    await navigate('/attendance/sessions/demo-session');
    expect(activePaths()).toEqual(['/attendance']);
    moduleButton('attendance').click();
    fixture.detectChanges();
    expect(moduleButton('attendance').getAttribute('aria-expanded')).toBe('false');
    await navigate('/attendance/history?studentNo=DEMO-ST-0001');
    expect(moduleButton('attendance').getAttribute('aria-expanded')).toBe('true');
    expect(activePaths()).toEqual(['/attendance/history']);
  });

  it('opens the finance module and highlights only the organization ledger on a deep link', async () => {
    await navigate('/finance/ledger?month=2026-12');
    expect(moduleButton('finance').getAttribute('aria-expanded')).toBe('true');
    expect(activePaths()).toEqual(['/finance/ledger']);
    expect(root.querySelector('nav a[href="/finance"]')?.classList.contains('is-active')).toBeFalse();
  });

  it('opens the staff module and selects only the organogram for a chart deep link', async () => {
    await navigate('/staff/organogram');
    expect(moduleButton('staff').getAttribute('aria-expanded')).toBe('true');
    expect(activePaths()).toEqual(['/staff/organogram']);
    expect(root.querySelector('nav a[href="/staff"]')?.classList.contains('is-active')).toBeFalse();
  });

  it('hides restricted modules and links for accountants while keeping their permitted staff tools', () => {
    session.update((value) => ({ ...value!, user: { ...value!.user, role: 'Accountant' } }));
    fixture.detectChanges();
    expect(Array.from(root.querySelectorAll('.module-toggle')).map((button) => button.getAttribute('aria-controls')))
      .toEqual(['nav-module-staff', 'nav-module-finance']);
    expect(root.querySelector('nav a[href="/staff/attendance"]')).not.toBeNull();
    expect(root.querySelector('nav a[href="/students"]')).toBeNull();
    expect(root.querySelector('nav a[href="/attendance/history"]')).toBeNull();
  });

  it('keeps teacher class attendance available without exposing the staff payroll directory to teachers', () => {
    session.update((value) => ({ ...value!, user: { ...value!.user, role: 'Teacher' } }));
    fixture.detectChanges();
    expect(moduleButton('staff')).not.toBeNull();
    expect(root.querySelector('nav a[href="/staff/attendance"]')).not.toBeNull();
    expect(root.querySelector('nav a[href="/staff"]')).toBeNull();
    expect(root.querySelector('nav a[href="/staff/organogram"]')).not.toBeNull();
    expect(moduleButton('finance')).toBeNull();
    expect(moduleButton('administration')).toBeNull();
  });

  it('omits empty modules for learners and guardians', () => {
    for (const role of ['Student', 'Guardian']) {
      session.update((value) => ({ ...value!, user: { ...value!.user, role } }));
      fixture.detectChanges();
      expect(root.querySelectorAll('.module-toggle').length).toBe(0);
      expect(root.querySelector(`nav a[href="${role === 'Student' ? '/portal' : '/dashboard'}"]`)).not.toBeNull();
    }
  });

  it('limits office staff navigation to student operations and fee collection', () => {
    session.update((value) => ({ ...value!, user: { ...value!.user, role: 'Staff' } }));
    fixture.detectChanges();
    for (const path of ['/students', '/attendance', '/attendance/history', '/finance', '/staff/organogram']) {
      expect(root.querySelector(`nav a[href="${path}"]`)).not.toBeNull();
    }
    for (const path of ['/staff', '/finance/ledger', '/finance/expenses', '/users', '/exams', '/academic']) {
      expect(root.querySelector(`nav a[href="${path}"]`)).toBeNull();
    }
  });

  it('updates module and child labels when switching to Bangla', () => {
    fixture.componentInstance.i18n.setLanguage('bn');
    fixture.detectChanges();
    expect(moduleButton('administration').textContent).toContain('প্রশাসন');
    expect(root.querySelector('nav a[href="/attendance/history"]')?.textContent).toContain('মাসিক ইতিহাস');
  });

  it('keeps the mobile menu open when expanding modules and closes it after navigation', async () => {
    fixture.componentInstance.toggleMobile();
    moduleButton('attendance').click();
    fixture.detectChanges();
    expect(fixture.componentInstance.mobileOpen()).toBeTrue();
    await navigate('/attendance/history');
    expect(fixture.componentInstance.mobileOpen()).toBeFalse();
  });
  it('uses current grants for custom role menus and removes revoked feature links', () => {
    const access = TestBed.inject(AccessFacade) as unknown as ReturnType<typeof createAccessStub>;
    session.update((value) => ({ ...value!, user: { ...value!.user, role: 'Exam Reviewer', baseRole: 'Teacher' } }));
    access.overrides.set(['exams.view']); fixture.detectChanges();
    expect(root.querySelector('nav a[href="/exams"]')).not.toBeNull();
    expect(root.querySelector('nav a[href="/students"]')).toBeNull();
    access.overrides.set([]); fixture.detectChanges();
    expect(root.querySelector('nav a[href="/exams"]')).toBeNull();
  });

});
