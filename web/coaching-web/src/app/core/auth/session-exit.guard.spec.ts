import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthFacade } from './auth.facade';
import { allowSessionExit } from './session-exit.guard';
import { accountNoticeKey } from '../../features/auth/pages/login.component';

describe('Session exit protection', () => {
  let session: ReturnType<typeof signal<object | null>>;
  beforeEach(() => {
    session = signal<object | null>({ user: { id: 'user-1' } });
    TestBed.configureTestingModule({ providers: [{ provide: AuthFacade, useValue: { session } }] });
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
});
