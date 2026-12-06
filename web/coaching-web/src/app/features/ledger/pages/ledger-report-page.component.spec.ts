import { AccessFacade } from '../../../core/access/access.facade';
import { createAccessStub } from '../../../core/access/access.testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { LedgerApi } from '../data/ledger.api';
import { LedgerFilter, LedgerOpening, LedgerReport, LedgerRow, SaveOpeningRequest } from '../data/ledger.models';
import { dhakaToday } from '../ledger.helpers';
import { LedgerReportPageComponent } from './ledger-report-page.component';

describe('Organization ledger report', () => {
  let fixture: ComponentFixture<LedgerReportPageComponent>;
  let component: LedgerReportPageComponent;
  let api: jasmine.SpyObj<LedgerApi>;

  beforeEach(async () => {
    localStorage.removeItem('coaching-hub.language');
    api = jasmine.createSpyObj<LedgerApi>('LedgerApi', ['heads', 'opening', 'saveOpening', 'report']);
    api.heads.and.returnValue(of([]));
    api.opening.and.returnValue(of({ current: null, history: [] }));
    api.report.and.callFake((filter) => of(reportFor(filter)));
    await TestBed.configureTestingModule({ imports: [LedgerReportPageComponent], providers: [{ provide: AccessFacade, useValue: createAccessStub() }, provideRouter([]), { provide: LedgerApi, useValue: api }] }).compileComponents();
    fixture = TestBed.createComponent(LedgerReportPageComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  afterEach(() => localStorage.removeItem('coaching-hub.language'));

  it('starts with the current Dhaka month through today and applies daily / yearly periods', () => {
    const today = dhakaToday();
    expect(api.report.calls.first().args[0]).toEqual({ from: today.slice(0, 7) + '-01', to: today });
    component.setMode('day'); component.period = today; component.applyFilters();
    expect(api.report.calls.mostRecent().args[0]).toEqual({ from: today, to: today });
    component.setMode('year'); component.period = '2024'; component.applyFilters();
    expect(api.report.calls.mostRecent().args[0]).toEqual({ from: '2024-01-01', to: '2024-12-31' });
  });

  it('clamps initial dates to the saved opening date before requesting the first report', () => {
    const opening = openingFor({ asOf: dhakaToday() });
    api.opening.and.returnValue(of({ current: opening, history: [opening] }));
    api.report.calls.reset();
    component.ngOnInit();
    expect(api.report.calls.first().args[0]).toEqual({ from: opening.asOf, to: dhakaToday() });
    expect(component.mode).toBe('custom');
    expect(component.customFrom).toBe(opening.asOf);
  });

  it('ignores an old report response that arrives after a newer filter result', () => {
    const old = new Subject<LedgerReport>(); const fresh = new Subject<LedgerReport>();
    api.report.and.returnValues(old, fresh);
    component.setMode('day'); component.period = '2026-11-01'; component.applyFilters();
    component.period = '2026-11-02'; component.applyFilters();
    fresh.next(reportFor({ from: '2026-11-02', to: '2026-11-02' }));
    old.next(reportFor({ from: '2026-11-01', to: '2026-11-01' }));
    expect(component.report()?.from).toBe('2026-11-02');
  });

  it('allows yearly reports after a midyear opening and reports only the available part', () => {
    const opening = openingFor({ asOf: '2024-07-01' });
    component.opening.set({ current: opening, history: [opening] });
    component.setMode('year'); component.period = '2024'; component.applyFilters();
    expect(api.report.calls.mostRecent().args[0]).toEqual({ from: '2024-07-01', to: '2024-12-31' });
    expect(component.partialPeriod()).toBeTrue();
    api.report.calls.reset();
    component.period = '2023'; component.applyFilters();
    expect(api.report).not.toHaveBeenCalled();
  });

  it('uses a frozen opening request and blocks navigation after an ambiguous save', () => {
    api.saveOpening.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 })));
    component.setOpening('cash', '1000.50'); component.setOpening('reason', 'Verified starting funds');
    component.saveOpening();
    const attempt = api.saveOpening.calls.mostRecent().args[0];
    expect(component.openingUncertain()).toBeTrue();
    expect(component.canLeavePage()).toBeFalse();
    component.setOpening('cash', '5000');
    expect(component.draft().cash).toBe('1000.50');
    api.saveOpening.and.callFake((request) => of(openingFor({ ...request, revision: 1 })));
    component.saveOpening();
    expect(api.saveOpening.calls.mostRecent().args[0]).toEqual(attempt);
    expect(component.openingUncertain()).toBeFalse();
  });

  it('requires discarding unsaved opening changes before a filter update', () => {
    api.report.calls.reset();
    component.setOpening('reason', 'Changing opening balance');
    component.applyFilters();
    expect(api.report).not.toHaveBeenCalled();
    expect(component.canLeavePage()).toBeFalse();
    component.discardOpening();
    expect(component.canLeavePage()).toBeTrue();
  });

  it('shows head-filtered net movement without claiming an organization cash balance', () => {
    component.report.set(reportFor({ from: '2026-11-01', to: '2026-11-30', headId: 'head-1' }, { openingBalance: null, closingBalance: null, totalExpense: 125, netMovement: -125 }));
    fixture.detectChanges();
    const metrics: HTMLElement = fixture.nativeElement.querySelector('.metrics');
    expect(metrics.textContent).toContain('Net movement');
    expect(metrics.textContent).not.toContain('Opening balance');
    expect(metrics.textContent).not.toContain('Closing balance');
  });

  it('exports every page using one expected version and includes rows beyond the screen page', async () => {
    const filter = { from: component.report()!.from, to: component.report()!.to };
    const allRows = Array.from({ length: 101 }, (_, i) => rowFor(i + 1, filter.from));
    const baseline = reportFor(filter, { totalCount: 101, totalIncome: 101, netMovement: 101, openingBalance: 100, closingBalance: 201, totalPages: 11, items: allRows.slice(0, 10), version: 'same-version' });
    component.report.set(baseline);
    api.report.and.callFake((_filter, page, pageSize) => of({ ...baseline, page: page ?? 1, pageSize: pageSize ?? 10, totalPages: Math.ceil(101 / (pageSize ?? 10)), items: pageSize === 1 ? allRows.slice(0, 1) : page === 2 ? allRows.slice(100) : allRows.slice(0, 100) }));
    let blob: Blob | undefined;
    spyOn(URL, 'createObjectURL').and.callFake((value) => { blob = value as Blob; return 'blob:ledger-report'; });
    spyOn(HTMLAnchorElement.prototype, 'click');
    await component.exportReport('csv');
    expect(api.report.calls.mostRecent().args[0].expectedVersion).toBe('same-version');
    expect(URL.createObjectURL).toHaveBeenCalledTimes(1);
    const csv = await blob!.text();
    expect(csv).toContain('RCPT-101');
    expect(component.exportedCount()).toBe(101);
    expect(component.exporting()).toBeFalse();
  });

  it('aborts an export when the backend rejects its ledger version', async () => {
    const baseline = component.report()!;
    component.report.set({ ...baseline, version: 'old-version' });
    api.report.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409, error: { detail: 'The ledger changed. Refresh and retry.' } })));
    spyOn(URL, 'createObjectURL');
    await component.exportReport('csv');
    expect(URL.createObjectURL).not.toHaveBeenCalled();
    expect(component.error()).toContain('ledger changed');
    expect(component.exporting()).toBeFalse();
  });
});

