import { CanDeactivateFn } from '@angular/router';
import type { TeacherAttendancePageComponent } from './pages/teacher-attendance-page.component';
export const teacherAttendanceGuard: CanDeactivateFn<TeacherAttendancePageComponent> = (component) => component.canLeavePage();
