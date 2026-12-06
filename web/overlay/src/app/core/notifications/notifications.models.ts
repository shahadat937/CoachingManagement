import { SearchTarget, searchTarget } from '../search/global-search.models';

export interface AppNotification {
  id: string;
  kind: string;
  reference: string | null;
  createdAt: string;
  isRead: boolean;
  readAt: string | null;
  targetType: string | null;
  targetId: string | null;
}
export interface NotificationPage {
  items: AppNotification[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
  unreadCount: number;
  snapshot: string;
}

const uuid = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;
export function validNotificationId(id: string): boolean { return uuid.test(id) && id !== '00000000-0000-0000-0000-000000000000'; }

/** Notification navigation is owned by the application, never by a server-provided URL. */
export function notificationTarget(item: AppNotification, can: (permission: string | readonly string[]) => boolean, baseRole: string): SearchTarget | null {
  const type = item.targetType, id = item.targetId;
  if (type === 'portal') return baseRole === 'Student' && can('student-portal.view') ? { commands: ['/portal'] } : null;
  if (type === 'access-control') return can('access-control.view') ? { commands: ['/access-control'] } : null;
  if (type === 'expense') return can('expenses.view') ? { commands: ['/finance/expenses'] } : null;
  if (!id || !validNotificationId(id) || baseRole === 'Student') return null;
  const permissions: Record<string, string | string[]> = {
    student: 'students.view', invoice: 'fee-collections.view', exam: 'exams.view',
    user: 'user-accounts.view', employee: ['employees.view', 'payroll.view'],
  };
  if (!type || !permissions[type] || !can(permissions[type])) return null;
  return searchTarget({ id, type: type as 'student' | 'invoice' | 'exam' | 'user' | 'employee', title: '', subtitle: null });
}

export function notificationVisible(item: AppNotification, can: (permission: string | readonly string[]) => boolean, baseRole: string): boolean {
  if (item.targetType === null) return item.kind.startsWith('account.');
  return notificationTarget(item, can, baseRole) !== null;
}

export function validateNotificationPage(value: NotificationPage): NotificationPage {
  const count = (number: number) => Number.isSafeInteger(number) && number >= 0;
  if (!value || !Array.isArray(value.items) || !count(value.totalCount) || !count(value.totalPages)
    || !count(value.unreadCount) || !Number.isSafeInteger(value.page) || value.page < 1
    || !Number.isSafeInteger(value.pageSize) || value.pageSize < 1 || value.pageSize > 100
    || value.items.length > value.pageSize || typeof value.snapshot !== 'string' || !value.snapshot || value.snapshot.length > 512
    || value.items.some((item) => !item || !validNotificationId(item.id) || typeof item.kind !== 'string' || item.kind.length > 64
      || typeof item.createdAt !== 'string' || !Number.isFinite(Date.parse(item.createdAt)) || typeof item.isRead !== 'boolean'
      || !(item.readAt === null || typeof item.readAt === 'string' && Number.isFinite(Date.parse(item.readAt)))
      || !(item.reference === null || typeof item.reference === 'string' && item.reference.length <= 256)
      || !(item.targetType === null || typeof item.targetType === 'string' && item.targetType.length <= 32)
      || !(item.targetId === null || typeof item.targetId === 'string' && validNotificationId(item.targetId)))) {
    throw new Error('Invalid notification response.');
  }
  return value;
}
