import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { CorrectPayrollRequest, PayPayrollRequest, PayrollDetail, PreparePayrollRequest, SaveTeacherAssignmentsRequest, StaffDetail, StaffFilters, StaffPage, StaffProfile, StaffProfileRequest, TeacherAssignments, TeacherPayrollPreview, TeachingOptions } from './staff.models';

@Injectable({ providedIn: 'root' })
export class StaffApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/staff';
  list(filters: StaffFilters, page = 1, pageSize = 10): Observable<StaffPage> {
    let params = new HttpParams().set('isActive', filters.isActive).set('page', page).set('pageSize', pageSize);
    for (const field of ['search', 'staffType', 'employmentType', 'paymentType'] as const) {
      if (filters[field]) params = params.set(field, filters[field]);
    }
    return this.http.get<StaffPage>(this.base, { params });
  }
  create(request: StaffProfileRequest): Observable<StaffProfile> { return this.http.post<StaffProfile>(this.base, request); }
  update(id: string, request: StaffProfileRequest & { revision: number }): Observable<StaffProfile> { return this.http.put<StaffProfile>(this.url(id), request); }
  detail(id: string, year: number): Observable<StaffDetail> { return this.http.get<StaffDetail>(this.url(id), { params: { year } }); }
  setActive(id: string, active: boolean, revision: number): Observable<StaffProfile> { return this.http.post<StaffProfile>(this.url(id) + (active ? '/activate' : '/deactivate'), { revision }); }
  prepare(id: string, request: PreparePayrollRequest): Observable<PayrollDetail> { return this.http.post<PayrollDetail>(this.url(id) + '/payrolls', request); }
  payrollPreview(id: string, month: string): Observable<TeacherPayrollPreview> { return this.http.get<TeacherPayrollPreview>(this.url(id) + '/payroll-preview', { params: { month } }); }
  payroll(id: string): Observable<PayrollDetail> { return this.http.get<PayrollDetail>(this.payrollUrl(id)); }
  correct(id: string, request: CorrectPayrollRequest): Observable<PayrollDetail> { return this.http.put<PayrollDetail>(this.payrollUrl(id), request); }
  pay(id: string, request: PayPayrollRequest): Observable<PayrollDetail> { return this.http.post<PayrollDetail>(this.payrollUrl(id) + '/payments', request); }
  teachingOptions(): Observable<TeachingOptions> { return this.http.get<TeachingOptions>(this.base + '/teaching-options'); }
  teachingAssignments(id: string): Observable<TeacherAssignments> { return this.http.get<TeacherAssignments>(this.url(id) + '/teaching-assignments'); }
  saveTeachingAssignments(id: string, request: SaveTeacherAssignmentsRequest): Observable<TeacherAssignments> { return this.http.put<TeacherAssignments>(this.url(id) + '/teaching-assignments', request); }
  private url(id: string): string { return this.base + '/' + encodeURIComponent(id); }
  private payrollUrl(id: string): string { return this.base + '/payrolls/' + encodeURIComponent(id); }
}
