import { TestBed } from '@angular/core/testing';
import { DepartmentSummary } from '../../../core/department.models';
import { I18nService } from '../../../core/i18n/i18n.service';
import { TargetSetup } from '../../../core/target-assignment.models';
import { PlanKpi } from '../../../core/target-plan.models';
import { PublishStepComponent } from './publish-step.component';

/** A KPI given to d1 and d2; a null number leaves the department without it. */
function kpi(
  code: string,
  aggregationType: PlanKpi['aggregationType'],
  direction: PlanKpi['direction'],
  d1: number | null,
  d2: number | null,
  lastYear: number | null,
): PlanKpi {
  const cell = (departmentId: string, value: number | null, target: number | null) => ({
    departmentId,
    eligible: true,
    headcount: 1,
    deptYearId: value === null ? null : 'dy',
    year: { value, source: null },
    quarters: [],
    history: [{ year: 2026, target, actual: null, actualQuarters: [], targetQuarters: [] }],
  });
  return {
    kpiId: code,
    code,
    name: code,
    aggregationType,
    direction,
    departments: [cell('d1', d1, lastYear), cell('d2', d2, null)],
  } as unknown as PlanKpi;
}

const kpis = [
  kpi('SUM_1', 'SUM', 'HIGHER_BETTER', 110, 190, 100),
  kpi('SUM_2', 'SUM', 'HIGHER_BETTER', 130, 0, 100),
  kpi('RATIO', 'RATIO', 'HIGHER_BETTER', 98, 97, 98),
  kpi('COMPLAINT', 'SUM', 'LOWER_BETTER', 0, 0, 0),
  kpi('SHARED', 'NO_AGGREGATION', 'HIGHER_BETTER', null, null, null),
];

const setup: TargetSetup = {
  branchYearId: 'by-1',
  hasBranchYear: true,
  importedAt: null,
  rowCount: 3,
  step: 'PUBLISH',
  status: 'DRAFT',
  quarters: { done: 3, total: 3 },
  allocation: { done: 2, total: 2 },
  canPublish: true,
  blockers: [],
};

describe('PublishStepComponent', () => {
  function render(inputs: Record<string, unknown> = {}): HTMLElement {
    TestBed.inject(I18nService).setLanguage('vi');
    const fixture = TestBed.createComponent(PublishStepComponent);
    const all = {
      year: 2027,
      kpis,
      setup,
      departments: [
        { id: 'br', name: 'Chi nhánh', managerName: 'BM' },
        { id: 'd1', name: 'KHCN', managerName: 'Phạm Thu Hà' },
        { id: 'd2', name: 'Dương Nội', managerName: null },
      ] as DepartmentSummary[],
      ...inputs,
    };
    Object.entries(all).forEach(([name, value]) => fixture.componentRef.setInput(name, value));
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  const alerts = (root: HTMLElement) =>
    [...root.querySelectorAll('[role="alert"]')].map((el) =>
      el.textContent?.replace(/\s+/g, ' ').trim(),
    );

  afterEach(() => localStorage.clear());

  it('counts the KPIs and shows one row per department receiving targets', () => {
    const root = render();

    expect(root.querySelector('caption')?.textContent?.trim()).toBe(
      '5 KPI, 4 giao phòng, 1 chỉ tính cho chi nhánh',
    );
    expect(root.querySelector('thead')?.textContent).toContain('So với 2026 (trung bình)');
    const rows = [...root.querySelectorAll('tbody tr')].map((row) => [...row.children]);
    expect(rows.map((cells) => cells.map((td) => td.textContent?.trim()))).toEqual([
      ['KHCN', 'Phạm Thu Hà', '4', '+20,0%'],
      ['Dương Nội', 'Chưa xác định', '3', '—'],
    ]);
    expect(rows[0][3].className).toContain('change-up');
    expect(rows[1][3].className).not.toMatch(/change-(up|down)/);
    expect(alerts(root)).toEqual([]);
  });

  it('leaves publishing to the page', () => {
    expect(render().querySelector('button')).toBeNull();
  });

  it('says so when no department receives a target', () => {
    const root = render({ kpis: [kpis[4]] });

    expect(root.querySelector('tbody')?.textContent?.trim()).toBe(
      'Chưa có phòng nào nhận chỉ tiêu.',
    );
  });

  it('names the KPIs that block publishing until the year is published', () => {
    const blockers = ['Mở thẻ', 'Huy động'].map((kpiName) => ({
      kpiId: kpiName,
      kpiCode: kpiName,
      kpiName,
    }));

    expect(alerts(render({ setup: { ...setup, canPublish: false, blockers } }))).toEqual([
      'Chỉ tiêu chưa chia đủ: Mở thẻ, Huy động',
    ]);
    expect(alerts(render({ setup: { ...setup, step: 'PUBLISHED', blockers } }))).toEqual([]);
  });

  it('shows why publishing failed', () => {
    expect(alerts(render({ error: 'Không phát hành được.' }))).toEqual(['Không phát hành được.']);
  });
});
