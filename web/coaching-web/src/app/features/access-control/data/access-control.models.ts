export type AccessAction = 'view' | 'create' | 'edit' | 'status';
export type RoleBase = 'Teacher' | 'Staff' | 'Student' | 'Accountant' | 'Guardian';

export interface AccessFeature {
  key: string;
  actions: AccessAction[];
}

export interface AccessRole {
  name: string;
  baseRole: string;
  isSystem: boolean;
  isActive: boolean;
  revision: number;
  permissions: string[];
}

export interface AccessRoleDirectory {
  features: AccessFeature[];
  roles: AccessRole[];
}

export interface CreateAccessRole {
  name: string;
  baseRole: RoleBase;
  permissions: string[];
}

export interface UpdateAccessRole {
  revision: number;
  permissions: string[];
  isActive: boolean;
}
