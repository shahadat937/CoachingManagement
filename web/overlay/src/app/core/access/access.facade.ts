import { HttpClient } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal } from '@angular/core';
import { Observable, catchError, finalize, map, of, shareReplay, tap, throwError } from 'rxjs';
import { AuthFacade } from '../auth/auth.facade';

export interface AccessSnapshot { role: string; baseRole: string; permissions: string[]; }
export interface AccessRoleOption { name: string; baseRole: string; isSystem: boolean; isActive: boolean; }

/** Identity owns the current grants. Permission results never survive a change of account. */
@Injectable({ providedIn: 'root' })
export class AccessFacade {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthFacade);
  private readonly snapshot = signal<AccessSnapshot | null>(null);
  private readonly owner = signal('');
  private version = 0;
  private pending: Observable<AccessSnapshot> | null = null;
  readonly loading = signal(false);
  readonly failed = signal(false);
  readonly permissions = computed<readonly string[]>(() => {
    const snapshot = this.snapshot();
    return this.isCurrent() ? snapshot?.permissions ?? [] : [];
  });

  constructor() {
    effect(() => {
      const key = this.sessionKey();
      if (key !== this.owner()) {
        this.owner.set(key); ++this.version; this.pending = null; this.snapshot.set(null); this.failed.set(false); this.loading.set(false);
        if (key) this.refresh().subscribe({ error: () => undefined });
      }
    }, { allowSignalWrites: true });
  }

  can(permission: string | readonly string[]): boolean { return typeof permission === 'string' ? this.permissions().includes(permission) : permission.some((entry) => this.permissions().includes(entry)); }
  currentSnapshot(): AccessSnapshot | null { return this.isCurrent() ? this.snapshot() : null; }
  roleOptions(): Observable<AccessRoleOption[]> { return this.http.get<AccessRoleOption[]>('/api/access/role-options'); }
  ensureLoaded(): Observable<boolean> {
    return this.currentSnapshot() ? of(true) : this.refresh().pipe(map(() => true), catchError(() => of(false)));
  }
  refresh(): Observable<AccessSnapshot> {
    const key = this.sessionKey();
    if (!key) return throwError(() => new Error('Sign in to load feature access.'));
    if (key !== this.owner()) { this.owner.set(key); ++this.version; this.pending = null; this.snapshot.set(null); }
    if (this.pending) return this.pending;
    const version = ++this.version;
    this.loading.set(true); this.failed.set(false);
    this.pending = this.http.get<AccessSnapshot>('/api/access/me').pipe(
      map((value) => {
        if (!value || typeof value.role !== 'string' || typeof value.baseRole !== 'string'
          || !Array.isArray(value.permissions) || !value.permissions.every((entry) => typeof entry === 'string')) {
          throw new Error('Invalid feature access response.');
        }
        return value;
      }),
      tap((value) => { if (version === this.version && key === this.sessionKey()) this.snapshot.set(value); }),
      catchError((error: unknown) => {
        if (version === this.version && key === this.sessionKey()) { this.snapshot.set(null); this.failed.set(true); }
        return throwError(() => error);
      }),
      finalize(() => { if (version === this.version) { this.pending = null; this.loading.set(false); } }),
      shareReplay({ bufferSize: 1, refCount: false }),
    );
    return this.pending;
  }
  private isCurrent(): boolean { const owner = this.owner(), key = this.sessionKey(); return !!owner && owner === key; }
  private sessionKey(): string {
    const session = this.auth.session();
    return session ? session.user.id + ':' + session.accessToken : '';
  }
}
