import { signal } from '@angular/core';
import { of } from 'rxjs';
import { AccessSnapshot } from './access.facade';

/** Mutable effective grants for component tests; production never imports this fixture. */
export function createAccessStub(role: () => string = () => 'Admin') {
  const overrides = signal<string[] | null>(null);
  const features: Record<string, string[]> = {
    Teacher: ['students', 'academics', 'student-attendance', 'exams', 'teacher-attendance', 'organogram'],
    Staff: ['students', 'student-attendance', 'fee-collections', 'organogram'],
    Accountant: ['employees', 'payroll', 'teacher-attendance', 'organogram', 'fee-collections', 'expense-heads', 'expenses', 'ledger'],
    Student: ['student-portal'], Guardian: [],
  };
  const can = (permission: string | readonly string[]): boolean => typeof permission !== 'string' ? permission.some(can)
    : overrides() !== null ? overrides()!.includes(permission) : role() === 'Admin' || (permission === 'dashboard.view' && ['Staff', 'Teacher', 'Accountant', 'Guardian'].includes(role())) || ((features[role()] ?? []).includes(permission.split('.')[0]) && !(role() === 'Teacher' && ['academics', 'organogram'].includes(permission.split('.')[0]) && !permission.endsWith('.view')) && !(role() === 'Staff' && permission.startsWith('organogram.') && !permission.endsWith('.view')));
  const currentSnapshot = (): AccessSnapshot => ({ role: role(), baseRole: role(), permissions: overrides() ?? [] });
  return { can, overrides, currentSnapshot, failed: signal(false), loading: signal(false), permissions: signal<string[]>([]),
    refresh: () => of(currentSnapshot()), ensureLoaded: () => of(true),
    roleOptions: () => of(['Admin', 'Teacher', 'Student', 'Staff', 'Accountant', 'Guardian'].map((name) => ({ name, baseRole: name, isSystem: true, isActive: true }))),
  };
}
