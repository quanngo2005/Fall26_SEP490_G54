/** SCR-PRF-01 wire types. Dates are ISO date-only. */
export type SalesScopeName = 'MONTH' | 'WEEK' | 'DAY';
export type SalesKpiStatus = 'MET' | 'ON_TRACK' | 'SLOW' | 'AT_RISK' | 'NO_DATA' | 'NO_TARGET';
/** The KPI table shows the attention KPIs, every KPI, or one status picked from the status summary. */
export type SalesKpiFilter = 'ATTENTION' | 'ALL' | SalesKpiStatus;
export type SalesWorkTiming = 'OVERDUE' | 'TODAY';
export type SalesResultState = 'IN_REVIEW' | 'NOT_MATCHED' | 'REWORK';

export interface SalesDashboard {
  employee: { fullName: string; departmentName: string; branchName: string | null };
  /** `isClosed`: a LOCKED or CLOSED period holds the month, so its figures are final. */
  period: {
    id: string;
    code: string;
    name: string;
    startDate: string;
    endDate: string;
    isClosed: boolean;
  };
  systemDate: string;
  dataDate: string | null;
  qualityDate: string | null;
  overview: {
    businessRate: number | null;
    isPartial: boolean;
    expectedRate: number | null;
    kpiCount: number;
    atRiskKpiCount: number;
    slowKpiCount: number;
    overdueWorkCount: number;
    dueTodayWorkCount: number;
    actionRequiredCount: number;
    waitingCount: number;
    businessRateParts: SalesRatePart[];
    /** Month KPIs with AT_RISK / SLOW / ON_TRACK / MET: the risk card's denominator. */
    evaluatedKpiCount: number;
    noDataKpiCount: number;
    noTargetKpiCount: number;
    /** AT_RISK and SLOW month KPIs in the API's priority order. */
    priorityKpiIds: string[];
  };
  scopes: SalesScope[];
  todayWorks: SalesWork[];
  actionItems: SalesAction[];
  waiting: { inReviewCount: number; openAppealCount: number };
  trend: SalesTrendMonth[];
}

export type SalesRateExclusion = 'NOT_VOLUME' | 'NO_TARGET' | 'NO_DATA';

/** One KPI of the business-rate breakdown; `excludedReason` is null when the KPI is counted. */
export interface SalesRatePart {
  kpiId: string;
  name: string;
  weightShare: number | null;
  achievementRate: number | null;
  excludedReason: SalesRateExclusion | null;
}

export interface SalesScope {
  scope: SalesScopeName;
  startDate: string;
  endDate: string;
  totalWorkingDays: number;
  elapsedWorkingDays: number;
  remainingWorkingDays: number;
  expectedRate: number | null;
  kpis: SalesKpi[];
}

export interface SalesKpi {
  kpiId: string;
  code: string;
  name: string;
  unit: string;
  aggregationType: 'SUM' | 'AVG' | 'RATIO' | 'BALANCE' | 'NO_AGGREGATION';
  direction: 'HIGHER_BETTER' | 'LOWER_BETTER' | 'ON_TARGET';
  source: 'SERVICE_RATING' | 'CORE_BANKING';
  weight: number | null;
  target: number;
  actual: number | null;
  achievementRate: number | null;
  gap: number | null;
  requiredDailyPace: number | null;
  sampleCount: number | null;
  status: SalesKpiStatus;
  isPartial: boolean;
  ratingDistribution: number[] | null;
  pendingCount: number;
  pendingValue: number | null;
  returnedCount: number;
  returnedValue: number | null;
}

export interface SalesWork {
  workId: string;
  code: string;
  title: string;
  customerCif: string | null;
  customerName: string | null;
  kpiId: string | null;
  kpiName: string | null;
  targetValue: number | null;
  plannedEndDate: string;
  timing: SalesWorkTiming;
}

interface SalesActionFields {
  submissionId: string | null;
  workId: string | null;
  workCode: string | null;
  kpiName: string | null;
  customerCif: string | null;
  reason: string | null;
  dueDate: string | null;
}

export type SalesAction = SalesActionFields &
  ({ type: 'NOT_MATCHED' | 'REWORK' } | { type: 'TARGET_CONFIRMATION'; year: number });

export interface SalesTrendMonth {
  periodId: string;
  code: string;
  startDate: string;
  businessRate: number | null;
  isCurrent: boolean;
  isClosed: boolean;
}

export interface SalesKpiDetail {
  kpiId: string;
  openWorkCount: number;
  results: SalesResult[];
  feedback: SalesFeedback[];
}

export interface SalesResult {
  submissionId: string;
  workId: string;
  workCode: string;
  customerCif: string | null;
  value: number | null;
  state: SalesResultState;
  reason: string | null;
}

export interface SalesFeedback {
  ratingDate: string;
  score: number;
  transactionCode: string;
  comment: string;
}
