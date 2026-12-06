import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { I18nService } from '../../../core/i18n/i18n.service';
import { StudentPortalApi } from '../data/student-portal.api';
import { OwnAttendance, OwnExamPage, OwnInvoiceDetail, OwnInvoicePage, OwnInvoiceStatus, OwnStudentProfile } from '../data/student-portal.models';

@Component({
  selector: 'app-student-portal-page', standalone: true, imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './student-portal-page.component.html', styleUrl: './student-portal-page.component.scss',
})
export class StudentPortalPageComponent implements OnInit {
  readonly i18n = inject(I18nService);
  private readonly api = inject(StudentPortalApi);
  private readonly destroyRef = inject(DestroyRef);
  readonly profile = signal<OwnStudentProfile | null>(null);
  readonly photoUrl = signal<string | null>(null);
  readonly photoFailed = signal(false);
  readonly profileLoading = signal(false);
  readonly profileError = signal<string | null>(null);
  readonly attendance = signal<OwnAttendance | null>(null);
  readonly attendanceLoading = signal(false);
  readonly attendanceError = signal<string | null>(null);
  readonly exams = signal<OwnExamPage | null>(null);
  readonly examsLoading = signal(false);
  readonly examsError = signal<string | null>(null);
  readonly fees = signal<OwnInvoicePage | null>(null);
  readonly feesLoading = signal(false);
  readonly feesError = signal<string | null>(null);
  readonly detail = signal<OwnInvoiceDetail | null>(null);
  readonly detailLoading = signal(false);
  readonly detailError = signal<string | null>(null);
  readonly selectedInvoiceId = signal<string | null>(null);
  readonly statuses: OwnInvoiceStatus[] = ['Unpaid', 'Partial', 'Paid', 'Overdue', 'Cancelled'];
  readonly initials = computed(() => this.profile()?.fullName.split(' ').filter(Boolean).slice(0, 2).map((part) => part[0]).join('') || 'ST');
  readonly shownExamYear = signal(Number(studentBusinessDate().slice(0, 4)));
  readonly shownFeeStatus = signal('');
  month = studentBusinessDate().slice(0, 7);
  year: string | number = Number(studentBusinessDate().slice(0, 4));
  status = '';
  private profileVersion = 0;
  private photoVersion = 0;
  private attendanceVersion = 0;
  private examsVersion = 0;
  private feesVersion = 0;
  private detailVersion = 0;

  constructor() { this.destroyRef.onDestroy(() => this.clearPhoto()); }
  ngOnInit(): void { this.loadProfile(); this.loadAttendance(); this.loadExams(); this.loadFees(); }

