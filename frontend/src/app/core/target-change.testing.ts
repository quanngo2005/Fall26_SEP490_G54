import {
  AdjustKpi,
  AdjustPeriod,
  EmployeeNumbers,
  TargetAdjustment,
  TargetChangeRequest,
} from './target-change.models';

/** The texts of an element with a space between them, as they are read on screen. */
export function shownText(element: Element | null | undefined): string {
  const parts: string[] = [];
  const walker = document.createTreeWalker(
    element ?? document.createElement('i'),
    NodeFilter.SHOW_TEXT,
  );
  while (walker.nextNode()) {
    parts.push(walker.currentNode.textContent!.replace(/\s+/g, ' ').trim());
  }
  return parts.filter(Boolean).join(' ');
}

/** A department on 20/11/2026: An, Bình and Chi have 8 customers a month and 98% of documents, Yến just joined. */
const period = (index: number, prefix: string, running: number): AdjustPeriod => ({
  index,
  code: `${prefix}${index}`,
  state: index < running ? 'ENDED' : index === running ? 'CURRENT' : 'UPCOMING',
  open: index >= running,
});

export const numbers = (
  employeeId: string,
  done: number,
  now: number,
  secondary = 0,
): EmployeeNumbers => ({
  employeeId,
  year: 96,
  quarters: [24, 24, 24, 24],
  months: Array.from({ length: 12 }, () => 8),
  actuals: Array.from({ length: 12 }, (_, i) => (i < 10 ? done : i === 10 ? now : null)),
  quarterActuals: [done * 3, done * 3, done * 3, done + now],
  yearActual: done * 10 + now,
  secondary: [0, 0, 0, secondary],
});

export const newcomer: EmployeeNumbers = {
  employeeId: 'n',
  year: null,
  quarters: [null, null, null, null],
  months: Array.from({ length: 12 }, () => null),
  actuals: Array.from({ length: 12 }, (_, i) => (i < 11 ? 0 : null)),
  quarterActuals: [0, 0, 0, 0],
  yearActual: 0,
  secondary: [0, 0, 0, 0],
};

export const customers = (more: Partial<AdjustKpi> = {}): AdjustKpi => ({
  kpiId: 'k1',
  code: 'KPI_NEW_CUST',
  name: 'Khách hàng mới',
  unit: 'KH',
  groupName: 'Kinh doanh',
  aggregationType: 'SUM',
  direction: 'HIGHER_BETTER',
  year: 288,
  quarters: [72, 72, 72, 72],
  waiting: [],
  people: [numbers('a', 6, 5), numbers('b', 9, 9, 2), numbers('c', 10, 8), newcomer],
  ...more,
});

const level = (employeeId: string, actual: number): EmployeeNumbers => ({
  employeeId,
  year: 98,
  quarters: [98, 98, 98, 98],
  months: Array.from({ length: 12 }, () => 98),
  actuals: Array.from({ length: 12 }, (_, i) => (i < 11 ? actual : null)),
  quarterActuals: [actual, actual, actual, actual],
  yearActual: actual,
  secondary: [0, 0, 0, 0],
});

export const documents = (more: Partial<AdjustKpi> = {}): AdjustKpi => ({
  kpiId: 'k2',
  code: 'KPI_DOC',
  name: 'Hồ sơ đúng quy trình',
  unit: '%',
  groupName: 'Tuân thủ',
  aggregationType: 'AVG',
  direction: 'HIGHER_BETTER',
  year: 98,
  quarters: [98, 98, 98, 98],
  waiting: [],
  people: [level('a', 94), level('b', 99)],
  ...more,
});

export const adjustment = (more: Partial<TargetAdjustment> = {}): TargetAdjustment => ({
  departmentId: 'd1',
  year: 2026,
  months: Array.from({ length: 12 }, (_, i) => period(i + 1, 'M', 11)),
  quarters: Array.from({ length: 4 }, (_, i) => period(i + 1, 'Q', 4)),
  employees: [
    { id: 'a', code: 'NV1', name: 'An', active: true, joinedMonth: null },
    { id: 'b', code: 'NV2', name: 'Bình', active: true, joinedMonth: null },
    { id: 'c', code: 'NV3', name: 'Chi', active: false, joinedMonth: null },
    { id: 'n', code: 'NV4', name: 'Yến', active: true, joinedMonth: 11 },
  ],
  kpis: [customers(), documents()],
  ...more,
});

/** 2 customers of November from An to Bình. */
export const changeRequest = (more: Partial<TargetChangeRequest> = {}): TargetChangeRequest => ({
  id: 'r1',
  departmentId: 'd1',
  departmentName: 'PGD Hàng Đậu',
  year: 2026,
  kind: 'MONTH',
  period: 'M11',
  kpiId: 'k1',
  kpiCode: 'KPI_NEW_CUST',
  kpiName: 'Khách hàng mới',
  unit: 'KH',
  direction: 'HIGHER_BETTER',
  status: 'PENDING',
  reasonType: 'REASSIGN',
  reason: 'An nhận thêm việc thu hồi hồ sơ',
  requestedBy: 'Trần Minh Đức',
  requestedAt: '2026-11-20T09:20:00',
  decidedBy: null,
  decidedAt: null,
  decisionNote: null,
  lines: [
    { employeeId: 'b', employeeCode: 'NV2', employeeName: 'Bình', from: 8, to: 10 },
    { employeeId: 'a', employeeCode: 'NV1', employeeName: 'An', from: 8, to: 6 },
    { employeeId: 'c', employeeCode: 'NV3', employeeName: 'Chi', from: 8, to: 8 },
  ],
  ...more,
});
