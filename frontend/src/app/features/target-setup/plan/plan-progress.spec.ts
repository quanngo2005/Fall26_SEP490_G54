import { ComponentFixture, TestBed } from '@angular/core/testing';
import {
  PlanHistory,
  PlanMonthInput,
  PlanPeriod,
  PlanValue,
  YearPlan,
} from '../../../core/target-plan.models';
import { PlanMonthsModalComponent } from './plan-months-modal.component';
import { PlanProgressComponent, progressPct, valueAt } from './plan-progress.component';

const v = (value: number | null): PlanValue => ({ value, source: null });
const months = (values: (number | null)[]): PlanValue[] => values.map(v);
const twelve = (fill: number | null): (number | null)[] => Array.from({ length: 12 }, () => fill);

function history(year: number, monthly: number | null): PlanHistory {
  const actualMonths = twelve(monthly);
  return {
    year,
    target: 1200,
    actual: monthly === null ? null : monthly * 12,
    actualQuarters: [0, 1, 2, 3].map(() => (monthly === null ? null : monthly * 3)),
    targetQuarters: [300, 300, 300, 300],
    actualMonths,
    targetMonths: twelve(100),
  };
}

function period(type: PlanPeriod['type'], index: number, locked = false): PlanPeriod {
  return {
    id: `${type}-${index}`,
    code: `${type}-${index}`,
    type,
    index,
    startDate: '2026-01-01',
    endDate: '2026-12-31',
    status: locked ? 'LOCKED' : 'OPEN',
    state: locked ? 'ENDED' : 'CURRENT',
    locked,
  };
}

function plan(): YearPlan {
  return {
    branchId: 'b',
    branchCode: 'CN',
    year: 2026,
    hasYearPeriod: true,
    status: 'ACTIVE',
    historyYears: [2024, 2025],
    departments: [{ id: 'd1', code: 'D1', name: 'Phòng 1' }],
    catalog: [],
    periods: [
      period('YEAR', 1),
      period('QUARTER', 1, true),
      period('QUARTER', 2),
      period('QUARTER', 3),
      period('QUARTER', 4),
      ...Array.from({ length: 12 }, (_, i) => period('MONTH', i + 1, i < 3)),
    ],
    versions: [
      {
        id: 'v1',
        number: 1,
        name: 'Ban hành 2026',
        status: 'APPLIED',
        reason: null,
        appliedAt: '2026-01-05T02:00:00Z',
        appliedByName: 'BM',
      },
    ],
    kpis: [
      {
        kpiId: 'k',
        code: 'MO_THE',
        name: 'Mở thẻ',
        unit: 'thẻ',
        aggregationType: 'SUM',
        direction: 'HIGHER_BETTER',
        groupCode: 'G',
        groupName: 'Kinh doanh',
        branchYearId: 'by',
        status: 'ACTIVE',
        year: v(1200),
        quarters: [v(300), v(300), v(300), v(300)],
        months: months(twelve(100)),
        history: [history(2024, 80), history(2025, 90)],
        progress: history(2026, 95),
        departments: [
          {
            departmentId: 'd1',
            eligible: true,
            headcount: 3,
            deptYearId: 'dy',
            year: v(1200),
            quarters: [v(300), v(300), v(300), v(300)],
            months: months([60, 70, 70, ...twelve(100).slice(3)]),
            history: [history(2025, 90)],
            progress: null,
          },
        ],
      },
    ],
  };
}

describe('plan progress helpers', () => {
  it('reads the year, a quarter and a month of a history record', () => {
    const h = history(2026, 95);
    expect(valueAt(h, { type: 'YEAR', index: 1, period: null })).toEqual({
      target: 1200,
      actual: 1140,
    });
    expect(valueAt(h, { type: 'QUARTER', index: 2, period: null })).toEqual({
      target: 300,
      actual: 285,
    });
    expect(valueAt(h, { type: 'MONTH', index: 12, period: null })).toEqual({
      target: 100,
      actual: 95,
    });
    expect(valueAt(null, { type: 'YEAR', index: 1, period: null })).toEqual({
      target: null,
      actual: null,
    });
  });

  it('gives a percent only with a positive target and an actual', () => {
    expect(progressPct(200, 150)).toBe(75);
    expect(progressPct(0, 150)).toBeNull();
    expect(progressPct(200, null)).toBeNull();
  });
});

