import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { CreateExpenseRequest, CreateHeadRequest, Expense, ExpenseFilter, ExpensePage, LedgerFilter, LedgerHead, LedgerOpening, LedgerReport, OpeningState, SaveOpeningRequest, UpdateHeadRequest } from './ledger.models';

@Injectable({ providedIn: 'root' })
export class LedgerApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/ledger';
  heads(): Observable<LedgerHead[]> { return this.http.get<LedgerHead[]>(this.base + '/heads'); }
  addHead(request: CreateHeadRequest): Observable<LedgerHead> { return this.http.post<LedgerHead>(this.base + '/heads', request); }
  updateHead(id: string, request: UpdateHeadRequest): Observable<LedgerHead> { return this.http.put<LedgerHead>(this.base + '/heads/' + encodeURIComponent(id), request); }
  expenses(filter: ExpenseFilter, page = 1, pageSize = 10): Observable<ExpensePage> { return this.http.get<ExpensePage>(this.base + '/expenses', { params: this.params(filter, page, pageSize) }); }
  expense(id: string): Observable<Expense> { return this.http.get<Expense>(this.base + '/expenses/' + encodeURIComponent(id)); }
  createExpense(request: CreateExpenseRequest): Observable<Expense> { return this.http.post<Expense>(this.base + '/expenses', request); }
  voidExpense(id: string, revision: number, reason: string): Observable<Expense> { return this.http.post<Expense>(this.base + '/expenses/' + encodeURIComponent(id) + '/void', { revision, reason }); }
  opening(): Observable<OpeningState> { return this.http.get<OpeningState>(this.base + '/opening'); }
  saveOpening(request: SaveOpeningRequest): Observable<LedgerOpening> { return this.http.post<LedgerOpening>(this.base + '/opening', request); }
  report(filter: LedgerFilter, page = 1, pageSize = 10): Observable<LedgerReport> { return this.http.get<LedgerReport>(this.base + '/report', { params: this.params(filter, page, pageSize) }); }
  private params(filter: object, page: number, pageSize: number): HttpParams {
    let params = new HttpParams().set('page', page).set('pageSize', pageSize);
    for (const [key, value] of Object.entries(filter)) if (value !== undefined && value !== null && value !== '') params = params.set(key, value);
    return params;
  }
}
