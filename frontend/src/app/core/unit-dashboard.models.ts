import {
  SalesForecast,
  SalesKpi,
  SalesKpiStatus,
  SalesPriorityPart,
  SalesRateExclusion,
  SalesStatusReason,
} from './sales-dashboard.models';

/** Wire types of `docs/api/UNIT_DASHBOARD_CONTRACT.md`. Dates are ISO date-only; null means "not known", never 0. */
export type UnitPeriodType = 'MONTH' | 'QUARTER' | 'HALF_YEAR' | 'YEAR';
export type UnitKpiSource = 'CORE_BANKING' | 'SERVICE_RATING' | 'INTERNAL' | 'BALANCE' | 'UNPROVEN';
export type UnitImportSource = 'CORE_BANKING' | 'SERVICE_RATING';

export interface UnitPeriod {
  /** Null for a half year, which is not a stored period. */
  periodId: string | null;
  code: string;
  name: string;
  type: UnitPeriodType;
  startDate: string;
  endDate: string;
  isFinal: boolean;
  isEnded: boolean;
}

export interface UnitSource {
  source: UnitImportSource;
  completeThrough: string | null;
  requiredThrough: string | null;
  lateUnits: { unitId: string; name: string; completeThrough: string | null }[];
}

export interface UnitOverview {
  kpiCount: number;
  evaluatedKpiCount: number;
  metKpiCount: number;
  onTrackKpiCount: number;
  slowKpiCount: number;
  /** Counts the NOT_MET KPIs once the period is over. */
  atRiskKpiCount: number;
  noDataKpiCount: number;
  noTargetKpiCount: number;
  unclassifiedKpiCount: number;
  notStartedKpiCount: number;
  childCount: number;
  childrenNeedingSupport: number;
  resultsToHandle: number;
}

export interface UnitKpi {
  kpiId: string;
  code: string;
  name: string;
  unit: string;
  aggregationType: SalesKpi['aggregationType'];
  direction: SalesKpi['direction'];
  source: UnitKpiSource;
  target: number | null;
  actual: number | null;
  achievementRate: number | null;
  gap: number | null;
  closedActual: number | null;
  expected: number | null;
  adherenceRate: number | null;
  paceGap: number | null;
  status: SalesKpiStatus;
  statusReason: SalesStatusReason | null;
  sourceCompleteThrough: string | null;
  sampleCount: number | null;
  isLowSample: boolean;
  requiredDailyPace: number | null;
  currentDailyPace: number | null;
  paceIncreaseRate: number | null;
  forecast: SalesForecast | null;
  weight: number | null;
  isFocus: boolean | null;
  priorityScore: number | null;
  priorityMissing: SalesPriorityPart[];
  pendingCount: number;
  allocatedTarget: number | null;
  unallocatedTarget: number | null;
  /** Readings kept on a unit's own target because no person can be named. */
  unassignedActual: number | null;
  /** Readings left out because the person's department on that day is unknown. */
  unattributedCount: number;
}

export interface UnitCell {
  kpiId: string;
  target: number | null;
  actual: number | null;
  achievementRate: number | null;
  gap: number | null;
  closedActual: number | null;
  expected: number | null;
  adherenceRate: number | null;
  gapRatio: number | null;
  status: SalesKpiStatus;
  statusReason: SalesStatusReason | null;
}

export interface UnitChild {
  id: string;
  type: 'EMPLOYEE' | 'UNIT';
  code: string;
  name: string;
  unitName: string | null;
  evaluatedKpiCount: number;
  atRiskKpiCount: number;
  slowKpiCount: number;
  topKpiId: string | null;
  cells: UnitCell[];
}

export interface UnitImportedFile {
  batchId: string;
  fileName: string;
  importedAt: string;
  completeThrough: string | null;
  rows: number;
  matchedRows: number;
  notMatchedRows: number;
  unreconciledRows: number;
  matchRate: number | null;
}

export interface UnitDashboard {
  unit: {
    id: string;
    code: string;
    name: string;
    level: string;
    branchName: string | null;
    salesStaffCount: number;
  };
  period: UnitPeriod;
  availablePeriods: UnitPeriod[];
  systemDate: string;
  closedThrough: string | null;
  workingDays: number;
  closedWorkingDays: number;
  remainingWorkingDays: number;
  expectedRate: number | null;
  sources: UnitSource[];
  overview: UnitOverview;
  kpis: UnitKpi[];
  priorityKpiIds: string[];
  weightReference: { profileCode: string; profileVersion: number; basis: string } | null;
  children: UnitChild[];
  importedFile: UnitImportedFile | null;
}

export interface UnitTrendPoint {
  periodId: string;
  code: string;
  startDate: string;
  businessRate: number | null;
  isCurrent: boolean;
  isFinal: boolean;
  /** False: no reference profile for that month, so every KPI counts the same. */
  hasProfileWeights: boolean;
}

export interface UnitRatePart {
  kpiId: string;
  code: string;
  name: string;
  target: number | null;
  actual: number | null;
  achievementRate: number | null;
  weightShare: number | null;
  contribution: number | null;
  excludedReason: SalesRateExclusion | null;
}

export interface UnitTrend {
  points: UnitTrendPoint[];
  closedBusinessRate: number | null;
  expectedRate: number | null;
  parts: UnitRatePart[];
}

/** `GET /performance-dashboard/employees/{id}/ledger`: the recorded readings of one person. */
export interface LedgerEntry {
  id: string;
  type: string;
  occurredAt: string;
  rawValue: number | null;
  workCode: string | null;
  description: string | null;
}

export interface EmployeeLedger {
  entries: { items: LedgerEntry[]; totalCount: number; page: number; pageSize: number };
}