describe('PlanProgressComponent', () => {
  let fixture: ComponentFixture<PlanProgressComponent>;
  const text = () => fixture.nativeElement.textContent as string;

  beforeEach(() => {
    fixture = TestBed.createComponent(PlanProgressComponent);
    fixture.componentRef.setInput('plan', plan());
    fixture.detectChanges();
  });

  it('shows the version in effect, the year and its quarters with last year', () => {
    expect(text()).toContain('Phiên bản #1 – Ban hành 2026');
    const headers = Array.from(fixture.nativeElement.querySelectorAll('thead th')) as HTMLElement[];
    expect(headers.length).toBe(6);
    expect(text()).toContain('95%');
    expect(text()).toContain('2025:');
    expect(fixture.nativeElement.querySelector('.lock')).not.toBeNull();
  });

  it('drills into a quarter and back to the year', () => {
    const quarter = fixture.nativeElement.querySelector('thead th button') as HTMLButtonElement;
    quarter.click();
    fixture.detectChanges();
    expect(text()).toContain('Tháng 1');
    (fixture.nativeElement.querySelector('.crumbs button') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(text()).not.toContain('Tháng 1');
  });

  it('adds the department rows and hides the comparison on demand', () => {
    const toggle = fixture.nativeElement.querySelector('input[type=checkbox]') as HTMLInputElement;
    toggle.checked = true;
    toggle.dispatchEvent(new Event('change'));
    const select = fixture.nativeElement.querySelector('select') as HTMLSelectElement;
    select.value = '0';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelectorAll('tr.dept').length).toBe(1);
    expect(text()).not.toContain('2025:');
  });
});

describe('PlanProgressComponent versions', () => {
  it('creates a new version with the typed name', () => {
    const fixture = TestBed.createComponent(PlanProgressComponent);
    fixture.componentRef.setInput('plan', plan());
    let name = '';
    fixture.componentInstance.createVersion.subscribe((n) => (name = n));
    fixture.detectChanges();
    const input = fixture.nativeElement.querySelector('.controls input.input') as HTMLInputElement;
    input.value = 'Giảm T12';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('.controls .button-primary') as HTMLButtonElement).click();
    expect(name).toBe('Giảm T12');
  });

  it('opens the version still being made instead of creating one', () => {
    const withDraft = plan();
    withDraft.versions = [
      {
        id: 'v2',
        number: 2,
        name: 'V2',
        status: 'DRAFT',
        reason: null,
        appliedAt: null,
        appliedByName: null,
      },
      ...(withDraft.versions ?? []),
    ];
    const fixture = TestBed.createComponent(PlanProgressComponent);
    fixture.componentRef.setInput('plan', withDraft);
    let opened = '';
    fixture.componentInstance.openVersion.subscribe((id) => (opened = id));
    fixture.detectChanges();
    const open = fixture.nativeElement.querySelector(
      '.controls .button-primary',
    ) as HTMLButtonElement;
    expect(open.textContent).toContain('Mở phiên bản #2');
    open.click();
    expect(opened).toBe('v2');
  });
});

describe('PlanMonthsModalComponent', () => {
  let fixture: ComponentFixture<PlanMonthsModalComponent>;
  let saved: PlanMonthInput[] | null;

  beforeEach(() => {
    saved = null;
    fixture = TestBed.createComponent(PlanMonthsModalComponent);
    const draft = plan();
    draft.status = 'DRAFT';
    fixture.componentRef.setInput('plan', draft);
    fixture.componentInstance.saved.subscribe((rows) => (saved = rows));
    fixture.detectChanges();
  });

  it('shows the department months of the quarter with last year as a hint', () => {
    const inputs = fixture.nativeElement.querySelectorAll(
      'td input',
    ) as NodeListOf<HTMLInputElement>;
    expect(Array.from(inputs).map((i) => i.value)).toEqual(['60', '70', '70']);
    expect(fixture.nativeElement.textContent).toContain('TT năm ngoái: 90');
  });

  it('emits only the rows that changed, for the picked quarter', () => {
    const quarter = fixture.nativeElement.querySelectorAll('select')[1] as HTMLSelectElement;
    quarter.value = '4';
    quarter.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    const first = fixture.nativeElement.querySelector('td input') as HTMLInputElement;
    first.value = '120';
    first.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('td.off')).not.toBeNull();

    (
      fixture.nativeElement.querySelector('.modal-footer .button-primary') as HTMLButtonElement
    ).click();

    expect(saved).toEqual([
      { kpiId: 'k', departmentId: 'd1', quarter: 4, months: [120, 100, 100] },
    ]);
  });
});
