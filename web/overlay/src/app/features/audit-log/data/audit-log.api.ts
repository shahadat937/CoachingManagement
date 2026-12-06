import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { AuditDetail, AuditFilters, AuditPage } from './audit-log.models';

@Injectable({ providedIn: 'root' })
export class AuditLogApi {
  private readonly http = inject(HttpClient);
  list(filters: AuditFilters, page = 1) {
    let params = new HttpParams().set('page', page).set('pageSize', filters.pageSize);
    for (const key of ['from', 'to', 'module', 'action', 'search'] as const) {
      const value = filters[key].trim(); if (value) params = params.set(key, value);
    }
    return this.http.get<AuditPage>('/api/audit-logs', { params });
  }
  detail(id: string) { return this.http.get<AuditDetail>('/api/audit-logs/' + encodeURIComponent(id)); }
}
