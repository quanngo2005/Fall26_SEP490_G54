import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { PlanHistory, PlanKpi, PlanValue, YearPlan } from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { splitMonths, splitQuarters, suggestBranch } from './plan-engine';
import { PlanSetupWizardComponent } from './plan-setup-wizard.component';
import {
  defaultSelection,
  matrixState,
  monthRows,
  quarterRows,
  WizardMethods,
  yearCells,
} from './plan-wizard';

const v = (value: number | null): PlanValue => ({ value, source: null });
const empty = (n: number): PlanValue[] => Array.from({ length: n }, () => v(null));

function history(
  year: number,
  target: number | null,
  actualMonths: (number | null)[],
): PlanHistory {
  const quarters = [0, 1, 2, 3].map((q) =>
    actualMonths.slice(q * 3, q * 3 + 3).reduce<number>((s, x) => s + (x ?? 0), 0),
  );
  return {
    year,
    target,
    actual: quarters.reduce((s, x) => s + x, 0),
    actualQuarters: quarters,
    targetQuarters:
      target === null ? [null, null, null, null] : [target / 4, target / 4, target / 4, target / 4],
    actualMonths,
    targetMonths: Array.from({ length: 12 }, () => (target === null ? null : target / 12)),
  };
}

const ramp = Array.from({ length: 12 }, (_, i) => i + 1);

function kpi(overrides: Partial<PlanKpi> = {}): PlanKpi {
  return {
    kpiId: 'k',
    code: 'MO_THE',
    name: 'Mở thẻ',
    unit: 'thẻ',
    aggregationType: 'SUM',
    direction: 'HIGHER_BETTER',
    groupCode: 'G',
    groupName: 'Kinh doanh',
    branchYearId: 'by',
    status: 'DRAFT',
    year: v(null),
    quarters: empty(4),
    months: empty(12),
    history: [history(2026, 780, ramp)],
    departments: [
      {
        departmentId: 'd1',
        eligible: true,
        headcount: 3,
        deptYearId: null,
        year: v(null),
        quarters: empty(4),
        months: empty(12),
        history: [history(2026, 300, ramp)],
      },
      {
        departmentId: 'd2',
        eligible: true,
        headcount: 2,
        deptYearId: null,
        year: v(null),
        quarters: empty(4),
        months: empty(12),
        history: [history(2026, null, ramp)],
      },
      {
        departmentId: 'd3',
        eligible: false,
        headcount: 0,
        deptYearId: null,
        year: v(null),
        quarters: empty(4),
        months: empty(12),
        history: [],
      },
    ],
    ...overrides,
  };
}

function plan(k: PlanKpi = kpi()): YearPlan {
  return {
    branchId: 'b',
    branchCode: 'CN',
    year: 2027,
    hasYearPeriod: true,
    status: 'DRAFT',
    historyYears: [2025, 2026],
    departments: [
      { id: 'd1', code: 'D1', name: 'Phòng 1' },
      { id: 'd2', code: 'D2', name: 'Phòng 2' },
      { id: 'd3', code: 'D3', name: 'Phòng 3' },
    ],
    kpis: [k],
    catalog: [],
  };
}

const methods: WizardMethods = {
  branch: 'PCT_ACTUAL',
  pct: 0,
  dept: 'PREV_ACTUAL',
  quarter: 'SEASON_PREV',
  month: 'MONTH_PREV',
  moneyStep: 1e7,
};

describe('plan engine additions', () => {
  it("suggests the branch from the two-year average and splits by last year's quarter targets", () => {
    const h = [
      history(
        2025,
        600,
        ramp.map(() => 50),
      ),
      history(2026, 780, ramp),
    ];
    expect(suggestBranch(h, 2026, 'AVG2', 10, 'HIGHER_BETTER', 1)).toBe(
      Math.round(((600 + 78) / 2) * 1.1),
    );
    expect(splitQuarters(400, [history(2026, 400, ramp)], 2026, 'TARGET_PREV', 1)).toEqual([
      100, 100, 100, 100,
    ]);
  });

  it('splits a quarter into months by the same months last year, or not at all without history', () => {
    expect(splitMonths(60, 1, [history(2026, null, ramp)], 2026, 'MONTH_PREV', 1)).toEqual([
      10, 20, 30,
    ]);
    expect(splitMonths(60, 1, [history(2026, 120, ramp)], 2026, 'MONTH_TARGET_PREV', 1)).toEqual([
      20, 20, 20,
    ]);
    const twoYears = [
      history(
        2025,
        null,
        ramp.map(() => 5),
      ),
      history(2026, null, ramp),
    ];
    expect(splitMonths(60, 1, twoYears, 2026, 'MONTH_AVG', 1)!.reduce((s, x) => s + x, 0)).toBe(60);
    expect(splitMonths(60, 1, [], 2026, 'MONTH_PREV', 1)).toBeNull();
  });
});

