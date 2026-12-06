import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';
import { AccessFacade } from '../access/access.facade';
import { AuthFacade } from '../auth/auth.facade';
import { I18nService } from '../i18n/i18n.service';
import { AppNotification, notificationTarget } from './notifications.models';

const kinds = new Set(['student.created', 'invoice.created', 'payment.received', 'exam.published', 'exam.reopened',
  'account.created', 'account.access-changed', 'role.updated', 'expense.created', 'expense.voided', 'payroll.paid']);
let selection = 0;

@Injectable({ providedIn: 'root' })
export class NotificationsPresenter {
  readonly i18n = inject(I18nService);
  private readonly access = inject(AccessFacade);
  private readonly auth = inject(AuthFacade);
  private readonly router = inject(Router);
  title(item: AppNotification): string { return this.i18n.t('notifications.kind.' + (kinds.has(item.kind) ? item.kind : 'unknown')); }
  date(item: AppNotification): string { return this.i18n.formatDate(item.createdAt, { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', timeZone: 'Asia/Dhaka' }); }
  target(item: AppNotification) {
    return notificationTarget(item, (permission) => this.access.can(permission),
      this.access.currentSnapshot()?.baseRole ?? this.auth.session()?.user.baseRole ?? this.auth.session()?.user.role ?? '');
  }
  open(item: AppNotification): void {
    const target = this.target(item);
    if (target) void this.router.navigate(target.commands, { queryParams: { ...target.queryParams, searchSelection: Date.now() + '-' + (++selection) } });
  }
}
