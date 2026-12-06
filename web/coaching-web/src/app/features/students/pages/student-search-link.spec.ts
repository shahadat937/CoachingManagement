import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { Actions } from '@ngrx/effects';
import { Action, provideStore } from '@ngrx/store';
import { BehaviorSubject, Subject, of } from 'rxjs';
import { AccessFacade } from '../../../core/access/access.facade';
import { AuthFacade } from '../../../core/auth/auth.facade';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AcademicApi } from '../../academic/data/academic.api';
import { Student } from '../data/student.models';
import { StudentsApi } from '../data/students.api';
import { studentsFeature } from '../store/students.reducer';
import { StudentsPageComponent } from './students-page.component';

describe('Student search result selection', () => {
  const firstId = 'a1000000-0000-4000-8000-000000000001';
  const secondId = 'a1000000-0000-4000-8000-000000000002';
  let fixture: ComponentFixture<StudentsPageComponent>;
  let component: StudentsPageComponent;
  let params: BehaviorSubject<ReturnType<typeof convertToParamMap>>;
  let api: jasmine.SpyObj<StudentsApi>;
  const session = signal({ user: { id: 'search-viewer', role: 'Guardian' } });
  const learner = (id: string): Student => ({ id, fullName: id === firstId ? 'Off-page learner' : 'Latest learner',
    studentNo: 'DEMO-ST-0001', classLevel: 8, batchId: null, batchName: null, guardianPhone: '01700000001',
    deviceUserId: null, isActive: true, createdAt: '2026-12-01T00:00:00Z', deactivatedAt: null, hasPhoto: false, photoUpdatedAt: null });

  beforeEach(async () => {
    params = new BehaviorSubject(convertToParamMap({}));
    api = jasmine.createSpyObj<StudentsApi>('StudentsApi', ['get']);
    api.get.and.callFake((id) => of(learner(id)));
    await TestBed.configureTestingModule({ imports: [StudentsPageComponent], providers: [
      provideStore({ students: studentsFeature.reducer }),
      { provide: Actions, useValue: new Actions(new Subject<Action>()) },
      { provide: AcademicApi, useValue: { classes: () => of([]) } },
      { provide: StudentsApi, useValue: api },
      { provide: AuthFacade, useValue: { session } },
      { provide: AccessFacade, useValue: { can: (permission: string) => permission === 'students.view' } },
      { provide: ActivatedRoute, useValue: { queryParamMap: params.asObservable() } },
    ] }).compileComponents();
    TestBed.inject(I18nService).setLanguage('en');
    fixture = TestBed.createComponent(StudentsPageComponent); component = fixture.componentInstance; fixture.detectChanges();
  });

  it('opens an off-page student without edit permission or changing the directory', () => {
    params.next(convertToParamMap({ studentId: firstId })); fixture.detectChanges();
    expect(api.get).toHaveBeenCalledOnceWith(firstId);
    expect(component.linkedStudent()?.id).toBe(firstId);
    expect(component.students()).toEqual([]);
    expect(component.editingStudent()).toBeNull(); expect(component.formOpen()).toBeFalse();
    expect((fixture.nativeElement as HTMLElement).querySelector('.search-result')?.textContent).toContain('Off-page learner');
  });

  it('ignores a delayed earlier record after another result was selected', () => {
    const first = new Subject<Student>(), latest = new Subject<Student>();
    api.get.and.callFake((id) => id === firstId ? first : latest);
    params.next(convertToParamMap({ studentId: firstId }));
    params.next(convertToParamMap({ studentId: secondId }));
    latest.next(learner(secondId)); first.next(learner(firstId));
    expect(component.linkedStudent()?.id).toBe(secondId);
  });

  it('does not send malformed record identifiers to the API', () => {
    params.next(convertToParamMap({ studentId: '../another-user' }));
    expect(api.get).not.toHaveBeenCalled(); expect(component.linkedStudentError()).toBe('students.searchResultUnavailable');
  });
});
