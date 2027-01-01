import { WorkListItem, WorkSummary } from '../../core/work.models';

export const TODAY = '2027-01-18';

export function work(extra: Partial<WorkListItem> = {}): WorkListItem {
  return {
    id: 'w1',
    code: 'WRK-1',
    title: 'Mở thẻ tín dụng Gold',
    workTypeId: 't1',
    workTypeName: 'Mở thẻ tín dụng Gold',
    businessCampaignId: null,
    assigneeEmployeeId: 'e1',
    assigneeEmployeeCode: 'NV001',
    assigneeEmployeeName: 'Nguyễn Văn A',
    departmentId: 'd1',
    departmentCode: 'D1',
    departmentName: 'Phòng 1',
    priority: 'Medium',
    status: 'IN_PROGRESS',
    plannedStartDate: '2027-01-01',
    plannedEndDate: '2027-01-20',
    effectiveDeadline: '2027-01-20',
    updatedAt: '2027-01-10T08:00:00+07:00',
    customerName: 'Trần Thị B',
    customerCif: '0001',
    group: 'NEXT',
    column: 'DOING',
    kpi: { status: 'WAITING_CORE', matchedCount: 0, totalCount: 0, reason: null },
    latestSubmission: null,
    wrongCode: null,
    ...extra,
  };
}

export function submission(
  status: 'SUBMITTED' | 'UNDER_REVIEW' | 'APPROVED',
  returnReason: string | null = null,
): NonNullable<WorkListItem['latestSubmission']> {
  return {
    id: 's1',
    submissionNo: 2,
    status,
    submittedAt: '2027-01-15T16:01:00+07:00',
    returnReason,
    reviewedBy: null,
  };
}

export function summary(extra: Partial<WorkSummary> = {}): WorkSummary {
  return {
    today: TODAY,
    openByAssignee: [
      {
        employeeId: 'e1',
        employeeCode: 'NV001',
        employeeName: 'Nguyễn Văn A',
        open: 2,
        overdue: 0,
        columnNew: 2,
        columnDoing: 0,
        columnReview: 0,
      },
      {
        employeeId: 'e2',
        employeeCode: 'NV002',
        employeeName: 'Phạm Văn D',
        open: 4,
        overdue: 1,
        columnNew: 1,
        columnDoing: 2,
        columnReview: 1,
      },
    ],
    tabs: { action: 3, waiting: 1, closed: 2, all: 6 },
    groups: { LATE: 1, NEXT: 2 },
    columns: [
      { column: 'NEW', total: 1, late: 0, today: 1, next: 0, noDate: 0 },
      { column: 'DOING', total: 9, late: 2, today: 0, next: 7, noDate: 0 },
      { column: 'REVIEW', total: 0, late: 0, today: 0, next: 0, noDate: 0 },
      { column: 'CLOSED', total: 2, late: 0, today: 0, next: 0, noDate: 0 },
    ],
    sources: { campaign: 2, other: 4 },
    output: { submitted: 4, waitingReview: 1, confirmed: 0 },
    ...extra,
  };
}
