import { AccessFacade } from '../../../core/access/access.facade';
import { createAccessStub } from '../../../core/access/access.testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Actions } from '@ngrx/effects';
import { Action, provideStore } from '@ngrx/store';
import { of, Subject } from 'rxjs';
import { AuthFacade } from '../../../core/auth/auth.facade';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AcademicApi } from '../../academic/data/academic.api';
import { AcademicBatch } from '../../academic/data/academic.models';
import { Student } from '../data/student.models';
import { studentsFeature } from '../store/students.reducer';
import { StudentsPageComponent } from './students-page.component';

describe('Student academic dropdowns', () => {
  let fixture: ComponentFixture<StudentsPageComponent>;
  let component: StudentsPageComponent;
  let api: jasmine.SpyObj<AcademicApi>;
  const role = signal('Admin');

  const batch = (classLevel: number, id = 'morning'): AcademicBatch => ({
    id, classLevel, name: 'Morning', code: null, coordinatorUserId: null, coordinatorName: null,
  });
  const learner: Student = {
    id: 'learner-1', studentNo: 'ST-001', fullName: 'Amina Rahman', classLevel: 8,
    batchId: 'morning', batchName: 'Morning', guardianPhone: '+8801712345678',
    deviceUserId: null, isActive: true, createdAt: '2026-12-01T00:00:00Z',
    deactivatedAt: null, hasPhoto: false, photoUpdatedAt: null,
  };

  beforeEach(async () => {
    role.set('Admin');
    api = jasmine.createSpyObj<AcademicApi>('AcademicApi', ['classes', 'batches', 'createClass', 'createBatch']);
    api.classes.and.returnValue(of([
      { classLevel: 2, name: 'Class 2', subjectCount: 0, batchCount: 0 },
      { classLevel: 8, name: 'Class 8', subjectCount: 0, batchCount: 1 },
    ]));
    api.batches.and.callFake((level) => of(level === 8 ? [batch(8)] : []));
    api.createClass.and.returnValue(of({ classLevel: 5, name: 'Class 5', subjectCount: 0, batchCount: 0 }));
    api.createBatch.and.returnValue(of(batch(8, 'evening')));
    await TestBed.configureTestingModule({
      imports: [StudentsPageComponent],
      providers: [{ provide: AccessFacade, useValue: createAccessStub(() => role()) },
        provideStore({ students: studentsFeature.reducer }),
        { provide: Actions, useValue: new Actions(new Subject<Action>()) },
        { provide: AcademicApi, useValue: api },
        { provide: AuthFacade, useValue: { session: () => ({ user: { role: role() } }) } },
      ],
    }).compileComponents();
    TestBed.inject(I18nService).setLanguage('en');
    fixture = TestBed.createComponent(StudentsPageComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('selects the actual class level when the saved catalogue has gaps', () => {
    component.openCreateForm();
    fixture.detectChanges();
    const select = fixture.nativeElement.querySelector('#classLevel') as HTMLSelectElement;
    expect(Array.from(select.options).slice(1).map((option) => option.textContent?.trim()))
      .toEqual(['Class 2', 'Class 8']);

    select.value = select.options[2].value;
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    expect(component.studentForm.controls.classLevel.value).toBe(8);
    expect(api.batches).toHaveBeenCalledWith(8);
    expect(component.createBatches()[0].classLevel).toBe(8);
  });

  it('preserves the learner class and batch when opening edit', () => {
    component.openEditForm(learner);
    fixture.detectChanges();

    expect(component.editStudentForm.controls.classLevel.value).toBe(8);
    expect(component.editStudentForm.controls.batchId.value).toBe('morning');
    const select = fixture.nativeElement.querySelector('#edit-classLevel') as HTMLSelectElement;
    expect(select.selectedOptions[0].textContent?.trim()).toBe('Class 8');
  });

  it('creates and selects a missing class without losing the learner draft', () => {
    component.openCreateForm();
    component.studentForm.controls.fullName.setValue('Amina Rahman');
    component.openAcademicSetup('create', 'class');
    component.academicSetupForm.controls.classLevel.setValue(5);
    component.saveAcademicSetup();

    expect(api.createClass).toHaveBeenCalledWith({ classLevel: 5 });
    expect(component.classLevels()).toContain(5);
    expect(component.studentForm.controls.classLevel.value).toBe(5);
    expect(component.studentForm.controls.fullName.value).toBe('Amina Rahman');
    expect(component.academicSaving()).toBeFalse();
  });

  it('creates a batch for the selected class and selects the result', () => {
    component.openCreateForm();
    component.studentForm.controls.classLevel.setValue(8);
    component.openAcademicSetup('create', 'batch');
    component.academicSetupForm.patchValue({ name: 'Evening', code: 'EV-08' });
    component.saveAcademicSetup();

    expect(api.createBatch).toHaveBeenCalledWith({ classLevel: 8, name: 'Evening', code: 'EV-08' });
    expect(component.studentForm.controls.batchId.value).toBe('evening');
    expect(component.createBatches().some((item) => item.id === 'evening')).toBeTrue();
  });

  it('creates a custom class and uses its name instead of its internal numeric key', () => {
    api.createClass.and.returnValue(of({ classLevel: 13, name: 'Nursery', subjectCount: 0, batchCount: 0 }));
    component.openCreateForm();
    component.openAcademicSetup('create', 'class');
    component.setClassCreationMode('custom');
    component.academicSetupForm.controls.name.setValue('  Nursery  ');
    component.saveAcademicSetup();
    fixture.detectChanges();

    expect(api.createClass).toHaveBeenCalledWith({ name: 'Nursery' });
    expect(component.studentForm.controls.classLevel.value).toBe(13);
    expect(component.studentForm.controls.classLevel.valid).toBeTrue();
    expect(component.classLabel(13)).toBe('Nursery');
    const select = fixture.nativeElement.querySelector('#classLevel') as HTMLSelectElement;
    expect(select.selectedOptions[0].textContent?.trim()).toBe('Nursery');
  });

  it('uses the custom class key when creating its batch', () => {
    api.classes.and.returnValue(of([{ classLevel: 13, name: 'HSC Science', subjectCount: 0, batchCount: 0 }]));
    api.createBatch.and.returnValue(of(batch(13, 'hsc-evening')));
    component.openCreateForm();
    component.studentForm.controls.classLevel.setValue(13);
    component.openAcademicSetup('create', 'batch');
    component.academicSetupForm.patchValue({ name: 'Evening', code: '' });
    component.saveAcademicSetup();

    expect(api.createBatch).toHaveBeenCalledWith({ classLevel: 13, name: 'Evening', code: null });
    expect(component.studentForm.controls.batchId.value).toBe('hsc-evening');
    expect(component.classLabel(13)).toBe('HSC Science');
  });

  it('selects an existing custom class by name without creating a duplicate', () => {
    api.classes.and.returnValue(of([{ classLevel: 13, name: 'Nursery', subjectCount: 0, batchCount: 0 }]));
    component.openCreateForm();
    component.openAcademicSetup('create', 'class');
    component.setClassCreationMode('custom');
    component.academicSetupForm.controls.name.setValue('  nursery  ');
    component.saveAcademicSetup();

    expect(api.createClass).not.toHaveBeenCalled();
    expect(component.studentForm.controls.classLevel.value).toBe(13);
  });

  it('ignores batches returned for a previously selected class', () => {
    const earlier = new Subject<AcademicBatch[]>();
    const current = new Subject<AcademicBatch[]>();
    api.batches.and.callFake((level) => level === 2 ? earlier : current);
    component.openCreateForm();
    component.studentForm.controls.classLevel.setValue(2);
    component.studentForm.controls.classLevel.setValue(8);
    current.next([batch(8)]);
    earlier.next([batch(2, 'wrong-class')]);

    expect(component.createBatches().map((item) => item.id)).toEqual(['morning']);
    expect(component.studentForm.controls.classLevel.value).toBe(8);
    expect(component.createBatchesLoading()).toBeFalse();
  });

  it('lets teachers select saved options without exposing setup creation', () => {
    role.set('Teacher');
    component.openCreateForm();
    fixture.detectChanges();

    expect(component.classLevels()).toEqual([2, 8]);
    expect(fixture.nativeElement.querySelector('.setup-label button')).toBeNull();
    component.openAcademicSetup('create', 'class');
    expect(component.academicEditor()).toBeNull();
    expect(api.createClass).not.toHaveBeenCalled();
  });
});
