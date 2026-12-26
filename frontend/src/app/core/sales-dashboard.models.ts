/** SCR-PRF-01 wire types. Dates are ISO date-only. */
export type SalesScopeName = 'MONTH' | 'WEEK' | 'DAY';
/** Set by the API (`KpiRiskClassifier`); the UI never derives a status itself. */
export type SalesKpiStatus =
  | 'MET'
  | 'ON_TRACK'
  | 'SLOW'
  | 'AT_RISK'
  | 'NOT_MET'
  | 'NOT_STARTED'
  | 'UNCLASSIFIED'
  | 'NO_DATA'
  | 'NO_TARGET';
export type SalesStatusReason =
  | 'NO_CALENDAR'
  | 'NO_CLOSED_DAY'
  | 'NO_PLAN'
  | 'NOTHING_DUE_YET'
  | 'NO_OPENING_PLAN'
  | 'NO_GROWTH_PLAN'
  | 'NO_POLICY'
  | 'OUT_OF_CATALOG'
  | 'SOURCE_UNKNOWN'
  | 'SOURCE_LATE'
  | 'SOURCE_PARTIAL'
  | 'NOT_DUE';
export type SalesForecastReason =
  | 'NOT_SUPPORTED'
  | 'PERIOD_NOT_RUNNING'
  | 'NO_TARGET'
  | 'NO_DATA'
  | 'NO_PLAN'
  | 'TOO_EARLY'
  | 'NEGATIVE_COUNT'
  | 'SOURCE_UNKNOWN'
  | 'SOURCE_LATE';
export type SalesPriorityPart = 'WEIGHT' | 'FOCUS';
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
  /** Days Core Banking and the service ratings are confirmed complete through for the unit; null when unconfirmed. */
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
    /** `businessRate` up to the last closed day: the only rate comparable with `expectedRate`. */
    closedBusinessRate: number | null;
    unclassifiedKpiCount: number;
    /** Once the month is over `atRiskKpiCount` counts the NOT_MET KPIs. */
    isPeriodEnded: boolean;
    /** Month KPIs with AT_RISK / SLOW / ON_TRACK / MET / NOT_MET: the risk card's denominator. */
    evaluatedKpiCount: number;
    noDataKpiCount: number;
    noTargetKpiCount: number;
    /** Month KPIs that need attention in the API's priority order. */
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
  /** Last closed working day; today is still a remaining day. */
  closedThrough: string | null;
  kpis: SalesKpi[];
}

/** `reason` is set, and the values are null, when there is no forecast. */
export interface SalesForecast {
  value: number | null;
  rate: number | null;
  shortfall: number | null;
  isHigh: boolean;
  reason: SalesForecastReason | null;
}

/** `actual`, `achievementRate` and `gap` include today; status and pace fields stop at `closedThrough`. */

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
  closedActual: number | null;
  expected: number | null;
  adherenceRate: number | null;
  paceGap: number | null;
  statusReason: SalesStatusReason | null;
  /** Day the imported source is confirmed complete through; the pace fields use it when the reason is SOURCE_LATE. */
  sourceCompleteThrough: string | null;
  isLowSample: boolean;
  currentDailyPace: number | null;
  paceIncreaseRate: number | null;
  /** MONTH scope only. */
  forecast: SalesForecast | null;
  priorityScore: number | null;
  priorityMissing: SalesPriorityPart[];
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
