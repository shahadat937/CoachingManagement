export type AttendanceStatus = 'Present' | 'Late' | 'Absent' | 'Excused';
export type AttendanceSource = 'Device' | 'Manual';

export interface AttendanceRow {
  studentId: string;
  status: AttendanceStatus;
  source: AttendanceSource;
  markedAt: string;
}

export interface CreateSessionRequest {
  classLevel: number; // 1..12
  subjectId: string;
  subjectName: string;
  roomCode: string;
  startsAt: string;
  endsAt: string;
}

export interface AttendanceSession {
  id: string;
  classLevel: number;
  subjectId: string;
  subjectName: string;
  roomCode: string;
  startsAt: string;
  endsAt: string;
  lateAfterMinutes: number;
}

export interface AttendanceRegisterRow {
  studentId: string;
  fullName: string;
  status: AttendanceStatus | null;
  source: AttendanceSource | null;
  markedAt: string | null;
}

export interface AttendanceRegister {
  session: AttendanceSession;
  rows: AttendanceRegisterRow[];
}

export interface SaveAttendanceRegisterRequest {
  marks: Array<{ studentId: string; status: AttendanceStatus }>;
}

export interface AttendanceStudent {
  studentId: string;
  fullName: string;
  classLevel: number;
  isActive: boolean;
}

export interface MonthlyAttendanceHistoryEntry {
  sessionId: string;
  subjectName: string;
  roomCode: string;
  startsAt: string;
  endsAt: string;
  status: AttendanceStatus | null;
  source: AttendanceSource | null;
  markedAt: string | null;
}

export interface MonthlyAttendanceHistory {
  studentId: string;
  fullName: string;
  classLevel: number;
  isActive: boolean;
  month: string;
  totalSessions: number;
  markedSessions: number;
  presentCount: number;
  lateCount: number;
  absentCount: number;
  excusedCount: number;
  unmarkedCount: number;
  attendancePercentage: number;
  entries: MonthlyAttendanceHistoryEntry[];
}
