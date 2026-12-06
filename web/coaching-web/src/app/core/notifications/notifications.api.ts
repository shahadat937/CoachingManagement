import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { NotificationPage } from './notifications.models';

@Injectable({ providedIn: 'root' })
export class NotificationsApi {
  private readonly http = inject(HttpClient);
  list(page = 1, pageSize = 10, unreadOnly = false) {
    return this.http.get<NotificationPage>('/api/notifications', { params: { page, pageSize, unreadOnly } });
  }
  count() { return this.http.get<{ unreadCount: number }>('/api/notifications/unread-count'); }
  setRead(id: string, isRead: boolean) { return this.http.patch<void>('/api/notifications/' + encodeURIComponent(id) + '/read', { isRead }); }
  readAll(through: string) { return this.http.post<void>('/api/notifications/read-all', { through }); }
}
