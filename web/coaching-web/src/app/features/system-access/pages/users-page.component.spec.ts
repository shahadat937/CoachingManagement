import { AccessFacade } from '../../../core/access/access.facade';
import { createAccessStub } from '../../../core/access/access.testing';
import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { Subject, of, throwError } from 'rxjs';
import { AuthFacade } from '../../../core/auth/auth.facade';
import { I18nService } from '../../../core/i18n/i18n.service';
import { SystemAccessApi } from '../data/system-access.api';
import { AccountProfile, SystemUser } from '../data/system-access.models';
import { UsersPageComponent } from './users-page.component';

describe('System account access', () => {
  let fixture: ComponentFixture<UsersPageComponent>;
  let component: UsersPageComponent;
  let api: jasmine.SpyObj<SystemAccessApi>;
  let auth: { session: ReturnType<typeof signal>; logout: jasmine.Spy };
  let router: jasmine.SpyObj<Router>;
  const admin: SystemUser = { id: 'admin-1', email: 'admin@example.local', fullName: 'Test Admin', role: 'Admin', isActive: true, revision: 0, studentId: null, staffId: null };
  const studentProfile: AccountProfile = { id: 'student-1', number: 'ST-0001', fullName: 'Demo Learner', kind: 'Student', isActive: true };
  const student: SystemUser = { id: 'user-1', email: 'student@example.local', fullName: 'Demo Learner', role: 'Student', isActive: true, revision: 0, studentId: 'student-1', staffId: null };

  beforeEach(async () => {
    localStorage.removeItem('coaching-hub.language');
    api = jasmine.createSpyObj<SystemAccessApi>('SystemAccessApi', ['list', 'profiles', 'create', 'update', 'setActive', 'resetPassword']);
    api.list.and.returnValue(of([admin, student]));
    api.profiles.and.returnValue(of([studentProfile]));
    api.create.and.returnValue(of(student));
    api.update.and.returnValue(of({ ...student, revision: 1 }));
    api.setActive.and.returnValue(of({ ...student, isActive: false, revision: 1 }));
    api.resetPassword.and.returnValue(of({ ...student, revision: 1 }));
    auth = { session: signal({ user: { id: admin.id } }), logout: jasmine.createSpy('logout') };
    router = jasmine.createSpyObj<Router>('Router', ['navigate']); router.navigate.and.returnValue(Promise.resolve(true));
    await TestBed.configureTestingModule({ imports: [UsersPageComponent], providers: [{ provide: AccessFacade, useValue: createAccessStub() }, { provide: SystemAccessApi, useValue: api }, { provide: AuthFacade, useValue: auth }, { provide: Router, useValue: router }] }).compileComponents();
    TestBed.inject(I18nService).setLanguage('en');
    fixture = TestBed.createComponent(UsersPageComponent); component = fixture.componentInstance; fixture.detectChanges();
  });
  afterEach(() => localStorage.removeItem('coaching-hub.language'));

  function enterStudent(): void {
    component.setDraft('email', student.email);
    component.setDraft('fullName', student.fullName);
    component.setDraft('password', 'A-long-initial-password');
    component.chooseProfile(studentProfile);
  }

  it('requires an existing profile for a new student account and clears the password after success', () => {
    component.setDraft('email', student.email); component.setDraft('fullName', student.fullName); component.setDraft('password', 'A-long-initial-password');
    component.save();
    expect(api.create).not.toHaveBeenCalled();
    component.chooseProfile(studentProfile); component.save();
    expect(api.create).toHaveBeenCalledOnceWith({ email: student.email, fullName: student.fullName, role: 'Student', password: 'A-long-initial-password', studentId: studentProfile.id, staffId: null });
    expect(component.draft().password).toBe('');
    expect(component.selected()?.id).toBe(student.id);
  });

  it('uses the office staff role for lookup and stores its employee link in staffId only', () => {
    component.setDraft('role', 'Staff'); component.profileQuery = 'OFF-01'; component.findProfiles();
    expect(api.profiles).toHaveBeenCalledWith('Staff', 'OFF-01');
    component.chooseProfile({ id: 'office-1', number: 'OFF-01', fullName: 'Office Person', kind: 'Staff', isActive: true });
    component.setDraft('email', 'office@example.local'); component.setDraft('password', 'Office-initial-password'); component.save();
    expect(api.create.calls.mostRecent().args[0]).toEqual(jasmine.objectContaining({ role: 'Staff', studentId: null, staffId: 'office-1' }));
  });

  it('preserves a linked student while editing account details without returning the password', () => {
    component.select(student); component.setDraft('fullName', 'Updated Learner'); component.save();
    expect(api.update).toHaveBeenCalledOnceWith(student.id, { revision: 0, fullName: 'Updated Learner', role: 'Student', studentId: student.studentId, staffId: null });
    expect(Object.keys(api.update.calls.mostRecent().args[1])).not.toContain('password');
  });

  it('prevents self-demotion and self-deactivation in the account editor', () => {
    component.select(admin); component.setDraft('role', 'Student'); component.askStatus(false); component.saveStatus();
    expect(component.draft().role).toBe('Admin');
    expect(component.confirmActive()).toBeNull();
    expect(api.setActive).not.toHaveBeenCalled();
  });

  it('freezes an interrupted account creation and reconciles the saved result without changing the email', () => {
    enterStudent();
    api.create.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 })));
    component.save();
    expect(component.uncertain()).toBeTrue();
    const first = api.create.calls.mostRecent().args[0];
    component.setDraft('email', 'different@example.local'); component.retry();
    expect(api.create.calls.mostRecent().args[0]).toEqual(first);
    expect(component.draft().email).toBe(student.email);
    api.list.and.returnValue(of([student])); component.resolveAttempt();
    expect(component.uncertain()).toBeFalse();
    expect(component.draft().password).toBe('');
    expect(component.selected()?.id).toBe(student.id);
  });

  it('keeps a conflict after an uncertain retry pending until the administrator checks the saved result', () => {
    enterStudent(); api.create.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 }))); component.save();
    api.create.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409 }))); component.retry();
    expect(component.uncertain()).toBeTrue();
    expect(component.canLeavePage()).toBeFalse();
    component.discard(); expect(component.draft().password).not.toBe('');
  });

  it('ignores a profile lookup response from the previously selected role', () => {
    const pending = new Subject<AccountProfile[]>(); api.profiles.and.returnValue(pending);
    component.profileQuery = 'Learner'; component.findProfiles();
    component.setDraft('role', 'Teacher'); pending.next([studentProfile]);
    expect(component.profiles()).toEqual([]);
    expect(component.draft().profileId).toBe('');
  });

  it('does not submit a password reset through the account details form', () => {
    component.select(student); component.newPassword.set('New-password-for-learner'); component.save();
    expect(api.update).not.toHaveBeenCalled(); expect(api.resetPassword).not.toHaveBeenCalled();
    component.setDraft('fullName', 'Blocked while resetting'); expect(component.draft().fullName).toBe(student.fullName);
    component.resetPassword(); expect(api.resetPassword).toHaveBeenCalledOnceWith(student.id, { revision: 0, newPassword: 'New-password-for-learner' });
    expect(component.newPassword()).toBe('');
  });

  it('does not guess a password change from account data after a lost reset response', () => {
    component.select(student); component.newPassword.set('New-password-for-learner');
    api.resetPassword.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 }))); component.resetPassword();
    api.list.and.returnValue(of([{ ...student, revision: 1 }])); component.resolveAttempt();
    expect(component.uncertain()).toBeFalse(); expect(component.newPassword()).toBe('');
    expect(component.error()).toContain('could not be confirmed');
    expect(auth.logout).not.toHaveBeenCalled();
  });

  it('ends the current session after the administrator resets their own password', () => {
    component.select(admin); component.newPassword.set('My-new-administrator-password');
    api.resetPassword.and.returnValue(of({ ...admin, revision: 1 })); component.resetPassword();
    expect(auth.logout).toHaveBeenCalled();
    expect(router.navigate).toHaveBeenCalledWith(['/login'], { queryParams: { returnUrl: '/users', notice: 'account-updated' } });
    expect(component.newPassword()).toBe('');
    expect(component.canLeavePage()).toBeTrue();
  });

  it('signs out after changing the current administrator profile because its token has been revoked', () => {
    component.select(admin); component.setDraft('fullName', 'Updated Administrator');
    api.update.and.returnValue(of({ ...admin, fullName: 'Updated Administrator', revision: 1 })); component.save();
    expect(auth.logout).toHaveBeenCalled();
    expect(router.navigate).toHaveBeenCalledWith(['/login'], { queryParams: { returnUrl: '/users', notice: 'account-updated' } });
    expect(component.dirty()).toBeFalse();
  });

  it('clears a lost own-account reset and returns to sign-in without retaining the password', () => {
    component.select(admin); component.newPassword.set('My-new-administrator-password');
    api.resetPassword.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 }))); component.resetPassword();
    expect(auth.logout).toHaveBeenCalled();
    expect(router.navigate).toHaveBeenCalledWith(['/login'], { queryParams: { returnUrl: '/users', notice: 'account-change-unconfirmed' } });
    expect(component.newPassword()).toBe('');
    expect(component.uncertain()).toBeFalse();
    expect(component.canLeavePage()).toBeTrue();
  });
  it('uses the base role to link an employee to a custom system role', () => {
    component.roleOptions.update((options) => [...options, { name: 'Science Tutor', baseRole: 'Teacher', isActive: true, isSystem: false }]);
    component.setDraft('role', 'Science Tutor'); component.setDraft('email', 'tutor@example.local'); component.setDraft('password', 'Science-initial-password');
    expect(component.needsProfile()).toBeTrue();
    component.chooseProfile({ id: 'teacher-1', number: 'TCH-01', fullName: 'Science Tutor Person', kind: 'Teacher', isActive: true });
    component.save();
    expect(api.create.calls.mostRecent().args[0]).toEqual(jasmine.objectContaining({ role: 'Science Tutor', studentId: null, staffId: 'teacher-1' }));
    expect(component.roleLabel('Science Tutor')).toBe('Science Tutor');
  });
  it('does not send account changes when an administrator has only directory View permission', () => {
    const access = TestBed.inject(AccessFacade) as unknown as ReturnType<typeof createAccessStub>;
    access.overrides.set(['user-accounts.view']);
    component.select(student); component.setDraft('fullName', 'Edited'); component.save(); component.askStatus(false); component.saveStatus(); component.resetPassword();
    expect(api.update).not.toHaveBeenCalled(); expect(api.setActive).not.toHaveBeenCalled(); expect(api.resetPassword).not.toHaveBeenCalled();
  });

});
