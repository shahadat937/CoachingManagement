import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { CreateInvoiceRequest, FinanceStudent, InvoiceDetail, InvoicePage, RecordPaymentRequest } from './finance.models';

@Injectable({ providedIn: 'root' })
export class FinanceApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/fee-invoices';

  list(search = '', status = '', page = 1, pageSize = 10): Observable<InvoicePage> {
    let params = new HttpParams().set('page', page).set('pageSize', pageSize);
    if (search) params = params.set('search', search);
    if (status) params = params.set('status', status);
    return this.http.get<InvoicePage>(this.baseUrl, { params });
  }

  students(search: string): Observable<FinanceStudent[]> {
    return this.http.get<FinanceStudent[]>(this.baseUrl + '/students', { params: { search } });
  }

  create(request: CreateInvoiceRequest): Observable<InvoiceDetail> {
    return this.http.post<InvoiceDetail>(this.baseUrl, request);
  }

  detail(id: string): Observable<InvoiceDetail> {
    return this.http.get<InvoiceDetail>(this.invoiceUrl(id));
  }

  recordPayment(id: string, request: RecordPaymentRequest): Observable<InvoiceDetail> {
    return this.http.post<InvoiceDetail>(this.invoiceUrl(id) + '/payments', request);
  }

  cancel(id: string, reason: string): Observable<InvoiceDetail> {
    return this.http.post<InvoiceDetail>(this.invoiceUrl(id) + '/cancel', { reason });
  }

  private invoiceUrl(id: string): string { return this.baseUrl + '/' + encodeURIComponent(id); }
}
