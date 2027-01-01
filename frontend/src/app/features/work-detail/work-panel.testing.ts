import { SubmissionContext, SubmissionDetail } from '../../core/result-submission.models';
import { WorkDetail, WorkDetailTransaction } from '../../core/work.models';

export const TODAY = '2027-01-18';

export function detail(extra: Partial<WorkDetail> = {}): WorkDetail {
  return {
    id: 'w1',
    code: 'WRK-1',
    title: 'Mở thẻ tín dụng Gold',
    description: null,
    workTypeId: 't1',
    workTypeName: 'Mở thẻ tín dụng Gold',
    businessCampaignId: null,
    businessCampaignName: null,
    assigneeEmployeeId: 'e1',
    assigneeEmployeeName: 'Nguyễn Văn A',
    assigneeEmployeeCode: 'NV001',
    priority: 'Medium',
    status: 'IN_PROGRESS',
    plannedStartDate: null,
    plannedEndDate: '2027-01-25',
    effectiveDeadline: '2027-01-25',
    estimatedHours: null,
    updatedAt: '2027-01-10T08:00:00+07:00',
    customerName: 'Trần Thị B',
    customerCif: '0001',
    relatedKpis: [{ code: 'K1', name: 'Thẻ tín dụng', creditRole: 'PROCESSOR' }],
    kpi: { status: 'WAITING_CORE', matchedCount: 0, totalCount: 0, reason: null },
    canClose: true,
    transactions: [],
    ...extra,
  };
}

export function code(
  transactionCode: string,
  status: WorkDetailTransaction['status'] = 'IN_REVIEW',
  reason: string | null = null,
): WorkDetailTransaction {
  return {
    id: `id-${transactionCode}`,
    transactionCode,
    status,
    reason,
    transactionDate: null,
    amount: null,
    coreWorkTypeName: null,
  };
}

export function submitted(extra: Partial<SubmissionDetail> = {}): SubmissionDetail {
  return {
    id: 's1',
    workId: 'w1',
    workCode: 'WRK-1',
    workTitle: '',
    submitterEmployeeId: 'e1',
    submitterEmployeeName: 'Nguyễn Văn A',
    submitterEmployeeCode: 'NV001',
    submissionNo: 1,
    status: 'SUBMITTED',
    comment: null,
    submittedAt: '2027-01-15T09:00:00+07:00',
    updatedAt: '2027-01-15T09:00:00+07:00',
    evidences: [],
    metrics: [],
    ...extra,
  };
}

export function submissionContext(units: string[] = ['thẻ']): SubmissionContext {
  return {
    workId: 'w1',
    workCode: 'WRK-1',
    workTitle: '',
    workStatus: 'IN_PROGRESS',
    assigneeEmployeeId: 'e1',
    assigneeEmployeeName: '',
    assigneeEmployeeCode: '',
    workTypeId: 't1',
    workTypeName: '',
    nextSubmissionNo: 1,
    previousSubmissionsCount: 0,
    kpiCriteria: units.map((unit, index) => ({
      kpiDefinitionId: `k${index}`,
      code: `K${index}`,
      name: `KPI ${index}`,
      description: null,
      unit,
      aggregationType: 'SUM',
      direction: 'HIGHER_IS_BETTER',
      isRequired: true,
      formula: null,
    })),
    allowedFileTypes: ['.pdf'],
    maxFileSizeBytes: 1_048_576,
    maxFileCount: 2,
  };
}
