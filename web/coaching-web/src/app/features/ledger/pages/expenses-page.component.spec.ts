import { AccessFacade } from '../../../core/access/access.facade';
import { createAccessStub } from '../../../core/access/access.testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { LedgerApi } from '../data/ledger.api';
import { Expense, ExpensePage, LedgerHead } from '../data/ledger.models';
import { ExpensesPageComponent } from './expenses-page.component';

describe('Expense vouchers', () => {
  let fixture: ComponentFixture<ExpensesPageComponent>;
  let component: ExpensesPageComponent;
  let api: jasmine.SpyObj<LedgerApi>;
  const head: LedgerHead = { id: 'rent', name: 'Rent', kind: 'Expense', code: 'Custom', isSystem: false, isActive: true, revision: 0 };
  function expense(overrides: Partial<Expense> = {}): Expense { return { id: 'voucher-1', requestId: 'request-1', voucherNo: 'EXP-0001', headId: 'rent', headName: 'Rent', amount: 123.45, paidOn: '2020-04-10', method: 'Cash', payee: 'Landlord', description: 'Monthly rent', reference: null, notes: null, createdAt: '2020-04-10T05:00:00Z', createdByName: 'Admin', isVoided: false, voidReason: null, voidedAt: null, voidedByName: null, revision: 0, ...overrides }; }
  function page(): ExpensePage { return { items: [expense()], totalCount: 23, page: 1, pageSize: 10, totalPages: 3, totalAmount: 999.75 }; }
  function fill(): void { component.setDraft('headId', 'rent'); component.setDraft('amount', '123.45'); component.setDraft('paidOn', '2020-04-10'); component.setDraft('payee', 'Landlord'); component.setDraft('description', 'Monthly rent'); }
  beforeEach(async () => {
    api = jasmine.createSpyObj<LedgerApi>('LedgerApi', ['heads', 'opening', 'expenses', 'expense', 'createExpense', 'voidExpense']);
    api.opening.and.returnValue(of({ current: null, history: [] }));
    api.heads.and.returnValue(of([head])); api.expenses.and.returnValue(of(page())); api.expense.and.callFake((id) => of(expense({ id })));
    api.createExpense.and.returnValue(of(expense())); api.voidExpense.and.returnValue(of(expense({ isVoided: true, voidReason: 'Duplicate entry', revision: 1 })));
    await TestBed.configureTestingModule({ imports: [ExpensesPageComponent], providers: [{ provide: AccessFacade, useValue: createAccessStub() }, provideRouter([]), { provide: LedgerApi, useValue: api }] }).compileComponents();
    TestBed.inject(I18nService).setLanguage('en'); fixture = TestBed.createComponent(ExpensesPageComponent); component = fixture.componentInstance; fixture.detectChanges();
  });
  it('uses server totals across pages and keeps two decimal places', () => {
    expect(component.page()?.totalAmount).toBe(999.75); expect(fixture.nativeElement.textContent).toContain('999.75');
    expect(component.money(123.4)).toContain('123.40');
  });
  it('records cents once while an expense save is pending', () => {
    fill(); const pending = new Subject<Expense>(); api.createExpense.and.returnValue(pending);
    component.saveExpense(); component.saveExpense(); expect(api.createExpense).toHaveBeenCalledTimes(1);
    expect(api.createExpense.calls.mostRecent().args[0]).toEqual(jasmine.objectContaining({ requestId: jasmine.any(String), amount: 123.45, headId: 'rent', paidOn: '2020-04-10' }));
    pending.next(expense()); expect(component.selected()?.voucherNo).toBe('EXP-0001'); expect(component.dirty()).toBeFalse();
  });
  it('locks an ambiguous expense and retries its unchanged request before allowing navigation', () => {
    fill(); api.createExpense.and.returnValue(throwError(() => new HttpErrorResponse({ status: 503 })));
    component.saveExpense(); const request = api.createExpense.calls.mostRecent().args[0];
    component.setDraft('amount', '999'); component.discardExpense(); component.selectExpense('voucher-2');
    expect(component.draft().amount).toBe('123.45'); expect(component.selectedId()).toBeNull(); expect(component.canLeavePage()).toBeFalse();
    api.createExpense.and.returnValue(of(expense())); component.saveExpense();
    expect(api.createExpense.calls.mostRecent().args[0]).toEqual(request); expect(component.uncertain()).toBeFalse();
  });
  it('rejects inactive heads, future dates and amounts with extra decimal places', () => {
    fill(); component.heads.set([{ ...head, isActive: false }]); component.saveExpense();
    component.heads.set([head]); component.setDraft('amount', '1.234'); component.saveExpense();
    component.setDraft('amount', '123.45'); component.setDraft('paidOn', '2099-01-01'); component.saveExpense();
    expect(api.createExpense).not.toHaveBeenCalled();
  });
  it('rejects a new expense before the saved opening date', () => {
    fill(); component.openingAsOf.set('2020-05-01'); component.saveExpense();
    expect(api.createExpense).not.toHaveBeenCalled();
  });
  it('ignores a stale detail response after choosing another voucher', () => {
    const pending = new Subject<Expense>(); api.expense.and.callFake((id) => id === 'voucher-1' ? pending : of(expense({ id })));
    component.selectExpense('voucher-1'); component.selectExpense('voucher-2'); pending.next(expense());
    expect(component.selected()?.id).toBe('voucher-2');
  });
  it('resolves a lost void response by checking the saved voucher after an idempotent retry conflict', () => {
    component.selectExpense('voucher-1'); component.voidReason = 'Duplicate entry';
    api.voidExpense.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 }))); component.voidExpense();
    expect(component.voidUncertain()).toBeTrue(); expect(component.canLeavePage()).toBeFalse();
    api.voidExpense.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409 })));
    api.expense.and.returnValue(of(expense({ isVoided: true, voidReason: 'Duplicate entry', revision: 1 }))); component.voidExpense();
    expect(api.voidExpense.calls.mostRecent().args).toEqual(['voucher-1', 0, 'Duplicate entry']);
    expect(component.selected()?.isVoided).toBeTrue(); expect(component.voidUncertain()).toBeFalse();
  });
  it('allows expense entry without requesting organization ledger balances', () => {
    const access = TestBed.inject(AccessFacade) as unknown as ReturnType<typeof createAccessStub>;
    access.overrides.set(['expenses.view', 'expenses.create']); api.opening.calls.reset();
    component.loadOpening(); fill(); component.saveExpense();
    expect(api.opening).not.toHaveBeenCalled(); expect(component.openingFailed()).toBeFalse();
    expect(api.createExpense).toHaveBeenCalledTimes(1);
  });

});
