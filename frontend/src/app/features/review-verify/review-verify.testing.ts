import { VerificationDossier, VerificationQueueItem } from '../../core/verification.models';

export const TODAY = '2027-01-18';

export function dossier(
  work: Partial<VerificationDossier['work']> = {},
  extra: Partial<VerificationDossier> = {},
): VerificationDossier {
  return {
    submissionId: 's1',
    submissionCode: 'SUB-1',
    submissionNo: 1,
    workId: 'w1',
    workCode: 'WRK-1',
    workTitle: 'Việc 1',
    submitter: {
      employeeId: 'e1',
      employeeCode: 'NV001',
      fullName: 'Nguyễn Văn A',
      jobPosition: '',
      department: '',
    },
    submittedAt: '2027-01-15T09:00:00+07:00',
    kpiItem: null,
    narrative: null,
    evidenceFiles: [],
    controlStandards: [],
    status: 'SUBMITTED',
    work: {
      status: 'SUBMITTED',
      workTypeName: 'Mở thẻ',
      customerName: 'Trần Thị B',
      customerCif: '0001',
      plannedEndDate: '2027-01-25',
      kpi: { status: 'WAITING_CORE', matchedCount: 0, totalCount: 1, reason: null },
      transactions: [],
      ...work,
    },
    ...extra,
  };
}

export function queued(
  id: string,
  extra: Partial<VerificationQueueItem> = {},
): VerificationQueueItem {
  return {
    submissionId: id,
    submissionCode: `SUB-${id}`,
    submissionNo: 1,
    workId: `w-${id}`,
    workCode: `WRK-${id}`,
    workTitle: `Việc ${id}`,
    workTypeName: 'Mở thẻ',
    submitterEmployeeId: 'e1',
    submitterEmployeeCode: 'NV001',
    submitterName: 'Nguyễn Văn A',
    departmentId: 'd1',
    departmentName: 'PGD 1',
    submittedAt: '2027-01-15T09:00:00+07:00',
    status: 'SUBMITTED',
    matchStatus: 'NONE',
    transactionCount: 0,
    matchedTransactionCount: 0,
    customerName: `Khách ${id}`,
    ...extra,
  };
}