describe('plan wizard', () => {
  it("ticks last year's pairs, suggests staffed new ones and locks the rest", () => {
    const k = kpi();
    expect(matrixState(k, 'd1', 2026)).toBe('PREV');
    expect(matrixState(k, 'd2', 2026)).toBe('SUGGEST');
    expect(matrixState(k, 'd3', 2026)).toBe('LOCKED');
    expect(defaultSelection(plan(k))).toEqual({ k: ['d1'] });
  });

  it('fills the branch and splits it over the ticked departments only', () => {
    const cells = yearCells(plan(), { k: ['d1', 'd2'] }, methods);
    expect(cells[0]).toEqual({ kpiId: 'k', departmentId: null, value: 78, source: 'SUGGESTED' });
    const depts = cells.slice(1);
    expect(depts.map((c) => c.departmentId)).toEqual(['d1', 'd2']);
    expect(depts.reduce((s, c) => s + (c.value ?? 0), 0)).toBe(78);
    expect(
      yearCells(plan(), { k: ['d1'] }, methods)
        .slice(1)
        .map((c) => c.value),
    ).toEqual([78]);
  });

  it('splits years into quarters and quarters into months, listing quarters with no history', () => {
    const d1 = { ...kpi().departments[0], year: v(78) };
    const d2 = { ...kpi().departments[1], year: v(40), history: [] };
    const withYears = plan(kpi({ year: v(118), departments: [d1, d2] }));
    const quarters = quarterRows(withYears, methods);
    expect(quarters.map((r) => r.departmentId)).toEqual(['d1', 'd2']);
    expect(quarters[0].quarters.reduce<number>((s, x) => s + (x ?? 0), 0)).toBe(78);

    const withQuarters = plan(
      kpi({
        year: v(118),
        departments: [
          { ...d1, quarters: [v(6), v(15), v(24), v(33)] },
          { ...d2, quarters: [v(10), v(10), v(10), v(10)] },
        ],
      }),
    );
    const { rows, missing } = monthRows(withQuarters, methods);
    expect(rows.filter((r) => r.departmentId === 'd1').length).toBe(4);
    expect(rows[0].months).toEqual([1, 2, 3]);
    expect(missing.length).toBe(4);
    expect(missing[0]).toEqual({ kpiCode: 'MO_THE', scope: 'd2', quarter: 1 });
  });
});

describe('PlanSetupWizardComponent', () => {
  let fixture: ComponentFixture<PlanSetupWizardComponent>;
  let api: jasmine.SpyObj<TargetPlanService>;
  const button = (label: string) =>
    (Array.from(fixture.nativeElement.querySelectorAll('button')) as HTMLButtonElement[]).find(
      (b) => b.textContent?.includes(label),
    )!;

  beforeEach(() => {
    api = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', [
      'saveCells',
      'saveQuarters',
      'saveMonths',
    ]);
    TestBed.configureTestingModule({ providers: [{ provide: TargetPlanService, useValue: api }] });
    fixture = TestBed.createComponent(PlanSetupWizardComponent);
    fixture.componentRef.setInput('plan', plan());
    fixture.detectChanges();
  });

  it('shows the KPI × department grid with last year ticked and locks unstaffed departments', () => {
    const cells = fixture.nativeElement.querySelectorAll('tbody td') as NodeListOf<HTMLElement>;
    expect((cells[0].querySelector('input') as HTMLInputElement).checked).toBeTrue();
    expect((cells[1].querySelector('input') as HTMLInputElement).checked).toBeFalse();
    expect(cells[2].querySelector('input')).toBeNull();
  });

  it('writes the numbers step by step and reports quarters left to type', () => {
    const second = fixture.nativeElement.querySelectorAll('tbody td input')[1] as HTMLInputElement;
    second.click();
    fixture.detectChanges();
    button('Tiếp').click();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Chia quý xuống tháng');

    const filled = plan(
      kpi({
        year: v(78),
        departments: [
          { ...kpi().departments[0], year: v(78), quarters: [v(6), v(15), v(24), v(33)] },
        ],
      }),
    );
    api.saveCells.and.returnValue(of(filled));
    api.saveQuarters.and.returnValue(of(filled));
    api.saveMonths.and.returnValue(of(filled));
    const applied: YearPlan[] = [];
    fixture.componentInstance.applied.subscribe((p) => applied.push(p));
    button('Điền số gợi ý').click();
    fixture.detectChanges();

    expect(api.saveCells).toHaveBeenCalled();
    expect(api.saveCells.calls.mostRecent().args[2].map((c) => c.departmentId)).toEqual([
      null,
      'd1',
      'd2',
    ]);
    expect(api.saveMonths).toHaveBeenCalled();
    expect(applied).toEqual([filled]);
    expect(fixture.nativeElement.textContent).toContain('Đã điền 3 ô năm');
  });
});
