export type SystemRole = 'Admin' | 'Accountant' | 'Teacher' | 'Student' | 'Staff' | 'Guardian';
export interface SystemUser {
  id: string; email: string; fullName: string; role: SystemRole; isActive: boolean;
  revision: number; studentId: string | null; staffId: string | null;
}
export interface AccountProfile { id: string; number: string; fullName: string; kind: 'Student' | 'Teacher' | 'Staff'; isActive: boolean; }
export interface UserFilters { search?: string; role?: string; isActive?: boolean; }
export interface UserProfileRequest { fullName: string; role: SystemRole; studentId: string | null; staffId: string | null; }
export interface CreateUserRequest extends UserProfileRequest { email: string; password: string; }
export interface UpdateUserRequest extends UserProfileRequest { revision: number; }
export interface ResetUserPasswordRequest { revision: number; newPassword: string; }
