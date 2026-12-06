import { ChangeDetectionStrategy, Component, DestroyRef, HostListener, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { I18nService } from '../../../core/i18n/i18n.service';
import { NotificationListComponent } from '../../../core/notifications/notification-list.component';
import { NotificationsFacade } from '../../../core/notifications/notifications.facade';
import { AppNotification } from '../../../core/notifications/notifications.models';
import { NotificationsPresenter } from '../../../core/notifications/notifications.presenter';

@Component({
  selector: 'app-notifications-page', standalone: true, imports: [NotificationListComponent],
  changeDetection: ChangeDetectionStrategy.OnPush, styleUrl: './notifications-page.component.scss',
  template: `
    <header class="page-head"><div><p class="eyebrow">{{ i18n.t('notifications.personal') }}</p><h1>{{ i18n.t('notifications.title') }}</h1><p class="hint">{{ i18n.t('notifications.intro') }}</p></div><button class="secondary" type="button" (click)="refresh()" [disabled]="notifications.inboxLoading() || notifications.busy()">{{ i18n.t('notifications.refresh') }}</button></header>
    <section class="panel" aria-labelledby="notification-inbox-title">
      <header class="inbox-head"><h2 id="notification-inbox-title">{{ i18n.t('notifications.inbox') }}</h2><div class="tools"><div class="tabs"><button type="button" [class.active]="!unreadOnly()" [attr.aria-pressed]="!unreadOnly()" (click)="filter(false)" [disabled]="notifications.busy()">{{ i18n.t('notifications.all') }}</button><button type="button" [class.active]="unreadOnly()" [attr.aria-pressed]="unreadOnly()" (click)="filter(true)" [disabled]="notifications.busy()">{{ i18n.t('notifications.unread') }}</button></div><button class="secondary" type="button" (click)="readAll()" [disabled]="notifications.busy() || notifications.inboxLoading() || !notifications.inbox()?.unreadCount">{{ i18n.t('notifications.markAllRead') }}</button></div></header>
      @if (notifications.mutationFailed()) { <p class="error" role="alert">{{ i18n.t('notifications.error.save') }}</p> }
      @if (notifications.inboxLoading()) { <p class="message" role="status">{{ i18n.t('notifications.loading') }}</p> }
      @else if (notifications.inboxFailed()) { <div class="message error" role="alert"><p>{{ i18n.t('notifications.error.load') }}</p><button class="secondary" type="button" (click)="refresh()">{{ i18n.t('notifications.retry') }}</button></div> }
      @else { @if (notifications.inbox(); as page) {
        @if (page.items.length) { <app-notification-list [items]="page.items" [busy]="notifications.busy()" (selected)="select($event)" (readChanged)="read($event)" /> }
        @else { <p class="message" role="status">{{ i18n.t(unreadOnly() ? 'notifications.emptyUnread' : 'notifications.empty') }}</p> }
        <footer class="pagination"><span>{{ i18n.t('notifications.pageInfo', { page: i18n.formatNumber(page.page), pages: i18n.formatNumber(page.totalPages || 1), total: i18n.formatNumber(page.totalCount) }) }}</span><button class="secondary" type="button" (click)="go(page.page - 1)" [disabled]="page.page <= 1 || notifications.busy()">{{ i18n.t('notifications.previous') }}</button><button class="secondary" type="button" (click)="go(page.page + 1)" [disabled]="page.page >= page.totalPages || notifications.busy()">{{ i18n.t('notifications.next') }}</button></footer>
      } }
    </section>
    <p class="hint">{{ i18n.t('notifications.privacy') }}</p>
  `,
})
export class NotificationsPageComponent {
  readonly notifications = inject(NotificationsFacade);
  readonly i18n = inject(I18nService);
  readonly unreadOnly = signal(false);
  private readonly presenter = inject(NotificationsPresenter);
  private readonly destroyRef = inject(DestroyRef);
  private lastScope = '';
  constructor() {
    effect(() => {
      const scope = this.notifications.scope();
      untracked(() => { if (scope && scope !== this.lastScope) { this.lastScope = scope; this.notifications.loadInbox(1, this.unreadOnly()); } });
    }, { allowSignalWrites: true });
  }
  filter(unread: boolean): void { this.unreadOnly.set(unread); this.notifications.loadInbox(1, unread); }
  go(page: number): void { if (!this.notifications.busy() && !this.notifications.inboxLoading() && page >= 1 && page <= (this.notifications.inbox()?.totalPages ?? 0)) this.notifications.loadInbox(page, this.unreadOnly()); }
  refresh(): void { this.notifications.refreshCount(); this.notifications.loadInbox(this.notifications.inbox()?.page ?? 1, this.unreadOnly()); }
  read(item: AppNotification): void { this.notifications.setRead(item, !item.isRead).pipe(takeUntilDestroyed(this.destroyRef)).subscribe(); }
  readAll(): void { const page = this.notifications.inbox(); if (page) this.notifications.readAll(page.snapshot).pipe(takeUntilDestroyed(this.destroyRef)).subscribe(); }
  select(item: AppNotification): void {
    if (this.notifications.busy()) return;
    if (item.isRead) { this.presenter.open(item); return; }
    this.notifications.setRead(item, true).pipe(takeUntilDestroyed(this.destroyRef)).subscribe((saved) => { if (saved) this.presenter.open(item); });
  }
  @HostListener('window:focus') focus(): void { this.refresh(); }
}
