import { AccessFacade } from '../../../core/access/access.facade';
import { createAccessStub } from '../../../core/access/access.testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Actions } from '@ngrx/effects';
import { Action, provideStore, Store } from '@ngrx/store';
import { of, Subject } from 'rxjs';
import { AuthFacade } from '../../../core/auth/auth.facade';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AcademicApi } from '../../academic/data/academic.api';
import { AcademicBatch } from '../../academic/data/academic.models';
import { Student } from '../data/student.models';
import { StudentsActions } from '../store/students.actions';
import { studentsFeature } from '../store/students.reducer';
import { StudentsPageComponent } from './students-page.component';

describe('Student academic dropdowns', () => {
  let fixture: ComponentFixture<StudentsPageComponent>;
  let component: StudentsPageComponent;
  let api: jasmine.SpyObj<AcademicApi>;
  let actions: Subject<Action>;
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
    actions = new Subject<Action>();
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
        { provide: Actions, useValue: new Actions(actions) },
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

  function enterValue(selector: string, value: string): void {
    const field = fixture.nativeElement.querySelector(selector) as HTMLInputElement | HTMLTextAreaElement;
    expect(field).withContext(selector).not.toBeNull();
    field.value = value;
    field.dispatchEvent(new Event('input'));
  }

  function fillRequiredCreateFields(): void {
    component.studentForm.patchValue({ studentNo: learner.studentNo, fullName: learner.fullName,
      classLevel: learner.classLevel, guardianPhone: learner.guardianPhone });
    component.studentForm.controls.batchId.setValue('morning');
  }

  it('saves Bangla name, a free-text session and multiline addresses from the add form', () => {
    component.openCreateForm();
    fillRequiredCreateFields();
    fixture.detectChanges();
    enterValue('#fullNameBangla', '  আমিনা রহমান  ');
    enterValue('#educationSession', '  2026-2027  ');
    enterValue('#presentAddress', '  বাড়ি ১০\nঢাকা  ');
    enterValue('#permanentAddress', '  গ্রাম: ফুলপুর\nময়মনসিংহ  ');
    const dispatch = spyOn(TestBed.inject(Store), 'dispatch');

    component.createStudent();

    expect(dispatch).toHaveBeenCalledOnceWith(StudentsActions.create({ request: {
      studentNo: learner.studentNo, fullName: learner.fullName, classLevel: 8,
      batchId: 'morning', batchName: 'Morning', guardianPhone: learner.guardianPhone, deviceUserId: null,
      fullNameBangla: 'আমিনা রহমান', educationSession: '2026-2027',
      presentAddress: 'বাড়ি ১০\nঢাকা', permanentAddress: 'গ্রাম: ফুলপুর\nময়মনসিংহ',
    } }));
  });

  it('prefills saved details on edit and submits changes while preserving class and batch', () => {
    component.openEditForm({ ...learner, fullNameBangla: 'আমিনা রহমান', educationSession: '2025-2026',
      presentAddress: 'পুরোনো বাসা\nঢাকা', permanentAddress: 'ফুলপুর\nময়মনসিংহ' });
    fixture.detectChanges();
    expect((fixture.nativeElement.querySelector('#edit-fullNameBangla') as HTMLInputElement).value).toBe('আমিনা রহমান');
    expect((fixture.nativeElement.querySelector('#edit-educationSession') as HTMLInputElement).value).toBe('2025-2026');
    expect((fixture.nativeElement.querySelector('#edit-presentAddress') as HTMLTextAreaElement).value).toBe('পুরোনো বাসা\nঢাকা');
    expect((fixture.nativeElement.querySelector('#edit-permanentAddress') as HTMLTextAreaElement).value).toBe('ফুলপুর\nময়মনসিংহ');
    enterValue('#edit-fullNameBangla', '  আমিনা আক্তার  ');
    enterValue('#edit-educationSession', '  HSC 2027  ');
    enterValue('#edit-presentAddress', '  নতুন বাসা\nঢাকা  ');
    enterValue('#edit-permanentAddress', ' \n ');
    const dispatch = spyOn(TestBed.inject(Store), 'dispatch');

    component.updateStudent();

    expect(dispatch).toHaveBeenCalledOnceWith(StudentsActions.update({ studentId: learner.id, request: {
      studentNo: learner.studentNo, fullName: learner.fullName, classLevel: 8,
      batchId: 'morning', batchName: 'Morning', guardianPhone: learner.guardianPhone, deviceUserId: null,
      fullNameBangla: 'আমিনা আক্তার', educationSession: 'HSC 2027', presentAddress: 'নতুন বাসা\nঢাকা', permanentAddress: null,
    } }));
  });

  it('keeps the added details optional, sends whitespace as null, and clears the next draft', () => {
    component.openCreateForm();
    fillRequiredCreateFields();
    component.studentForm.patchValue({ fullNameBangla: '  ', educationSession: '', presentAddress: '\n ', permanentAddress: '' });
    expect(component.studentForm.valid).toBeTrue();
    const dispatch = spyOn(TestBed.inject(Store), 'dispatch');
    component.createStudent();
    expect(dispatch).toHaveBeenCalledWith(StudentsActions.create({ request: {
      studentNo: learner.studentNo, fullName: learner.fullName, classLevel: 8,
      batchId: 'morning', batchName: 'Morning', guardianPhone: learner.guardianPhone, deviceUserId: null,
      fullNameBangla: null, educationSession: null, presentAddress: null, permanentAddress: null,
    } }));

    component.studentForm.patchValue({ fullNameBangla: 'আমিনা', educationSession: '2026', presentAddress: 'ঢাকা', permanentAddress: 'খুলনা' });
    component.closeCreateForm();
    component.openCreateForm();
    for (const name of ['fullNameBangla', 'educationSession', 'presentAddress', 'permanentAddress'] as const) {
      expect(component.studentForm.controls[name].value).toBe('');
    }
    component.closeCreateForm();
    component.openEditForm(learner);
    for (const name of ['fullNameBangla', 'educationSession', 'presentAddress', 'permanentAddress'] as const) {
      expect(component.editStudentForm.controls[name].value).toBe('');
      expect(component.editStudentForm.controls[name].valid).toBeTrue();
    }
    expect(component.editStudentForm.valid).toBeTrue();
  });

  it('checks optional-field length boundaries and displays Bangla validation in both forms', () => {
    TestBed.inject(I18nService).setLanguage('bn');
    component.openCreateForm();
    fillRequiredCreateFields();
    component.openEditForm(learner);
    const limits = { fullNameBangla: 256, educationSession: 64, presentAddress: 1000, permanentAddress: 1000 };
    for (const name of Object.keys(limits) as (keyof typeof limits)[]) {
      for (const form of [component.studentForm, component.editStudentForm]) {
        const control = form.controls[name];
        control.setValue('ক'.repeat(limits[name]));
        expect(control.valid).withContext(`${name} accepts its maximum length`).toBeTrue();
        control.setValue('ক'.repeat(limits[name] + 1));
        control.markAsTouched();
        expect(control.hasError('maxlength')).withContext(name).toBeTrue();
      }
    }
    const dispatch = spyOn(TestBed.inject(Store), 'dispatch');
    component.createStudent();
    component.updateStudent();
    expect(dispatch).not.toHaveBeenCalled();
    fixture.detectChanges();
    const errors = Array.from(fixture.nativeElement.querySelectorAll('.field-error') as NodeListOf<HTMLElement>)
      .map((element) => element.textContent?.trim());
    expect(errors).toContain('বাংলা নাম সর্বোচ্চ ২৫৬ অক্ষরের হতে পারে।');
    expect(errors).toContain('শিক্ষাবর্ষ সর্বোচ্চ ৬৪ অক্ষরের হতে পারে।');
    expect(errors).toContain('বর্তমান ঠিকানা সর্বোচ্চ ১০০০ অক্ষরের হতে পারে।');
    expect(errors).toContain('স্থায়ী ঠিকানা সর্বোচ্চ ১০০০ অক্ষরের হতে পারে।');
    expect(component.feedbackMessage('Student name in Bangla must be 256 characters or fewer.'))
      .toBe('বাংলা নাম সর্বোচ্চ ২৫৬ অক্ষরের হতে পারে।');
  });

  it('retains returned details while retrying a replacement photo after an edit', () => {
    component.openEditForm(learner);
    const photo = new File(['photo'], 'student.png', { type: 'image/png' });
    component.editSelectedPhoto.set(photo);
    const dispatch = spyOn(TestBed.inject(Store), 'dispatch');
    const updated = { ...learner, fullNameBangla: 'আমিনা রহমান', educationSession: '2026-2027',
      presentAddress: 'বাড়ি ১০\nঢাকা', permanentAddress: 'ফুলপুর' };

    actions.next(StudentsActions.updateSuccess({ student: updated }));

    expect(component.editStudentForm.getRawValue()).toEqual(jasmine.objectContaining({
      fullNameBangla: updated.fullNameBangla, educationSession: updated.educationSession,
      presentAddress: updated.presentAddress, permanentAddress: updated.permanentAddress,
      classLevel: 8, batchId: 'morning',
    }));
    expect(dispatch).toHaveBeenCalledOnceWith(StudentsActions.uploadPhoto({ studentId: learner.id, photo }));
    expect(component.editStudentForm.pristine).toBeTrue();
  });
});
