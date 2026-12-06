import { AccessFacade } from '../../../core/access/access.facade';
import { AccessDirective } from '../../../core/access/access.directive';
import { ChangeDetectionStrategy, Component, DestroyRef, HostListener, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import { I18nService } from '../../../core/i18n/i18n.service';
import { LedgerApi } from '../data/ledger.api';
import { CreateExpenseRequest, Expense, ExpenseFilter, ExpensePage, LedgerHead, LedgerMethod } from '../data/ledger.models';
import { dateRange, dhakaToday, escapeHtml, isAmbiguous, parseMoney, printHtml, problemMessage, validDate } from '../ledger.helpers';

interface ExpenseDraft { headId: string; amount: string; paidOn: string; method: LedgerMethod; payee: string; description: string; reference: string; notes: string; }
@Component({ selector: 'app-expenses-page', standalone: true, imports: [AccessDirective, FormsModule, RouterLink], changeDetection: ChangeDetectionStrategy.OnPush, templateUrl: './expenses-page.component.html', styleUrl: '../ledger-shared.scss' })
export class ExpensesPageComponent {
  readonly access = inject(AccessFacade);
  readonly i18n = inject(I18nService);
  private readonly api = inject(LedgerApi);
  private readonly destroyRef = inject(DestroyRef);
  readonly today = dhakaToday();
  readonly methods: LedgerMethod[] = ['Cash', 'Bank', 'bKash', 'Nagad'];
  readonly heads = signal<LedgerHead[]>([]);
  readonly manualHeads = computed(() => this.heads().filter((head) => head.kind === 'Expense' && !head.isSystem));
  readonly activeHeads = computed(() => this.manualHeads().filter((head) => head.isActive));
  readonly headsLoading = signal(false);
  readonly headsFailed = signal(false);
  readonly openingAsOf = signal<string | null>(null);
  readonly openingLoading = signal(false);
  readonly openingFailed = signal(false);
  readonly page = signal<ExpensePage | null>(null);
  readonly loading = signal(false);
  readonly listFailed = signal(false);
  readonly selected = signal<Expense | null>(null);
  readonly selectedId = signal<string | null>(null);
  readonly detailLoading = signal(false);
  readonly detailFailed = signal(false);
  readonly creating = signal(false);
  readonly voiding = signal(false);
  readonly uncertain = signal(false);
  readonly voidUncertain = signal(false);
  readonly busy = computed(() => this.creating() || this.voiding());
  readonly locked = computed(() => this.busy() || this.uncertain() || this.voidUncertain());
  readonly draft = signal<ExpenseDraft>(this.emptyDraft());
  readonly dirty = computed(() => JSON.stringify(this.draft()) !== JSON.stringify(this.emptyDraft()));
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);
  from = this.today.slice(0, 7) + '-01';
  to = this.today;
  headFilter = '';
  includeVoided = false;
  voidReason = '';
  private appliedFilter: ExpenseFilter = { from: this.from, to: this.to };
  private createAttempt: CreateExpenseRequest | null = null;
  private voidAttempt: { id: string; revision: number; reason: string } | null = null;
  private listVersion = 0;
  private detailVersion = 0;
  private headVersion = 0;
  private openingVersion = 0;

  constructor() { this.loadHeads(); this.loadOpening(); this.loadExpenses(1); }
  money(value: number): string { return this.i18n.formatNumber(value, { style: 'currency', currency: 'BDT', minimumFractionDigits: 2, maximumFractionDigits: 2 }); }
  date(value: string): string { return this.i18n.formatDate(value + 'T00:00:00+06:00', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'Asia/Dhaka' }); }
  timestamp(value: string): string { return this.i18n.formatDate(value, { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', timeZone: 'Asia/Dhaka' }); }
  method(value: string): string { return this.i18n.t('finance.method.' + value); }
  setDraft<K extends keyof ExpenseDraft>(key: K, value: ExpenseDraft[K]): void { if (!this.locked()) this.draft.update((draft) => ({ ...draft, [key]: value })); }

  loadHeads(): void {
    if (this.locked()) return;
    const version = ++this.headVersion; this.headsLoading.set(true); this.headsFailed.set(false);
    this.api.heads().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (heads) => { if (version === this.headVersion) { this.heads.set(heads); this.headsLoading.set(false); } },
      error: (error: unknown) => { if (version === this.headVersion) { this.headsLoading.set(false); this.headsFailed.set(true); this.fail(error); } },
    });
  }
  loadOpening(): void {
    if (!this.access.can('ledger.view')) {
      ++this.openingVersion; this.openingAsOf.set(null); this.openingLoading.set(false); this.openingFailed.set(false);
      return;
    }
    if (this.locked()) return;
    const version = ++this.openingVersion; this.openingLoading.set(true); this.openingFailed.set(false);
    this.api.opening().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (state) => { if (version === this.openingVersion) { this.openingAsOf.set(state.current?.asOf ?? null); this.openingLoading.set(false); } },
      error: (error: unknown) => { if (version === this.openingVersion) { this.openingLoading.set(false); this.openingFailed.set(true); this.fail(error); } },
    });
  }
  applyFilters(): void {
    if (this.locked()) return;
    const range = dateRange('custom', '', this.from, this.to);
    if (!range) { this.error.set(this.i18n.t('ledger.error.dates')); return; }
    this.appliedFilter = { ...range, headId: this.headFilter || undefined, includeVoided: this.includeVoided };
    this.loadExpenses(1);
  }
  loadExpenses(page = this.page()?.page || 1): void {
    if (this.locked()) return;
    const version = ++this.listVersion;
    this.loading.set(true); this.listFailed.set(false);
    this.api.expenses({ ...this.appliedFilter }, page, 10).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (result) => { if (version === this.listVersion) { this.page.set(result); this.loading.set(false); } },
      error: (error: unknown) => { if (version === this.listVersion) { this.loading.set(false); this.listFailed.set(true); this.fail(error); } },
    });
  }
  changePage(page: number): void { if (!this.loading() && page >= 1 && page <= (this.page()?.totalPages || 1)) this.loadExpenses(page); }

  saveExpense(): void {
    if (!(this.access.can('expenses.create'))) return;
    if (this.busy() || this.voidUncertain()) return;
    if (this.voidReason.trim()) { this.error.set(this.i18n.t('ledger.error.voidDraft')); return; }
    if (!this.uncertain()) {
      const draft = this.draft(), amount = parseMoney(draft.amount);
      if (this.headsLoading() || this.headsFailed() || this.openingLoading() || this.openingFailed() || !this.activeHeads().some((head) => head.id === draft.headId) || amount === null || !validDate(draft.paidOn) || draft.paidOn > dhakaToday()
        || (!!this.openingAsOf() && draft.paidOn < this.openingAsOf()!)
        || !this.methods.includes(draft.method) || draft.payee.trim().length < 2 || draft.payee.trim().length > 200 || draft.description.trim().length < 2 || draft.description.trim().length > 300 || draft.reference.trim().length > 100 || draft.notes.trim().length > 500) {
        this.error.set(this.i18n.t('ledger.error.expenseInput')); return;
      }
      this.createAttempt = { requestId: crypto.randomUUID(), headId: draft.headId, amount, paidOn: draft.paidOn, method: draft.method, payee: draft.payee.trim(), description: draft.description.trim(), reference: draft.reference.trim() || null, notes: draft.notes.trim() || null };
    }
    if (!this.createAttempt) return;
    this.creating.set(true); this.error.set(null); this.success.set(null); ++this.detailVersion; this.detailLoading.set(false);
    this.api.createExpense(this.createAttempt).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => {
        this.creating.set(false); this.uncertain.set(false); this.createAttempt = null; this.draft.set(this.emptyDraft());
        this.selectedId.set(saved.id); this.selected.set(saved); this.detailFailed.set(false); this.voidReason = '';
        this.success.set(this.i18n.t('ledger.success.expense')); this.loadExpenses(1);
      },
      error: (error: unknown) => { this.creating.set(false); this.uncertain.set(isAmbiguous(error)); this.fail(error); },
    });
  }
  discardExpense(): void { if (!this.locked()) { this.draft.set(this.emptyDraft()); this.createAttempt = null; } }

  selectExpense(id: string): void {
    if (this.locked() || (this.voidReason.trim() && !window.confirm(this.i18n.t('ledger.discardConfirm')))) return;
    this.selectedId.set(id); this.selected.set(null); this.voidReason = ''; this.loadDetail();
  }
  loadDetail(): void {
    const id = this.selectedId(); if (!id || this.locked()) return;
    const version = ++this.detailVersion; this.detailLoading.set(true); this.detailFailed.set(false);
    this.api.expense(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (row) => { if (version === this.detailVersion && id === this.selectedId()) { this.selected.set(row); this.detailLoading.set(false); } },
      error: (error: unknown) => { if (version === this.detailVersion) { this.detailLoading.set(false); this.detailFailed.set(true); this.fail(error); } },
    });
  }
  voidExpense(): void {
    if (!(this.access.can('expenses.status'))) return;
    const row = this.selected();
    if (!row || this.busy() || this.uncertain() || row.isVoided) return;
    if (!this.voidUncertain()) {
      const reason = this.voidReason.trim().replace(/\s+/g, ' ');
      if (reason.length < 2 || reason.length > 500) { this.error.set(this.i18n.t('ledger.error.reason')); return; }
      this.voidAttempt = { id: row.id, revision: row.revision, reason };
    }
    const attempt = this.voidAttempt; if (!attempt) return;
    this.voiding.set(true); this.error.set(null); this.success.set(null); ++this.detailVersion;
    this.api.voidExpense(attempt.id, attempt.revision, attempt.reason).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (saved) => this.voidSucceeded(saved),
      error: (error: unknown) => {
        if (this.voidUncertain() && error instanceof HttpErrorResponse && error.status === 409) {
          this.api.expense(attempt.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
            next: (saved) => { if (saved.isVoided && saved.voidReason === attempt.reason) this.voidSucceeded(saved); else { this.voiding.set(false); this.voidUncertain.set(false); this.selected.set(saved); this.fail(error); } },
            error: (readError: unknown) => { this.voiding.set(false); this.voidUncertain.set(true); this.fail(readError); },
          });
        } else { this.voiding.set(false); this.voidUncertain.set(isAmbiguous(error)); this.fail(error); }
      },
    });
  }
  discardVoid(): void { if (!this.locked()) this.voidReason = ''; }
  printVoucher(): void {
    const row = this.selected(); if (!row || this.locked()) return;
    const e = escapeHtml, label = (key: string) => e(this.i18n.t('ledger.' + key));
    const body = '<h1>' + e(this.i18n.t('app.name')) + '</h1><h2>' + label('expenses.voucher') + ' ' + e(row.voucherNo) + '</h2>'
      + (row.isVoided ? '<p><strong>' + label('voided') + '</strong> — ' + e(row.voidReason) + '</p>' : '')
      + '<table>' + [[label('date'), this.date(row.paidOn)], [label('head'), row.headName], [label('expenses.payee'), row.payee], [label('description'), row.description], [label('method'), this.method(row.method)], [label('amount'), this.money(row.amount)], [label('reference'), row.reference || '—'], [label('notes'), row.notes || '—'], [label('createdBy'), row.createdByName + ' · ' + this.timestamp(row.createdAt)]].map(([name, value]) => '<tr><th>' + name + '</th><td>' + e(value) + '</td></tr>').join('') + '</table>';
    if (!printHtml(row.voucherNo, body)) this.error.set(this.i18n.t('ledger.error.popup'));
  }
  canLeavePage(): boolean { return !this.locked() && ((!this.dirty() && !this.voidReason.trim()) || window.confirm(this.i18n.t('ledger.discardConfirm'))); }
  @HostListener('window:beforeunload', ['$event']) beforeUnload(event: BeforeUnloadEvent): void { if (this.locked() || this.dirty() || this.voidReason.trim()) { event.preventDefault(); event.returnValue = ''; } }
  private emptyDraft(): ExpenseDraft { return { headId: '', amount: '', paidOn: this.today, method: 'Cash', payee: '', description: '', reference: '', notes: '' }; }
  private voidSucceeded(row: Expense): void { this.voiding.set(false); this.voidUncertain.set(false); this.voidAttempt = null; this.selected.set(row); this.voidReason = ''; this.success.set(this.i18n.t('ledger.success.void')); this.loadExpenses(); }
  private fail(error: unknown): void { this.error.set(this.i18n.errorMessage(problemMessage(error), 'ledger.error.request')); }
}
