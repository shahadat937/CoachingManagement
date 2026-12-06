import { AccessFacade } from '../../../core/access/access.facade';
import { AccessDirective } from '../../../core/access/access.directive';
import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, HostListener, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Subject, debounceTime } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AuthFacade } from '../../../core/auth/auth.facade';
import { FinanceApi } from '../data/finance.api';
import { FeePayment, FinanceStudent, InvoiceDetail, InvoicePage, InvoiceStatus, PaymentMethod, RecordPaymentRequest } from '../data/finance.models';

interface PaymentDraft { amount: string; paidOn: string; method: PaymentMethod; reference: string; notes: string; }

@Component({
  selector: 'app-finance-page',
  standalone: true,
  imports: [AccessDirective, FormsModule, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './finance-page.component.html',
  styleUrl: './finance-page.component.scss',
})
export class FinancePageComponent implements OnInit {
  readonly access = inject(AccessFacade);
  private readonly auth = inject(AuthFacade);
  readonly canManageExpenses = computed(() => ['expense-heads.view', 'expenses.view', 'ledger.view'].some((permission) => this.access.can(permission)));
  readonly i18n = inject(I18nService);
  private readonly api = inject(FinanceApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute, { optional: true });
  readonly page = signal<InvoicePage | null>(null);
  readonly detail = signal<InvoiceDetail | null>(null);
  readonly selectedId = signal<string | null>(null);
  readonly students = signal<FinanceStudent[]>([]);
  readonly selectedStudent = signal<FinanceStudent | null>(null);
  readonly loading = signal(false);
  readonly listFailed = signal(false);
  readonly detailLoading = signal(false);
  readonly detailFailed = signal(false);
  readonly studentLoading = signal(false);
  readonly studentFailed = signal(false);
  readonly creating = signal(false);
  readonly paying = signal(false);
  readonly cancelling = signal(false);
  readonly paymentUncertain = signal(false);
  readonly busy = computed(() => this.creating() || this.paying() || this.cancelling());
  readonly payment = signal<PaymentDraft>(emptyPayment());
  readonly paymentDirty = computed(() => {
    const draft = this.payment();
    return !!draft.amount.trim() || !!draft.reference.trim() || !!draft.notes.trim()
      || draft.method !== 'Cash' || draft.paidOn !== businessDate();
  });
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);
  readonly statuses: InvoiceStatus[] = ['Unpaid', 'Partial', 'Paid', 'Overdue', 'Cancelled'];
  readonly methods: PaymentMethod[] = ['Cash', 'bKash', 'Nagad', 'Bank'];
  readonly today = businessDate();
  studentQuery = '';
  search = '';
  status = '';
  title = '';
  amount = '';
  dueDate = businessDate();
  pageSize = 10;
  cancelOpen = false;
  cancelReason = '';
  private appliedSearch = '';
  private appliedStatus = '';
  private studentVersion = 0;
  private listVersion = 0;
  private detailVersion = 0;
  private readonly studentSearches = new Subject<string>();
  private paymentAttempt: { invoiceId: string; fingerprint: string; request: RecordPaymentRequest } | null = null;

  ngOnInit(): void {
    this.studentSearches.pipe(debounceTime(300), takeUntilDestroyed(this.destroyRef))
      .subscribe((query) => this.loadStudents(query));
    this.loadInvoices();
    this.route?.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const id = params.get('invoiceId');
      if (!id) return;
      if (!/^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i.test(id) || !this.access.can('fee-collections.view')) {
        this.showError('finance.error.detail'); return;
      }
      this.selectInvoice(id);
    });
  }

  onStudentQuery(value: string): void {
    if (this.busy()) return;
    this.studentQuery = value;
    this.selectedStudent.set(null);
    this.students.set([]);
    this.studentFailed.set(false);
    this.studentLoading.set(false);
    ++this.studentVersion;
    this.studentSearches.next(value.trim());
  }

  loadStudents(query = this.studentQuery.trim()): void {
    if (query.length < 2 || query.length > 100 || query !== this.studentQuery.trim() || this.busy() || this.selectedStudent()) return;
    const version = ++this.studentVersion;
    this.studentLoading.set(true);
    this.studentFailed.set(false);
    this.api.students(query).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (students) => {
        if (version !== this.studentVersion || query !== this.studentQuery.trim()) return;
        this.studentLoading.set(false);
        this.students.set(students);
      },
      error: (error: unknown) => {
        if (version !== this.studentVersion) return;
        this.studentLoading.set(false);
        this.studentFailed.set(true);
        this.error.set(this.apiError(error, 'finance.error.students'));
      },
    });
  }

  chooseStudent(student: FinanceStudent): void {
    if (this.busy()) return;
    ++this.studentVersion;
    this.studentLoading.set(false);
    this.selectedStudent.set(student);
    this.students.set([]);
  }

  clearStudent(): void {
    if (this.busy()) return;
    this.selectedStudent.set(null);
    this.studentQuery = '';
    this.students.set([]);
    this.studentLoading.set(false);
    ++this.studentVersion;
    this.studentSearches.next('');
  }

  applyFilters(): void {
    if (this.busy() || !this.canLeaveDetail()) return;
    if (this.search.trim().length > 100) { this.showError('finance.error.search'); return; }
    this.appliedSearch = this.search.trim();
    this.appliedStatus = this.status;
    this.loadInvoices(1);
  }

  loadInvoices(page = this.page()?.page ?? 1): void {
    const version = ++this.listVersion;
    this.loading.set(true);
    this.listFailed.set(false);
    this.api.list(this.appliedSearch, this.appliedStatus, page, this.pageSize)
      .pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (result) => {
          if (version !== this.listVersion) return;
          this.loading.set(false);
          if (!result.items.length && result.totalCount > 0 && page > result.totalPages) {
            this.loadInvoices(Math.max(1, result.totalPages));
            return;
          }
          this.page.set(result);
        },
        error: (error: unknown) => {
          if (version !== this.listVersion) return;
          this.loading.set(false);
          this.listFailed.set(true);
          this.error.set(this.apiError(error, 'finance.error.list'));
        },
      });
  }

  changePage(page: number): void {
    if (this.busy() || this.loading() || !this.canLeaveDetail() || page < 1 || page > (this.page()?.totalPages ?? 1)) return;
    this.loadInvoices(page);
  }

  changePageSize(value: string): void {
    if (this.busy() || !this.canLeaveDetail()) return;
    this.pageSize = Number(value);
    this.loadInvoices(1);
  }

  selectInvoice(id: string): void {
    if (this.busy() || (id === this.selectedId() && this.detail()) || !this.canLeaveDetail()) return;
    this.selectedId.set(id);
    this.detail.set(null);
    this.resetPayment();
    this.cancelOpen = false;
    this.cancelReason = '';
    this.clearFeedback();
    this.loadDetail(id);
  }

  refreshDetail(): void {
    if (this.busy() || !this.canLeaveDetail()) return;
    const id = this.selectedId();
    if (id) this.loadDetail(id);
  }

  private loadDetail(id: string): void {
    const version = ++this.detailVersion;
    this.detailLoading.set(true);
    this.detailFailed.set(false);
    this.api.detail(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (detail) => {
        if (version !== this.detailVersion || id !== this.selectedId()) return;
        this.detailLoading.set(false);
        this.detail.set(detail);
      },
      error: (error: unknown) => {
        if (version !== this.detailVersion || id !== this.selectedId()) return;
        this.detailLoading.set(false);
        this.detailFailed.set(true);
        this.error.set(this.apiError(error, 'finance.error.detail'));
      },
    });
  }

  createInvoice(): void {
    if (!(this.access.can('fee-collections.create'))) return;
    if (this.busy() || !this.canLeaveDetail()) return;
    const student = this.selectedStudent();
    const title = normalized(this.title);
    if (!student || title.length < 2 || title.length > 200 || !positiveMoney(this.amount, 10000000) || !validDate(this.dueDate)) {
      this.showError('finance.error.createInput'); return;
    }
    this.creating.set(true);
    ++this.detailVersion;
    this.detailLoading.set(false);
    this.clearFeedback();
    this.api.create({ studentId: student.id, title, amount: Number(this.amount), dueDate: this.dueDate })
      .pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (detail) => {
          this.creating.set(false);
          this.title = '';
          this.amount = '';
          this.clearStudent();
          this.selectedId.set(detail.invoice.id);
          this.detail.set(detail);
          this.detailFailed.set(false);
          this.resetPayment();
          this.cancelOpen = false;
          this.success.set(this.i18n.t('finance.success.created'));
          this.loadInvoices(1);
        },
        error: (error: unknown) => {
          this.creating.set(false);
          this.error.set(this.apiError(error, 'finance.error.create'));
        },
      });
  }

  setPayment(field: keyof PaymentDraft, value: string): void {
    if (this.busy() || this.paymentUncertain() || this.detailLoading() || !this.canCollect()) return;
    this.payment.update((draft) => ({ ...draft, [field]: value }));
  }

  canCollect(): boolean {
    const invoice = this.detail()?.invoice;
    return !!invoice && !invoice.isCancelled && invoice.balance > 0;
  }

  recordPayment(): void {
    if (!(this.access.can('fee-collections.create'))) return;
    const detail = this.detail();
    if (!detail || this.busy() || this.detailLoading() || !this.canCollect()) return;
    const draft = this.payment();
    if (!positiveMoney(draft.amount, detail.invoice.balance) || !validDate(draft.paidOn) || draft.paidOn > businessDate()
      || !this.methods.includes(draft.method) || draft.reference.trim().length > 100 || draft.notes.trim().length > 500) {
      this.showError('finance.error.paymentInput'); return;
    }
    const payload = { amount: Number(draft.amount), paidOn: draft.paidOn, method: draft.method,
      reference: draft.reference.trim() || null, notes: draft.notes.trim() || null };
    const fingerprint = JSON.stringify(payload);
    if (!this.paymentAttempt || (!this.paymentUncertain() && (this.paymentAttempt.invoiceId !== detail.invoice.id || this.paymentAttempt.fingerprint !== fingerprint))) {
      this.paymentAttempt = { invoiceId: detail.invoice.id, fingerprint, request: { requestId: crypto.randomUUID(), ...payload } };
    }
    const request: RecordPaymentRequest = this.paymentAttempt.request;
    this.paying.set(true);
    ++this.detailVersion;
    this.clearFeedback();
    this.api.recordPayment(detail.invoice.id, request).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (updated) => {
        this.paying.set(false);
        this.detail.set(updated);
        this.resetPayment();
        this.success.set(this.i18n.t('finance.success.payment'));
        this.loadInvoices();
      },
      error: (error: unknown) => {
        this.paying.set(false);
        // A missing response does not establish whether the server committed.
        // Keep the exact attempt immutable until its idempotent retry resolves.
        const definitiveRejection = error instanceof HttpErrorResponse && [400, 401, 403, 404, 409, 422].includes(error.status);
        this.paymentUncertain.set(!definitiveRejection);
        this.error.set(this.apiError(error, 'finance.error.payment'));
      },
    });
  }

  discardPayment(): void { if (!this.busy() && !this.paymentUncertain()) this.resetPayment(); }

  openCancel(): void {
    if (!(this.access.can('fee-collections.status'))) return;
    const invoice = this.detail()?.invoice;
    if (this.busy() || this.detailLoading() || !invoice || invoice.paidAmount > 0 || invoice.isCancelled || !this.canLeaveDetail()) return;
    this.cancelOpen = true;
  }

  cancelInvoice(): void {
    if (!(this.access.can('fee-collections.status'))) return;
    const invoice = this.detail()?.invoice;
    if (this.busy() || this.detailLoading() || !invoice || invoice.paidAmount > 0 || invoice.isCancelled || !this.canLeaveDetail()) return;
    const reason = normalized(this.cancelReason);
    if (reason.length < 2 || reason.length > 500) { this.showError('finance.error.cancelInput'); return; }
    this.cancelling.set(true);
    ++this.detailVersion;
    this.clearFeedback();
    this.api.cancel(invoice.id, reason).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (updated) => {
        this.cancelling.set(false);
        this.detail.set(updated);
        this.cancelOpen = false;
        this.cancelReason = '';
        this.success.set(this.i18n.t('finance.success.cancelled'));
        this.loadInvoices();
      },
      error: (error: unknown) => {
        this.cancelling.set(false);
        this.error.set(this.apiError(error, 'finance.error.cancel'));
      },
    });
  }

  canLeavePage(): boolean { return !this.busy() && this.canLeaveDetail(); }

  @HostListener('window:beforeunload', ['$event'])
  beforeUnload(event: BeforeUnloadEvent): void {
    if (this.busy() || this.paymentUncertain() || this.paymentDirty()) { event.preventDefault(); event.returnValue = ''; }
  }

  private canLeaveDetail(): boolean {
    if (this.paymentUncertain()) { this.showError('finance.error.unconfirmed'); return false; }
    if (!this.paymentDirty()) return true;
    this.showError('finance.error.unsaved');
    return false;
  }

  private resetPayment(): void { this.payment.set(emptyPayment()); this.paymentAttempt = null; this.paymentUncertain.set(false); }
  clearFeedback(): void { this.error.set(null); this.success.set(null); }
  private showError(key: string): void { this.success.set(null); this.error.set(this.i18n.t(key)); }
  private apiError(error: unknown, fallback: string): string {
    if (!(error instanceof HttpErrorResponse)) return this.i18n.t(fallback);
    const body = error.error;
    const validation = body?.errors && typeof body.errors === 'object' ? Object.values(body.errors).flat().find((value) => typeof value === 'string') : null;
    return this.i18n.errorMessage(typeof validation === 'string' ? validation : body?.detail, fallback);
  }

  money(value: number): string {
    return new Intl.NumberFormat(this.i18n.locale(), { style: 'currency', currency: 'BDT', currencyDisplay: 'narrowSymbol', minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(value);
  }

  date(value: string): string { return this.i18n.formatDate(value + 'T12:00:00', { day: 'numeric', month: 'short', year: 'numeric' }); }
  statusLabel(status: InvoiceStatus): string { return this.i18n.t('finance.status.' + status); }
  methodLabel(method: PaymentMethod): string { return this.i18n.t('finance.method.' + method); }

  previousCollections(): number {
    const detail = this.detail();
    if (!detail) return 0;
    return Math.max(0, Math.round((detail.invoice.paidAmount - detail.payments.reduce((sum, payment) => sum + payment.amount, 0)) * 100) / 100);
  }

  printInvoice(payment?: FeePayment): void {
    const detail = this.detail();
    if (!detail || this.busy() || this.detailLoading()) return;
    if (payment && !detail.payments.some((item) => item.id === payment.id)) return;
    const popup = window.open('', '_blank', 'width=900,height=700');
    if (!popup) { this.showError('finance.error.print'); return; }
    const e = escapeHtml;
    const label = (key: string) => e(this.i18n.t('finance.' + key));
    const invoice = detail.invoice;
    const payments = payment ? [payment] : detail.payments;
    const heading = payment ? this.i18n.t('finance.receipt') : this.i18n.t('finance.invoice');
    const previous = !payment && this.previousCollections() > 0 ? '<tr><td colspan="4">' + label('previousCollections') + ' — ' + label('previousHint') + '</td><td class="number">' + e(this.money(this.previousCollections())) + '</td></tr>' : '';
    const rows = previous + payments.map((item) => '<tr><td>' + e(item.receiptNo) + '</td><td>' + e(this.date(item.paidOn)) + '</td><td>' + e(this.methodLabel(item.method)) + '</td><td>' + e(item.reference || '—') + '</td><td class="number">' + e(this.money(item.amount)) + '</td></tr>').join('');
    popup.document.open();
    popup.document.write('<!doctype html><html lang="' + this.i18n.language() + '"><head><meta charset="utf-8"><title>' + e(heading + ' - ' + (payment?.receiptNo || invoice.invoiceNo)) + '</title><style>@page{size:A4;margin:16mm}body{font:14px Arial,sans-serif;color:#203148;line-height:1.5}h1{margin:0}h2{font-size:20px;margin-top:24px}.muted{color:#60718a}table{border-collapse:collapse;width:100%;margin:18px 0}th,td{padding:10px;border:1px solid #dce3ec;text-align:left}th{background:#f4f6fa}.number{text-align:right}.totals{margin-left:auto;max-width:320px}.totals p{display:flex;justify-content:space-between}button{padding:10px 18px;background:#6159e9;color:white;border:0;cursor:pointer}@media print{button{display:none}}</style></head><body><button onclick="window.print()">' + label('print') + '</button><h1>' + e(this.i18n.t('app.name')) + '</h1><p class="muted">' + e(heading) + '</p><h2>' + e(payment?.receiptNo || invoice.invoiceNo) + '</h2><p><strong>' + e(invoice.studentName) + '</strong><br>' + e(invoice.studentNo) + (invoice.batchName ? ' · ' + e(invoice.batchName) : '') + '</p><p>' + label('invoice') + ': ' + e(invoice.invoiceNo) + '<br>' + label('dueDate') + ': ' + e(this.date(invoice.dueDate)) + '<br>' + label('status') + ': ' + e(this.statusLabel(invoice.status)) + '</p><table><thead><tr><th>' + label('description') + '</th><th class="number">' + label('amount') + '</th></tr></thead><tbody><tr><td>' + e(invoice.title) + '</td><td class="number">' + e(this.money(invoice.amount)) + '</td></tr></tbody></table>' + (invoice.cancelReason ? '<p>' + label('cancelReason') + ': ' + e(invoice.cancelReason) + '</p>' : '') + '<div class="totals"><p><span>' + label('paid') + '</span><strong>' + e(this.money(invoice.paidAmount)) + '</strong></p><p><span>' + label('balance') + '</span><strong>' + e(this.money(invoice.balance)) + '</strong></p></div><h2>' + label('payments') + '</h2><table><thead><tr><th>' + label('receiptNo') + '</th><th>' + label('paidOn') + '</th><th>' + label('method') + '</th><th>' + label('reference') + '</th><th class="number">' + label('amount') + '</th></tr></thead><tbody>' + (rows || '<tr><td colspan="5">' + label('noPayments') + '</td></tr>') + '</tbody></table>' + (payment?.notes ? '<p>' + label('notes') + ': ' + e(payment.notes) + '</p>' : '') + '<p class="muted">' + label('savedRecord') + '</p></body></html>');
    popup.document.close();
    popup.document.head.insertAdjacentHTML('beforeend', '<style>table{table-layout:fixed}th,td{overflow-wrap:anywhere;word-break:break-word}</style>');
    popup.focus();
  }
}

function businessDate(): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Dhaka', year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date());
}
function emptyPayment(): PaymentDraft { return { amount: '', paidOn: businessDate(), method: 'Cash', reference: '', notes: '' }; }
function normalized(value: string): string { return value.trim().replace(/\s+/g, ' '); }
function positiveMoney(value: string, max: number): boolean {
  return /^\d+(?:\.\d{1,2})?$/.test(value.trim()) && Number.isFinite(Number(value)) && Number(value) > 0 && Number(value) <= max;
}
function validDate(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value) || value < '2000-01-01' || value > '2100-12-31') return false;
  const date = new Date(value + 'T12:00:00Z');
  return !Number.isNaN(date.getTime()) && date.toISOString().slice(0, 10) === value;
}
function escapeHtml(value: string): string {
  return value.replace(/[&<>"']/g, (character) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[character]!);
}
