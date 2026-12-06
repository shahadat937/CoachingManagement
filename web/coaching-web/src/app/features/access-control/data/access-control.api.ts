import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { AccessRole, AccessRoleDirectory, CreateAccessRole, UpdateAccessRole } from './access-control.models';

@Injectable({ providedIn: 'root' })
export class AccessControlApi {
  private readonly http = inject(HttpClient);

  directory() { return this.http.get<AccessRoleDirectory>('/api/access/roles'); }
  create(body: CreateAccessRole) { return this.http.post<AccessRole>('/api/access/roles', body); }
  update(name: string, body: UpdateAccessRole) { return this.http.put<AccessRole>('/api/access/roles/' + encodeURIComponent(name), body); }
}
