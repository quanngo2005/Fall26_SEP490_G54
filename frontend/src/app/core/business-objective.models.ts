import { CampaignObjective } from './campaign.models';
import { KpiOption } from './work-type.models';

/** API values are UPPER_SNAKE strings (docs/api/BUSINESS_OBJECTIVE_CONTRACT.md). */
export type BusinessObjectiveStatus = 'DRAFT' | 'ACTIVE' | 'CLOSED' | 'CANCELLED';

export interface BusinessObjective extends CampaignObjective {
  parentObjectiveId: string | null;
  branchId?: string | null;
  branchCode?: string | null;
  branchName?: string | null;
  /** Date-only, YYYY-MM-DD. */
  startDate: string;
  /** Date-only, YYYY-MM-DD. */
  endDate: string;
  status: BusinessObjectiveStatus;
  updatedAt: string;
}

export interface BusinessObjectiveFilter {
  keyword?: string;
  status?: BusinessObjectiveStatus | '';
  branchId?: string;
}

export interface BusinessObjectiveSaveRequest {
  code: string;
  name: string;
  description?: string | null;
  /** Date-only, YYYY-MM-DD. */
  startDate: string;
  /** Date-only, YYYY-MM-DD. */
  endDate: string;
  parentObjectiveId?: string | null;
  branchId?: string | null;
}

export interface BusinessObjectiveUsage {
  kpiCount: number;
  targetCount: number;
  campaignCount: number;
  childObjectiveCount: number;
}

export interface BusinessObjectiveKpiItem {
  kpiDefinitionId: string;
  kpiCode: string;
  kpiName: string;
  unit: string;
}

export interface BusinessObjectiveDetail {
  objective: BusinessObjective;
  usage: BusinessObjectiveUsage;
  kpis: BusinessObjectiveKpiItem[];
}

export interface ObjectiveKpi {
  id: string;
  businessObjectiveId: string;
  kpiDefinitionId: string;
  kpiCode: string;
  kpiName: string;
  unit: string;
}

export type { KpiOption };
