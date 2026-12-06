import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Subject, of, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { StudentPortalApi } from '../data/student-portal.api';
import { OwnAttendance, OwnExamPage, OwnInvoiceDetail, OwnInvoicePage, OwnStudentProfile } from '../data/student-portal.models';
import { StudentPortalPageComponent, studentBusinessDate } from './student-portal-page.component';

describe('Private student portal', () => {
  let fixture: ComponentFixture<StudentPortalPageComponent>;
  let component: StudentPortalPageComponent;
  let api: jasmine.SpyObj<StudentPortalApi>;
  const profile: OwnStudentProfile = { studentId: 'student-1', studentNo: 'ST-0001', fullName: 'Own Learner', classLevel: 9, batchId: 'batch-1', batchName: 'Morning', guardianPhone: '01700000000', isActive: true, hasPhoto: false };

  function attendance(month = '2026-12', totalSessions = 4): OwnAttendance {
    return { studentId: profile.studentId, fullName: profile.fullName, classLevel: 9, isActive: true, month, totalSessions,
      markedSessions: 4, presentCount: 2, lateCount: 1, absentCount: 1, excusedCount: 0, unmarkedCount: 0, attendancePercentage: 75, entries: [] };
  }
  function results(): OwnExamPage {
    return { items: [{ examId: 'exam-1', title: 'Published monthly exam', examDate: '2026-12-01', classLevel: 9, className: 'Class 9', batchName: 'Morning', subjectName: 'English', totalMarks: 100, passMarks: 33, score: 80.25, isAbsent: false, percentage: 80.25, result: 'Pass', publishedAt: '2026-12-02T04:00:00Z' }], page: 1, pageSize: 10, totalCount: 15, totalPages: 2 };
  }
  function detail(id = 'invoice-1', studentId = profile.studentId): OwnInvoiceDetail {
    return { invoice: { id, invoiceNo: 'INV-' + id, studentId, studentNo: profile.studentNo, studentName: profile.fullName,
      classLevel: 9, batchId: 'batch-1', batchName: 'Morning', title: 'Monthly tuition', amount: 100.25, paidAmount: 30.25,
      balance: 70, dueDate: '2026-12-10', status: 'Partial', createdAt: '2026-12-01T04:00:00Z', isCancelled: false, cancelReason: null },
      payments: [{ id: 'payment-1', requestId: 'request-1', receiptNo: 'RCPT-1', amount: 20.25, paidOn: '2026-12-02', method: 'Cash', reference: null, notes: null, createdAt: '2026-12-02T04:00:00Z' }] };
  }
  function fees(): OwnInvoicePage {
    return { items: [detail().invoice], totalCount: 14, page: 1, pageSize: 10, totalPages: 2,
      summary: { invoiceCount: 14, totalAmount: 500.75, paidAmount: 300.25, outstandingAmount: 200.50, overdueAmount: 50.25 } };
  }
  beforeEach(async () => {
    localStorage.removeItem('coaching-hub.language');
    api = jasmine.createSpyObj<StudentPortalApi>('StudentPortalApi', ['profile', 'photo', 'attendance', 'results', 'invoices', 'invoice']);
    api.profile.and.returnValue(of(profile)); api.photo.and.returnValue(of(new Blob(['photo'], { type: 'image/jpeg' })));
    api.attendance.and.returnValue(of(attendance())); api.results.and.returnValue(of(results())); api.invoices.and.returnValue(of(fees()));
    api.invoice.and.callFake((id) => of(detail(id)));
    await TestBed.configureTestingModule({ imports: [StudentPortalPageComponent], providers: [{ provide: StudentPortalApi, useValue: api }] }).compileComponents();
    TestBed.inject(I18nService).setLanguage('en');
    fixture = TestBed.createComponent(StudentPortalPageComponent); component = fixture.componentInstance; fixture.detectChanges();
  });
  afterEach(() => localStorage.removeItem('coaching-hub.language'));

  it('loads only the private portal APIs and presents server totals with currency cents', () => {
    expect(api.profile).toHaveBeenCalledWith();
    expect(api.attendance).toHaveBeenCalledWith(studentBusinessDate().slice(0, 7));
    expect(api.results).toHaveBeenCalledWith(Number(studentBusinessDate().slice(0, 4)), 1, 10);
    expect(api.invoices).toHaveBeenCalledWith('', 1, 10);
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain(profile.fullName); expect(text).toContain(profile.studentNo);
    expect(text).toContain('500.75'); expect(text).toContain('200.50');
    expect(component.exams()?.items[0].score).toBe(80.25);
    expect(text).not.toContain('Record payment'); expect(text).not.toContain('Create invoice');
  });

  it('keeps attendance, published results and fees usable when profile loading fails', () => {
    api.profile.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
    component.loadProfile(); fixture.detectChanges();
    expect(component.profileError()).toBe('studentPortal.error.profile');
    expect(component.attendance()?.presentCount).toBe(2);
    expect(component.exams()?.items[0].title).toBe('Published monthly exam');
    expect(component.fees()?.summary.totalAmount).toBe(500.75);
  });

  it('asks the administrator to link a missing student account without a management-data fallback', () => {
    api.profile.and.returnValue(throwError(() => new HttpErrorResponse({ status: 403 })));
    component.loadProfile(); fixture.detectChanges();
    expect(component.profileError()).toBe('studentPortal.error.notLinked');
    expect(fixture.nativeElement.querySelector('a[href="/students"]')).toBeNull();
  });

  it('ignores attendance responses for a previously selected month', () => {
    const old = new Subject<OwnAttendance>(); const latest = new Subject<OwnAttendance>();
    api.attendance.and.returnValues(old, latest);
    component.month = '2026-10'; component.loadAttendance();
    component.month = '2026-11'; component.loadAttendance();
    latest.next(attendance('2026-11', 7)); old.next(attendance('2026-10', 99));
    expect(component.attendance()?.month).toBe('2026-11'); expect(component.attendance()?.totalSessions).toBe(7);
  });

  it('rejects invalid attendance months and years before requesting records', () => {
    api.attendance.calls.reset(); api.results.calls.reset();
    component.month = '2026-13'; component.loadAttendance(); component.year = 1999; component.loadExams();
    expect(api.attendance).not.toHaveBeenCalled(); expect(api.results).not.toHaveBeenCalled();
    expect(component.attendanceError()).toBe('studentPortal.error.month');
    expect(component.examsError()).toBe('studentPortal.error.year');
  });

  it('keeps the applied exam year and fee filter while changing pages', () => {
    const year = component.shownExamYear();
    component.year = year + 1; component.loadExams(2, false);
    expect(api.results.calls.mostRecent().args).toEqual([year, 2, 10]);
    component.status = 'Paid'; component.loadFees(2, false);
    expect(api.invoices.calls.mostRecent().args).toEqual(['', 2, 10]);
  });

  it('ignores stale exam and invoice-list responses', () => {
    const oldResults = new Subject<OwnExamPage>(); const latestResults = new Subject<OwnExamPage>();
    api.results.and.returnValues(oldResults, latestResults);
    component.year = 2025; component.loadExams(); component.year = 2026; component.loadExams();
    latestResults.next(results()); oldResults.next({ ...results(), items: [] });
    expect(component.exams()?.items.length).toBe(1); expect(component.shownExamYear()).toBe(2026);
    const oldFees = new Subject<OwnInvoicePage>(); const latestFees = new Subject<OwnInvoicePage>(); api.invoices.and.returnValues(oldFees, latestFees);
    component.status = 'Unpaid'; component.loadFees(); component.status = 'Paid'; component.loadFees();
    latestFees.next(fees()); oldFees.next({ ...fees(), items: [] });
    expect(component.fees()?.items.length).toBe(1); expect(component.shownFeeStatus()).toBe('Paid');
  });

  it('opens only the selected invoice and rejects a late response for another selection', () => {
    const old = new Subject<OwnInvoiceDetail>(); const latest = new Subject<OwnInvoiceDetail>(); api.invoice.and.returnValues(old, latest);
    component.selectInvoice('invoice-1'); component.selectInvoice('invoice-2');
    latest.next(detail('invoice-2')); old.next(detail('invoice-1'));
    expect(component.selectedInvoiceId()).toBe('invoice-2'); expect(component.detail()?.invoice.id).toBe('invoice-2');
  });

  it('rejects an invoice detail whose returned owner differs from the loaded profile', () => {
    api.invoice.and.returnValue(of(detail('invoice-other', 'another-student'))); component.selectInvoice('invoice-other');
    expect(component.detail()).toBeNull(); expect(component.detailError()).toBe('studentPortal.error.detail');
  });

  it('shows previously collected amounts separately without fabricating dated receipts', () => {
    component.selectInvoice('invoice-1');
    expect(component.previousCollections()).toBe(10);
    expect(component.detail()?.payments.length).toBe(1);
  });

  it('revokes private photo URLs when refreshing the profile and destroying the page', () => {
    spyOn(URL, 'createObjectURL').and.returnValues('blob:first-photo', 'blob:second-photo'); const revoke = spyOn(URL, 'revokeObjectURL');
    api.profile.and.returnValue(of({ ...profile, hasPhoto: true })); component.loadProfile();
    expect(component.photoUrl()).toBe('blob:first-photo'); component.loadProfile();
    expect(revoke).toHaveBeenCalledWith('blob:first-photo'); expect(component.photoUrl()).toBe('blob:second-photo');
    fixture.destroy(); expect(revoke).toHaveBeenCalledWith('blob:second-photo');
  });

  it('uses the Dhaka business date across a UTC year boundary and supports Bangla labels', () => {
    expect(studentBusinessDate(new Date('2026-12-31T19:00:00Z'))).toBe('2027-01-01');
    TestBed.inject(I18nService).setLanguage('bn'); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain(TestBed.inject(I18nService).t('studentPortal.profile'));
  });
});
