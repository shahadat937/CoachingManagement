export type TeacherClassStatus = 'Scheduled' | 'Present' | 'Late' | 'Absent' | 'Cancelled';
export interface TeacherReference { id: string; staffNo: string; fullName: string; }
export interface TeacherRegisterOptions {
  classes: { classLevel: number; name: string }[];
  batches: { id: string; classLevel: number; name: string; coordinatorUserId: string | null }[];
  subjects: { id: string; classLevel: number; name: string }[];
}
export interface TeacherAssignmentChoices {
  teacherId: string;
  assignments: { classLevel: number; className: string; batches: { id: string; name: string }[] }[];
}
export interface TeacherClassRow {
  id: string; createdAt: string; teacherId: string; teacherNo: string; teacherName: string;
  classLevel: number; className: string; batchId: string; batchName: string; subjectId: string; subjectName: string;
  classDate: string; startsAt: string; endsAt: string; status: TeacherClassStatus; arrivalTime: string | null;
  isCompleted: boolean; markedAt: string | null; markedById: string | null; markedByName: string | null;
  verifiedAt: string | null; verifiedById: string | null; verifiedByName: string | null;
  createdById: string; createdByName: string; notes: string | null; revision: number;
  reopenReason: string | null; reopenedAt: string | null; reopenedById: string | null; reopenedByName: string | null;
  payrollId: string | null; isPayrollLocked: boolean;
}
export interface TeacherClassSummary {
  totalClasses: number; pendingCount: number; presentCount: number; lateCount: number; absentCount: number;
  cancelledCount: number; verifiedCompletedCount: number; payrollLockedCount: number;
}
export interface TeacherClassPage { items: TeacherClassRow[]; totalCount: number; page: number; pageSize: number; totalPages: number; summary: TeacherClassSummary; }
export interface TeacherClassFilters { month: string; teacherId: string; batchId: string; status: string; }
export interface ScheduleTeacherClass {
  requestId: string; teacherId: string; classLevel: number; batchId: string; subjectId: string;
  classDate: string; startsAt: string; endsAt: string; notes: string | null;
}
export interface MarkTeacherClass { revision: number; status: TeacherClassStatus; arrivalTime: string | null; notes: string | null; }
