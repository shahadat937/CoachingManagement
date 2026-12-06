import { AccessFacade } from '../../../core/access/access.facade';
import { createAccessStub } from '../../../core/access/access.testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Subject, of, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { StaffApi } from '../data/staff.api';
import { StaffProfile, TeacherAssignments, TeachingOptions } from '../data/staff.models';
import { TeacherAssignmentsComponent } from './teacher-assignments.component';

describe('Teacher class and batch assignments', () => {
  let fixture: ComponentFixture<TeacherAssignmentsComponent>;
  let component: TeacherAssignmentsComponent;
  let api: jasmine.SpyObj<StaffApi>;
  const teacher = (overrides: Partial<StaffProfile> = {}): StaffProfile => ({
    id: 'teacher-1', staffNo: 'T-001', fullName: 'Amina Rahman', staffType: 'Teacher', employmentType: 'PartTime',
    paymentType: 'PerClass', rate: 500.25, phone: null, designation: null, joinedOn: '2026-01-01',
    isActive: true, deactivatedAt: null, revision: 0, createdAt: '2026-01-01T00:00:00Z', ...overrides,
  });
  const options: TeachingOptions = {
    classes: [{ classLevel: 9, name: 'Class 9' }, { classLevel: 10, name: 'SSC' }, { classLevel: 13, name: 'Nursery' }],
    batches: [{ id: 'morning-9', classLevel: 9, name: 'Morning' }, { id: 'evening-9', classLevel: 9, name: 'Evening' }, { id: 'science-10', classLevel: 10, name: 'Science batch' }],
  };
  const saved = (staff = teacher()): TeacherAssignments => ({ staff, assignments: [
    { classLevel: 9, className: 'Class 9', batches: [{ id: 'morning-9', name: 'Morning' }] },
  ] });

  beforeEach(async () => {
    api = jasmine.createSpyObj<StaffApi>('StaffApi', ['teachingOptions', 'teachingAssignments', 'saveTeachingAssignments']);
    api.teachingOptions.and.returnValue(of(options));
    api.teachingAssignments.and.callFake((id) => of(saved(teacher({ id }))));
    api.saveTeachingAssignments.and.callFake((id, request) => of({
      staff: teacher({ id, revision: request.revision + 1 }),
      assignments: request.assignments.map((item) => ({
        classLevel: item.classLevel, className: options.classes.find((entry) => entry.classLevel === item.classLevel)!.name,
        batches: item.batchIds.map((batchId) => options.batches.find((batch) => batch.id === batchId)!).map((batch) => ({ id: batch.id, name: batch.name })),
      })),
    }));
    await TestBed.configureTestingModule({ imports: [TeacherAssignmentsComponent], providers: [{ provide: AccessFacade, useValue: createAccessStub() }, { provide: StaffApi, useValue: api }] }).compileComponents();
    TestBed.inject(I18nService).setLanguage('en');
    fixture = TestBed.createComponent(TeacherAssignmentsComponent); component = fixture.componentInstance;
    fixture.componentRef.setInput('staff', teacher()); fixture.detectChanges();
  });

  it('saves multiple levels and multiple matching batches in one request', () => {
    component.beginEdit(); component.toggleBatch(9, 'evening-9', true);
    component.classToAdd = '10'; component.addClass(); component.toggleBatch(10, 'science-10', true);
    component.save();
    expect(api.saveTeachingAssignments).toHaveBeenCalledOnceWith('teacher-1', { revision: 0, assignments: [
      { classLevel: 9, batchIds: ['morning-9', 'evening-9'] }, { classLevel: 10, batchIds: ['science-10'] },
    ] });
    expect(component.dirty()).toBeFalse(); expect(component.saved()?.staff.rate).toBe(500.25);
  });

  it('shows a working Save all assignments button beside the editor heading', () => {
    component.beginEdit(); fixture.detectChanges();
    const button = fixture.nativeElement.querySelector('.assignment-head .assignment-save-top') as HTMLButtonElement;
    expect(button.textContent).toContain('Save all assignments');
    expect(button.disabled).toBeTrue();
    component.toggleBatch(9, 'evening-9', true); fixture.detectChanges();
    expect(button.disabled).toBeFalse(); button.click();
    expect(api.saveTeachingAssignments).toHaveBeenCalledOnceWith('teacher-1', {
      revision: 0, assignments: [{ classLevel: 9, batchIds: ['morning-9', 'evening-9'] }],
    });
  });

  it('loads assignments when the initial block clears without changing the teacher input', () => {
    const nextTeacher = teacher({ id: 'teacher-2' });
    fixture.componentRef.setInput('blocked', true);
    fixture.componentRef.setInput('staff', nextTeacher); fixture.detectChanges();
    expect(component.saved()).toBeNull(); api.teachingAssignments.calls.reset();
    fixture.componentRef.setInput('blocked', false); fixture.detectChanges();
    expect(api.teachingAssignments).toHaveBeenCalledOnceWith('teacher-2');
    expect(component.saved()?.staff.id).toBe('teacher-2');
    component.beginEdit(); expect(component.editing()).toBeTrue();
  });

  it('renders saved custom class names and explicit class-only assignments', () => {
    component.saved.set({ staff: teacher(), assignments: [{ classLevel: 13, className: 'Nursery', batches: [] }] });
    fixture.detectChanges(); const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Nursery'); expect(text).toContain('No batches selected'); expect(text).not.toContain('All batches');
  });

  it('allows a class assignment without assigning every batch implicitly', () => {
    component.beginEdit(); component.classToAdd = '13'; component.addClass(); component.save();
    expect(api.saveTeachingAssignments.calls.mostRecent().args[1].assignments).toContain({ classLevel: 13, batchIds: [] });
  });

  it('avoids duplicate classes or batches and ignores batches from another class', () => {
    component.beginEdit(); component.classToAdd = '9'; component.addClass();
    component.toggleBatch(9, 'morning-9', true); component.toggleBatch(9, 'science-10', true);
    expect(component.drafts()).toEqual([{ classLevel: 9, batchIds: ['morning-9'] }]);
  });

  it('clears every assignment using an explicit empty list', () => {
    component.beginEdit(); component.clearAll(); component.save();
    expect(api.saveTeachingAssignments).toHaveBeenCalledWith('teacher-1', { revision: 0, assignments: [] });
    expect(component.saved()?.assignments).toEqual([]);
  });

  it('keeps inactive teachers read-only while displaying their assignments', () => {
    fixture.componentRef.setInput('staff', teacher({ isActive: false })); fixture.detectChanges(); component.beginEdit();
    expect(component.editing()).toBeFalse(); expect(fixture.nativeElement.textContent).toContain('Morning');
    expect(fixture.nativeElement.textContent).toContain('Reactivate');
  });

  it('does not expose an assignments panel or request for office staff', () => {
    api.teachingAssignments.calls.reset(); fixture.componentRef.setInput('staff', teacher({ id: 'office-1', staffType: 'OfficeStaff' })); fixture.detectChanges();
    expect(api.teachingAssignments).not.toHaveBeenCalled(); expect(fixture.nativeElement.querySelector('.teaching-assignments')).toBeNull();
  });

  it('ignores a late assignment response after selecting another teacher', () => {
    const pending = new Subject<TeacherAssignments>(); api.teachingAssignments.and.returnValue(pending); component.loadAssignments();
    api.teachingAssignments.and.returnValue(of({ staff: teacher({ id: 'teacher-2' }), assignments: [] }));
    fixture.componentRef.setInput('staff', teacher({ id: 'teacher-2' })); fixture.detectChanges(); pending.next(saved());
    expect(component.saved()?.staff.id).toBe('teacher-2'); expect(component.saved()?.assignments).toEqual([]);
  });

  it('resets old loading state when a newly selected teacher is temporarily blocked from reading', () => {
    const pending = new Subject<TeacherAssignments>(); api.teachingAssignments.and.returnValue(pending); component.loadAssignments();
    fixture.componentRef.setInput('blocked', true); fixture.componentRef.setInput('staff', teacher({ id: 'teacher-2' })); fixture.detectChanges();
    expect(component.loading()).toBeFalse();
    api.teachingAssignments.and.returnValue(of(saved(teacher({ id: 'teacher-2', revision: 1 }))));
    fixture.componentRef.setInput('blocked', false); fixture.componentRef.setInput('staff', teacher({ id: 'teacher-2', revision: 1 })); fixture.detectChanges();
    expect(component.saved()?.staff.id).toBe('teacher-2'); expect(component.loading()).toBeFalse();
    pending.next(saved()); expect(component.saved()?.staff.id).toBe('teacher-2');
  });

  it('reloads an older in-flight assignment read once after the profile revision advances', () => {
    const pending = new Subject<TeacherAssignments>(); api.teachingAssignments.and.returnValue(pending); component.loadAssignments();
    fixture.componentRef.setInput('staff', teacher({ revision: 2 })); fixture.detectChanges();
    api.teachingAssignments.and.returnValue(of(saved(teacher({ revision: 2 })))); pending.next(saved());
    expect(component.saved()?.staff.revision).toBe(2); expect(component.failed()).toBeFalse(); expect(component.loading()).toBeFalse();
  });

  it('does not replace edited class selections when options finish loading', () => {
    const pending = new Subject<TeachingOptions>(); api.teachingOptions.and.returnValue(pending); component.beginEdit();
    component.removeClass(9); pending.next(options);
    expect(component.drafts()).toEqual([]); expect(component.dirty()).toBeTrue();
  });

  it('preserves dirty selections if the parent receives a newer profile revision', () => {
    component.beginEdit(); component.toggleBatch(9, 'evening-9', true); api.teachingAssignments.calls.reset();
    fixture.componentRef.setInput('staff', teacher({ revision: 1 })); fixture.detectChanges();
    expect(component.drafts()[0].batchIds).toContain('evening-9'); expect(component.conflict()).toBeTrue();
    expect(api.teachingAssignments).not.toHaveBeenCalled();
  });

  it('preserves selections on a conflict until the user explicitly discards and reloads', () => {
    component.beginEdit(); component.toggleBatch(9, 'evening-9', true);
    api.saveTeachingAssignments.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409 })));
    component.save(); expect(component.dirty()).toBeTrue(); expect(component.conflict()).toBeTrue();
    expect(component.drafts()[0].batchIds).toContain('evening-9');
    component.loadAssignments(true); expect(component.editing()).toBeFalse(); expect(component.dirty()).toBeFalse();
    expect(component.saved()?.assignments[0].batches.length).toBe(1);
  });

  it('keeps a recoverable options failure from saving an incomplete list', () => {
    component.saved.set({ staff: teacher(), assignments: [...saved().assignments, { classLevel: 13, className: 'Nursery', batches: [] }] });
    api.teachingOptions.and.returnValue(throwError(() => new HttpErrorResponse({ status: 503 })));
    component.beginEdit(); component.removeClass(9); component.save();
    expect(api.saveTeachingAssignments).not.toHaveBeenCalled(); expect(component.dirty()).toBeTrue(); expect(component.optionsFailed()).toBeTrue();
  });

  it('can explicitly clear every assignment even when Academic options are unavailable', () => {
    api.teachingOptions.and.returnValue(throwError(() => new HttpErrorResponse({ status: 503 })));
    component.beginEdit(); component.clearAll(); component.save();
    expect(api.saveTeachingAssignments).toHaveBeenCalledWith('teacher-1', { revision: 0, assignments: [] });
  });

  it('emits the saved staff revision without changing contract or pay amounts', () => {
    const changed = jasmine.createSpy('changed'); component.changed.subscribe(changed);
    const dirty = jasmine.createSpy('dirty'); component.dirtyChange.subscribe(dirty);
    component.beginEdit(); component.toggleBatch(9, 'evening-9', true); component.save();
    expect(changed).toHaveBeenCalledWith(jasmine.objectContaining({ id: 'teacher-1', revision: 1, rate: 500.25, paymentType: 'PerClass' }));
    expect(dirty).toHaveBeenCalledWith(true); expect(dirty.calls.mostRecent().args[0]).toBeFalse();
  });

  it('refreshes the saved assignment revision after payroll preparation changes the profile', () => {
    api.teachingAssignments.and.returnValue(of(saved(teacher({ revision: 3 }))));
    fixture.componentRef.setInput('staff', teacher({ revision: 3 })); fixture.detectChanges();
    component.beginEdit(); component.toggleBatch(9, 'evening-9', true); component.save();
    expect(api.saveTeachingAssignments.calls.mostRecent().args[1].revision).toBe(3);
  });
});