function reportFor(filter: LedgerFilter, overrides: Partial<LedgerReport> = {}): LedgerReport {
  return { from: filter.from, to: filter.to, headId: filter.headId ?? null, method: filter.method ?? null, openingConfigured: false, openingAsOf: null, openingBalance: 0, totalIncome: 0, totalExpense: 0, netMovement: 0, closingBalance: 0, items: [], totalCount: 0, page: 1, pageSize: 10, totalPages: 0, headTotals: [], methodTotals: [], legacyStudentCollections: 0, legacySalaryPayouts: 0, version: 'initial-version', ...overrides };
}
function openingFor(overrides: Partial<LedgerOpening | SaveOpeningRequest> = {}): LedgerOpening {
  return { id: 'opening-1', requestId: 'request-1', revision: 1, asOf: '2026-11-01', cash: 100, bank: 0, bKash: 0, nagad: 0, reason: 'Reconciled', createdAt: '2026-12-05T06:00:00Z', createdByName: 'Admin', ...overrides };
}
function rowFor(index: number, date: string): LedgerRow {
  return { id: 'payment-' + index, source: 'StudentPayment', sourceId: 'invoice-' + index, date, createdAt: '2026-12-01T06:00:00Z', voucherNo: 'RCPT-' + index, headId: 'income-head', headName: 'Student payments', headCode: 'StudentPayments', description: 'Tuition', party: 'Demo learner', method: 'Cash', income: 1, expense: 0, balance: 100 + index };
}
