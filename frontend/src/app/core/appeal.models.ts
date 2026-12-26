/** Mirrors G54.BLL.Dtos.Appeal (docs/api/APPEAL_CONTRACT.md). Enums are UPPER_SNAKE strings. */
export type AppealStatus =
  | 'OPEN'
  | 'UNDER_REVIEW'
  | 'RETURNED'
  | 'FORWARDED_TO_BM'
  | 'FORWARDED_TO_QA'
  | 'ACCEPTED'
  | 'REJECTED'
  | 'WITHDRAWN';

export type AppealType = 'WORK' | 'RISK_EVENT';

/** `MINE` only the caller's own appeals, `TEAM` only the other employees' appeals the caller may see. */
export type AppealScope = 'MINE' | 'TEAM';

export type DmAppealAction = 'RETURN' | 'FORWARD';
export type QaAppealDecision = 'ACCEPT' | 'REJECT';

export type WorkDiscrepancyCode =
  | 'NO_CORE_TRANSACTION'
  | 'CUSTOMER_CIF_MISMATCH'
  | 'EMPLOYEE_MISMATCH'
  | 'PRODUCT_MISMATCH'
  | 'NOT_MATCHED'
  | 'IN_REVIEW';

export type AppealTransactionStatus = 'MATCHED' | 'NOT_MATCHED' | 'IN_REVIEW';

export interface AppealEvidence {
  id: string;
  fileName: string;
  fileSize: number | null;
  mimeType: string | null;
  previewUrl: string;
  downloadUrl: string;
  isResponseEvidence: boolean;
}

export interface AppealTransaction {
  transactionCode: string;
  status: AppealTransactionStatus;
  reason: string | null;
  importBatchFileName?: string | null;
  productCode?: string | null;
  amount?: number | null;
  transactionDate?: string | null;
  coreCustomerCif?: string | null;
  coreEmployeeCode?: string | null;
}

export interface AppealWorkKpi {
  kpiDefinitionId: string;
  kpiCode: string;
  kpiName: string;
  unit: string;
  isRequired: boolean;
  multiplier: number;
}

export interface EligibleAppealWork {
  workId: string;
  workCode: string;
  workTitle: string;
  workStatus: string;
  workTypeName: string | null;
  productCode: string | null;
  customerName: string | null;
  customerCif: string | null;
  targetValue: number | null;
  latestSubmissionValue: number | null;
  hasDiscrepancy: boolean;
  discrepancyCodes: string[];
  hasOpenAppeal: boolean;
  transactions: AppealTransaction[];
  kpis?: AppealWorkKpi[];
}

export interface AppealRiskEvent {
  riskEventId: string;
  code: string;
  eventType: string;
  severity: string;
  status: string;
  description: string;
  penaltyPoints: number;
  occurredAt: string;
  recordedAt: string;
  recordedByName: string;
  workCode?: string | null;
  workTitle?: string | null;
  hasOpenAppeal?: boolean;
  reversedAt?: string | null;
  reversalReason?: string | null;
  evidences?: AppealEvidence[];
}

export interface AppealListItem {
  id: string;
  performanceEvaluationId: string;
  evaluationPeriodId: string;
  evaluationPeriodName: string;
  appealType: AppealType;
  workId: string | null;
  workCode: string | null;
  workTitle: string | null;
  riskEventId: string | null;
  riskEventCode: string | null;
  riskEventType: string | null;
  riskEventSeverity: string | null;
  employeeId: string;
  employeeCode: string;
  employeeName: string;
  status: AppealStatus;
  filedAt: string;
  forwardedAt: string | null;
  decidedAt: string | null;
  submittedToHoAt: string | null;
  updatedAt: string;
  jobPositionTitle: string | null;
  forwardedByEmployeeName: string | null;
  dmNote: string | null;
  resolvedByEmployeeName: string | null;
  note: string | null;
  /** Decided after the period locked; the locked score stays as it is (EVALUATION_LIFECYCLE_CONTRACT §6). */
  isPostLockException?: boolean;
}

export interface AppealDetail {
  id: string;
  performanceEvaluationId: string;
  evaluationPeriodId: string;
  evaluationPeriodName: string;
  appealType: AppealType;
  workId: string | null;
  workCode: string | null;
  workTitle: string | null;
  workStatus: string | null;
  workTypeName: string | null;
  workProductCode: string | null;
  workCustomerName: string | null;
  workCustomerCif: string | null;
  workTargetValue: number | null;
  riskEventId: string | null;
  riskEvent: AppealRiskEvent | null;
  employeeId: string;
  employeeCode: string;
  employeeName: string;
  status: AppealStatus;
  filedAt: string;
  forwardedByEmployeeId: string | null;
  forwardedByEmployeeName: string | null;
  forwardedAt: string | null;
  dmNote: string | null;
  decidedAt: string | null;
  submittedToHoAt: string | null;
  updatedAt: string;
  reason: string;
  note: string | null;
  resolvedByEmployeeId: string | null;
  resolvedByEmployeeName: string | null;
  evidences: AppealEvidence[];
  responseEvidences: AppealEvidence[];
  transactions: AppealTransaction[];
  discrepancyCodes: string[];
  canDmReview: boolean;
  canQaDecide: boolean;
  canBmAct: boolean;
  workKpis?: AppealWorkKpi[];
  isPostLockException?: boolean;
}

export interface AppealFilter {
  /** One or more statuses; sent as a comma separated list, empty means every status. */
  status?: readonly AppealStatus[];
  appealType?: AppealType;
  scope?: AppealScope;
  periodId?: string;
  jobPositionId?: string;
  page?: number;
  pageSize?: number;
}

export interface DmReviewAppealRequest {
  action: DmAppealAction;
  note?: string | null;
}

export interface SubmitWorkAppealsToHeadOfficeRequest {
  periodId?: string | null;
  appealIds?: readonly string[] | null;
  note?: string | null;
}

export interface HeadOfficeSyncResult {
  processedCount: number;
  updatedWorkCodes: string[];
  recalculatedEvaluationIds: string[];
  appeals: AppealDetail[];
}
