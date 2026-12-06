import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Subject, of, throwError } from 'rxjs';
import { AccessFacade } from '../../../core/access/access.facade';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AccessControlApi } from '../data/access-control.api';
import { AccessFeature, AccessRole, AccessRoleDirectory } from '../data/access-control.models';
import { AccessControlPageComponent } from './access-control-page.component';

describe('Role feature access editor', () => {
  let fixture: ComponentFixture<AccessControlPageComponent>;
  let component: AccessControlPageComponent;
  let api: jasmine.SpyObj<AccessControlApi>;
  let allowed: ReturnType<typeof signal<string[]>>;
  let refresh: jasmine.Spy;
  const students: AccessFeature = { key: 'students', actions: ['view', 'create', 'edit', 'status'] };
  const portal: AccessFeature = { key: 'student-portal', actions: ['view'] };
  const features: AccessFeature[] = [students, { key: 'academics', actions: ['view', 'create', 'edit', 'status'] }, portal];
  const admin: AccessRole = { name: 'Admin', baseRole: 'Admin', isSystem: true, isActive: true, revision: 0, permissions: features.flatMap((feature) => feature.actions.map((action) => feature.key + '.' + action)) };
  const staff: AccessRole = { name: 'Staff', baseRole: 'Staff', isSystem: true, isActive: true, revision: 2, permissions: ['students.view'] };
  const custom: AccessRole = { name: 'Receptionist', baseRole: 'Guardian', isSystem: false, isActive: true, revision: 0, permissions: ['students.view'] };
  const directory = (): AccessRoleDirectory => ({ features, roles: [admin, staff, custom] });

  beforeEach(async () => {
    localStorage.removeItem('coaching-hub.language');
    allowed = signal(['access-control.view', 'access-control.create', 'access-control.edit', 'access-control.status']);
    refresh = jasmine.createSpy('refresh').and.returnValue(of({ role: 'Admin', baseRole: 'Admin', permissions: allowed() }));
    api = jasmine.createSpyObj<AccessControlApi>('AccessControlApi', ['directory', 'create', 'update']);
    api.directory.and.returnValue(of(directory())); api.create.and.returnValue(of(custom)); api.update.and.returnValue(of({ ...staff, revision: 3, permissions: ['students.view', 'students.edit'] }));
    await TestBed.configureTestingModule({ imports: [AccessControlPageComponent], providers: [{ provide: AccessControlApi, useValue: api }, { provide: AccessFacade, useValue: { can: (permission: string) => allowed().includes(permission), refresh } }] }).compileComponents();
    TestBed.inject(I18nService).setLanguage('en');
    fixture = TestBed.createComponent(AccessControlPageComponent); component = fixture.componentInstance; fixture.detectChanges();
  });
  afterEach(() => localStorage.removeItem('coaching-hub.language'));

  it('keeps Administrator permissions immutable even for an editor', () => {
    component.toggle(students, 'view', false); component.setAll(false); component.save();
    expect(component.draft().permissions).toEqual(admin.permissions.slice().sort());
    expect(component.canSave()).toBeFalse(); expect(api.update).not.toHaveBeenCalled();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('full access');
  });

  it('automatically adds View for mutations and clears mutations when View is removed', () => {
    component.select(staff); component.toggle(students, 'edit', true);
    expect(component.draft().permissions).toEqual(['students.edit', 'students.view']);
    component.toggle(students, 'create', true); component.toggle(students, 'view', false);
    expect(component.draft().permissions).toEqual([]);
  });

  it('submits a custom role and refreshes the current effective permissions', () => {
    component.startCreate(); component.setName('ReceptionTeam'); component.setBaseRole('Staff'); component.toggle(students, 'create', true);
    api.create.and.returnValue(of({ ...custom, name: 'ReceptionTeam', baseRole: 'Staff', permissions: ['students.create', 'students.view'] }));
    component.save();
    expect(api.create).toHaveBeenCalledOnceWith({ name: 'ReceptionTeam', baseRole: 'Staff', permissions: ['students.create', 'students.view'] });
    expect(component.selected()?.name).toBe('ReceptionTeam'); expect(component.dirty()).toBeFalse(); expect(refresh).toHaveBeenCalled();
  });

  it('rejects an invalid or duplicate role name before sending a create request', () => {
    component.startCreate(); component.setName('invalid role'); component.save();
    expect(api.create).not.toHaveBeenCalled(); component.setName('receptionist'); component.save(); expect(api.create).not.toHaveBeenCalled();
  });

  it('limits Student account types to their own read-only portal', () => {
    component.startCreate(); component.toggle(students, 'edit', true); component.setBaseRole('Student'); component.toggle(students, 'view', true); component.toggle(portal, 'view', true); component.setAll(true);
    expect(component.draft().permissions).toEqual(['student-portal.view']); expect(component.eligible(students)).toBeFalse();
  });

  it('enforces read-only permission controls in both UI and mutation handlers', () => {
    allowed.set(['access-control.view']); component.select(staff); component.toggle(students, 'edit', true); component.setAll(true); component.startCreate(); component.setActive(false); component.save(); fixture.detectChanges();
    expect(component.draft().permissions).toEqual(staff.permissions); expect(component.creating()).toBeFalse(); expect(api.update).not.toHaveBeenCalled(); expect(api.create).not.toHaveBeenCalled();
    const checkboxes = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll<HTMLInputElement>('.permission-matrix input'));
    expect(checkboxes.every((input) => input.disabled)).toBeTrue();
  });

  it('allows status-only access on custom roles while preserving their permissions', () => {
    allowed.set(['access-control.view', 'access-control.status']); component.select(custom); component.setActive(false); component.toggle(students, 'edit', true);
    api.update.and.returnValue(of({ ...custom, revision: 1, isActive: false })); component.save();
    expect(api.update).toHaveBeenCalledOnceWith(custom.name, { revision: 0, permissions: ['students.view'], isActive: false });
  });

  it('does not deactivate built-in roles', () => {
    component.select(staff); component.setActive(false);
    expect(component.draft().isActive).toBeTrue(); expect(component.canChangeStatus()).toBeFalse();
  });

  it('keeps a conflicted draft and uses the fresh revision only after reloading', () => {
    component.select(staff); component.toggle(students, 'edit', true);
    api.update.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409 }))); component.save();
    expect(component.conflict()).toBeTrue(); expect(component.draft().permissions).toContain('students.edit'); expect(component.canSave()).toBeFalse();
    api.directory.and.returnValue(of({ features, roles: [admin, { ...staff, revision: 5, permissions: ['students.view', 'students.create'] }] }));
    component.loadDirectory(true);
    expect(component.selected()?.revision).toBe(5); expect(component.draft().permissions).toEqual(['students.edit', 'students.view']); expect(component.canSave()).toBeTrue();
    api.update.and.returnValue(of({ ...staff, revision: 6, permissions: ['students.edit', 'students.view'] })); component.save();
    expect(api.update.calls.mostRecent().args[1].revision).toBe(5);
  });

  it('freezes an ambiguous creation and reconciles it without resending the POST', () => {
    component.startCreate(); component.setName('ReceptionTeam'); component.toggle(students, 'view', true);
    api.create.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 }))); component.save(); component.setName('DifferentRole'); component.save();
    expect(component.uncertain()).toBeTrue(); expect(component.canLeavePage()).toBeFalse(); expect(component.draft().name).toBe('ReceptionTeam'); expect(api.create).toHaveBeenCalledTimes(1);
    api.directory.and.returnValue(of({ features, roles: [admin, staff, { ...custom, name: 'ReceptionTeam' }] })); component.checkSavedResult();
    expect(component.uncertain()).toBeFalse(); expect(component.selected()?.name).toBe('ReceptionTeam'); expect(component.dirty()).toBeFalse(); expect(api.create).toHaveBeenCalledTimes(1);
  });

  it('keeps an uncertain result pending if the result cannot be confirmed', () => {
    component.select(staff); component.toggle(students, 'edit', true); api.update.and.returnValue(throwError(() => new HttpErrorResponse({ status: 504 }))); component.save(); component.checkSavedResult();
    expect(component.uncertain()).toBeTrue(); expect(component.resultChecked()).toBeTrue(); expect(component.draft().permissions).toContain('students.edit');
  });

  it('ignores an earlier directory response when a later refresh has completed', () => {
    const earlier = new Subject<AccessRoleDirectory>(), latest = new Subject<AccessRoleDirectory>();
    api.directory.and.returnValues(earlier, latest); component.loadDirectory(); component.loadDirectory();
    latest.next({ features, roles: [custom] }); earlier.next({ features, roles: [admin] });
    expect(component.roles()).toEqual([custom]); expect(component.selected()?.name).toBe(custom.name);
  });

  it('blocks edits after a directory load failure', () => {
    component.select(staff); api.directory.and.returnValue(throwError(() => new HttpErrorResponse({ status: 503 }))); component.loadDirectory(); component.toggle(students, 'edit', true); component.save();
    expect(component.failed()).toBeTrue(); expect(component.draft().permissions).toEqual(staff.permissions); expect(api.update).not.toHaveBeenCalled();
  });
});
