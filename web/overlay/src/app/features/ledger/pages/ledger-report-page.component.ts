import { AccessFacade } from '../../../core/access/access.facade';
import { AccessDirective } from '../../../core/access/access.directive';
import { ChangeDetectionStrategy, Component, DestroyRef, HostListener, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { LedgerApi } from '../data/ledger.api';
import { LedgerFilter, LedgerHead, LedgerMethod, LedgerOpening, LedgerReport, LedgerRow, OpeningState, SaveOpeningRequest } from '../data/ledger.models';
import { DateMode, dateRange, dhakaToday, downloadCsv, escapeHtml, isAmbiguous, parseMoney, problemMessage, validDate } from '../ledger.helpers';

interface OpeningDraft { asOf: string; cash: string; bank: string; bKash: string; nagad: string; reason: string; }

@Component({
  selector: 'app-ledger-report-page', standalone: true, imports: [AccessDirective, FormsModule, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './ledger-report-page.component.html',
  styleUrls: ['../ledger-shared.scss', './ledger-report-page.component.scss'],
})
export class LedgerReportPageComponent implements OnInit {
  readonly access = inject(AccessFacade);
  readonly i18n = inject(I18nService);
  private readonly api = inject(LedgerApi);
  private readonly destroyRef = inject(DestroyRef);
  readonly today = dhakaToday();
  readonly methods: LedgerMethod[] = ['Cash', 'Bank', 'bKash', 'Nagad'];
  readonly modes: DateMode[] = ['day', 'month', 'year', 'custom'];
  readonly heads = signal<LedgerHead[]>([]);
  readonly headsFailed = signal(false);
  readonly opening = signal<OpeningState | null>(null);
  readonly openingLoading = signal(false);
  readonly openingFailed = signal(false);
  readonly openingVisible = signal(false);
  readonly savingOpening = signal(false);
  readonly openingUncertain = signal(false);
  readonly report = signal<LedgerReport | null>(null);
  readonly loading = signal(false);
  readonly failed = signal(false);
  readonly exporting = signal(false);
  readonly partialPeriod = signal(false);
  readonly exportedCount = signal(0);
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);
  readonly draft = signal<OpeningDraft>(emptyOpening(this.today.slice(0, 7) + '-01'));
  private readonly draftBaseline = signal(JSON.stringify(this.draft()));
  readonly openingDirty = computed(() => JSON.stringify(this.draft()) !== this.draftBaseline());
  readonly busy = computed(() => this.savingOpening() || this.exporting() || this.openingLoading());
  readonly locked = computed(() => this.busy() || this.openingUncertain());
  readonly canExport = computed(() => !!this.report() && !this.loading() && !this.failed() && !this.locked());
  mode: DateMode = 'month';
  period = this.today.slice(0, 7);
  customFrom = this.today.slice(0, 7) + '-01';
  customTo = this.today;
  headId = '';
  method: LedgerMethod | '' = '';
  private applied: LedgerFilter = { from: this.customFrom, to: this.customTo };
  private reportVersion = 0;
  private contextVersion = 0;
  private openingAttempt: SaveOpeningRequest | null = null;
  private alive = true;

  constructor() { this.destroyRef.onDestroy(() => { this.alive = false; }); }

  ngOnInit(): void { this.loadHeads(); this.fetchOpening(true); }

  loadHeads(): void {
    this.headsFailed.set(false);
    this.api.heads().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (heads) => this.heads.set(heads),
      error: (error: unknown) => { this.headsFailed.set(true); this.showApiError(error, 'ledgerReport.error.heads'); },
    });
  }

  refresh(): void {
    if (this.locked() || !this.canLeaveDraft()) return;
    this.fetchOpening(true);
    if (this.headsFailed()) this.loadHeads();
  }

  private fetchOpening(refreshReport: boolean): void {
    const version = ++this.contextVersion;
    this.openingLoading.set(true); this.openingFailed.set(false);
    this.api.opening().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (state) => {
        if (version !== this.contextVersion) return;
        this.openingLoading.set(false); this.opening.set(state); this.resetDraft(state.current);
        if (state.current && this.applied.from < state.current.asOf) {
          this.partialPeriod.set(true);
          this.applied = { ...this.applied, from: state.current.asOf, to: this.applied.to < state.current.asOf ? state.current.asOf : this.applied.to };
          this.mode = 'custom'; this.customFrom = this.applied.from; this.customTo = this.applied.to;
        }
        if (refreshReport) this.loadReport(1);
      },
      error: (error: unknown) => {
        if (version !== this.contextVersion) return;
        this.openingLoading.set(false); this.openingFailed.set(true); this.showApiError(error, 'ledgerReport.error.opening');
      },
    });
  }

  setMode(mode: DateMode): void {
    this.mode = mode;
    this.period = mode === 'day' ? this.today : mode === 'year' ? this.today.slice(0, 4) : this.today.slice(0, 7);
  }

  applyFilters(): void {
    if (this.locked() || !this.canLeaveDraft()) return;
    const range = dateRange(this.mode, String(this.period), this.customFrom, this.customTo);
    if (!range) { this.showError('ledgerReport.error.dates'); return; }
    if (this.mode === 'month' && String(this.period) === this.today.slice(0, 7)) range.to = this.today;
    if (this.mode === 'year' && String(this.period) === this.today.slice(0, 4)) range.to = this.today;
    const cutoff = this.opening()?.current?.asOf;
    if (cutoff && range.to < cutoff) { this.showError('ledgerReport.error.cutoff'); return; }
    const partial = !!cutoff && range.from < cutoff;
    if (partial && cutoff) range.from = cutoff;
    this.partialPeriod.set(partial);
    this.applied = { ...range, ...(this.headId ? { headId: this.headId } : {}), ...(this.method ? { method: this.method } : {}) };
    this.loadReport(1);
  }

  private loadReport(page: number): void {
    const version = ++this.reportVersion;
    this.loading.set(true); this.failed.set(false); this.error.set(null);
    this.api.report({ ...this.applied }, page, 10).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (report) => {
        if (version !== this.reportVersion) return;
        this.loading.set(false);
        if (report.totalCount && !report.items.length && page > report.totalPages) { this.loadReport(Math.max(1, report.totalPages)); return; }
        this.report.set(report);
      },
      error: (error: unknown) => {
        if (version !== this.reportVersion) return;
        this.loading.set(false); this.failed.set(true); this.showApiError(error, 'ledgerReport.error.report');
      },
    });
  }

  retryReport(): void { if (!this.locked()) this.loadReport(this.report()?.page ?? 1); }
  changePage(page: number): void {
    if (!this.locked() && !this.loading() && page >= 1 && page <= (this.report()?.totalPages ?? 1)) this.loadReport(page);
  }

  toggleOpening(): void {
    if (!(this.access.can('ledger.edit'))) return;
    if (this.locked() || (this.openingVisible() && !this.canLeaveDraft())) return;
    this.openingVisible.update((value) => !value);
  }

  setOpening(field: keyof OpeningDraft, value: string): void {
    if (!this.locked()) this.draft.update((draft) => ({ ...draft, [field]: value }));
  }

  discardOpening(): void {
    if (!this.locked()) { this.resetDraft(this.opening()?.current ?? null); this.error.set(null); }
  }

  saveOpening(): void {
    if (!(this.access.can('ledger.edit'))) return;
    if (this.busy() || this.openingFailed() || !this.opening()) return;
    if (!this.openingAttempt) {
      const draft = this.draft();
      const cash = parseMoney(draft.cash, true, 1_000_000_000);
      const bank = parseMoney(draft.bank, true, 1_000_000_000);
      const bKash = parseMoney(draft.bKash, true, 1_000_000_000);
      const nagad = parseMoney(draft.nagad, true, 1_000_000_000);
      const reason = draft.reason.trim().replace(/\s+/g, ' ');
      if (!validDate(draft.asOf) || draft.asOf > this.today || cash === null || bank === null || bKash === null || nagad === null || reason.length < 2 || reason.length > 500) {
        this.showError('ledgerReport.error.openingInput'); return;
      }
      this.openingAttempt = { requestId: crypto.randomUUID(), revision: this.opening()?.current?.revision ?? 0, asOf: draft.asOf, cash, bank, bKash, nagad, reason };
    }
    this.savingOpening.set(true); this.error.set(null); this.success.set(null);
    this.api.saveOpening(this.openingAttempt).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.savingOpening.set(false); this.openingAttempt = null; this.openingUncertain.set(false);
        this.success.set(this.i18n.t('ledgerReport.savedOpening')); this.fetchOpening(true);
      },
      error: (error: unknown) => {
        this.savingOpening.set(false);
        if (isAmbiguous(error)) { this.openingUncertain.set(true); this.showError('ledgerReport.error.uncertain'); }
        else { this.openingAttempt = null; this.openingUncertain.set(false); this.showApiError(error, 'ledgerReport.error.saveOpening'); }
      },
    });
  }

  private resetDraft(opening: LedgerOpening | null): void {
    const draft = opening ? { asOf: opening.asOf, cash: String(opening.cash), bank: String(opening.bank), bKash: String(opening.bKash), nagad: String(opening.nagad), reason: '' }
      : emptyOpening(this.today.slice(0, 7) + '-01');
    this.draft.set(draft); this.draftBaseline.set(JSON.stringify(draft));
  }

  canLeavePage(): boolean {
    if (this.busy()) { this.showError('ledgerReport.error.busy'); return false; }
    return this.canLeaveDraft();
  }
  private canLeaveDraft(): boolean {
    if (this.openingUncertain()) { this.showError('ledgerReport.error.uncertain'); return false; }
    if (this.openingDirty()) { this.showError('ledgerReport.error.unsaved'); return false; }
    return true;
  }
  @HostListener('window:beforeunload', ['$event']) beforeUnload(event: BeforeUnloadEvent): void {
    if (this.busy() || this.openingDirty() || this.openingUncertain()) { event.preventDefault(); event.returnValue = ''; }
  }

  async exportReport(kind: 'print' | 'csv'): Promise<void> {
    const displayed = this.report();
    if (!displayed || !this.canExport() || !this.canLeaveDraft()) return;
    const popup = kind === 'print' ? window.open('', '_blank', 'width=1100,height=760') : null;
    if (kind === 'print' && !popup) { this.showError('ledgerReport.error.popup'); return; }
    if (popup) { popup.document.title = this.i18n.t('ledgerReport.preparing'); popup.document.body.textContent = this.i18n.t('ledgerReport.preparing'); }
    this.exporting.set(true); this.exportedCount.set(0); this.error.set(null);
    try {
      const signature = reportSignature(displayed);
      const filter = { ...this.applied, ...(displayed.version ? { expectedVersion: displayed.version } : {}) };
      const first = await firstValueFrom(this.api.report(filter, 1, 100).pipe(takeUntilDestroyed(this.destroyRef)));
      if (reportSignature(first) !== signature) throw new Error('changed');
      const rows = [...first.items]; this.exportedCount.set(rows.length);
      for (let page = 2; page <= first.totalPages; page++) {
        const next = await firstValueFrom(this.api.report(filter, page, 100).pipe(takeUntilDestroyed(this.destroyRef)));
        if (reportSignature(next) !== signature) throw new Error('changed');
        rows.push(...next.items); this.exportedCount.set(rows.length);
      }
      const check = await firstValueFrom(this.api.report(filter, 1, 1).pipe(takeUntilDestroyed(this.destroyRef)));
      if (reportSignature(check) !== signature || rows.length !== first.totalCount || !consistentRows(first, rows)) throw new Error('changed');
      if (!this.alive) { popup?.close(); return; }
      if (kind === 'csv') this.exportCsv(first, rows);
      else if (popup && !popup.closed) this.writePrint(popup, first, rows);
    } catch (error: unknown) {
      popup?.close();
      if (this.alive) {
        if (error instanceof Error && error.message === 'changed') this.showError('ledgerReport.error.changed');
        else this.showApiError(error, 'ledgerReport.error.export');
      }
    } finally { if (this.alive) this.exporting.set(false); }
  }

  private exportCsv(report: LedgerReport, rows: LedgerRow[]): void {
    const t = (key: string) => this.i18n.t('ledgerReport.' + key);
    const output: (string | number)[][] = [
      [this.i18n.t('app.name'), t('title')], [t('from'), report.from, t('to'), report.to],
      [t('selectedHead'), this.filterHeadName(report)], [t('method'), report.method ? this.methodName(report.method) : t('allMethods')],
      [t('opening'), report.openingBalance ?? ''], [t('income'), report.totalIncome], [t('expense'), report.totalExpense],
      [t('closing'), report.closingBalance ?? ''], [t('net'), report.netMovement],
      [t('basis')], ...(report.openingConfigured ? [] : [[t('noOpening')]]),
      ...(report.headId ? [[t('headScope')]] : []), ...(this.partialPeriod() ? [[t('partialPeriod')]] : []),
      ...(report.legacyStudentCollections || report.legacySalaryPayouts ? [[t('legacy'), report.legacyStudentCollections, report.legacySalaryPayouts]] : []),
      [], [t('date'), t('voucher'), t('head'), t('description'), t('party'), t('method'), t('income'), t('expense'), t(report.headId ? 'cumulative' : 'balance')],
      ...rows.map((row) => [row.date, row.voucherNo, this.headName(row.headCode, row.headName), row.description, row.party, this.methodName(row.method), row.income, row.expense, row.balance ?? '']),
      [], [t('headTotals')], [t('head'), t('income'), t('expense')],
      ...report.headTotals.map((head) => [this.headName(head.headCode, head.headName), head.income, head.expense]),
      [], [t('methodTotals')], [t('method'), t('income'), t('expense')],
      ...report.methodTotals.map((method) => [this.methodName(method.method), method.income, method.expense]),
    ];
    downloadCsv('care-academy-ledger-' + report.from + '-' + report.to + '.csv', output);
  }

  private writePrint(popup: Window, report: LedgerReport, rows: LedgerRow[]): void {
    const e = (value: unknown) => escapeHtml(String(value ?? ''));
    const t = (key: string) => e(this.i18n.t('ledgerReport.' + key));
    const cells = rows.map((row) => '<tr><td>' + e(this.date(row.date)) + '</td><td>' + e(row.voucherNo) + '</td><td>' + e(this.headName(row.headCode, row.headName)) + '</td><td>' + e(row.description) + '<br>' + e(row.party) + '</td><td>' + e(this.methodName(row.method)) + '</td><td class="number">' + e(this.money(row.income)) + '</td><td class="number">' + e(this.money(row.expense)) + '</td><td class="number">' + e(row.balance === null ? '—' : this.money(row.balance)) + '</td></tr>').join('');
    const headRows = report.headTotals.map((head) => '<tr><td>' + e(this.headName(head.headCode, head.headName)) + '</td><td class="number">' + e(this.money(head.income)) + '</td><td class="number">' + e(this.money(head.expense)) + '</td></tr>').join('');
    const methodRows = report.methodTotals.map((method) => '<tr><td>' + e(this.methodName(method.method)) + '</td><td class="number">' + e(this.money(method.income)) + '</td><td class="number">' + e(this.money(method.expense)) + '</td></tr>').join('');
    const totals = (this.partialPeriod() ? '<p class="muted">' + t('partialPeriod') + ' ' + e(this.date(report.from)) + ' — ' + e(this.date(report.to)) + '</p>' : '') + '<p>' + (report.headId ? '' : t('opening') + ': ' + e(this.money(report.openingBalance ?? 0)) + ' · ') + t('income') + ': ' + e(this.money(report.totalIncome)) + ' · ' + t('expense') + ': ' + e(this.money(report.totalExpense)) + ' · ' + t(report.headId ? 'net' : 'closing') + ': ' + e(this.money(report.headId ? report.netMovement : report.closingBalance ?? 0)) + '</p>';
    popup.document.open();
    popup.document.write('<!doctype html><html lang="' + e(this.i18n.language()) + '"><head><meta charset="utf-8"><title>' + t('title') + '</title><style>@page{size:A4 landscape;margin:12mm}body{font:12px Arial,sans-serif;color:#203148;line-height:1.45}table{border-collapse:collapse;table-layout:fixed;width:100%;margin:14px 0}th,td{border:1px solid #d6ddea;padding:7px;overflow-wrap:anywhere;text-align:left;vertical-align:top}.number{text-align:right}thead{display:table-header-group}tr{break-inside:avoid}th{background:#f4f6fa}.muted{color:#61718a}.warning{border:1px solid #e8b962;padding:8px}button{padding:9px 16px}@media print{button{display:none}}</style></head><body><button onclick="window.print()">' + t('print') + '</button><h1>' + e(this.i18n.t('app.name')) + '</h1><h2>' + t('title') + '</h2><p>' + e(this.date(report.from)) + ' — ' + e(this.date(report.to)) + '<br>' + t('selectedHead') + ': ' + e(this.filterHeadName(report)) + ' · ' + t('method') + ': ' + e(report.method ? this.methodName(report.method) : this.i18n.t('ledgerReport.allMethods')) + '</p><p class="muted">' + t('basis') + '</p>' + (!report.openingConfigured ? '<p class="warning">' + t('noOpening') + '</p>' : '') + (report.headId ? '<p class="muted">' + t('headScope') + '</p>' : '') + (report.legacyStudentCollections || report.legacySalaryPayouts ? '<p class="warning">' + t('legacy') + '<br>' + t('legacyStudents') + ': ' + e(this.money(report.legacyStudentCollections)) + ' · ' + t('legacySalaries') + ': ' + e(this.money(report.legacySalaryPayouts)) + '</p>' : '') + totals + '<table><thead><tr><th>' + t('date') + '</th><th>' + t('voucher') + '</th><th>' + t('head') + '</th><th>' + t('description') + '</th><th>' + t('method') + '</th><th>' + t('income') + '</th><th>' + t('expense') + '</th><th>' + t('balance') + '</th></tr></thead><tbody>' + (cells || '<tr><td colspan="8">' + t('empty') + '</td></tr>') + '</tbody></table><h2>' + t('headTotals') + '</h2><table><thead><tr><th>' + t('head') + '</th><th>' + t('income') + '</th><th>' + t('expense') + '</th></tr></thead><tbody>' + headRows + '</tbody></table><h2>' + t('methodTotals') + '</h2><table><thead><tr><th>' + t('method') + '</th><th>' + t('income') + '</th><th>' + t('expense') + '</th></tr></thead><tbody>' + methodRows + '</tbody></table></body></html>');
    popup.document.close(); popup.focus();
  }

  filterHeadName(report: LedgerReport): string {
    const head = this.heads().find((item) => item.id === report.headId);
    return head ? this.headName(head.code, head.name) : report.headId ? report.headTotals.find((item) => item.headId === report.headId)?.headName || report.headId : this.i18n.t('ledgerReport.allHeads');
  }
  headName(code: string, name: string): string { return code === 'Custom' ? name : this.i18n.t('ledgerReport.head.' + code); }
  methodName(method: string): string { return this.i18n.t('finance.method.' + method); }
  money(value: number): string { return new Intl.NumberFormat(this.i18n.locale(), { style: 'currency', currency: 'BDT', currencyDisplay: 'narrowSymbol', minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(value); }
  date(value: string): string { return this.i18n.formatDate(value + 'T12:00:00+06:00', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'Asia/Dhaka' }); }
  timestamp(value: string): string { return this.i18n.formatDate(value, { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', timeZone: 'Asia/Dhaka' }); }
  clearFeedback(): void { this.error.set(null); this.success.set(null); }
  private showError(key: string): void { this.success.set(null); this.error.set(this.i18n.t(key)); }
  private showApiError(error: unknown, fallback: string): void { this.success.set(null); this.error.set(this.i18n.errorMessage(problemMessage(error), fallback)); }
}

function emptyOpening(asOf: string): OpeningDraft { return { asOf, cash: '0', bank: '0', bKash: '0', nagad: '0', reason: '' }; }
function reportSignature(report: LedgerReport): string {
  const heads = [...report.headTotals].sort((a, b) => a.headId.localeCompare(b.headId));
  const methods = [...report.methodTotals].sort((a, b) => a.method.localeCompare(b.method));
  return JSON.stringify([report.from, report.to, report.headId ?? '', report.method ?? '', report.totalCount, report.openingConfigured, report.openingAsOf, report.openingBalance, report.totalIncome, report.totalExpense, report.netMovement, report.closingBalance, heads, methods, report.legacyStudentCollections, report.legacySalaryPayouts, report.version ?? '']);
}
function cents(value: number): number { return Math.round(value * 100); }
function consistentRows(report: LedgerReport, rows: LedgerRow[]): boolean {
  const keys = new Set<string>(); let income = 0; let expense = 0; let balance = cents(report.openingBalance ?? 0);
  for (const row of rows) {
    const key = row.source + ':' + row.id;
    if (keys.has(key)) return false;
    keys.add(key); income += cents(row.income); expense += cents(row.expense); balance += cents(row.income) - cents(row.expense);
    if (report.headId ? row.balance !== null : row.balance === null || cents(row.balance) !== balance) return false;
  }
  return income === cents(report.totalIncome) && expense === cents(report.totalExpense) && (!!report.headId || report.closingBalance === null || balance === cents(report.closingBalance));
}
