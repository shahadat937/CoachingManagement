import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import {
  AttendanceRegister,
  AttendanceRow,
  AttendanceSession,
  AttendanceStudent,
  AttendanceStatus,
  CreateBatchSessionRequest,
  CreateSessionRequest,
  MonthlyAttendanceHistory,
  SaveAttendanceRegisterRequest,
} from './attendance.models';

@Injectable({ providedIn: 'root' })
export class AttendanceApi {
  private http = inject(HttpClient);
  private base = '/api/attendance'; // proxied to the gateway (see proxy.conf.json)

  createSession(req: CreateSessionRequest) {
    return this.http.post<{ id: string }>(`${this.base}/sessions`, req);
  }

  createBatchSession(req: CreateBatchSessionRequest) {
    return this.http.post<{ id: string }>(`${this.base}/sessions/batch`, req);
  }

  sessions(classLevel: number, startsFrom: string, startsTo: string, batchId?: string) {
    let params = new HttpParams()
      .set('classLevel', String(classLevel))
      .set('startsFrom', startsFrom)
      .set('startsTo', startsTo);
    if (batchId) {
      params = params.set('batchId', batchId);
    }

    return this.http.get<AttendanceSession[]>(`${this.base}/sessions`, {
      params,
    });
  }

  register(sessionId: string) {
    return this.http.get<AttendanceRegister>(`${this.base}/sessions/${encodeURIComponent(sessionId)}/register`);
  }

  saveRegister(sessionId: string, request: SaveAttendanceRegisterRequest) {
    return this.http.put<void>(`${this.base}/sessions/${encodeURIComponent(sessionId)}/register`, request);
  }

  records(sessionId: string) {
    return this.http.get<AttendanceRow[]>(`${this.base}/sessions/${sessionId}/records`);
  }
  mark(sessionId: string, studentId: string, status: AttendanceStatus) {
    return this.http.put<void>(`${this.base}/sessions/${sessionId}/students/${studentId}`, { status });
  }

  students(search = '', classLevel?: number, limit = 20) {
    let params = new HttpParams().set('limit', String(limit));
    if (search.trim()) {
      params = params.set('search', search.trim());
    }
    if (classLevel) {
      params = params.set('classLevel', String(classLevel));
    }

    return this.http.get<AttendanceStudent[]>(`${this.base}/students`, { params });
  }

  monthlyHistory(studentId: string, month: string) {
    return this.http.get<MonthlyAttendanceHistory>(
      `${this.base}/students/${encodeURIComponent(studentId)}/monthly-history`,
      { params: new HttpParams().set('month', month) },
    );
  }
}
