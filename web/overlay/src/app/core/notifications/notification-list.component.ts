import { ChangeDetectionStrategy, Component, input, output, inject } from '@angular/core';
import { AppNotification } from './notifications.models';
import { NotificationsPresenter } from './notifications.presenter';

@Component({
  selector: 'app-notification-list', standalone: true, changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: './notification-list.component.scss',
  template: `
    <ul class="notification-list">
      @for (item of items(); track item.id) {
        <li [class.unread]="!item.isRead">
          <button class="notification-content" type="button" (click)="selected.emit(item)" [disabled]="busy()">
            <span class="read-dot" [class.read]="item.isRead" aria-hidden="true"></span>
            <span class="notification-copy"><strong>{{ presenter.title(item) }}</strong>@if (item.reference) { <span class="reference">{{ item.reference }}</span> }<time [attr.datetime]="item.createdAt">{{ presenter.date(item) }}</time><span class="sr-only">{{ presenter.i18n.t(item.isRead ? 'notifications.read' : 'notifications.unread') }}</span></span>
            @if (presenter.target(item)) { <span class="arrow" aria-hidden="true">↗</span> }
          </button>
          <button class="read-toggle" type="button" (click)="readChanged.emit(item)" [disabled]="busy()" [attr.aria-label]="presenter.i18n.t(item.isRead ? 'notifications.markUnread' : 'notifications.markRead') + ': ' + presenter.title(item)">{{ presenter.i18n.t(item.isRead ? 'notifications.markUnread' : 'notifications.markRead') }}</button>
        </li>
      }
    </ul>
  `,
})
export class NotificationListComponent {
  readonly presenter = inject(NotificationsPresenter);
  readonly items = input.required<AppNotification[]>();
  readonly busy = input(false);
  readonly selected = output<AppNotification>();
  readonly readChanged = output<AppNotification>();
}
