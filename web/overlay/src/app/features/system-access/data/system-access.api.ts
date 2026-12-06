import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { AccountProfile, CreateUserRequest, ResetUserPasswordRequest, SystemRole, SystemUser, UpdateUserRequest, UserFilters } from './system-access.models';

@Injectable({ providedIn: 'root' })
export class SystemAccessApi {
  private readonly http = inject(HttpClient);
  get(id: string) { return this.http.get<SystemUser>('/api/users/' + encodeURIComponent(id)); }
  list(filters: UserFilters = {}) {
    let params = new HttpParams();
    if (filters.search) params = params.set('search', filters.search);
    if (filters.role) params = params.set('role', filters.role);
    if (filters.isActive !== undefined) params = params.set('isActive', filters.isActive);
    return this.http.get<SystemUser[]>('/api/users', { params });
  }
  profiles(role: SystemRole, search: string) { return this.http.get<AccountProfile[]>('/api/users/profiles', { params: { role, search } }); }
  create(body: CreateUserRequest) { return this.http.post<SystemUser>('/api/users', body); }
  update(id: string, body: UpdateUserRequest) { return this.http.put<SystemUser>('/api/users/' + encodeURIComponent(id), body); }
  setActive(id: string, revision: number, active: boolean) { return this.http.post<SystemUser>('/api/users/' + encodeURIComponent(id) + (active ? '/activate' : '/deactivate'), { revision }); }
  resetPassword(id: string, body: ResetUserPasswordRequest) { return this.http.post<SystemUser>('/api/users/' + encodeURIComponent(id) + '/reset-password', body); }
}
