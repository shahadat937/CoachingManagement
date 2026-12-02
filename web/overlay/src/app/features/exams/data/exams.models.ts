export interface ExamSummary {
  id: string;
  title: string;
  classLevel: number;
  className: string;
  batchId: string | null;
  batchName: string | null;
  subjectId: string;
  subjectName: string;
  examDate: string;
  totalMarks: number;
  passMarks: number;
  isPublished: boolean;
  publishedAt: string | null;
  createdAt: string;
  totalStudents: number;
  markedCount: number;
}

export interface CreateExamRequest {
  title: string;
  classLevel: number;
  batchId: string;
  subjectId: string;
  examDate: string;
  totalMarks: number;
  passMarks: number;
}

export type ExamResult = 'Pass' | 'Fail' | 'Absent' | 'Unmarked';

export interface ExamResultRow {
  studentId: string;
  studentNo: string | null;
  fullName: string;
  score: number | null;
  isAbsent: boolean;
  percentage: number | null;
  result: ExamResult;
  rank: number | null;
  markedAt: string | null;
}

export interface ExamResultSummary {
  totalStudents: number;
  markedCount: number;
  pendingCount: number;
  absentCount: number;
  passedCount: number;
  failedCount: number;
  averageScore: number | null;
  highestScore: number | null;
}

export interface ExamRegister {
  exam: ExamSummary;
  rows: ExamResultRow[];
  summary: ExamResultSummary;
}

export interface ExamMark {
  studentId: string;
  score: number | null;
  isAbsent: boolean;
}

