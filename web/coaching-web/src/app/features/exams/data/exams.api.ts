import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { CreateExamRequest, ExamMark, ExamRegister, ExamSummary } from './exams.models';

@Injectable({ providedIn: 'root' })
export class ExamsApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/exams';

  list(classLevel?: number, batchId?: string): Observable<ExamSummary[]> {
    let params = new HttpParams();
    if (classLevel) params = params.set('classLevel', classLevel);
    if (batchId) params = params.set('batchId', batchId);
    return this.http.get<ExamSummary[]>(this.baseUrl, { params });
  }

  create(request: CreateExamRequest): Observable<ExamSummary> {
    return this.http.post<ExamSummary>(this.baseUrl, request);
  }

  register(examId: string): Observable<ExamRegister> {
    return this.http.get<ExamRegister>(this.examUrl(examId) + '/register');
  }

  saveMarks(examId: string, marks: ExamMark[]): Observable<ExamRegister> {
    return this.http.put<ExamRegister>(this.examUrl(examId) + '/marks', { marks });
  }

  publish(examId: string): Observable<ExamRegister> {
    return this.http.post<ExamRegister>(this.examUrl(examId) + '/publish', null);
  }

  reopen(examId: string): Observable<ExamRegister> {
    return this.http.post<ExamRegister>(this.examUrl(examId) + '/reopen', null);
  }

  private examUrl(examId: string): string {
    return this.baseUrl + '/' + encodeURIComponent(examId);
  }
}

