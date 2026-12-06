import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { GlobalSearchResponse } from './global-search.models';

@Injectable({ providedIn: 'root' })
export class GlobalSearchApi {
  private readonly http = inject(HttpClient);
  search(query: string) { return this.http.get<GlobalSearchResponse>('/api/search', { params: { q: query, limit: 5 } }); }
}
