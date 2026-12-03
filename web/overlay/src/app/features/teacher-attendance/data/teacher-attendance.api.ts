import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { MarkTeacherClass, ScheduleTeacherClass, TeacherAssignmentChoices, TeacherClassFilters, TeacherClassPage, TeacherClassRow, TeacherReference, TeacherRegisterOptions } from './teacher-attendance.models';

@Injectable({ providedIn: 'root' })
export class TeacherAttendanceApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/staff/class-register';
  options(): Observable<TeacherRegisterOptions> { return this.http.get<TeacherRegisterOptions>(this.base + '/options'); }
  teachers(search = ''): Observable<TeacherReference[]> { return this.http.get<TeacherReference[]>(this.base + '/teachers', { params: search ? { search } : {} }); }
  assignments(id: string): Observable<TeacherAssignmentChoices> { return this.http.get<TeacherAssignmentChoices>(this.base + '/teachers/' + encodeURIComponent(id) + '/assignments'); }
  list(filters: TeacherClassFilters, page = 1, pageSize = 10): Observable<TeacherClassPage> {
    let params = new HttpParams().set('month', filters.month).set('page', page).set('pageSize', pageSize);
    for (const key of ['teacherId', 'batchId', 'status'] as const) if (filters[key]) params = params.set(key, filters[key]);
    return this.http.get<TeacherClassPage>(this.base, { params });
  }
  get(id: string): Observable<TeacherClassRow> { return this.http.get<TeacherClassRow>(this.url(id)); }
  schedule(request: ScheduleTeacherClass): Observable<TeacherClassRow> { return this.http.post<TeacherClassRow>(this.base, request); }
  mark(id: string, request: MarkTeacherClass): Observable<TeacherClassRow> { return this.http.put<TeacherClassRow>(this.url(id) + '/attendance', request); }
  confirm(id: string, revision: number): Observable<TeacherClassRow> { return this.http.post<TeacherClassRow>(this.url(id) + '/confirm', { revision }); }
  reopen(id: string, revision: number, reason: string): Observable<TeacherClassRow> { return this.http.post<TeacherClassRow>(this.url(id) + '/reopen', { revision, reason }); }
  private url(id: string): string { return this.base + '/' + encodeURIComponent(id); }
}
