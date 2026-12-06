import { DOCUMENT } from '@angular/common';
import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, Subject, catchError, finalize, interval, map, of, takeUntil, timeout } from 'rxjs';
import { AccessFacade } from '../access/access.facade';
import { AuthFacade } from '../auth/auth.facade';
import { NotificationsApi } from './notifications.api';
import { AppNotification, NotificationPage, notificationVisible, validateNotificationPage } from './notifications.models';

@Injectable({ providedIn: 'root' })
export class NotificationsFacade {
  private readonly api = inject(NotificationsApi);
  private readonly auth = inject(AuthFacade);
  private readonly access = inject(AccessFacade);
  private readonly document = inject(DOCUMENT);
  private readonly cancel = new Subject<void>();
  private readonly owner = signal('');
  private readonly countValue = signal<number | null>(null);
  private readonly recentValue = signal<NotificationPage | null>(null);
  private readonly inboxValue = signal<NotificationPage | null>(null);
  private countVersion = 0;
  private recentVersion = 0;
  private inboxVersion = 0;
  private mutationVersion = 0;
  private recentFilter = false;
  private inboxRequest = { page: 1, unreadOnly: false };
  readonly countLoading = signal(false);
  readonly countFailed = signal(false);
  readonly recentLoading = signal(false);
  readonly recentFailed = signal(false);
  readonly inboxLoading = signal(false);
  readonly inboxFailed = signal(false);
  readonly busy = signal(false);
  readonly mutationFailed = signal(false);
  readonly scope = computed(() => {
    const session = this.auth.session();
    return session ? [session.user.id, session.accessToken, this.access.permissions().join(',')].join(':') : '';
  });
  readonly unreadCount = computed(() => { const count = this.countValue(); return this.isCurrent() ? count : null; });
  readonly recent = computed(() => this.visiblePage(this.recentValue()));
  readonly inbox = computed(() => this.visiblePage(this.inboxValue()));

  constructor() {
    inject(DestroyRef).onDestroy(() => this.cancel.next());
    effect(() => {
      const scope = this.scope();
      untracked(() => { if (scope !== this.owner()) { this.reset(scope); if (scope) this.refreshCount(); } });
    }, { allowSignalWrites: true });
    interval(30_000).pipe(takeUntilDestroyed()).subscribe(() => { if (this.document.visibilityState !== 'hidden') this.refreshCount(); });
  }

  refreshCount(): void {
    const scope = this.prepare();
    if (!scope || this.countLoading()) return;
    const version = ++this.countVersion;
    this.countLoading.set(true); this.countFailed.set(false);
    this.api.count().pipe(timeout(15_000), takeUntil(this.cancel)).subscribe({
      next: (value) => {
        if (!this.current(scope) || version !== this.countVersion) return;
        this.countLoading.set(false);
        if (!value || !Number.isSafeInteger(value.unreadCount) || value.unreadCount < 0) { this.countValue.set(null); this.countFailed.set(true); return; }
        this.countValue.set(value.unreadCount);
      },
      error: () => { if (this.current(scope) && version === this.countVersion) { this.countLoading.set(false); this.countValue.set(null); this.countFailed.set(true); } },
    });
  }

