import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, Subject, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import {
  PlanDepartmentCell,
  PlanEmployee,
  PlanHistory,
  PlanKpi,
  PlanValue,
  YearPlan,
} from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { clockOf, rowsOf } from './progress/plan-forecast';
import { impactBars, impactScale } from './progress/impact-bars';
import { progressChart } from './progress/progress-chart';
import { PlanProgressComponent } from './plan-progress.component';

const v = (value: number | null): PlanValue => ({ value, source: null });
const TODAY = new Date(2026, 8, 30);

/** The texts of an element with one space between them, as they are read on the screen. */
function words(element: Element | null | undefined): string {
  const texts: string[] = [];
  const walk = (node: Node) => {
    if (node.nodeType === Node.TEXT_NODE && node.textContent?.trim()) {
      texts.push(node.textContent.trim().replace(/\s+/g, ' '));
    }
    node.childNodes.forEach(walk);
  };
  if (element) {
    walk(element);
  }
  return texts.join(' ');
}

/** `monthly` in January to September; an average when `average`. */
function history(year: number, monthly: number, average = false, months = 9): PlanHistory {
  const add = (n: number) => (n === 0 ? null : average ? monthly : monthly * n);
  return {
    year,
    target: null,
    actual: add(months),
    actualQuarters: [0, 1, 2, 3].map((q) => add(Math.max(0, Math.min(3, months - q * 3)))),
    targetQuarters: [null, null, null, null],
    actualMonths: Array.from({ length: 12 }, (_, i) => (i < months ? monthly : null)),
  };
}

function numbers(target: number, monthly: number, average = false) {
  const part = (n: number) => v(average ? target : target / n);
  return {
    year: v(target),
    quarters: [1, 2, 3, 4].map(() => part(4)),
    months: Array.from({ length: 12 }, () => part(12)),
    history: [history(2025, monthly, average, 12)],
    progress: history(2026, monthly, average),
  };
}

const cell = (departmentId: string, target: number, monthly: number): PlanDepartmentCell => ({
  departmentId,
  eligible: true,
  headcount: 3,
  deptYearId: departmentId,
  ...numbers(target, monthly),
});

const employee = (
  kpiId: string,
  departmentId: string,
  name: string,
  target: number,
  monthly: number,
  secondary = 0,
): PlanEmployee => ({
  kpiId,
  departmentId,
  employeeId: name,
  employeeName: name,
  target,
  targetQuarters: [1, 2, 3, 4].map(() => target / 4),
  targetMonths: Array.from({ length: 12 }, () => target / 12),
  actualMonths: Array.from({ length: 12 }, (_, i) => (i < 9 ? monthly : null)),
  secondary: secondary
    ? { year: secondary, quarters: [1, 2, 3, 4].map(() => secondary / 4) }
    : null,
});

/** GOOD in d1: An is over the target and will get 60 of 60, Bình is not; WEAK in d1 hangs on Bình. */
const EMPLOYEES: readonly PlanEmployee[] = [
  employee('GOOD', 'd1', 'An', 300, 50, 60),
  employee('GOOD', 'd1', 'Bình', 300, 30, 40),
  employee('WEAK', 'd1', 'An', 300, 25),
  employee('WEAK', 'd1', 'Bình', 300, 10),
];

function kpi(code: string, change: Partial<PlanKpi>): PlanKpi {
  return {
    kpiId: code,
    code,
    name: code,
    unit: 'thẻ',
    aggregationType: 'SUM',
    direction: 'HIGHER_BETTER',
    groupCode: 'G',
    groupName: 'Kinh doanh',
    branchYearId: code,
    status: 'ACTIVE',
    departments: [],
    ...numbers(1200, 100),
    ...change,
  };
}

