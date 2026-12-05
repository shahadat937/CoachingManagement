import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { OrgChart, SaveOrgChartRequest } from './organogram.models';

@Injectable({ providedIn: 'root' })
export class OrganogramApi {
  private readonly http = inject(HttpClient);
  private readonly path = '/api/staff/organogram';

  get(): Observable<OrgChart> { return this.http.get<OrgChart>(this.path); }
  save(request: SaveOrgChartRequest): Observable<OrgChart> { return this.http.put<OrgChart>(this.path, request); }
}
