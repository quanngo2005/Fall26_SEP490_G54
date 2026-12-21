import { ComponentFixture, TestBed } from '@angular/core/testing';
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

describe('PublishStepComponent (W7)', () => {
  function render(): ComponentFixture<PublishStepComponent> {
    TestBed.inject(I18nService).setLanguage('vi');
    const fixture = TestBed.createComponent(PublishStepComponent);
    fixture.componentRef.setInput('year', 2027);
    fixture.componentRef.setInput('kpis', kpis);
    fixture.componentRef.setInput('setup', setup);
    fixture.componentRef.setInput('departments', [
      { id: 'br', name: 'Chi nhánh', managerName: 'BM' },
      { id: 'd1', name: 'KHCN', managerName: 'Phạm Thu Hà' },
      { id: 'd2', name: 'Dương Nội', managerName: null },
    ] as DepartmentSummary[]);
    fixture.detectChanges();
    return fixture;
  }

  const root = (fixture: ComponentFixture<PublishStepComponent>) =>
    fixture.nativeElement as HTMLElement;

  afterEach(() => localStorage.clear());

  it('shows the summary cards and one row per department receiving targets', () => {
    const fixture = render();

    expect(
      Array.from(root(fixture).querySelectorAll('.summary-value')).map((el) =>
        el.textContent?.trim(),
      ),
    ).toEqual(['5 · 4 giao phòng · 1 áp dụng chung', '2']);
    const rows = Array.from(root(fixture).querySelectorAll('.publish-table tbody tr')).map((row) =>
      Array.from(row.querySelectorAll('td')).map((td) => td.textContent?.trim()),
    );
    expect(rows).toEqual([
      ['KHCN', 'Phạm Thu Hà', '4', '+20,0%', '—'],
      ['Dương Nội', 'Chưa xác định', '3', '—', 'Chưa có chỉ tiêu 2026'],
    ]);
    const changeCells = Array.from(root(fixture).querySelectorAll('.publish-table tbody tr')).map(
      (row) => row.querySelectorAll('td')[3].className,
    );
    expect(changeCells[0]).toContain('change-up');
    expect(changeCells[1]).not.toMatch(/change-(up|down)/);
  });

  it('emits publish from "Phát hành cho 2 phòng" and back from "Về chia tháng"', () => {
    const fixture = render();
    const publish = spyOn(fixture.componentInstance.publish, 'emit');
    const back = spyOn(fixture.componentInstance.back, 'emit');
    const buttons = Array.from(
      root(fixture).querySelectorAll<HTMLButtonElement>('.publish-footer button'),
    );

    expect(buttons.map((b) => b.textContent?.trim())).toEqual([
      'Về chia tháng',
      'Phát hành cho 2 phòng',
    ]);
    buttons[1].click();
    buttons[0].click();

    expect(publish).toHaveBeenCalled();
    expect(back).toHaveBeenCalled();
  });
});
