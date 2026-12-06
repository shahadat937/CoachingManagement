import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, HostListener, Injector, ViewChild, afterNextRender, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink } from '@angular/router';
import { filter } from 'rxjs';
import { I18nService } from '../i18n/i18n.service';
import { NotificationListComponent } from './notification-list.component';
import { NotificationsFacade } from './notifications.facade';
import { AppNotification } from './notifications.models';
import { NotificationsPresenter } from './notifications.presenter';

@Component({
  selector: 'app-notification-bell', standalone: true, imports: [RouterLink, NotificationListComponent],
  changeDetection: ChangeDetectionStrategy.OnPush, styleUrl: './notification-bell.component.scss',
  templateUrl: './notification-bell.component.html',
})
export class NotificationBellComponent {
  readonly notifications = inject(NotificationsFacade);
  readonly i18n = inject(I18nService);
  private readonly presenter = inject(NotificationsPresenter);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly destroyRef = inject(DestroyRef);
  private readonly router = inject(Router);
  @ViewChild('trigger') private trigger?: ElementRef<HTMLButtonElement>;
  @ViewChild('panel') private panel?: ElementRef<HTMLElement>;
  readonly opened = signal(false);
  readonly unreadOnly = signal(false);
  private lastScope = '';

  constructor() {
    effect(() => { const scope = this.notifications.scope(); if (scope !== this.lastScope) { this.lastScope = scope; this.opened.set(false); this.unreadOnly.set(false); } }, { allowSignalWrites: true });
    this.router.events.pipe(filter((event) => event instanceof NavigationEnd), takeUntilDestroyed(this.destroyRef)).subscribe(() => this.close());
  }
  toggle(): void {
    if (this.opened()) { this.close(); return; }
    this.opened.set(true); this.notifications.clearMutationError(); this.notifications.refreshCount(); this.notifications.loadRecent(this.unreadOnly());
  }
  filter(unread: boolean): void { this.unreadOnly.set(unread); this.notifications.loadRecent(unread); }
  refresh(): void { this.notifications.refreshCount(); this.notifications.loadRecent(this.unreadOnly()); }
  read(item: AppNotification): void { this.notifications.setRead(item, !item.isRead).pipe(takeUntilDestroyed(this.destroyRef)).subscribe(); }
  readAll(): void { const page = this.notifications.recent(); if (page) this.notifications.readAll(page.snapshot).pipe(takeUntilDestroyed(this.destroyRef)).subscribe(); }
  select(item: AppNotification): void {
    if (this.notifications.busy()) return;
    if (item.isRead) { this.presenter.open(item); if (this.presenter.target(item)) this.close(); return; }
    this.notifications.setRead(item, true).pipe(takeUntilDestroyed(this.destroyRef)).subscribe((saved) => {
      if (saved) { this.presenter.open(item); if (this.presenter.target(item)) this.close(); }
    });
  }
  close(restoreFocus = false): void {
    this.opened.set(false);
    if (restoreFocus) afterNextRender(() => this.trigger?.nativeElement.focus(), { injector: this.injector });
  }
  triggerKey(event: KeyboardEvent): void {
    if (event.key !== 'ArrowDown') return;
    event.preventDefault(); if (!this.opened()) this.toggle();
    afterNextRender(() => this.panel?.nativeElement.querySelector<HTMLElement>('button:not(:disabled),a')?.focus(), { injector: this.injector });
  }
  @HostListener('window:focus') windowFocus(): void { this.notifications.refreshCount(); if (this.opened()) this.notifications.loadRecent(this.unreadOnly()); }
  @HostListener('focusout', ['$event']) blur(event: FocusEvent): void { if (!(event.relatedTarget instanceof Node) || !this.element.nativeElement.contains(event.relatedTarget)) this.close(); }
  @HostListener('document:pointerdown', ['$event']) outside(event: PointerEvent): void { if (event.target instanceof Node && !this.element.nativeElement.contains(event.target)) this.close(); }
  @HostListener('keydown.escape', ['$event']) escape(event: KeyboardEvent): void { if (this.opened()) { event.preventDefault(); event.stopPropagation(); this.close(true); } }
}
