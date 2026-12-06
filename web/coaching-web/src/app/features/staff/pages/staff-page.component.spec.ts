import { AccessFacade } from '../../../core/access/access.facade';
import { createAccessStub } from '../../../core/access/access.testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Subject, of, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { StaffApi } from '../data/staff.api';
import { EmploymentType, PayrollDetail, StaffDetail, StaffPage, StaffPaymentType, StaffProfile, StaffType, TeacherPayrollPreview } from '../data/staff.models';
import { StaffPageComponent } from './staff-page.component';

describe('Teachers and staff workflow', () => {
  let component: StaffPageComponent;
  let fixture: ComponentFixture<StaffPageComponent>;
  let api: jasmine.SpyObj<StaffApi>;
  const month = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Dhaka', year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date()).slice(0, 7);
  const year = Number(month.slice(0, 4));
  function staff(overrides: Partial<StaffProfile> = {}): StaffProfile {
    return { id: 'staff-1', staffNo: 'T-001', fullName: 'Test Teacher', staffType: 'Teacher', employmentType: 'FullTime', paymentType: 'FixedSalary', rate: 100.25,
      phone: null, designation: null, joinedOn: '2000-01-01', isActive: true, deactivatedAt: null, revision: 0, createdAt: '2026-01-01T00:00:00Z', ...overrides };
  }
  function payroll(id = 'payroll-1', overrides: Partial<PayrollDetail['payroll']> = {}): PayrollDetail {
    return { payroll: { id, staffId: 'staff-1', staffNo: 'T-001', staffName: 'Test Teacher', staffType: 'Teacher', employmentType: 'FullTime', paymentType: 'FixedSalary',
      month, rate: 100.25, units: 1, amount: 100.25, paidAmount: 0, balance: 100.25, status: 'Unpaid', revision: 0, createdAt: '2026-01-01T00:00:00Z', adjustmentReason: null, ...overrides }, payments: [] };
  }
  function detail(id = 'staff-1', historyYear = year): StaffDetail { return { staff: staff({ id }), year: historyYear, payrolls: [payroll().payroll, payroll('payroll-2').payroll] }; }
  function page(): StaffPage { return { items: [staff()], totalCount: 25, page: 1, pageSize: 10, totalPages: 3 }; }
  function fillProfile(): void {
    component.setProfile('staffNo', 'T-001'); component.setProfile('fullName', ' Test   Teacher '); component.setProfile('rate', '100.25');
  }
  beforeEach(async () => {
    api = jasmine.createSpyObj<StaffApi>('StaffApi', ['list', 'create', 'update', 'detail', 'setActive', 'prepare', 'payroll', 'correct', 'pay', 'payrollPreview', 'teachingOptions', 'teachingAssignments', 'saveTeachingAssignments']);
    api.list.and.returnValue(of(page()));
    api.detail.and.callFake((id, selectedYear) => of(detail(id, selectedYear)));
    api.payroll.and.callFake((id) => of(payroll(id)));
    api.create.and.returnValue(of(staff()));
    api.update.and.returnValue(of(staff({ revision: 1 })));
    api.setActive.and.returnValue(of(staff({ isActive: false, revision: 1 })));
    api.prepare.and.returnValue(of(payroll()));
    api.payrollPreview.and.callFake((id, selectedMonth) => of({ teacherId: id, month: selectedMonth, verifiedClasses: 3, pendingClasses: 0, totalClasses: 3, isPastMonth: selectedMonth < month, hasPayroll: false, isAttendanceBasedPayroll: true, canPrepare: selectedMonth < month }));
    api.correct.and.returnValue(of(payroll('payroll-1', { rate: 50.25, amount: 50.25, balance: 50.25, revision: 1, adjustmentReason: 'Correction' })));
    api.pay.and.returnValue(of(payroll('payroll-1', { paidAmount: 25, balance: 75.25, status: 'Partial', revision: 1 })));
    api.teachingOptions.and.returnValue(of({ classes: [], batches: [] }));
    api.teachingAssignments.and.callFake((id) => of({ staff: staff({ id }), assignments: [] }));
    api.saveTeachingAssignments.and.returnValue(of({ staff: staff({ revision: 1 }), assignments: [] }));
    await TestBed.configureTestingModule({ imports: [StaffPageComponent], providers: [{ provide: AccessFacade, useValue: createAccessStub() }, provideRouter([]), { provide: StaffApi, useValue: api }] }).compileComponents();
    TestBed.inject(I18nService).setLanguage('en');
    fixture = TestBed.createComponent(StaffPageComponent); component = fixture.componentInstance; fixture.detectChanges();
    component.selectStaff('staff-1'); component.selectPayroll('payroll-1');
  });

  it('keeps all employment and pay combinations available to teachers and office staff', () => {
    for (const staffType of ['Teacher', 'OfficeStaff'] as StaffType[]) {
      for (const employmentType of ['FullTime', 'PartTime'] as EmploymentType[]) {
        for (const paymentType of ['FixedSalary', 'PerClass'] as StaffPaymentType[]) {
          component.startCreate(); fillProfile(); component.setProfile('paymentType', paymentType); component.setProfile('employmentType', employmentType); component.setProfile('staffType', staffType);
          expect(component.profile().paymentType).toBe(paymentType);
          component.saveProfile();
          expect(api.create.calls.mostRecent().args[0]).toEqual(jasmine.objectContaining({ staffType, employmentType, paymentType, rate: 100.25, fullName: 'Test Teacher' }));
        }
      }
    }
    expect(api.create).toHaveBeenCalledTimes(8);
  });

  it('uses all filters and server pagination without replacing the selected payroll', () => {
    component.filters = { search: ' T-001 ', staffType: 'Teacher', employmentType: 'PartTime', paymentType: 'PerClass', isActive: false };
    component.applyFilters(); component.changePage(2);
    expect(api.list).toHaveBeenCalledWith({ ...component.filters, search: 'T-001' }, 2, 10);
    expect(component.selectedPayrollId()).toBe('payroll-1');
    expect(component.money(123.45)).toContain('123.45');
  });

  it('rejects incomplete profiles and rates with more than two decimals', () => {
    component.startCreate(); component.saveProfile(); expect(api.create).not.toHaveBeenCalled();
    fillProfile(); component.setProfile('rate', '10.001'); component.saveProfile(); expect(api.create).not.toHaveBeenCalled();
    component.setProfile('rate', '0'); component.saveProfile(); expect(api.create).not.toHaveBeenCalled();
  });

  it('sends the expected profile revision and protects a dirty profile during selection', () => {
    component.startEdit(); component.setProfile('fullName', 'New Name');
    component.selectStaff('staff-2'); expect(component.selectedStaffId()).toBe('staff-1'); expect(component.canLeavePage()).toBeFalse();
    component.saveProfile(); expect(api.update).toHaveBeenCalledWith('staff-1', jasmine.objectContaining({ revision: 0, fullName: 'New Name' }));
    expect(component.profileDirty()).toBeFalse();
  });

  it('changes status using a revision without deleting history', () => {
    component.startEdit();
    component.changeActive(); expect(api.setActive).toHaveBeenCalledWith('staff-1', false, 0);
    expect(component.staffDetail()?.staff.isActive).toBeFalse(); expect(component.staffDetail()?.payrolls.length).toBe(2);
    expect(component.profileOpen()).toBeFalse();
  });

  it('prepares a full fixed monthly salary with exactly one unit', () => {
    component.prepareUnits = '99'; component.preparePayroll();
    expect(api.prepare).toHaveBeenCalledWith('staff-1', jasmine.objectContaining({ month, units: 1 }));
    expect(component.prepareAmount()).toBe(100.25);
  });

  it('calculates office class-based pay from the manual completed count with cents', () => {
    component.staffDetail.set({ ...detail(), staff: staff({ staffType: 'OfficeStaff', employmentType: 'PartTime', paymentType: 'PerClass', rate: 50.25 }) });
    component.prepareUnits = '3'; expect(component.prepareAmount()).toBe(150.75); component.preparePayroll();
    expect(api.prepare).toHaveBeenCalledWith('staff-1', jasmine.objectContaining({ units: 3 }));
  });

  it('rejects future or pre-joining months and fractional class counts', () => {
    component.staffDetail.set({ ...detail(), staff: staff({ staffType: 'OfficeStaff', paymentType: 'PerClass', joinedOn: month + '-01' }) });
    component.prepareUnits = '2.5'; component.preparePayroll();
    component.prepareUnits = '2'; component.prepareMonth = '2100-12'; component.preparePayroll();
    component.prepareMonth = '2000-01'; component.preparePayroll(); expect(api.prepare).not.toHaveBeenCalled();
  });

  it('retries an ambiguous preparation with the same frozen payload and blocks navigation', () => {
    api.prepare.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 })));
    component.preparePayroll(); const original = api.prepare.calls.mostRecent().args[1];
    component.setPrepare('month', '2000-01'); component.selectStaff('staff-2');
    expect(component.prepareUncertain()).toBeTrue(); expect(component.prepareMonth).toBe(month); expect(component.canLeavePage()).toBeFalse();
    api.prepare.and.returnValue(of(payroll())); component.preparePayroll();
    expect(api.prepare.calls.mostRecent().args[1]).toEqual(original); expect(component.prepareUncertain()).toBeFalse();
  });

  it('closes a pristine profile editor and refreshes the staff revision after preparation', () => {
    component.startEdit(); expect(component.profileDirty()).toBeFalse();
    api.detail.and.returnValue(of({ ...detail(), staff: staff({ revision: 4 }) }));
    component.preparePayroll(); expect(component.profileOpen()).toBeFalse(); expect(component.staffDetail()?.staff.revision).toBe(4);
  });

  it('preserves class counts across a late profile refresh', () => {
    component.staffDetail.set({ ...detail(), staff: staff({ staffType: 'OfficeStaff', paymentType: 'PerClass' }) });
    component.prepareUnits = '7'; const pending = new Subject<StaffDetail>(); api.detail.and.returnValue(pending);
    component.refreshStaff(); pending.next({ ...detail(), staff: staff({ staffType: 'OfficeStaff', paymentType: 'PerClass', revision: 2 }) });
    expect(component.prepareUnits).toBe('7');
  });

  it('ignores an old staff response after another person is selected', () => {
    const pending = new Subject<StaffDetail>(); api.detail.and.returnValue(pending); component.selectStaff('staff-2');
    api.detail.and.callFake((id, selectedYear) => of(detail(id, selectedYear))); component.selectStaff('staff-3');
    component.startEdit(); component.setProfile('fullName', 'Draft name'); pending.next(detail('staff-2'));
    expect(component.staffDetail()?.staff.id).toBe('staff-3'); expect(component.profile().fullName).toBe('Draft name');
  });

  it('does not let a late payroll response replace the latest selection or payment draft', () => {
    const pending = new Subject<PayrollDetail>(); api.payroll.and.returnValue(pending); component.selectPayroll('payroll-2');
    api.payroll.and.returnValue(of(payroll('payroll-3'))); component.selectPayroll('payroll-3'); component.setPayment('amount', '10'); pending.next(payroll('payroll-2'));
    expect(component.payrollDetail()?.payroll.id).toBe('payroll-3'); expect(component.payment().amount).toBe('10');
  });

  it('retains paid history revisions when a late staff refresh arrives after switching payslips', () => {
    const pending = new Subject<StaffDetail>(); api.detail.and.returnValue(pending); component.refreshStaff();
    component.setPayment('amount', '25'); component.payPayroll(); component.selectPayroll('payroll-2'); pending.next(detail());
    expect(component.staffDetail()?.payrolls.find((item) => item.id === 'payroll-1')?.paidAmount).toBe(25);
    expect(component.historyTotals().paid).toBe(25);
  });

  it('retains a paid prepared payroll across a late cross-year history response', () => {
    const previousMonth = (year - 1) + '-12'; const prepared = payroll('previous-payroll', { month: previousMonth });
    api.prepare.and.returnValue(of(prepared)); const pending = new Subject<StaffDetail>(); api.detail.and.returnValue(pending);
    component.prepareMonth = previousMonth; component.preparePayroll();
    expect(component.staffDetail()?.year).toBe(year - 1);
    api.pay.and.returnValue(of(payroll('previous-payroll', { month: previousMonth, paidAmount: 25, balance: 75.25, revision: 1, status: 'Partial' })));
    component.setPayment('amount', '25'); component.payPayroll();
    pending.next({ staff: staff({ revision: 1 }), payrolls: [prepared.payroll], year: year - 1 });
    expect(component.historyTotals().paid).toBe(25);
  });

  it('requires a reason for unpaid corrections and uses the saved pay basis', () => {
    component.payrollDetail.set(payroll('payroll-1', { paymentType: 'PerClass', units: 2, amount: 200.5, balance: 200.5 }));
    component.startCorrection(); component.setCorrection('rate', '50.25'); component.setCorrection('units', '3'); component.saveCorrection();
    expect(api.correct).not.toHaveBeenCalled(); component.setCorrection('reason', ' Correct   count '); component.saveCorrection();
    expect(api.correct).toHaveBeenCalledWith('payroll-1', { revision: 0, rate: 50.25, units: 3, reason: 'Correct count' });
  });

  it('does not permit corrections after any payment', () => {
    component.payrollDetail.set(payroll('payroll-1', { paidAmount: 1, balance: 99.25 })); component.startCorrection(); component.saveCorrection();
    expect(component.correctionOpen()).toBeFalse(); expect(api.correct).not.toHaveBeenCalled();
  });

  it('allows clearing both numeric count inputs without throwing', fakeAsync(() => {
    component.staffDetail.set({ ...detail(), staff: staff({ staffType: 'OfficeStaff', paymentType: 'PerClass' }) }); fixture.detectChanges(); tick();
    const prepareInput = fixture.nativeElement.querySelector('#payroll-units') as HTMLInputElement;
    prepareInput.value = ''; prepareInput.dispatchEvent(new Event('input')); tick();
    expect(component.prepareUnits).toBe('');
    component.payrollDetail.set(payroll('payroll-1', { paymentType: 'PerClass' })); component.startCorrection(); fixture.detectChanges(); tick();
    const correctionInput = fixture.nativeElement.querySelector('#correct-units') as HTMLInputElement;
    correctionInput.value = ''; correctionInput.dispatchEvent(new Event('input')); tick();
    expect(component.correction().units).toBe('');
  }));

  it('rejects zero, overpayments, and amounts with excessive precision', () => {
    for (const amount of ['0', '100.26', '1.001']) { component.setPayment('amount', amount); component.payPayroll(); }
    expect(api.pay).not.toHaveBeenCalled();
  });

  it('blocks duplicate clicks and adopts the saved partial balance', () => {
    const pending = new Subject<PayrollDetail>(); api.pay.and.returnValue(pending);
    component.setPayment('amount', '25'); component.payPayroll(); component.payPayroll(); expect(api.pay).toHaveBeenCalledTimes(1);
    pending.next(payroll('payroll-1', { paidAmount: 25, balance: 75.25, revision: 1, status: 'Partial' }));
    expect(component.payrollDetail()?.payroll.balance).toBe(75.25); expect(component.paymentDirty()).toBeFalse();
  });

  it('locks ambiguous payment fields, discard and selection until an identical retry succeeds', () => {
    api.pay.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 })));
    component.setPayment('amount', '25'); component.payPayroll(); const original = api.pay.calls.mostRecent().args[1];
    component.setPayment('amount', '30'); component.discardPayment(); component.selectStaff('staff-2');
    expect(component.payment().amount).toBe('25'); expect(component.canLeavePage()).toBeFalse();
    api.pay.and.returnValue(of(payroll('payroll-1', { paidAmount: 25, balance: 75.25, revision: 1 }))); component.payPayroll();
    expect(api.pay.calls.mostRecent().args[1]).toEqual(original); expect(component.paymentUncertain()).toBeFalse();
  });

  it('treats parse errors, request timeouts and server failures as ambiguous payments', () => {
    for (const status of [200, 408, 503]) {
      api.pay.and.returnValue(throwError(() => new HttpErrorResponse({ status })));
      component.setPayment('amount', '25'); component.payPayroll(); component.setPayment('reference', 'Changed');
      expect(component.paymentUncertain()).toBeTrue(); expect(component.payment().reference).toBe('');
      api.pay.and.returnValue(of(payroll())); component.payPayroll();
    }
  });

  it('allows correcting a definitively rejected payment using a new request ID', () => {
    api.pay.and.returnValue(throwError(() => new HttpErrorResponse({ status: 400 })));
    component.setPayment('amount', '25'); component.payPayroll(); const original = api.pay.calls.mostRecent().args[1];
    component.setPayment('amount', '30'); component.payPayroll();
    expect(component.paymentUncertain()).toBeFalse(); expect(api.pay.calls.mostRecent().args[1].requestId).not.toBe(original.requestId);
  });

  it('protects a normal unsaved payment and supports explicit discard', () => {
    component.setPayment('amount', '15'); component.selectPayroll('payroll-2'); expect(component.selectedPayrollId()).toBe('payroll-1');
    component.discardPayment(); component.selectPayroll('payroll-2'); expect(component.selectedPayrollId()).toBe('payroll-2');
  });

  it('prints escaped saved payroll terms and only the selected voucher', () => {
    const voucher = { id: 'voucher-1', requestId: 'request-1', voucherNo: 'SAL-one', amount: 20, paidOn: month + '-01', method: 'Cash' as const, reference: '<reference>', notes: 'Saved payment', createdAt: '2026-01-01T00:00:00Z' };
    component.payrollDetail.set({ ...payroll('payroll-1', { staffName: '<script>alert(1)</script>', paidAmount: 40, balance: 60.25 }), payments: [voucher, { ...voucher, id: 'voucher-2', voucherNo: 'SAL-two' }] });
    const write = jasmine.createSpy('write'); const popup = { document: { open: jasmine.createSpy(), write, close: jasmine.createSpy() }, focus: jasmine.createSpy() };
    spyOn(window, 'open').and.returnValue(popup as unknown as Window); component.printPayroll(voucher);
    const html = write.calls.mostRecent().args[0] as string;
    expect(html).toContain('&lt;script&gt;'); expect(html).not.toContain('<script>'); expect(html).toContain('&lt;reference&gt;');
    expect(html).toContain('SAL-one'); expect(html).not.toContain('SAL-two'); expect(html).toContain('overflow-wrap:anywhere');
  });

  it('protects assignment drafts from navigation, payroll preparation, and salary entry', () => {
    component.assignmentDirty.set(true);
    component.selectStaff('staff-2'); component.preparePayroll(); component.setPayment('amount', '20'); component.payPayroll();
    expect(component.selectedStaffId()).toBe('staff-1'); expect(component.canLeavePage()).toBeFalse();
    expect(api.prepare).not.toHaveBeenCalled(); expect(api.pay).not.toHaveBeenCalled(); expect(component.payment().amount).toBe('');
  });

  it('uses the updated staff revision after saving teaching assignments and ignores an older profile refresh', () => {
    const pending = new Subject<StaffDetail>(); api.detail.and.returnValue(pending); component.refreshStaff();
    component.onTeachingChanged(staff({ revision: 5 })); pending.next(detail());
    component.startEdit(); component.setProfile('fullName', 'Updated teacher'); component.saveProfile();
    expect(api.update).toHaveBeenCalledWith('staff-1', jasmine.objectContaining({ revision: 5 }));
  });

  it('lets a pending history-year request finish after a newer assignment profile arrives', () => {
    const pending = new Subject<StaffDetail>(); api.detail.and.returnValue(pending);
    component.changeYear(String(year - 1)); component.onTeachingChanged(staff({ revision: 5 }));
    expect(component.staffLoading()).toBeTrue();
    pending.next({ staff: staff(), year: year - 1, payrolls: [] });
    expect(component.staffDetail()?.year).toBe(year - 1); expect(component.staffDetail()?.payrolls).toEqual([]);
    expect(component.staffDetail()?.staff.revision).toBe(5); expect(component.staffLoading()).toBeFalse();
  });

  it('requires clearing teaching assignments before converting a teacher to office staff', () => {
    component.assignmentCount.set(2); component.startEdit(); component.setProfile('staffType', 'OfficeStaff'); component.saveProfile();
    expect(api.update).not.toHaveBeenCalled(); expect(component.error()).toContain('Remove teaching assignments');
  });

  it('guides an empty directory to create a teacher before assigning classes and batches', () => {
    component.page.set({ items: [], totalCount: 0, totalPages: 0, page: 1, pageSize: 10 });
    fixture.detectChanges();
    const empty = fixture.nativeElement.querySelector('.directory .empty') as HTMLElement;
    expect(empty.textContent).toContain('save a Teacher profile first');
    const add = empty.querySelector('button') as HTMLButtonElement;
    expect(add.textContent).toContain('Add teacher'); add.click();
    expect(component.profileOpen()).toBeTrue(); expect(component.profile().staffType).toBe('Teacher');
  });

  function chooseClassTeacher(): void {
    component.staffDetail.set({ ...detail(), staff: staff({ paymentType: 'PerClass', rate: 50.25 }) });
    component.setPrepare('month', (year - 1) + '-12');
  }

  it('uses verified teacher classes and sends zero client units even after attempted count inflation', () => {
    chooseClassTeacher(); component.setPrepare('units', '999'); component.prepareUnits = '999';
    expect(component.prepareAmount()).toBe(150.75);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('#payroll-units')).toBeNull();
    expect((fixture.nativeElement.querySelector('#verified-payroll-units') as HTMLInputElement).readOnly).toBeTrue();
    component.preparePayroll();
    expect(api.prepare).toHaveBeenCalledWith('staff-1', jasmine.objectContaining({ month: (year - 1) + '-12', units: 0 }));
  });

  it('blocks verified payroll when the current month or unfinished classes make it unavailable', () => {
    chooseClassTeacher(); component.setPrepare('month', month); component.preparePayroll();
    expect(api.prepare).not.toHaveBeenCalled();
    component.setPrepare('month', (year - 1) + '-12');
    component.payrollPreview.update((preview) => ({ ...preview!, pendingClasses: 1, canPrepare: false }));
    component.preparePayroll(); expect(api.prepare).not.toHaveBeenCalled();
  });

  it('clears the old verified estimate while refreshing and ignores an older month response', () => {
    chooseClassTeacher(); const pending = new Subject<TeacherPayrollPreview>(); api.payrollPreview.and.returnValue(pending);
    component.setPrepare('month', (year - 1) + '-11');
    expect(component.prepareAmount()).toBe(0); expect(component.verifiedPayrollReady()).toBeFalse();
    api.payrollPreview.and.returnValue(of({ teacherId: 'staff-1', month: (year - 1) + '-10', verifiedClasses: 2, pendingClasses: 0, totalClasses: 2, isPastMonth: true, hasPayroll: false, isAttendanceBasedPayroll: true, canPrepare: true }));
    component.setPrepare('month', (year - 1) + '-10');
    pending.next({ teacherId: 'staff-1', month: (year - 1) + '-11', verifiedClasses: 99, pendingClasses: 0, totalClasses: 99, isPastMonth: true, hasPayroll: false, isAttendanceBasedPayroll: true, canPrepare: true });
    expect(component.payrollPreview()?.verifiedClasses).toBe(2); expect(component.prepareAmount()).toBe(100.5);
  });

  it('ignores a teacher preview after changing staff and blocks preparation after preview failures', () => {
    chooseClassTeacher(); const pending = new Subject<TeacherPayrollPreview>(); api.payrollPreview.and.returnValue(pending); component.loadPayrollPreview();
    component.selectStaff('staff-2'); pending.next({ teacherId: 'staff-1', month: (year - 1) + '-12', verifiedClasses: 99, pendingClasses: 0, totalClasses: 99, isPastMonth: true, hasPayroll: false, isAttendanceBasedPayroll: true, canPrepare: true });
    expect(component.payrollPreview()).toBeNull();
    component.selectStaff('staff-1'); api.payrollPreview.and.returnValue(throwError(() => new HttpErrorResponse({ status: 503 })));
    chooseClassTeacher(); component.preparePayroll(); expect(component.previewFailed()).toBeTrue(); expect(api.prepare).not.toHaveBeenCalled();
  });

  it('retries the original verified payroll request when a refresh cannot establish its result', () => {
    chooseClassTeacher(); api.prepare.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 })));
    component.preparePayroll(); const request = api.prepare.calls.mostRecent().args[1];
    component.payrollPreview.set(null); component.previewFailed.set(true); component.setPrepare('units', '100');
    api.prepare.and.returnValue(of(payroll())); component.preparePayroll();
    expect(api.prepare.calls.mostRecent().args[1]).toEqual(request); expect(request.units).toBe(0);
  });

  it('keeps attendance-based correction units locked while allowing a justified rate correction', () => {
    component.payrollDetail.set(payroll('payroll-1', { paymentType: 'PerClass', isAttendanceBased: true, units: 3, amount: 300.75, balance: 300.75 }));
    component.startCorrection(); component.setCorrection('units', '999'); expect(component.correction().units).toBe('3');
    component.correction.update((draft) => ({ ...draft, units: '999' }));
    component.setCorrection('rate', '50.25'); component.setCorrection('reason', 'Rate correction'); component.saveCorrection();
    expect(api.correct).toHaveBeenCalledWith('payroll-1', { revision: 0, rate: 50.25, units: 3, reason: 'Rate correction' });
  });

  it('prints the verified count source on an attendance-based payslip', () => {
    component.payrollDetail.set(payroll('payroll-1', { paymentType: 'PerClass', isAttendanceBased: true, units: 3 }));
    const write = jasmine.createSpy('write');
    spyOn(window, 'open').and.returnValue({ document: { open: jasmine.createSpy(), write, close: jasmine.createSpy() }, focus: jasmine.createSpy() } as unknown as Window);
    component.printPayroll();
    expect(write.calls.mostRecent().args[0]).toContain(component.i18n.t('staff.attendanceSource'));
  });
});
