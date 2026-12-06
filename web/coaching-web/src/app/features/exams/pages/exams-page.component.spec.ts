import { AccessFacade } from '../../../core/access/access.facade';
import { createAccessStub } from '../../../core/access/access.testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, Subject, BehaviorSubject } from 'rxjs';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AcademicApi } from '../../academic/data/academic.api';
import { AcademicClassSummary } from '../../academic/data/academic.models';
import { ExamsApi } from '../data/exams.api';
import { ExamRegister, ExamSummary } from '../data/exams.models';
import { ExamsPageComponent } from './exams-page.component';

describe('Exams workflow', () => {
  let fixture: ComponentFixture<ExamsPageComponent>;
  let component: ExamsPageComponent;
  let api: jasmine.SpyObj<ExamsApi>;
  let academic: jasmine.SpyObj<AcademicApi>;
  let searchParams: BehaviorSubject<ReturnType<typeof convertToParamMap>>;
  const classes: AcademicClassSummary[] = [{ classLevel: 13, name: 'Nursery', subjectCount: 1, batchCount: 1 }];

  function register(id = 'exam-1'): ExamRegister {
    return {
      exam: {
        id, title: 'Literacy assessment', classLevel: 13, className: 'Nursery', batchId: 'batch-1', batchName: 'Morning',
        subjectId: 'subject-1', subjectName: 'Early literacy', examDate: '2026-12-02', totalMarks: 100, passMarks: 40,
        isPublished: false, publishedAt: null, createdAt: '2026-12-02T00:00:00Z', totalStudents: 2, markedCount: 0,
      },
      rows: ['student-1', 'student-2'].map((studentId, index) => ({
        studentId, studentNo: `NUR-00${index + 1}`, fullName: `Learner ${index + 1}`, score: null,
        isAbsent: false, percentage: null, result: 'Unmarked', rank: null, markedAt: null,
      })),
      summary: { totalStudents: 2, markedCount: 0, pendingCount: 2, absentCount: 0, passedCount: 0, failedCount: 0, averageScore: null, highestScore: null },
    };
  }

  beforeEach(async () => {
    searchParams = new BehaviorSubject(convertToParamMap({}));
    api = jasmine.createSpyObj<ExamsApi>('ExamsApi', ['list', 'register', 'create', 'saveMarks', 'publish', 'reopen']);
    academic = jasmine.createSpyObj<AcademicApi>('AcademicApi', ['classes', 'subjects', 'batches']);
    academic.classes.and.returnValue(of(classes));
    academic.subjects.and.returnValue(of([{ id: 'subject-1', classLevel: 13, name: 'Early literacy', code: 'LIT' }]));
    academic.batches.and.returnValue(of([{ id: 'batch-1', classLevel: 13, name: 'Morning', code: null, coordinatorUserId: null, coordinatorName: null }]));
    api.list.and.returnValue(of([register().exam]));
    api.register.and.callFake((id) => of(register(id)));
    api.saveMarks.and.returnValue(of(register()));
    api.publish.and.returnValue(of({ ...register(), exam: { ...register().exam, isPublished: true } }));
    api.reopen.and.returnValue(of(register()));
    await TestBed.configureTestingModule({
      imports: [ExamsPageComponent],
      providers: [{ provide: AccessFacade, useValue: createAccessStub() }, { provide: ExamsApi, useValue: api }, { provide: AcademicApi, useValue: academic }, { provide: ActivatedRoute, useValue: { queryParamMap: searchParams.asObservable() } }],
    }).compileComponents();
    TestBed.inject(I18nService).setLanguage('en');
    fixture = TestBed.createComponent(ExamsPageComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('keeps a directly selected search register while the class directory reloads', () => {
    const id = 'a2000000-0000-4000-8000-000000000001';
    searchParams.next(convertToParamMap({ examId: id }));
    expect(api.register).toHaveBeenCalledWith(id);
    expect(component.selectedExamId()).toBe(id);
    expect(component.register()?.exam.id).toBe(id);
    expect(component.selectedClassLevel()).toBe(13);
  });

  it('loads exams for a custom class and renders the saved class name', () => {
    expect(component.selectedClassLevel()).toBe(13);
    expect(api.list).toHaveBeenCalled();
    expect(component.register()?.exam.className).toBe('Nursery');
    expect(fixture.nativeElement.textContent).toContain('Nursery');
  });

  it('saves zero as a score and absence as null in one submission', () => {
    const rows = component.register()!.rows;
    component.setScore(rows[0], '0');
    component.setAbsent(rows[1], true);
    component.saveMarks();

    expect(api.saveMarks).toHaveBeenCalledWith('exam-1', [
      { studentId: 'student-1', score: 0, isAbsent: false },
      { studentId: 'student-2', score: null, isAbsent: true },
    ]);
    expect(component.draftCount()).toBe(0);
  });

  it('can clear a saved result back to unmarked', () => {
    const saved = register();
    saved.rows[0] = { ...saved.rows[0], score: 60, result: 'Pass', percentage: 60 };
    component.register.set(saved);
    component.setScore(saved.rows[0], '');
    component.saveMarks();

    expect(api.saveMarks).toHaveBeenCalledWith('exam-1', [{ studentId: 'student-1', score: null, isAbsent: false }]);
  });

  it('rejects a score outside the total or with excessive precision before saving any row', () => {
    const row = component.register()!.rows[0];
    component.setScore(row, '100.01');
    component.saveMarks();
    expect(api.saveMarks).not.toHaveBeenCalled();
    expect(component.draftCount()).toBe(1);
    component.setScore(row, '50.123');
    component.saveMarks();
    expect(api.saveMarks).not.toHaveBeenCalled();
  });

  it('protects unsaved results when another exam is selected', () => {
    component.setScore(component.register()!.rows[0], '25');
    component.selectExam('exam-2');

    expect(component.selectedExamId()).toBe('exam-1');
    expect(component.draftCount()).toBe(1);
    expect(component.error()).toBeTruthy();
    expect(api.register).not.toHaveBeenCalledWith('exam-2');
  });

  it('does not let a delayed exam list replace a newer selection and its drafts', () => {
    const pending = new Subject<ExamSummary[]>();
    api.list.and.returnValue(pending);
    component.refreshExams();
    component.selectExam('exam-2');
    component.setScore(component.register()!.rows[0], '70');
    pending.next([register().exam, register('exam-2').exam]);

    expect(component.selectedExamId()).toBe('exam-2');
    expect(component.register()?.exam.id).toBe('exam-2');
    expect(component.draftCount()).toBe(1);
    expect(component.scoreValue(component.register()!.rows[0])).toBe('70');
  });

  it('does not discard marks entered while the class catalogue is refreshing', () => {
    const pending = new Subject<AcademicClassSummary[]>();
    academic.classes.and.returnValue(pending);
    component.loadClasses();
    component.setScore(component.register()!.rows[0], '70');
    pending.next(classes);

    expect(component.register()?.exam.id).toBe('exam-1');
    expect(component.draftCount()).toBe(1);
  });

  it('requires complete saved results before publishing and locks published marks', () => {
    component.publishResults();
    expect(api.publish).not.toHaveBeenCalled();
    const completed = register();
    completed.summary.pendingCount = 0;
    completed.summary.markedCount = 2;
    completed.rows = completed.rows.map((row) => ({ ...row, score: 60, result: 'Pass' }));
    component.register.set(completed);
    component.publishResults();
    expect(api.publish).toHaveBeenCalledWith('exam-1');
    component.setScore(component.register()!.rows[0], '5');
    expect(component.draftCount()).toBe(0);
  });

  it('does not print a register containing unsaved score changes', () => {
    const popup = spyOn(window, 'open');
    component.setScore(component.register()!.rows[0], '70');
    component.printResults();
    expect(popup).not.toHaveBeenCalled();
    expect(component.error()).toBeTruthy();
  });
});