/** d1 falls 30% short of WEAK; GOOD is well over its target. */
function plan(): YearPlan {
  return {
    branchId: 'b',
    branchCode: 'CN',
    year: 2026,
    hasYearPeriod: true,
    status: 'ACTIVE',
    historyYears: [2024, 2025],
    departments: [
      { id: 'd1', code: 'D1', name: 'Phòng 1' },
      { id: 'd2', code: 'D2', name: 'Phòng 2' },
      { id: 'd3', code: 'D3', name: 'Phòng trống' },
    ],
    catalog: [],
    kpis: [
      kpi('GOOD', {
        name: 'Khách mới',
        ...numbers(1200, 150),
        departments: [cell('d1', 600, 80), cell('d2', 600, 70)],
      }),
      kpi('WEAK', {
        name: 'Mở thẻ',
        ...numbers(1200, 92),
        departments: [cell('d1', 600, 35), cell('d2', 600, 57)],
      }),
      kpi('KPI_CHURN', {
        name: 'Rời bỏ',
        unit: '%',
        aggregationType: 'AVG',
        direction: 'LOWER_BETTER',
        ...numbers(3.5, 3.4, true),
      }),
    ],
  };
}

describe('impact bars', () => {
  const rows = rowsOf(plan(), 'd1', 0, clockOf(2026, TODAY));

  it('draws both directions on one scale and cuts what is taller than the plot', () => {
    const scale = impactScale(rows, 12);
    const [good, weak] = impactBars(rows, scale);
    expect(good.up).toBeTrue();
    expect(good.cut).toBeTrue();
    expect(weak.level).toBe('far');
    expect(weak.over).toBeCloseTo(-30);
    // 30 down and 12 up share the plot: 12 takes 12/42 of it, wherever it is drawn
    expect(scale.down).toBe(30);
    expect(good.height).toBeCloseTo((12 / 42) * 100);
    expect(weak.top).toBeCloseTo(good.height);
    expect(weak.top + weak.height).toBeCloseTo(100);
  });
});

describe('progress chart', () => {
  const clock = clockOf(2026, TODAY);
  const chartOf = (unit: string | null, code: string, scope: 0 | 1 = 0) =>
    progressChart(rowsOf(plan(), unit, scope, clock).find((r) => r.kpi.code === code)!)!;

  it('draws the results up to the last finished month and the forecast on from there', () => {
    const chart = chartOf('d1', 'WEAK');
    expect(chart.dots.length).toBe(12);
    expect(chart.dots.filter((d) => d.ahead).length).toBe(3);
    expect(chart.today).toBeCloseTo((8.5 / 12) * 100);
    expect(chart.forecast.startsWith(`M${chart.today!.toFixed(2)}`)).toBeTrue();
    // 35 a month against 50: the target stands over the forecast
    expect(chart.tags.map((t) => t.kind)).toEqual(['target', 'forecast']);
    expect(chart.tags[0].y).toBeLessThan(chart.tags[1].y);
    // no label twice for a KPI that is counted
    const labels = chart.grid.map((g) => Math.round(g.value));
    expect(new Set(labels).size).toBe(labels.length);
  });

  it('keeps the two names apart and inside the plot when the lines end together', () => {
    const together = plan();
    together.kpis = [kpi('SAME', numbers(1200, 100)), kpi('NONE', { ...numbers(0, 0) })];
    for (const row of rowsOf(together, null, 0, clock)) {
      const ys = progressChart(row)!.tags.map((t) => t.y);
      expect(Math.abs(ys[0] - ys[1])).toBeGreaterThanOrEqual(9.99);
      expect(Math.max(...ys)).toBeLessThanOrEqual(100);
    }
  });

  it('has neither a forecast nor a break once the period is over', () => {
    const chart = chartOf(null, 'KPI_CHURN', 1);
    expect(chart.dots.length).toBe(3);
    expect([chart.forecast, chart.today]).toEqual(['', null]);
  });
});

