import { WorkDetailTransaction, WorkKpiStatus, WorkStatus } from './work.models';

/** Mirrors G54.BLL.Dtos.Verification (docs/api/SUBMISSION_VERIFICATION_KPI_RESULT_CONTRACT.md). */
export type DecisionType = 'APPROVED' | 'REVISION_REQUIRED' | 'REJECTED';
export type SubmissionStatus =
  'DRAFT' | 'SUBMITTED' | 'UNDER_REVIEW' | 'APPROVED' | 'REJECTED' | 'WITHDRAWN';

export interface VerificationQueueItem {
  submissionId: string;
  submissionCode: string;
  submissionNo: number;
  workId: string;
  workCode: string;
  workTitle: string;
  workTypeName: string | null;
  submitterEmployeeId: string;
  submitterEmployeeCode: string;
  submitterName: string;
  departmentId: string;
  departmentName: string;
  submittedAt: string;
  status: 'SUBMITTED' | 'UNDER_REVIEW';
  matchStatus: 'NONE' | 'MATCHED' | 'NOT_MATCHED' | 'IN_REVIEW';
  transactionCount: number;
  matchedTransactionCount: number;
  customerName: string | null;
}

export interface SubmitterInfo {
  employeeId: string;
  employeeCode: string;
  fullName: string;
  jobPosition: string;
  department: string;
}

export interface DossierKpiItem {
  kpiDefinitionId: string | null;
  kpiCode: string;
  kpiName: string;
  declaredValue: number;
  unit: string;
}

export interface EvidenceItem {
  fileId: string;
  fileName: string;
  fileSize: number | null;
  mimeType: string | null;
  previewUrl: string;
  downloadUrl: string | null;
}

export interface ControlStandard {
  id: string;
  name: string;
  passed: boolean;
}

/** The work behind a dossier, for reviewers who cannot open works. */
export interface DossierWork {
  status: WorkStatus;
  workTypeName: string | null;
  customerName: string | null;
  customerCif: string | null;
  plannedEndDate: string | null;
  /** Null when the work type has no KPI. */
  kpi: WorkKpiStatus | null;
  transactions: WorkDetailTransaction[];
}

export interface VerificationDossier {
  submissionId: string;
  submissionCode: string;
  submissionNo: number;
  workId: string;
  workCode: string;
  workTitle: string;
  submitter: SubmitterInfo;
  submittedAt: string;
  kpiItem: DossierKpiItem | null;
  narrative: string | null;
  evidenceFiles: EvidenceItem[];
  controlStandards: ControlStandard[];
  status: SubmissionStatus;
  work: DossierWork;
}

export type ReturnCategory = 'EMPLOYEE_ERROR' | 'CUSTOMER_REQUEST';

export interface VerificationDecisionPayload {
  decision: DecisionType;
  feedback: string | null;
  /** ISO 8601 with offset; required for REVISION_REQUIRED and must be in the future. */
  resubmitDeadline: string | null;
  /** Only with REVISION_REQUIRED. */
  reasonCategory: ReturnCategory | null;
}

export interface VerificationDecisionResult {
  verificationId: string;
  decision: string;
  submissionStatus: string;
  workStatus: string;
  verifiedAt: string;
  message: string;
}
