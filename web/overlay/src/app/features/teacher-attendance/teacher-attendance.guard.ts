import { CanDeactivateFn } from '@angular/router';
import type { TeacherAttendancePageComponent } from './pages/teacher-attendance-page.component';
import { allowSessionExit } from '../../core/auth/session-exit.guard';
export const teacherAttendanceGuard: CanDeactivateFn<TeacherAttendancePageComponent> = (component) => allowSessionExit(component, ['teacher-attendance']);
