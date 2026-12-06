import type { MonthlyAttendanceHistory } from '../../attendance/data/attendance.models';
import type { InvoiceDetail, InvoicePage, InvoiceStatus } from '../../finance/data/finance.models';

export type OwnAttendance = MonthlyAttendanceHistory;
export type OwnInvoicePage = InvoicePage;
export type OwnInvoiceDetail = InvoiceDetail;
export type OwnInvoiceStatus = InvoiceStatus;
export interface OwnStudentProfile {
  studentId: string; studentNo: string; fullName: string; classLevel: number;
  batchId: string | null; batchName: string | null; guardianPhone: string; isActive: boolean; hasPhoto: boolean;
}
export interface OwnExamResult {
  examId: string; title: string; examDate: string; classLevel: number; className: string;
  batchName: string | null; subjectName: string; totalMarks: number; passMarks: number;
  score: number | null; isAbsent: boolean; percentage: number | null;
  result: 'Pass' | 'Fail' | 'Absent' | 'Unmarked'; publishedAt: string | null;
}
export interface OwnExamPage { items: OwnExamResult[]; totalCount: number; page: number; pageSize: number; totalPages: number; }
