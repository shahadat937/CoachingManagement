import { AccessFacade } from '../access/access.facade';
import { createAccessStub } from '../access/access.testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthFacade } from './auth.facade';
import { allowSessionExit } from './session-exit.guard';
import { accountNoticeKey } from '../../features/auth/pages/login.component';

describe('Session exit protection', () => {
  let session: ReturnType<typeof signal<object | null>>;
  beforeEach(() => {
    session = signal<object | null>({ user: { id: 'user-1' } });
    TestBed.configureTestingModule({ providers: [{ provide: AccessFacade, useValue: createAccessStub() }, { provide: AuthFacade, useValue: { session } }] });
  });

  it('keeps the editor decision while a session is signed in', () => {
    const editor = { canLeavePage: jasmine.createSpy('canLeave').and.returnValue(false) };
    expect(TestBed.runInInjectionContext(() => allowSessionExit(editor))).toBeFalse();
    expect(editor.canLeavePage).toHaveBeenCalled();
  });

  it('lets a revoked or signed-out session reach sign-in without a dirty-form trap', () => {
    session.set(null);
    const editor = { canLeavePage: jasmine.createSpy('canLeave').and.returnValue(false) };
    expect(TestBed.runInInjectionContext(() => allowSessionExit(editor))).toBeTrue();
    expect(editor.canLeavePage).not.toHaveBeenCalled();
  });

  it('only displays known account-change notices on sign-in', () => {
    expect(accountNoticeKey('account-updated')).toBe('login.accountUpdated');
    expect(accountNoticeKey('account-change-unconfirmed')).toBe('login.accountChangeUnconfirmed');
    expect(accountNoticeKey('<script>alert(1)</script>')).toBeNull();
    expect(accountNoticeKey('untrusted message')).toBeNull();
    expect(accountNoticeKey(null)).toBeNull();
  });
  it('offers a discard exit when a permission refresh hides an editor action', () => {
    const access = TestBed.inject(AccessFacade) as unknown as ReturnType<typeof createAccessStub>;
    access.overrides.set(['fee-collections.view', 'fee-collections.status']);
    spyOn(window, 'confirm').and.returnValue(true);
    const editor = { canLeavePage: () => false, busy: () => false };
    expect(TestBed.runInInjectionContext(() => allowSessionExit(editor, ['fee-collections']))).toBeTrue();
    expect(window.confirm).toHaveBeenCalled();
  });
  it('keeps an in-flight or uncertain save protected after grants change', () => {
    const access = TestBed.inject(AccessFacade) as unknown as ReturnType<typeof createAccessStub>;
    access.overrides.set([]); spyOn(window, 'confirm').and.returnValue(true);
    const editor = { canLeavePage: () => false, busy: () => true };
    expect(TestBed.runInInjectionContext(() => allowSessionExit(editor, ['employees', 'payroll']))).toBeFalse();
    expect(window.confirm).not.toHaveBeenCalled();
  });

});
