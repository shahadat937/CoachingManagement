import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import {
  AcademicBatch,
  AcademicClassSummary,
  AcademicCoordinator,
  AcademicRoutineSlot,
  AcademicSubject,
  CreateAcademicBatchRequest,
  CreateAcademicClassRequest,
  CreateAcademicSubjectRequest,
  SaveAcademicSetupRequest,
  SaveAcademicSetupResponse,
  SaveAcademicRoutineRequest,
  UpdateAcademicBatchCoordinatorRequest,
} from './academic.models';

@Injectable({ providedIn: 'root' })
export class AcademicApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/academic';

  classes(): Observable<AcademicClassSummary[]> {
    return this.http.get<AcademicClassSummary[]>(`${this.baseUrl}/classes`);
  }

  createClass(request: CreateAcademicClassRequest): Observable<AcademicClassSummary> {
    return this.http.post<AcademicClassSummary>(`${this.baseUrl}/classes`, request);
  }

  subjects(classLevel: number): Observable<AcademicSubject[]> {
    return this.http.get<AcademicSubject[]>(`${this.baseUrl}/subjects`, {
      params: new HttpParams().set('classLevel', String(classLevel)),
    });
  }

  batches(classLevel: number): Observable<AcademicBatch[]> {
    return this.http.get<AcademicBatch[]>(`${this.baseUrl}/batches`, {
      params: new HttpParams().set('classLevel', String(classLevel)),
    });
  }

  createSubject(request: CreateAcademicSubjectRequest): Observable<AcademicSubject> {
    return this.http.post<AcademicSubject>(`${this.baseUrl}/subjects`, request);
  }

  createBatch(request: CreateAcademicBatchRequest): Observable<AcademicBatch> {
    return this.http.post<AcademicBatch>(`${this.baseUrl}/batches`, request);
  }

  coordinators(): Observable<AcademicCoordinator[]> {
    return this.http.get<IdentityUserSummary[]>('/api/users').pipe(
      map((users) => users
        .filter((user): user is IdentityUserSummary & { role: AcademicCoordinator['role'] } =>
          user.isActive !== false && (user.role === 'Admin' || user.role === 'Teacher'))
        .map((user) => ({
          id: user.id,
          fullName: user.fullName,
          role: user.role,
        }))
        .sort((left, right) => left.fullName.localeCompare(right.fullName))),
    );
  }

  assignBatchCoordinator(
    batchId: string,
    request: UpdateAcademicBatchCoordinatorRequest,
  ): Observable<AcademicBatch> {
    return this.http.put<AcademicBatch>(
      `${this.baseUrl}/batches/${encodeURIComponent(batchId)}/coordinator`,
      request,
    );
  }

  saveSetup(request: SaveAcademicSetupRequest): Observable<SaveAcademicSetupResponse> {
    return this.http.post<SaveAcademicSetupResponse>(`${this.baseUrl}/setup`, request);
  }

  routines(batchId: string): Observable<AcademicRoutineSlot[]> {
    return this.http.get<AcademicRoutineSlot[]>(`${this.baseUrl}/routines`, {
      params: new HttpParams().set('batchId', batchId),
    });
  }

  createRoutine(request: SaveAcademicRoutineRequest): Observable<AcademicRoutineSlot> {
    return this.http.post<AcademicRoutineSlot>(`${this.baseUrl}/routines`, request);
  }

  updateRoutine(id: string, request: SaveAcademicRoutineRequest): Observable<AcademicRoutineSlot> {
    return this.http.put<AcademicRoutineSlot>(`${this.baseUrl}/routines/${id}`, request);
  }

  deleteRoutine(id: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/routines/${id}`);
  }
}

interface IdentityUserSummary {
  id: string;
  fullName: string;
  role: string;
  isActive?: boolean;
}
