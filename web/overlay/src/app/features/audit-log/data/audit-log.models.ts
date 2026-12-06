export const AUDIT_ACTIONS = ['Create', 'Update', 'Delete', 'Activate', 'Deactivate'] as const;
export type AuditAction = typeof AUDIT_ACTIONS[number];
export const AUDIT_MODULES = ['academics', 'students', 'student-attendance', 'exams', 'fee-collections', 'employees', 'payroll', 'teacher-attendance', 'organogram', 'expense-heads', 'expenses', 'ledger', 'devices', 'user-accounts', 'access-control'] as const;
export interface AuditRow {
  id: string; service: string; module: string; entityType: string; recordId: string;
  reference: string | null; action: AuditAction; occurredAt: string; actorId: string | null;
  actorName: string; actorRole: string | null; correlationId: string;
}
export interface AuditFieldChange { field: string; before: string | null; after: string | null; redacted: boolean; }
export interface AuditDetail extends AuditRow { changes: AuditFieldChange[]; }
export interface AuditPage { items: AuditRow[]; totalCount: number; page: number; pageSize: number; totalPages: number; }
export interface AuditFilters { from: string; to: string; module: string; action: string; search: string; pageSize: number; }
export const emptyAuditFilters = (): AuditFilters => ({ from: '', to: '', module: '', action: '', search: '', pageSize: 20 });
export const isAuditId = (value: string): boolean => /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value);

export function auditFiltersValid(filters: AuditFilters): boolean {
  const date = (value: string): boolean => !value || /^\d{4}-\d{2}-\d{2}$/.test(value) && value >= '0001-01-02' && value <= '9999-12-30' && !Number.isNaN(Date.parse(value)) && new Date(value).toISOString().slice(0, 10) === value;
  return date(filters.from) && date(filters.to) && (!filters.from || !filters.to || filters.from <= filters.to) && filters.search.length <= 200;
}
function validRow(row: AuditRow): boolean {
  return !!row && typeof row.id === 'string' && isAuditId(row.id) && AUDIT_ACTIONS.includes(row.action)
    && ['service', 'module', 'entityType', 'recordId', 'actorName', 'correlationId'].every((key) => typeof row[key as keyof AuditRow] === 'string')
    && [row.reference, row.actorId, row.actorRole].every((value) => value === null || typeof value === 'string')
    && typeof row.occurredAt === 'string' && !Number.isNaN(Date.parse(row.occurredAt));
}
export function validateAuditPage(value: AuditPage): AuditPage {
  if (!value || !Array.isArray(value.items) || !value.items.every(validRow)
    || !Number.isSafeInteger(value.totalCount) || value.totalCount < 0
    || !Number.isSafeInteger(value.page) || value.page < 1 || !Number.isSafeInteger(value.pageSize) || value.pageSize < 1 || value.pageSize > 100
    || !Number.isSafeInteger(value.totalPages) || value.totalPages < 0 || value.items.length > value.pageSize) throw new Error('Invalid audit log response.');
  return value;
}
export function validateAuditDetail(value: AuditDetail): AuditDetail {
  if (!validRow(value) || !Array.isArray(value.changes) || !value.changes.every((change) => !!change && typeof change.field === 'string' && typeof change.redacted === 'boolean'
    && [change.before, change.after].every((entry) => entry === null || typeof entry === 'string'))) throw new Error('Invalid audit detail response.');
  return value;
}
