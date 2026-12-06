import { accessRefreshGuard } from './core/access/access-refresh.guard';
import { Routes } from '@angular/router';
import { authGuard } from './core/auth/auth.guard';
import { roleGuard } from './core/auth/role.guard';
import { MODULE_DATA } from './core/navigation/navigation';
import { financeUnsavedGuard } from './features/finance/finance.guard';
import { staffUnsavedGuard } from './features/staff/staff.guard';
import { teacherAttendanceGuard } from './features/teacher-attendance/teacher-attendance.guard';
import { ledgerUnsavedGuard } from './features/ledger/ledger.guard';
import { organogramUnsavedGuard } from './features/organogram/organogram.guard';
import { homeGuard } from './core/auth/home.guard';
import { accessControlUnsavedGuard } from './features/access-control/access-control.guard';
import { usersUnsavedGuard } from './features/system-access/system-access.guard';

export const routes: Routes = [
  { path: 'login', loadComponent: () => import('./features/auth/pages/login.component').then((m) => m.LoginComponent) },
  {
    path: '',
    canActivate: [authGuard],
    canActivateChild: [accessRefreshGuard],
    loadComponent: () => import('./core/layout/app-shell.component').then((m) => m.AppShellComponent),
    children: [
      { path: 'audit-logs', title: 'Audit log', canActivate: [roleGuard], data: { permission: 'audit-log.view' }, loadComponent: () => import('./features/audit-log/pages/audit-log-page.component').then((m) => m.AuditLogPageComponent) },
      { path: 'notifications', title: 'Notifications', loadComponent: () => import('./features/notifications/pages/notifications-page.component').then((m) => m.NotificationsPageComponent) },
      { path: 'dashboard', title: 'Dashboard', canActivate: [homeGuard], loadComponent: () => import('./features/dashboard/pages/dashboard.component').then((m) => m.DashboardComponent) },
      { path: 'portal', title: 'My student portal', canActivate: [roleGuard], data: { permission: 'student-portal.view', baseRole: 'Student' }, loadComponent: () => import('./features/student-portal/pages/student-portal-page.component').then((m) => m.StudentPortalPageComponent) },
      {
        path: 'students',
        title: 'Students',
        canActivate: [roleGuard],
        data: MODULE_DATA['students'],
        loadChildren: () => import('./features/students/students.routes').then((m) => m.STUDENT_ROUTES),
      },
      {
        path: 'academic',
        title: 'Academic',
        canActivate: [roleGuard],
        data: MODULE_DATA['academic'],
        loadChildren: () => import('./features/academic/academic.routes').then((m) => m.ACADEMIC_ROUTES),
      },
      {
        path: 'attendance',
        title: 'Attendance',
        canActivate: [roleGuard],
        data: MODULE_DATA['attendance'],
        loadChildren: () => import('./features/attendance/attendance.routes').then((m) => m.ATTENDANCE_ROUTES),
      },
      { path: 'exams', title: 'Examinations', canActivate: [roleGuard], data: MODULE_DATA['exams'], loadComponent: () => import('./features/exams/pages/exams-page.component').then((m) => m.ExamsPageComponent) },
      { path: 'finance/expense-heads', title: 'Expense heads', canActivate: [roleGuard], canDeactivate: [ledgerUnsavedGuard], data: { permission: 'expense-heads.view' }, loadComponent: () => import('./features/ledger/pages/expense-heads-page.component').then((m) => m.ExpenseHeadsPageComponent) },
      { path: 'finance/expenses', title: 'Expense vouchers', canActivate: [roleGuard], canDeactivate: [ledgerUnsavedGuard], data: { permission: 'expenses.view' }, loadComponent: () => import('./features/ledger/pages/expenses-page.component').then((m) => m.ExpensesPageComponent) },
      { path: 'finance/ledger', title: 'Organization ledger', canActivate: [roleGuard], canDeactivate: [ledgerUnsavedGuard], data: { permission: 'ledger.view' }, loadComponent: () => import('./features/ledger/pages/ledger-report-page.component').then((m) => m.LedgerReportPageComponent) },
      { path: 'finance', title: 'Finance', canActivate: [roleGuard], canDeactivate: [financeUnsavedGuard], data: MODULE_DATA['finance'], loadComponent: () => import('./features/finance/pages/finance-page.component').then((m) => m.FinancePageComponent) },
      { path: 'staff/organogram', title: 'Organization organogram', canActivate: [roleGuard], canDeactivate: [organogramUnsavedGuard], data: { permission: 'organogram.view' }, loadComponent: () => import('./features/organogram/pages/organogram-page.component').then((m) => m.OrganogramPageComponent) },
      { path: 'staff/attendance', title: 'Teacher class attendance', canActivate: [roleGuard], canDeactivate: [teacherAttendanceGuard], data: { permission: 'teacher-attendance.view' }, loadComponent: () => import('./features/teacher-attendance/pages/teacher-attendance-page.component').then((m) => m.TeacherAttendancePageComponent) },
      { path: 'staff', title: 'Teachers & staff', canActivate: [roleGuard], canDeactivate: [staffUnsavedGuard], data: { permission: ['employees.view', 'payroll.view'] }, loadComponent: () => import('./features/staff/pages/staff-page.component').then((m) => m.StaffPageComponent) },
      { path: 'devices', title: 'Devices', canActivate: [roleGuard], data: MODULE_DATA['devices'], loadComponent: () => import('./features/workspace/pages/module-page.component').then((m) => m.ModulePageComponent) },
      { path: 'access-control', title: 'Access control', canActivate: [roleGuard], canDeactivate: [accessControlUnsavedGuard], data: { permission: 'access-control.view' }, loadComponent: () => import('./features/access-control/pages/access-control-page.component').then((m) => m.AccessControlPageComponent) },
      { path: 'users', title: 'Team access', canActivate: [roleGuard], canDeactivate: [usersUnsavedGuard], data: MODULE_DATA['users'], loadComponent: () => import('./features/system-access/pages/users-page.component').then((m) => m.UsersPageComponent) },
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      { path: '**', redirectTo: 'dashboard' },
    ],
  },
];
