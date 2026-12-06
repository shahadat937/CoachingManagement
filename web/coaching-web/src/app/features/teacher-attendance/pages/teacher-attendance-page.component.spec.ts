import { AccessFacade } from '../../../core/access/access.facade';
import { createAccessStub } from '../../../core/access/access.testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { Subject, of, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { TeacherAttendanceApi } from '../data/teacher-attendance.api';
import { TeacherAssignmentChoices, TeacherClassPage, TeacherClassRow, TeacherRegisterOptions } from '../data/teacher-attendance.models';
import { TeacherAttendancePageComponent } from './teacher-attendance-page.component';

describe('Teacher class attendance workflow', () => {
  let component: TeacherAttendancePageComponent;
  let fixture: ComponentFixture<TeacherAttendancePageComponent>;
  let api: jasmine.SpyObj<TeacherAttendanceApi>;
  const month = '2020-04';
  const options: TeacherRegisterOptions = {
    classes: [{ classLevel: 20, name: 'HSC Science' }, { classLevel: 21, name: 'Nursery' }],
    batches: [{ id: 'batch-1', classLevel: 20, name: 'Morning', coordinatorUserId: 'coordinator' }, { id: 'batch-2', classLevel: 20, name: 'Evening', coordinatorUserId: 'coordinator' }, { id: 'batch-3', classLevel: 21, name: 'Weekend', coordinatorUserId: null }],
    subjects: [{ id: 'subject-1', classLevel: 20, name: 'Physics' }, { id: 'subject-2', classLevel: 21, name: 'English' }],
  };
  function row(overrides: Partial<TeacherClassRow> = {}): TeacherClassRow {
    return { id: 'class-1', createdAt: '2020-04-01T00:00:00Z', teacherId: 'teacher-1', teacherNo: 'T-001', teacherName: 'Teacher One',
      classLevel: 20, className: 'HSC Science', batchId: 'batch-1', batchName: 'Morning', subjectId: 'subject-1', subjectName: 'Physics',
      classDate: '2020-04-10', startsAt: '09:00:00', endsAt: '10:00:00', status: 'Scheduled', arrivalTime: null, isCompleted: false,
      markedAt: null, markedById: null, markedByName: null, verifiedAt: null, verifiedById: null, verifiedByName: null,
      createdById: 'creator', createdByName: 'Admin', notes: null, revision: 2, payrollId: null, isPayrollLocked: false,
      reopenReason: null, reopenedAt: null, reopenedById: null, reopenedByName: null, ...overrides };
  }
  function page(items = [row()], overrides: Partial<TeacherClassPage> = {}): TeacherClassPage {
    return { items, totalCount: items.length, page: 1, pageSize: 10, totalPages: items.length ? 1 : 0,
      summary: { totalClasses: 27, pendingCount: 12, presentCount: 10, lateCount: 2, absentCount: 2, cancelledCount: 1, verifiedCompletedCount: 8, payrollLockedCount: 4 }, ...overrides };
  }
  function assignments(id = 'teacher-1'): TeacherAssignmentChoices {
    return { teacherId: id, assignments: [{ classLevel: 20, className: 'HSC Science', batches: [{ id: 'batch-1', name: 'Morning' }] }, { classLevel: 21, className: 'Nursery', batches: [] }] };
  }
  function fillSchedule(): void {
    component.startSchedule(); component.setSchedule('teacherId', 'teacher-1'); component.setSchedule('classLevel', '20');
    component.setSchedule('batchId', 'batch-1'); component.setSchedule('subjectId', 'subject-1'); component.setSchedule('classDate', '2020-04-10');
  }
  beforeEach(async () => {
    api = jasmine.createSpyObj<TeacherAttendanceApi>('TeacherAttendanceApi', ['options', 'teachers', 'assignments', 'list', 'get', 'schedule', 'mark', 'confirm', 'reopen']);
    api.options.and.returnValue(of(options));
    api.teachers.and.returnValue(of([{ id: 'teacher-1', staffNo: 'T-001', fullName: 'Teacher One' }, { id: 'teacher-2', staffNo: 'T-002', fullName: 'Teacher Two' }]));
    api.assignments.and.callFake((id) => of(assignments(id)));
    api.list.and.returnValue(of(page())); api.get.and.callFake((id) => of(row({ id })));
    api.schedule.and.returnValue(of(row())); api.mark.and.returnValue(of(row({ status: 'Present', revision: 3 })));
    api.confirm.and.returnValue(of(row({ status: 'Present', isCompleted: true, verifiedAt: '2020-04-10T05:00:00Z', verifiedByName: 'Coordinator', revision: 4 })));
    api.reopen.and.returnValue(of(row({ status: 'Present', revision: 5 })));
    await TestBed.configureTestingModule({ imports: [TeacherAttendancePageComponent], providers: [{ provide: AccessFacade, useValue: createAccessStub() }, { provide: TeacherAttendanceApi, useValue: api }, { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap({ month, teacherId: 'teacher-1' }) } } }] }).compileComponents();
    TestBed.inject(I18nService).setLanguage('en');
    fixture = TestBed.createComponent(TeacherAttendancePageComponent); component = fixture.componentInstance; fixture.detectChanges();
  });

  it('loads deep linked month and teacher and uses server totals across all pages', () => {
    expect(api.list).toHaveBeenCalledWith({ month, teacherId: 'teacher-1', batchId: '', status: '' }, 1);
    expect(component.page()?.summary.totalClasses).toBe(27); expect(component.page()?.items.length).toBe(1);
    expect(fixture.nativeElement.textContent).toContain('27');
  });

  it('offers custom class names and only explicit assigned batches', () => {
    fillSchedule();
    expect(component.availableClasses().map((item) => item.name)).toEqual(['HSC Science']);
    expect(component.availableBatches().map((item) => item.id)).toEqual(['batch-1']);
    expect(component.availableSubjects().map((item) => item.id)).toEqual(['subject-1']);
    expect(component.className(20)).toBe('HSC Science');
  });

  it('rejects class-only assignments, foreign subjects and invalid schedule dates', () => {
    fillSchedule(); component.setSchedule('batchId', 'batch-2'); component.saveSchedule();
    component.setSchedule('batchId', 'batch-1'); component.setSchedule('subjectId', 'subject-2'); component.saveSchedule();
    component.setSchedule('subjectId', 'subject-1'); component.setSchedule('classDate', '2020-02-31'); component.saveSchedule();
    component.setSchedule('classDate', '2020-99-10'); expect(() => component.saveSchedule()).not.toThrow();
    component.setSchedule('classDate', '2020-04-10'); component.setSchedule('endsAt', '08:00'); component.saveSchedule();
    expect(api.schedule).not.toHaveBeenCalled();
  });

  it('sends a dated schedule with one request key and blocks duplicate saves', () => {
    fillSchedule(); component.setSchedule('notes', ' Actual lesson ');
    const pending = new Subject<TeacherClassRow>(); api.schedule.and.returnValue(pending);
    component.saveSchedule(); component.saveSchedule(); expect(api.schedule).toHaveBeenCalledTimes(1);
    expect(api.schedule.calls.mostRecent().args[0]).toEqual(jasmine.objectContaining({ requestId: jasmine.any(String), teacherId: 'teacher-1', classLevel: 20, batchId: 'batch-1', subjectId: 'subject-1', classDate: '2020-04-10', startsAt: '09:00', endsAt: '10:00', notes: 'Actual lesson' }));
    pending.next(row()); expect(component.scheduleOpen()).toBeFalse(); expect(component.selected()?.id).toBe('class-1');
  });

  it('freezes an ambiguous schedule and retries its identical request before navigation', () => {
    fillSchedule(); api.schedule.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 })));
    component.saveSchedule(); const request = api.schedule.calls.mostRecent().args[0];
    component.setSchedule('notes', 'Changed'); component.discardSchedule(); component.selectRow('class-2');
    expect(component.scheduleUncertain()).toBeTrue(); expect(component.schedule().notes).toBe(''); expect(component.canLeavePage()).toBeFalse();
    api.schedule.and.returnValue(of(row())); component.saveSchedule(); expect(api.schedule.calls.mostRecent().args[0]).toEqual(request);
    expect(component.scheduleUncertain()).toBeFalse();
  });

  it('allows correcting a definite schedule rejection with a new request key', () => {
    fillSchedule(); api.schedule.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409 })));
    component.saveSchedule(); const request = api.schedule.calls.mostRecent().args[0];
    component.setSchedule('startsAt', '08:30'); component.saveSchedule();
    expect(component.scheduleUncertain()).toBeFalse(); expect(api.schedule.calls.mostRecent().args[0].requestId).not.toBe(request.requestId);
  });

  it('ignores old assignment responses when a different teacher has been selected', () => {
    fillSchedule(); component.discardSchedule(); component.startSchedule();
    const pending = new Subject<TeacherAssignmentChoices>(); api.assignments.and.returnValue(pending); component.setSchedule('teacherId', 'teacher-1');
    api.assignments.and.returnValue(of({ teacherId: 'teacher-2', assignments: [] })); component.setSchedule('teacherId', 'teacher-2'); pending.next(assignments());
    expect(component.choices()?.teacherId).toBe('teacher-2'); expect(component.availableClasses()).toEqual([]);
  });

  it('keeps unsaved attendance when a late detail response belongs to another row', () => {
    const pending = new Subject<TeacherClassRow>(); api.get.and.returnValue(pending); component.selectRow('old-class');
    api.get.and.returnValue(of(row({ id: 'new-class' }))); component.selectRow('new-class'); component.setAttendance('notes', 'Observed class');
    pending.next(row({ id: 'old-class' })); expect(component.selected()?.id).toBe('new-class'); expect(component.attendance().notes).toBe('Observed class');
    component.selectRow('other-class'); expect(component.selectedId()).toBe('new-class');
    component.discardAttendance(); api.get.and.callFake((id) => of(row({ id }))); component.selectRow('other-class'); expect(component.selectedId()).toBe('other-class');
  });

  it('marks attendance with the saved revision and actual arrival without confirming automatically', () => {
    component.selectRow('class-1'); component.setAttendance('status', 'Late'); component.setAttendance('arrivalTime', '09:15'); component.setAttendance('notes', 'Traffic'); component.saveAttendance();
    expect(api.mark).toHaveBeenCalledWith('class-1', { revision: 2, status: 'Late', arrivalTime: '09:15', notes: 'Traffic' });
    expect(api.confirm).not.toHaveBeenCalled(); expect(component.attendanceDirty()).toBeFalse();
  });

  it('requires a completed past class with Present or Late before confirmation', () => {
    component.selectRow('class-1'); component.confirmClass(); expect(api.confirm).not.toHaveBeenCalled();
    api.get.and.returnValue(of(row({ id: 'class-2', status: 'Present', classDate: '2099-04-10' }))); component.selectRow('class-2'); component.confirmClass(); expect(api.confirm).not.toHaveBeenCalled();
    api.get.and.returnValue(of(row({ id: 'class-3', status: 'Late' }))); component.selectRow('class-3'); component.confirmClass();
    expect(api.confirm).toHaveBeenCalledWith('class-3', 2); expect(component.selected()?.isCompleted).toBeTrue();
  });

  it('clears an existing actual arrival when changing presence to cancellation', () => {
    api.get.and.returnValue(of(row({ status: 'Present', arrivalTime: '09:03:00' }))); component.selectRow('class-1');
    expect(component.attendance().arrivalTime).toBe('09:03'); component.setAttendance('status', 'Cancelled'); component.saveAttendance();
    expect(api.mark).toHaveBeenCalledWith('class-1', jasmine.objectContaining({ status: 'Cancelled', arrivalTime: null }));
  });

  it('rejects future presence and absence before the scheduled end', () => {
    api.get.and.returnValue(of(row({ classDate: '2099-04-10' }))); component.selectRow('class-1');
    component.setAttendance('status', 'Present'); component.saveAttendance(); component.setAttendance('status', 'Absent'); component.saveAttendance(); expect(api.mark).not.toHaveBeenCalled();
    component.setAttendance('status', 'Cancelled'); component.saveAttendance(); expect(api.mark).toHaveBeenCalledWith('class-1', jasmine.objectContaining({ status: 'Cancelled' }));
  });

  it('shows marker and verifier audit and requires a reason before reopening', () => {
    api.get.and.returnValue(of(row({ status: 'Present', isCompleted: true, markedAt: '2020-04-10T04:00:00Z', markedByName: 'Observer', verifiedAt: '2020-04-10T05:00:00Z', verifiedByName: 'Coordinator' })));
    component.selectRow('class-1'); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Observer'); expect(fixture.nativeElement.textContent).toContain('Coordinator');
    component.reopenClass(); expect(api.reopen).not.toHaveBeenCalled(); component.reopenReason = ' Correct observation '; component.reopenClass();
    expect(api.reopen).toHaveBeenCalledWith('class-1', 2, 'Correct observation');
  });

  it('locks the entire payroll month even when an absent row has no payroll id', () => {
    api.get.and.returnValue(of(row({ status: 'Absent', isPayrollLocked: true, payrollId: null })));
    component.selectRow('class-1'); component.setAttendance('status', 'Present'); component.saveAttendance(); component.confirmClass();
    expect(component.canMark()).toBeFalse(); expect(component.canConfirm()).toBeFalse(); expect(api.mark).not.toHaveBeenCalled(); expect(api.confirm).not.toHaveBeenCalled();
    fixture.detectChanges(); expect(fixture.nativeElement.querySelector('.mark-form')).toBeNull();
  });

  it('ignores a late list response and preserves all server summary counts', () => {
    const pending = new Subject<TeacherClassPage>(); api.list.and.returnValue(pending); component.loadClasses();
    api.list.and.returnValue(of(page([row({ id: 'new-class' })]))); component.filters.batchId = 'batch-1'; component.applyFilters();
    pending.next(page([row({ id: 'old-class' })])); expect(component.page()?.items[0].id).toBe('new-class'); expect(component.page()?.summary.verifiedCompletedCount).toBe(8);
  });

  it('explains an empty coordinator scope and allows retrying failed options', () => {
    api.options.and.returnValue(throwError(() => new HttpErrorResponse({ status: 503 }))); component.loadContext(); expect(component.contextFailed()).toBeTrue();
    api.options.and.returnValue(of({ classes: [], batches: [], subjects: [] })); component.loadContext(); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('assign you as a batch coordinator'); expect(component.contextFailed()).toBeFalse();
  });

  it('prints all matching pages with escaped teacher text and confirmation audit', () => {
    const write = jasmine.createSpy('write'); const close = jasmine.createSpy('close');
    spyOn(window, 'open').and.returnValue({ document: { open: jasmine.createSpy(), write, close: jasmine.createSpy() }, focus: jasmine.createSpy(), close } as unknown as Window);
    api.list.and.callFake((_filters, number, size) => of(page([row({ id: number === 1 ? 'one' : 'two', teacherName: '<script>bad</script>', isCompleted: true, verifiedByName: 'Coordinator', verifiedAt: '2020-04-10T05:00:00Z' })], { totalCount: 2, totalPages: 2, page: number ?? 1, pageSize: size ?? 100 })));
    component.printHistory(); expect(api.list).toHaveBeenCalledWith(jasmine.any(Object), 2, 100);
    const html = write.calls.mostRecent().args[0] as string;
    expect(html).toContain('&lt;script&gt;'); expect(html).not.toContain('<script>'); expect(html).toContain('Coordinator'); expect(html).toContain('overflow-wrap:anywhere'); expect(close).not.toHaveBeenCalled();
  });

  it('refuses an oversized or changing print result without rendering a partial history', () => {
    const write = jasmine.createSpy('write'); const close = jasmine.createSpy('close');
    spyOn(window, 'open').and.returnValue({ document: { open: jasmine.createSpy(), write, close: jasmine.createSpy() }, focus: jasmine.createSpy(), close } as unknown as Window);
    api.list.and.returnValue(of(page([row()], { totalCount: 1001, totalPages: 11 }))); component.printHistory(); expect(close).toHaveBeenCalled(); expect(write).not.toHaveBeenCalled();
    api.list.and.returnValue(of(page([row()], { totalCount: 2, totalPages: 1 }))); component.printHistory(); expect(write).not.toHaveBeenCalled(); expect(component.printing()).toBeFalse();
  });
});
