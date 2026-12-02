export interface AcademicClassSummary {
  classLevel: number;
  name: string;
  subjectCount: number;
  batchCount: number;
}

export interface CreateAcademicClassRequest {
  classLevel?: number;
  name?: string;
}

export interface AcademicSubject {
  id: string;
  classLevel: number;
  name: string;
  code: string;
}

export interface AcademicBatch {
  id: string;
  classLevel: number;
  name: string;
  code: string | null;
  coordinatorUserId: string | null;
  coordinatorName: string | null;
}

export interface AcademicCoordinator {
  id: string;
  fullName: string;
  role: 'Admin' | 'Teacher';
}

export interface CreateAcademicSubjectRequest {
  classLevel: number;
  name: string;
  code: string;
}

export interface CreateAcademicBatchRequest {
  classLevel: number;
  name: string;
  code: string | null;
}

export interface UpdateAcademicBatchCoordinatorRequest {
  coordinatorUserId: string | null;
  coordinatorName: string | null;
}

export interface AcademicSetupSubjectInput {
  name: string;
  code: string;
}

export interface AcademicSetupBatchInput {
  name: string;
  code: string | null;
}

export interface SaveAcademicSetupRequest {
  classLevel: number;
  subjects: AcademicSetupSubjectInput[];
  batches: AcademicSetupBatchInput[];
}

export interface SaveAcademicSetupResponse {
  subjects: AcademicSubject[];
  batches: AcademicBatch[];
}

export interface AcademicRoutineSlot {
  id: string;
  batchId: string;
  subjectId: string;
  subjectName: string;
  subjectCode: string;
  dayOfWeek: number;
  startTime: string;
  endTime: string;
  roomCode: string;
  teacherName: string | null;
}

export interface SaveAcademicRoutineRequest {
  batchId: string;
  subjectId: string;
  dayOfWeek: number;
  startTime: string;
  endTime: string;
  roomCode: string;
  teacherName: string | null;
}