  loadRecent(unreadOnly = this.recentFilter): void { this.recentFilter = unreadOnly; this.load('recent', 1, 5, unreadOnly); }
  loadInbox(page = 1, unreadOnly = false): void { this.inboxRequest = { page, unreadOnly }; this.load('inbox', page, 10, unreadOnly); }
  private load(area: 'recent' | 'inbox', page: number, pageSize: number, unreadOnly: boolean): void {
    const scope = this.prepare(); if (!scope) return;
    const version = area === 'recent' ? ++this.recentVersion : ++this.inboxVersion;
    const loading = area === 'recent' ? this.recentLoading : this.inboxLoading;
    const failed = area === 'recent' ? this.recentFailed : this.inboxFailed;
    const target = area === 'recent' ? this.recentValue : this.inboxValue;
    loading.set(true); failed.set(false); this.mutationFailed.set(false);
    this.api.list(page, pageSize, unreadOnly).pipe(timeout(15_000), map(validateNotificationPage), takeUntil(this.cancel)).subscribe({
      next: (value) => {
        if (!this.current(scope) || version !== (area === 'recent' ? this.recentVersion : this.inboxVersion)) return;
        if (area === 'inbox' && value.page > Math.max(1, value.totalPages)) { this.loadInbox(Math.max(1, value.totalPages), unreadOnly); return; }
        target.set(value); loading.set(false);
      },
      error: () => { if (this.current(scope) && version === (area === 'recent' ? this.recentVersion : this.inboxVersion)) { target.set(null); loading.set(false); failed.set(true); } },
    });
  }

  setRead(item: AppNotification, isRead: boolean): Observable<boolean> {
    if (!this.isCurrent() || !this.hasItem(item) || this.busy()) return of(false);
    return this.mutate(() => this.api.setRead(item.id, isRead));
  }
  readAll(snapshot: string): Observable<boolean> {
    if (!this.isCurrent() || this.busy() || ![this.recent()?.snapshot, this.inbox()?.snapshot].includes(snapshot)) return of(false);
    return this.mutate(() => this.api.readAll(snapshot));
  }
  private mutate(operation: () => Observable<void>): Observable<boolean> {
    const scope = this.prepare(), version = ++this.mutationVersion;
    if (!scope) return of(false);
    this.busy.set(true); this.mutationFailed.set(false);
    return operation().pipe(timeout(15_000), takeUntil(this.cancel), map(() => {
      if (!this.current(scope) || version !== this.mutationVersion) return false;
      const hadRecent = !!this.recentValue(), hadInbox = !!this.inboxValue();
      ++this.countVersion; ++this.recentVersion; ++this.inboxVersion;
      this.countLoading.set(false); this.countValue.set(null); this.refreshCount();
      if (hadRecent) this.loadRecent(this.recentFilter);
      if (hadInbox) this.loadInbox(this.inboxRequest.page, this.inboxRequest.unreadOnly);
      return true;
    }), catchError(() => {
      if (this.current(scope) && version === this.mutationVersion) { this.mutationFailed.set(true); this.refreshCount(); }
      return of(false);
    }), finalize(() => { if (this.current(scope) && version === this.mutationVersion) this.busy.set(false); }));
  }
  clearMutationError(): void { this.mutationFailed.set(false); }
  private hasItem(item: AppNotification): boolean {
    return [this.recent(), this.inbox()].some((page) => page?.items.some((current) => current.id === item.id && current.createdAt === item.createdAt));
  }
  private visiblePage(page: NotificationPage | null): NotificationPage | null {
    if (!this.isCurrent() || !page) return null;
    const baseRole = this.access.currentSnapshot()?.baseRole ?? this.auth.session()?.user.baseRole ?? this.auth.session()?.user.role ?? '';
    return { ...page, items: page.items.filter((item) => notificationVisible(item, (permission) => this.access.can(permission), baseRole)) };
  }
  private prepare(): string { const scope = this.scope(); if (scope !== this.owner()) this.reset(scope); return scope; }
  private current(scope: string): boolean { return !!scope && scope === this.owner() && scope === this.scope(); }
  private isCurrent(): boolean { const owner = this.owner(), scope = this.scope(); return !!owner && owner === scope; }
  private reset(scope: string): void {
    this.cancel.next(); this.owner.set(scope); ++this.countVersion; ++this.recentVersion; ++this.inboxVersion; ++this.mutationVersion;
    this.countValue.set(null); this.recentValue.set(null); this.inboxValue.set(null);
    this.countLoading.set(false); this.countFailed.set(false); this.recentLoading.set(false); this.recentFailed.set(false);
    this.inboxLoading.set(false); this.inboxFailed.set(false); this.busy.set(false); this.mutationFailed.set(false);
  }
}
