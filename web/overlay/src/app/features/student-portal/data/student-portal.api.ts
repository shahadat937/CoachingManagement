import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { OwnAttendance, OwnExamPage, OwnInvoiceDetail, OwnInvoicePage, OwnStudentProfile } from './student-portal.models';

/** Ownership comes from the signed login session; there is no student-ID argument. */
@Injectable({ providedIn: 'root' })
export class StudentPortalApi {
  private readonly http = inject(HttpClient);
  profile() { return this.http.get<OwnStudentProfile>('/api/students/me'); }
  photo() { return this.http.get('/api/students/me/photo', { responseType: 'blob' }); }
  attendance(month: string) { return this.http.get<OwnAttendance>('/api/attendance/me', { params: new HttpParams().set('month', month) }); }
  results(year: number, page = 1, pageSize = 10) {
    return this.http.get<OwnExamPage>('/api/exams/me', { params: new HttpParams().set('year', year).set('page', page).set('pageSize', pageSize) });
  }
  invoices(status = '', page = 1, pageSize = 10) {
    let params = new HttpParams().set('page', page).set('pageSize', pageSize);
    if (status) params = params.set('status', status);
    return this.http.get<OwnInvoicePage>('/api/fee-invoices/me', { params });
  }
  invoice(invoiceId: string) { return this.http.get<OwnInvoiceDetail>('/api/fee-invoices/me/' + encodeURIComponent(invoiceId)); }
}
