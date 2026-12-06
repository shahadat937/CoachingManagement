import { HttpErrorResponse } from '@angular/common/http';
import { SystemRole, SystemUser } from './data/system-access.models';
export const SYSTEM_ROLES: SystemRole[] = ['Admin', 'Teacher', 'Student', 'Staff', 'Accountant', 'Guardian'];
export function linkedProfileId(user: SystemUser): string { const base = user.baseRole ?? user.role; return base === 'Student' ? user.studentId ?? '' : base === 'Teacher' || base === 'Staff' ? user.staffId ?? '' : ''; }
export function requiresProfile(role: SystemRole): boolean { return role === 'Student' || role === 'Teacher' || role === 'Staff'; }
export function accessProblem(error: unknown): string | null {
  if (!(error instanceof HttpErrorResponse) || typeof error.error !== 'object' || !error.error) return null;
  if (error.error.errors && typeof error.error.errors === 'object') {
    const values = Object.values(error.error.errors).flat().filter((value): value is string => typeof value === 'string');
    if (values.length) return values.join(' ');
  }
  return typeof error.error.detail === 'string' ? error.error.detail : null;
}
export function ambiguousAccess(error: unknown): boolean { return !(error instanceof HttpErrorResponse) || ![400, 401, 403, 404, 409, 422].includes(error.status); }