describe('PlanProgressComponent', () => {
  let fixture: ComponentFixture<PlanProgressComponent>;
  let page: HTMLElement;
  let answer: Observable<PlanEmployee[]>;
  const text = (selector: string) => words(page.querySelector(selector));
  const all = (selector: string) => Array.from(page.querySelectorAll<HTMLElement>(selector));
  const click = (element: HTMLElement) => {
    element.click();
    fixture.detectChanges();
  };
  const show = (change: { plan?: YearPlan; today?: Date } = {}) => {
    fixture = TestBed.createComponent(PlanProgressComponent);
    fixture.componentRef.setInput('plan', change.plan ?? plan());
    fixture.componentRef.setInput('today', change.today ?? TODAY);
    fixture.detectChanges();
    page = fixture.nativeElement;
  };

  beforeEach(() => {
    answer = of([...EMPLOYEES]);
    TestBed.configureTestingModule({
      providers: [{ provide: TargetPlanService, useValue: { employees: () => answer } }],
    });
  });

  it('sets the branch apart from its departments, each with its KPIs and secondary targets', () => {
    show();
    expect(all('app-progress-units h2').map((x) => x.textContent)).toEqual(['Chi nhánh', 'Phòng']);
    const [branch, first, second, ...rest] = all('app-progress-units button').map(words);
    expect(rest).toEqual([]);
    expect(branch).toBe('Toàn chi nhánh 2/3 KPI dự báo đạt 1 gần đạt 1/1 chỉ tiêu phụ');
    expect(first).toBe('Phòng 1 1/2 KPI dự báo đạt 1 chưa đạt 1/1 chỉ tiêu phụ');
    expect(second).toContain('Chưa giao chỉ tiêu phụ');
  });

  it('opens on the KPI that is worst off: speed, what is needed and what each department brings', () => {
    show();
    expect(text('app-progress-quote h2')).toBe('Mở thẻ');
    expect(text('app-progress-quote .main')).toBe('Dự báo cuối năm 1.104 ▼ −96 Tỷ lệ đạt 92%');
    expect(text('app-progress-figures')).toContain('Tốc độ 3 tháng gần nhất 92 / tháng');
    expect(text('app-progress-figures')).toContain(
      'Cần đạt 124 / tháng Gấp 1,3 lần tốc độ hiện tại',
    );
    // 57 and 35 of 92 a month; the largest part first
    expect(all('app-progress-quote tbody tr').map(words)).toEqual([
      'Phòng 2 62% 57 0% +84 114%',
      'Phòng 1 38% 35 0% −180 70%',
    ]);
  });

  it('keeps primary and secondary targets in tables of their own', () => {
    show();
    expect(
      all('app-progress-board h2, app-progress-secondary h2').map((x) => x.textContent),
    ).toEqual(['Chỉ tiêu chính', 'Chỉ tiêu phụ']);
    const primary = all('app-progress-board tbody tr').map(words);
    expect(primary[0]).toBe('Mở thẻ thẻ 1.200 828 92 0% 124 1.104 −96 92%');
    // an average has no speed and nothing that is still needed
    expect(primary[1]).toBe('Rời bỏ % 3,5 3,4 0% 3,4 −0,1 100%');
    expect(text('app-progress-board thead')).not.toContain('Chỉ tiêu phụ');
    // An: 450 of 300, so 60 of 60; Bình: 270 of 300 now and 360 in the end, so 40 of 40 are forecast
    expect(all('app-progress-secondary tr').map(words)).toEqual([
      'KPI Chỉ tiêu phụ Thực đạt Dự báo Tỷ lệ đạt',
      'Phòng 1',
      'Khách mới thẻ 100 60 100 100%',
      'An 60/60 Bình 0/40',
      'Phòng 2 Chưa giao',
      'Phòng trống Chưa giao',
    ]);
  });

  it('lists the KPIs best to worst in the chart and worst to best in the table', () => {
    show();
    expect(all('app-progress-impact button small').map((x) => x.textContent)).toEqual([
      'GOOD',
      'KH rời bỏ',
      'WEAK',
    ]);
    expect(all('app-progress-board tbody th button').map((x) => x.textContent!.trim())).toEqual([
      'Mở thẻ',
      'Rời bỏ',
      'Khách mới',
    ]);
  });

  it('follows the KPI picked in the chart or in the table', () => {
    show();
    click(all('app-progress-impact button')[0]);
    expect(text('app-progress-quote h2')).toBe('Khách mới');
    expect(text('app-progress-board tr.on th button')).toBe('Khách mới');
    expect(text('app-progress-figures')).toContain('Cần đạt Đã đạt');
    click(all('app-progress-board tbody tr')[1]);
    expect(text('app-progress-quote h2')).toBe('Rời bỏ');
    expect(text('app-progress-figures')).toContain('Bình quân 3 tháng gần nhất 3,4');
  });

  it('shows a department with the months of a KPI and what each employee brings', () => {
    show();
    click(all('app-progress-units button')[1]);
    expect(page.querySelector('app-progress-impact')).toBeNull();
    expect(text('app-progress-board thead')).toBe('KPI Chỉ tiêu Thực đạt Dự báo Tỷ lệ đạt');
    expect(text('app-progress-detail h2')).toBe('Mở thẻ');
    const [head, target, actual, gap, rate] = all('app-progress-detail tr').map(words);
    expect(head).toContain('Tháng 12 Cả năm');
    expect(target).toBe(`Chỉ tiêu ${'50 '.repeat(12)}600`);
    expect(actual).toBe(`Thực đạt / Dự báo ${'35 '.repeat(12)}420`);
    expect(gap).toBe(`Chênh lệch ${'−15 '.repeat(12)}−180`);
    expect(rate).toBe(`Tỷ lệ đạt ${'70% '.repeat(12)}70%`);
    expect(all('.legend li').map((x) => x.textContent)).toEqual(['Chỉ tiêu', 'Thực đạt', 'Dự báo']);
    expect(all('.tag').map((x) => x.textContent!.trim())).toEqual(['Chỉ tiêu', 'Dự báo']);
    expect(text('app-progress-shares h3')).toBe('Đóng góp theo nhân viên');
    expect(all('app-progress-shares tbody tr').map(words)).toEqual([
      'An 300 225 71,4% 25 0% 25 0 100%',
      'Bình 300 90 28,6% 10 0% 70 −180 40%',
    ]);
    expect(all('app-progress-shares .body > svg path').length).toBe(2);
    // its own secondary targets, without a line for the department
    expect(all('app-progress-secondary tbody tr').length).toBe(2);
    click(page.querySelector<HTMLElement>('app-progress-secondary .name button')!);
    expect(text('app-progress-detail h2')).toBe('Khách mới');
  });

  it('opens a department from the box of a KPI and from the secondary targets', () => {
    show();
    click(all('app-progress-quote .view')[0]);
    expect(text('app-progress-units button.on .name')).toBe('Phòng 2');
    expect(text('app-progress-detail h2')).toBe('Mở thẻ');
    // nobody there has numbers for this KPI
    expect(page.querySelector('app-progress-shares')).toBeNull();
    click(all('app-progress-units button')[0]);
    click(page.querySelector<HTMLElement>('app-progress-secondary .name button')!);
    expect(text('app-progress-units button.on .name')).toBe('Phòng 1');
    expect(text('app-progress-detail h2')).toBe('Khách mới');
  });

  it('opens one KPI of the branch in full and goes back', () => {
    show();
    click(page.querySelector<HTMLElement>('app-progress-quote .open')!);
    expect(page.querySelector('app-progress-impact')).toBeNull();
    expect(page.querySelector('app-progress-secondary')).toBeNull();
    expect(text('app-progress-shares h3')).toBe('Đóng góp theo phòng');
    expect(all('app-progress-shares tbody tr').length).toBe(2);
    click(page.querySelector<HTMLElement>('.back')!);
    expect(page.querySelector('app-progress-impact')).not.toBeNull();
  });

  it('changes to a quarter, with its result once it is over', () => {
    show();
    click(all('.segments button')[1]);
    expect(text('app-progress-quote .main')).toBe('Kết quả quý 1 276 ▼ −24 Tỷ lệ đạt 92%');
    expect(text('app-progress-figures')).not.toContain('Tốc độ');
    expect(text('app-progress-board thead')).toBe('KPI Chỉ tiêu Thực đạt Chênh lệch Tỷ lệ đạt');
    expect(text('app-progress-secondary thead')).toBe('KPI Chỉ tiêu phụ Thực đạt Tỷ lệ đạt');
    expect(text('app-progress-impact h2')).toBe('Tỷ lệ đạt theo KPI');
    expect(text('app-progress-units button')).toContain('2/3 KPI đạt chỉ tiêu');
    click(page.querySelector<HTMLElement>('app-progress-quote .open')!);
    expect(all('app-progress-detail tbody th').map(words)).toContain('Thực đạt');
    expect(all('.tag').map((x) => x.textContent!.trim())).toEqual(['Chỉ tiêu', 'Thực đạt']);
    click(all('.segments button')[4]);
    expect(text('app-progress-figures .main')).toContain('Dự báo cuối quý 4');
    // nobody has brought anything to a quarter that has not started
    expect(text('app-progress-shares tbody')).toContain('—');
    expect(page.querySelector('app-progress-shares .body > svg')).toBeNull();
  });

  it('compares the departments of an average without parts of a whole', () => {
    const average = plan();
    average.kpis = [
      kpi('CSAT', {
        name: 'Hài lòng',
        unit: '%',
        aggregationType: 'AVG',
        ...numbers(90, 80, true),
        departments: [
          { ...cell('d1', 0, 0), ...numbers(90, 80, true) },
          { ...cell('d2', 0, 0), ...numbers(90, 85, true) },
        ],
      }),
    ];
    show({ plan: average });
    click(page.querySelector<HTMLElement>('app-progress-quote .open')!);
    expect(text('app-progress-shares h3')).toBe('Theo phòng');
    expect(text('app-progress-shares thead')).toBe(
      'Phòng Chỉ tiêu Thực đạt Tốc độ Chênh lệch Tỷ lệ đạt',
    );
  });

  it('says so while the employees load and lets a failure be tried again', () => {
    const waiting = new Subject<PlanEmployee[]>();
    answer = waiting;
    show();
    expect(text('app-progress-secondary [role=status]')).toBe('Đang tải…');
    expect(text('app-progress-units button')).not.toContain('chỉ tiêu phụ');
    answer = throwError(() => new Error('down'));
    waiting.error(new Error('down'));
    fixture.detectChanges();
    expect(text('app-progress-secondary [role=alert]')).toContain(
      'Không tải được số liệu nhân viên.',
    );
    // the primary targets do not depend on it
    expect(all('app-progress-board tbody tr').length).toBe(3);
    answer = of([]);
    click(page.querySelector<HTMLElement>('app-progress-secondary .retry')!);
    expect(text('app-progress-secondary p')).toBe('Chưa giao chỉ tiêu phụ');
  });

  it('keeps the numbers of the plan and says so while there is no result', () => {
    show({ today: new Date(2025, 11, 1) });
    expect(text('.none')).toContain('Chưa có thực đạt');
    expect(text('app-progress-units button')).toBe('Toàn chi nhánh 3 KPI 1 chỉ tiêu phụ');
    expect(page.querySelector('app-progress-impact')).toBeNull();
    expect(all('app-progress-board tbody tr').length).toBe(3);
  });

  it('is written in English too', () => {
    show();
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(text('app-progress-impact h2')).toBe('Forecast achievement rate by KPI');
    expect(text('app-progress-board h2')).toBe('Primary targets');
    expect(text('app-progress-secondary h2')).toBe('Secondary targets');
    TestBed.inject(I18nService).setLanguage('vi');
  });
});
