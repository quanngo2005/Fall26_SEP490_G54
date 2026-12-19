/** API values are UPPER_SNAKE strings (docs/api/WORK_TYPE_CONTRACT.md). */
export type WorkTypeStatus = 'ACTIVE' | 'INACTIVE' | 'ARCHIVED';

export interface WorkTypeKpiDetail {
  kpiDefinitionId: string;
  kpiCode: string;
  kpiName: string;
  isRequired: boolean;
  /** Weight applied to the raw value when a verified result is recorded (task multiplier). */
  multiplier: number;
  /** Date-only, YYYY-MM-DD. */
  effectiveFrom: string;
  /** Date-only, YYYY-MM-DD; null means no end date. */
  effectiveTo: string | null;
}

export interface WorkTypeDetail {
  id: string;
  code: string;
  name: string;
  description: string | null;
  /** Product this work type represents (e.g. a credit card tier); null when not matched to any product. */
  productCode: string | null;
  status: WorkTypeStatus;
  createdAt: string;
  updatedAt?: string;
  kpis: WorkTypeKpiDetail[];
}

export interface KpiOption {
  id: string;
  code: string;
  name: string;
  unit: string;
}

export interface WorkTypeFilter {
  keyword?: string;
  status?: WorkTypeStatus;
  page?: number;
  pageSize?: number;
}

export interface WorkTypeKpiItem {
  kpiDefinitionId: string;
  isRequired: boolean;
  /** Weight applied to the raw value (0.0001 to 10, default 1). */
  multiplier: number;
  /** Date-only, YYYY-MM-DD. */
  effectiveFrom: string;
  /** Date-only, YYYY-MM-DD; null means no end date. */
  effectiveTo: string | null;
}

export interface SaveWorkTypeRequest {
  code: string;
  name: string;
  description?: string | null;
  productCode?: string | null;
  kpis: WorkTypeKpiItem[];
}

export type CreateWorkTypeRequest = SaveWorkTypeRequest;
export type UpdateWorkTypeRequest = SaveWorkTypeRequest & { expectedUpdatedAt?: string };

export interface MultiplierRequest {
  id: string;
  workTypeId: string;
  workTypeCode: string;
  workTypeName: string;
  kpiDefinitionId: string;
  kpiCode: string;
  kpiName: string;
  productCode: string;
  effectiveFrom: string;
  effectiveTo: string | null;
  originalMultiplier: number;
  proposedMultiplier: number;
  status: 'PENDING_APPROVAL' | 'APPROVED' | 'REJECTED' | 'CANCELLED';
  reason: string | null;
  submittedBy: string;
  submittedAt: string;
  decidedBy: string | null;
  decidedAt: string | null;
}
