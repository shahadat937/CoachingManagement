export interface Student {
  id: string;
  createdAt: string;
  studentNo: string;
  fullName: string;
  fullNameBangla?: string | null;
  educationSession?: string | null;
  presentAddress?: string | null;
  permanentAddress?: string | null;
  classLevel: number;
  batchId: string | null;
  batchName: string | null;
  guardianPhone: string;
  deviceUserId: string | null;
  isActive: boolean;
  deactivatedAt: string | null;
  hasPhoto: boolean;
  photoUpdatedAt: string | null;
}

export interface StudentPage {
  items: Student[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
}

export interface CreateStudentRequest {
  studentNo: string;
  fullName: string;
  fullNameBangla?: string | null;
  educationSession?: string | null;
  presentAddress?: string | null;
  permanentAddress?: string | null;
  classLevel: number;
  batchId: string | null;
  batchName: string | null;
  guardianPhone: string;
  deviceUserId?: string | null;
}

export interface UpdateStudentRequest {
  studentNo: string;
  fullName: string;
  fullNameBangla?: string | null;
  educationSession?: string | null;
  presentAddress?: string | null;
  permanentAddress?: string | null;
  classLevel: number;
  batchId: string | null;
  batchName: string | null;
  guardianPhone: string;
  deviceUserId?: string | null;
}

export interface StudentPhotoMetadata {
  contentType: 'image/jpeg' | 'image/png' | 'image/webp';
  sizeBytes: number;
  updatedAt: string;
}
