import { AccessFacade } from '../../../core/access/access.facade';
import { createAccessStub } from '../../../core/access/access.testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { Subject, of, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AuthFacade } from '../../../core/auth/auth.facade';
import { FinanceApi } from '../data/finance.api';
import { FeePayment, FinanceStudent, InvoiceDetail, InvoicePage } from '../data/finance.models';
import { FinancePageComponent } from './finance-page.component';

describe('Finance workflow', () => {
  let fixture: ComponentFixture<FinancePageComponent>;
  let component: FinancePageComponent;
  let api: jasmine.SpyObj<FinanceApi>;
  const student: FinanceStudent = { id: 'student-1', studentNo: 'DEMO-ST-0001', fullName: 'Test Learner', classLevel: 13, batchId: null, batchName: null };

  function detail(id = 'invoice-1'): InvoiceDetail {
    return { invoice: {
      id, invoiceNo: 'INV-' + id, studentId: student.id, studentNo: student.studentNo, studentName: student.fullName,
      classLevel: student.classLevel, batchId: null, batchName: null, title: 'Monthly tuition', amount: 100.25,
      paidAmount: 0, balance: 100.25, dueDate: '2026-12-10', status: 'Unpaid', createdAt: '2026-12-02T00:00:00Z',
      isCancelled: false, cancelReason: null,
    }, payments: [] };
  }

  function page(): InvoicePage {
    return { items: [detail().invoice, detail('invoice-2').invoice], page: 1, pageSize: 10,
      totalCount: 27, totalPages: 3, summary: { invoiceCount: 27, totalAmount: 2700.75, paidAmount: 1500.50, outstandingAmount: 1200.25, overdueAmount: 400.25 } };
  }

  beforeEach(async () => {
    api = jasmine.createSpyObj<FinanceApi>('FinanceApi', ['list', 'students', 'detail', 'create', 'recordPayment', 'cancel']);
    api.list.and.returnValue(of(page()));
    api.students.and.returnValue(of([student]));
    api.detail.and.callFake((id) => of(detail(id)));
    api.create.and.returnValue(of(detail('new-invoice')));
    api.recordPayment.and.returnValue(of(detail()));
    api.cancel.and.returnValue(of({ ...detail(), invoice: { ...detail().invoice, isCancelled: true, status: 'Cancelled', balance: 0, cancelReason: 'Issued by mistake' } }));
    await TestBed.configureTestingModule({ imports: [FinancePageComponent], providers: [{ provide: AccessFacade, useValue: createAccessStub(() => TestBed.inject(AuthFacade).session()?.user.role ?? 'Admin') }, provideRouter([]), { provide: FinanceApi, useValue: api }, { provide: AuthFacade, useValue: { session: signal({ user: { role: 'Admin' } }) } }] }).compileComponents();
    TestBed.inject(I18nService).setLanguage('en');
    fixture = TestBed.createComponent(FinancePageComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
    component.selectInvoice('invoice-1');
  });

  it('keeps fee collections available for Staff while hiding organization finance links', () => {
    const session = TestBed.inject(AuthFacade).session as unknown as { set(value: { user: { role: string } }): void };
    session.set({ user: { role: 'Staff' } });
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(component.canManageExpenses()).toBeFalse();
    expect(root.querySelector('a[href="/finance/expense-heads"]')).toBeNull();
    expect(root.querySelector('a[href="/finance/expenses"]')).toBeNull();
    expect(root.querySelector('a[href="/finance/ledger"]')).toBeNull();
    expect(root.querySelector('#payment-amount')).not.toBeNull();
  });

  it('uses the server totals for all matching invoices and preserves currency cents', () => {
    expect(api.list).toHaveBeenCalledWith('', '', 1, 10);
    expect(component.page()?.summary.invoiceCount).toBe(27);
    expect(component.money(123.45)).toContain('123.45');
    component.search = 'DEMO-ST-0001';
    component.status = 'Overdue';
    component.applyFilters();
    expect(api.list).toHaveBeenCalledWith('DEMO-ST-0001', 'Overdue', 1, 10);
    component.changePage(2);
    expect(api.list).toHaveBeenCalledWith('DEMO-ST-0001', 'Overdue', 2, 10);
  });

  it('ignores stale learner lookups and searches the full student number', fakeAsync(() => {
    const oldSearch = new Subject<FinanceStudent[]>();
    api.students.and.returnValue(oldSearch);
    component.onStudentQuery('DEMO-ST-0001');
    tick(300);
    expect(api.students).toHaveBeenCalledWith('DEMO-ST-0001');
    component.onStudentQuery('Different learner');
    api.students.and.returnValue(of([]));
    oldSearch.next([student]);
    expect(component.students()).toEqual([]);
    tick(300);
    expect(api.students).toHaveBeenCalledWith('Different learner');
  }));

  it('creates an invoice using the selected learner and validated amount', () => {
    component.chooseStudent(student);
    component.title = '  Monthly   tuition  ';
    component.amount = '1200.50';
    component.dueDate = '2026-12-10';
    component.createInvoice();
    expect(api.create).toHaveBeenCalledWith({ studentId: 'student-1', title: 'Monthly tuition', amount: 1200.5, dueDate: '2026-12-10' });
    expect(component.detail()?.invoice.id).toBe('new-invoice');
    expect(component.selectedStudent()).toBeNull();
  });

  it('rejects overpayments, zero, excessive precision, and future dates before posting', () => {
    for (const amount of ['0', '-1', '100.26', '50.123', '1e2']) {
      component.setPayment('amount', amount);
      component.recordPayment();
    }
    component.setPayment('amount', '50');
    component.setPayment('paidOn', '2100-12-31');
    component.recordPayment();
    expect(api.recordPayment).not.toHaveBeenCalled();
  });

  it('keeps the same request ID when retrying an unconfirmed payment', () => {
    api.recordPayment.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 })));
    component.setPayment('amount', '25.15');
    component.recordPayment();
    component.recordPayment();
    const first = api.recordPayment.calls.argsFor(0)[1];
    const second = api.recordPayment.calls.argsFor(1)[1];
    expect(first.requestId).toMatch(/^[0-9a-f-]{36}$/i);
    expect(second).toEqual(first);
    expect(component.payment().amount).toBe('25.15');
    expect(component.paymentDirty()).toBeTrue();
  });

  it('locks an ambiguous payment against editing, discard, and selection until its exact retry resolves', () => {
    api.recordPayment.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0 })));
    component.setPayment('amount', '25');
    component.recordPayment();
    expect(component.paymentUncertain()).toBeTrue();
    component.setPayment('amount', '30');
    component.discardPayment();
    component.selectInvoice('invoice-2');
    expect(component.payment().amount).toBe('25');
    expect(component.selectedId()).toBe('invoice-1');
    expect(component.canLeavePage()).toBeFalse();
    api.recordPayment.and.returnValue(of({ ...detail(), invoice: { ...detail().invoice, paidAmount: 25, balance: 75.25 } }));
    component.recordPayment();
    expect(api.recordPayment.calls.argsFor(0)[1]).toEqual(api.recordPayment.calls.argsFor(1)[1]);
    expect(component.paymentUncertain()).toBeFalse();
    expect(component.paymentDirty()).toBeFalse();
  });

  it('allows correcting a payment after a known validation rejection using a new request ID', () => {
    api.recordPayment.and.returnValue(throwError(() => new HttpErrorResponse({ status: 400 })));
    component.setPayment('amount', '25');
    component.recordPayment();
    expect(component.paymentUncertain()).toBeFalse();
    component.setPayment('amount', '30');
    component.recordPayment();
    expect(api.recordPayment.calls.argsFor(0)[1].requestId).not.toBe(api.recordPayment.calls.argsFor(1)[1].requestId);
  });

  it('also freezes a payment after server failures where the response may follow a commit', () => {
    api.recordPayment.and.returnValue(throwError(() => new HttpErrorResponse({ status: 503 })));
    component.setPayment('amount', '25');
    component.recordPayment();
    component.setPayment('reference', 'Changed reference');
    expect(component.payment().reference).toBe('');
    expect(component.paymentUncertain()).toBeTrue();
  });

  it('keeps a payment locked after a successful HTTP response that could not be parsed', () => {
    api.recordPayment.and.returnValue(throwError(() => new HttpErrorResponse({ status: 200, error: new SyntaxError('Invalid response') })));
    component.setPayment('amount', '25');
    component.recordPayment();
    component.discardPayment();
    expect(component.paymentUncertain()).toBeTrue();
    expect(component.payment().amount).toBe('25');
    component.recordPayment();
    expect(api.recordPayment.calls.argsFor(0)[1]).toEqual(api.recordPayment.calls.argsFor(1)[1]);
  });

  it('keeps a timed-out payment locked for an exact retry', () => {
    api.recordPayment.and.returnValue(throwError(() => new HttpErrorResponse({ status: 408 })));
    component.setPayment('amount', '25');
    component.recordPayment();
    component.setPayment('amount', '30');
    expect(component.paymentUncertain()).toBeTrue();
    expect(component.payment().amount).toBe('25');
  });

  it('prevents duplicate clicks while saving, then uses the returned saved balance', () => {
    const pending = new Subject<InvoiceDetail>();
    api.recordPayment.and.returnValue(pending);
    component.setPayment('amount', '100.25');
    component.recordPayment();
    component.recordPayment();
    expect(api.recordPayment).toHaveBeenCalledTimes(1);
    pending.next({ ...detail(), invoice: { ...detail().invoice, paidAmount: 100.25, balance: 0, status: 'Paid' } });
    expect(component.canCollect()).toBeFalse();
    expect(component.paymentDirty()).toBeFalse();
  });

  it('protects an unsaved payment during invoice selection or route navigation', () => {
    component.setPayment('amount', '20');
    component.selectInvoice('invoice-2');
    expect(component.selectedId()).toBe('invoice-1');
    expect(component.canLeavePage()).toBeFalse();
    component.discardPayment();
    component.selectInvoice('invoice-2');
    expect(component.selectedId()).toBe('invoice-2');
  });

  it('ignores a late detail response after another invoice has been selected', () => {
    const oldRequest = new Subject<InvoiceDetail>();
    api.detail.and.returnValue(oldRequest);
    component.selectInvoice('invoice-2');
    api.detail.and.returnValue(of(detail('invoice-3')));
    component.selectInvoice('invoice-3');
    component.setPayment('amount', '60');
    oldRequest.next(detail('invoice-2'));
    expect(component.detail()?.invoice.id).toBe('invoice-3');
    expect(component.payment().amount).toBe('60');
  });

  it('does not let a previous detail request overwrite a newly created invoice', () => {
    const oldRequest = new Subject<InvoiceDetail>();
    api.detail.and.returnValue(oldRequest);
    component.selectInvoice('invoice-2');
    component.chooseStudent(student);
    component.title = 'New tuition';
    component.amount = '50';
    component.createInvoice();
    component.setPayment('amount', '10');
    oldRequest.next(detail('invoice-2'));
    expect(component.detail()?.invoice.id).toBe('new-invoice');
    expect(component.payment().amount).toBe('10');
  });

  it('does not let a late list refresh replace an invoice or its payment entry', () => {
    const pending = new Subject<InvoicePage>();
    api.list.and.returnValue(pending);
    component.loadInvoices();
    component.selectInvoice('invoice-2');
    component.setPayment('amount', '15');
    pending.next(page());
    expect(component.detail()?.invoice.id).toBe('invoice-2');
    expect(component.payment().amount).toBe('15');
  });

  it('refuses cancellation after any collection and refuses payment on cancelled invoices', () => {
    component.detail.set({ ...detail(), invoice: { ...detail().invoice, paidAmount: 10, balance: 90.25 } });
    component.cancelReason = 'Mistake';
    component.cancelInvoice();
    expect(api.cancel).not.toHaveBeenCalled();
    component.detail.set({ ...detail(), invoice: { ...detail().invoice, isCancelled: true, status: 'Cancelled' } });
    component.setPayment('amount', '10');
    component.recordPayment();
    expect(api.recordPayment).not.toHaveBeenCalled();
  });

  it('requires a reason and records a cancellation without deleting the invoice', () => {
    component.cancelReason = ' ';
    component.cancelInvoice();
    expect(api.cancel).not.toHaveBeenCalled();
    component.cancelReason = ' Issued   by mistake ';
    component.cancelInvoice();
    expect(api.cancel).toHaveBeenCalledWith('invoice-1', 'Issued by mistake');
    expect(component.detail()?.invoice.status).toBe('Cancelled');
  });

  it('shows previous collections separately without fabricating receipt records', () => {
    component.detail.set({ ...detail(), invoice: { ...detail().invoice, paidAmount: 40.15, balance: 60.1 } });
    fixture.detectChanges();
    expect(component.previousCollections()).toBe(40.15);
    expect(fixture.nativeElement.textContent).toContain('Previous collections');
    expect(component.detail()?.payments.length).toBe(0);
  });

  it('escapes learner and invoice text in printable documents', () => {
    component.detail.set({ ...detail(), invoice: { ...detail().invoice, studentName: '<script>alert(1)</script>', title: '<img src=x onerror=alert(1)>', paidAmount: 20 } });
    const write = jasmine.createSpy('write');
    const popup = { document: { open: jasmine.createSpy(), write, close: jasmine.createSpy(), head: { insertAdjacentHTML: jasmine.createSpy() } }, focus: jasmine.createSpy() };
    spyOn(window, 'open').and.returnValue(popup as unknown as Window);
    component.printInvoice();
    const html = write.calls.mostRecent().args[0] as string;
    expect(html).toContain('&lt;script&gt;');
    expect(html).not.toContain('<script>');
    expect(html).not.toContain('<img');
    expect(html).toContain('Previous collections');
  });

  it('prints only the selected saved receipt', () => {
    const receipt = (id: string): FeePayment => ({ id, requestId: id, receiptNo: 'RCPT-' + id, amount: 10, paidOn: '2026-12-01', method: 'Cash', reference: null, notes: null, createdAt: '2026-12-01T00:00:00Z' });
    const payment = receipt('one');
    component.detail.set({ ...detail(), payments: [payment, receipt('two')], invoice: { ...detail().invoice, paidAmount: 20 } });
    const write = jasmine.createSpy('write');
    const popup = { document: { open: jasmine.createSpy(), write, close: jasmine.createSpy(), head: { insertAdjacentHTML: jasmine.createSpy() } }, focus: jasmine.createSpy() };
    spyOn(window, 'open').and.returnValue(popup as unknown as Window);
    component.printInvoice(payment);
    expect(write.calls.mostRecent().args[0]).toContain('RCPT-one');
    expect(write.calls.mostRecent().args[0]).not.toContain('RCPT-two');
  });
  it('blocks collection and invoice mutations for a role with View only', () => {
    const access = TestBed.inject(AccessFacade) as unknown as ReturnType<typeof createAccessStub>;
    access.overrides.set(['fee-collections.view']);
    component.createInvoice(); component.recordPayment(); component.openCancel(); component.cancelInvoice();
    expect(api.create).not.toHaveBeenCalled(); expect(api.recordPayment).not.toHaveBeenCalled(); expect(api.cancel).not.toHaveBeenCalled();
    fixture.detectChanges();
    const createPanel = fixture.nativeElement.querySelector('.create-panel') as HTMLElement;
    expect(createPanel.style.display).toBe('none');
  });

});
