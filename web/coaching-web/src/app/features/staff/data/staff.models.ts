export type StaffType = 'Teacher' | 'OfficeStaff';
export type EmploymentType = 'FullTime' | 'PartTime';
export type StaffPaymentType = 'FixedSalary' | 'PerClass';
export type PayrollStatus = 'Unpaid' | 'Partial' | 'Paid';
export type StaffPaymentMethod = 'Cash' | 'bKash' | 'Nagad' | 'Bank';

export interface StaffProfile {
  id: string; staffNo: string; fullName: string; staffType: StaffType; employmentType: EmploymentType;
  paymentType: StaffPaymentType; rate: number; phone: string | null; designation: string | null;
  joinedOn: string; isActive: boolean; deactivatedAt: string | null; revision: number; createdAt: string;
}
export interface StaffProfileRequest {
  staffNo: string; fullName: string; staffType: StaffType; employmentType: EmploymentType;
  paymentType: StaffPaymentType; rate: number; phone: string | null; designation: string | null; joinedOn: string;
}
export interface StaffFilters {
  search: string; staffType: string; employmentType: string; paymentType: string; isActive: boolean;
}
export interface StaffPage { items: StaffProfile[]; totalCount: number; page: number; pageSize: number; totalPages: number; }
export interface StaffDetail { staff: StaffProfile; payrolls: StaffPayroll[]; year: number; }
export interface StaffPayroll {
  id: string; staffId: string; staffNo: string; staffName: string; staffType: StaffType;
  employmentType: EmploymentType; paymentType: StaffPaymentType; month: string; rate: number; units: number;
  amount: number; paidAmount: number; balance: number; status: PayrollStatus; revision: number;
  createdAt: string; adjustmentReason: string | null;
  isAttendanceBased?: boolean;
}
export interface PayrollPayment {
  id: string; requestId: string; voucherNo: string; amount: number; paidOn: string;
  method: StaffPaymentMethod; reference: string | null; notes: string | null; createdAt: string;
}
export interface PayrollDetail { payroll: StaffPayroll; payments: PayrollPayment[]; }
export interface PreparePayrollRequest { requestId: string; month: string; units: number; }
export interface TeacherPayrollPreview {
  teacherId: string; month: string; verifiedClasses: number; pendingClasses: number; totalClasses: number;
  isPastMonth: boolean; hasPayroll: boolean; isAttendanceBasedPayroll: boolean; canPrepare: boolean;
}
export interface CorrectPayrollRequest { revision: number; rate: number; units: number; reason: string; }
export interface PayPayrollRequest {
  requestId: string; amount: number; paidOn: string; method: StaffPaymentMethod;
  reference: string | null; notes: string | null;
}

export interface TeachingClassOption { classLevel: number; name: string; }
export interface TeachingBatchOption { id: string; classLevel: number; name: string; }
export interface TeachingOptions { classes: TeachingClassOption[]; batches: TeachingBatchOption[]; }
export interface TeacherClassAssignment {
  classLevel: number; className: string; batches: { id: string; name: string }[];
}
export interface TeacherAssignments { staff: StaffProfile; assignments: TeacherClassAssignment[]; }
export interface SaveTeacherAssignmentsRequest {
  revision: number; assignments: { classLevel: number; batchIds: string[] }[];
}
