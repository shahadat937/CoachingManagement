export interface OrgPosition {
  id: string;
  title: string;
  department: string | null;
  parentId: string | null;
  staffId: string | null;
  sortOrder: number;
  isActive: boolean;
  notes: string | null;
}

export interface OrgStaffReference {
  id: string;
  staffNo: string;
  fullName: string;
  staffType: string;
  designation: string | null;
  isActive: boolean;
}

export interface OrgChart {
  revision: number;
  positions: OrgPosition[];
  staff: OrgStaffReference[];
  lastUpdatedAt: string | null;
  lastUpdatedByName: string | null;
  canManage: boolean;
}

export interface SaveOrgChartRequest {
  requestId: string;
  revision: number;
  positions: OrgPosition[];
}
