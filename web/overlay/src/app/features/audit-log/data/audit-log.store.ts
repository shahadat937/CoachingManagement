import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { Subject, map, takeUntil, timeout } from 'rxjs';
import { AccessFacade } from '../../../core/access/access.facade';
import { AuthFacade } from '../../../core/auth/auth.facade';
import { AuditLogApi } from './audit-log.api';
import { AuditDetail, AuditFilters, AuditPage, AuditRow, auditFiltersValid, emptyAuditFilters, isAuditId, validateAuditDetail, validateAuditPage } from './audit-log.models';

@Injectable()
export class AuditLogStore {
  private readonly api = inject(AuditLogApi);
  private readonly auth = inject(AuthFacade);
  private readonly access = inject(AccessFacade);
  private readonly cancel = new Subject<void>();
  private readonly owner = signal('');
  private readonly pageValue = signal<AuditPage | null>(null);
  private readonly detailValue = signal<AuditDetail | null>(null);
  private readonly selectedValue = signal<AuditRow | null>(null);
  private pageVersion = 0;
  private detailVersion = 0;
  private applied = emptyAuditFilters();
  readonly filters = signal(emptyAuditFilters());
  readonly filterInvalid = signal(false);
  readonly loading = signal(false);
  readonly failed = signal(false);
  readonly forbidden = signal(false);
  readonly detailLoading = signal(false);
  readonly detailFailed = signal(false);
  readonly scope = computed(() => {
    const session = this.auth.session();
    return session && this.access.can('audit-log.view') && (this.access.currentSnapshot()?.baseRole ?? session.user.baseRole ?? session.user.role) !== 'Student'
      ? [session.user.id, session.accessToken, this.access.permissions().join(',')].join(':') : '';
  });
  readonly page = computed(() => this.current() ? this.pageValue() : null);
  readonly detail = computed(() => this.current() ? this.detailValue() : null);
  readonly selected = computed(() => this.current() ? this.selectedValue() : null);
  readonly allowed = computed(() => !!this.scope() && !this.forbidden());

  constructor() {
    inject(DestroyRef).onDestroy(() => this.cancel.next());
    effect(() => {
      const scope = this.scope();
      untracked(() => {
        if (scope === this.owner()) return;
        this.cancel.next(); this.owner.set(scope); ++this.pageVersion; ++this.detailVersion;
        this.pageValue.set(null); this.detailValue.set(null); this.selectedValue.set(null);
        this.loading.set(false); this.failed.set(false); this.forbidden.set(false); this.detailLoading.set(false); this.detailFailed.set(false);
        this.filters.set(emptyAuditFilters()); this.applied = emptyAuditFilters(); this.filterInvalid.set(false);
        if (scope) this.load(1);
      });
    }, { allowSignalWrites: true });
  }
  apply(): void {
    if (!auditFiltersValid(this.filters())) { this.filterInvalid.set(true); return; }
    this.filterInvalid.set(false); this.applied = { ...this.filters(), search: this.filters().search.trim() }; this.close(); this.load(1);
  }
  clear(): void { this.filters.set(emptyAuditFilters()); this.apply(); }
  refresh(): void { this.close(); this.load(this.page()?.page ?? 1); }
  go(page: number): void {
    if (!Number.isSafeInteger(page) || page < 1 || page > Math.max(1, this.page()?.totalPages ?? 1) || this.loading()) return;
    this.close(); this.load(page);
  }
  private load(page: number): void {
    const scope = this.scope(); if (!scope || scope !== this.owner() || this.forbidden()) return;
    const version = ++this.pageVersion;
    this.loading.set(true); this.failed.set(false); this.pageValue.set(null);
    this.api.list(this.applied, page).pipe(timeout(15_000), map(validateAuditPage), takeUntil(this.cancel)).subscribe({
      next: (value) => {
        if (!this.current(scope) || version !== this.pageVersion) return;
        if (value.page > Math.max(1, value.totalPages)) { this.load(Math.max(1, value.totalPages)); return; }
        this.pageValue.set(value); this.loading.set(false);
      },
      error: (error: { status?: number }) => {
        if (!this.current(scope) || version !== this.pageVersion) return;
        this.pageValue.set(null); this.loading.set(false);
        if (error.status === 403 || error.status === 401) this.deny(); else this.failed.set(true);
      },
    });
  }
  open(row: AuditRow): void {
    if (!this.current() || this.forbidden() || !isAuditId(row.id) || !this.page()?.items.some((item) => item.id === row.id)) return;
    const scope = this.scope(), version = ++this.detailVersion;
    this.selectedValue.set(row); this.detailValue.set(null); this.detailLoading.set(true); this.detailFailed.set(false);
    this.api.detail(row.id).pipe(timeout(15_000), map(validateAuditDetail), takeUntil(this.cancel)).subscribe({
      next: (value) => {
        if (!this.current(scope) || version !== this.detailVersion) return;
        this.detailLoading.set(false);
        if (value.id !== row.id) { this.detailFailed.set(true); return; }
        this.detailValue.set(value);
      },
      error: (error: { status?: number }) => {
        if (!this.current(scope) || version !== this.detailVersion) return;
        this.detailLoading.set(false);
        if (error.status === 403 || error.status === 401) this.deny(); else this.detailFailed.set(true);
      },
    });
  }
  close(): void { ++this.detailVersion; this.selectedValue.set(null); this.detailValue.set(null); this.detailLoading.set(false); this.detailFailed.set(false); }
  private current(scope = this.scope()): boolean { return !!scope && scope === this.owner() && scope === this.scope(); }
  private deny(): void {
    this.cancel.next(); ++this.pageVersion; ++this.detailVersion; this.pageValue.set(null); this.close(); this.loading.set(false); this.failed.set(false); this.forbidden.set(true);
  }
}