  loadProfile(): void {
    const version = ++this.profileVersion; ++this.photoVersion;
    this.profileLoading.set(true); this.profileError.set(null); this.clearPhoto(); this.photoFailed.set(false);
    this.api.profile().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (profile) => {
        if (version !== this.profileVersion) return;
        this.profile.set(profile); this.profileLoading.set(false);
        if (profile.hasPhoto) this.loadPhoto();
      },
      error: (error: unknown) => {
        if (version !== this.profileVersion) return;
        this.profileLoading.set(false); this.profileError.set(this.errorKey(error, 'profile', true));
      },
    });
  }

  private loadPhoto(): void {
    const version = ++this.photoVersion;
    this.api.photo().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (photo) => {
        if (version !== this.photoVersion) return;
        this.clearPhoto();
        if (!['image/jpeg', 'image/png', 'image/webp'].includes(photo.type) || photo.size > 2 * 1024 * 1024) { this.photoFailed.set(true); return; }
        this.photoUrl.set(URL.createObjectURL(photo));
      },
      error: (error: unknown) => {
        if (version === this.photoVersion) this.photoFailed.set(!(error instanceof HttpErrorResponse && error.status === 404));
      },
    });
  }
  private clearPhoto(): void { const url = this.photoUrl(); if (url) URL.revokeObjectURL(url); this.photoUrl.set(null); }

  loadAttendance(): void {
    if (!/^\d{4}-(0[1-9]|1[0-2])$/.test(this.month) || Number(this.month.slice(0, 4)) < 2000 || Number(this.month.slice(0, 4)) > 2100) {
      this.attendanceError.set('studentPortal.error.month'); return;
    }
    const version = ++this.attendanceVersion; const month = this.month;
    this.attendanceLoading.set(true); this.attendanceError.set(null);
    this.api.attendance(month).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (data) => { if (version === this.attendanceVersion) { this.attendance.set(data); this.attendanceLoading.set(false); } },
      error: (error: unknown) => { if (version === this.attendanceVersion) { this.attendanceLoading.set(false); this.attendanceError.set(this.errorKey(error, 'attendance')); } },
    });
  }

  loadExams(page = 1, apply = true): void {
    const year = apply ? Number(this.year) : this.shownExamYear();
    if (!Number.isInteger(year) || year < 2000 || year > 2100) { this.examsError.set('studentPortal.error.year'); return; }
    if (page < 1 || (!apply && page > (this.exams()?.totalPages || 1))) return;
    const version = ++this.examsVersion;
    this.examsLoading.set(true); this.examsError.set(null);
    this.api.results(year, page, 10).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (data) => { if (version === this.examsVersion) { this.exams.set(data); this.shownExamYear.set(year); this.examsLoading.set(false); } },
      error: (error: unknown) => { if (version === this.examsVersion) { this.examsLoading.set(false); this.examsError.set(this.errorKey(error, 'exams')); } },
    });
  }

  loadFees(page = 1, apply = true): void {
    const status = apply ? this.status : this.shownFeeStatus();
    if (status && !this.statuses.includes(status as OwnInvoiceStatus)) { this.feesError.set('studentPortal.error.fees'); return; }
    if (page < 1 || (!apply && page > (this.fees()?.totalPages || 1))) return;
    const version = ++this.feesVersion; this.clearInvoice();
    this.feesLoading.set(true); this.feesError.set(null);
    this.api.invoices(status, page, 10).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (data) => { if (version === this.feesVersion) { this.fees.set(data); this.shownFeeStatus.set(status); this.feesLoading.set(false); } },
      error: (error: unknown) => { if (version === this.feesVersion) { this.feesLoading.set(false); this.feesError.set(this.errorKey(error, 'fees')); } },
    });
  }

  selectInvoice(invoiceId: string): void {
    const version = ++this.detailVersion;
    this.selectedInvoiceId.set(invoiceId); this.detail.set(null); this.detailLoading.set(true); this.detailError.set(null);
    this.api.invoice(invoiceId).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (data) => {
        if (version !== this.detailVersion || this.selectedInvoiceId() !== invoiceId) return;
        this.detailLoading.set(false);
        if (data.invoice.id !== invoiceId || (this.profile() && data.invoice.studentId !== this.profile()!.studentId)) { this.detailError.set('studentPortal.error.detail'); return; }
        this.detail.set(data);
      },
      error: (error: unknown) => { if (version === this.detailVersion) { this.detailLoading.set(false); this.detailError.set(this.errorKey(error, 'detail')); } },
    });
  }
  clearInvoice(): void { ++this.detailVersion; this.selectedInvoiceId.set(null); this.detail.set(null); this.detailLoading.set(false); this.detailError.set(null); }
  previousCollections(): number {
    const detail = this.detail();
    return detail ? Math.max(0, Math.round(detail.invoice.paidAmount * 100) - detail.payments.reduce((sum, payment) => sum + Math.round(payment.amount * 100), 0)) / 100 : 0;
  }
  label(value: string | null | undefined): string { return this.i18n.t('studentPortal.status.' + (value || 'Unmarked')); }
  method(value: string): string { return this.i18n.t('finance.method.' + value); }
  number(value: number): string { return this.i18n.formatNumber(value, { maximumFractionDigits: 2 }); }
  money(value: number): string { return this.i18n.formatNumber(value, { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + ' ৳'; }
  date(value: string): string { return this.i18n.formatDate(value + 'T12:00:00+06:00', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'Asia/Dhaka' }); }
  timestamp(value: string): string { return this.i18n.formatDate(value, { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', timeZone: 'Asia/Dhaka' }); }
  private errorKey(error: unknown, area: string, profile = false): string {
    if (error instanceof HttpErrorResponse) {
      if (error.status === 403 || (profile && error.status === 404)) return 'studentPortal.error.notLinked';
      if (error.status === 401) return 'studentPortal.error.session';
    }
    return 'studentPortal.error.' + area;
  }
}

export function studentBusinessDate(now = new Date()): string {
  const parts = new Intl.DateTimeFormat('en-GB', { timeZone: 'Asia/Dhaka', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(now);
  const read = (type: string) => parts.find((part) => part.type === type)!.value;
  return read('year') + '-' + read('month') + '-' + read('day');
}
