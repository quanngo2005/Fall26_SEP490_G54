import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PlanKpi } from '../../../../core/target-plan.models';
import { Clock, forecast, ForecastRow, Scope } from './plan-forecast';
import { ProgressBoardComponent } from './progress-board.component';
import { ProgressDetailComponent } from './progress-detail.component';
import { ProgressFiguresComponent } from './progress-figures.component';
import { ProgressImpactComponent } from './progress-impact.component';
import { SecondaryLine, Share, sharesOf } from './progress-people';
import { ProgressQuoteComponent } from './progress-quote.component';
import { OpenedUnit, ProgressSecondaryComponent } from './progress-secondary.component';
import { ProgressSharesComponent } from './progress-shares.component';
import { ProgressUnitsComponent } from './progress-units.component';

const END_OF_SEPTEMBER: Clock = { done: 9, share: 0 };

/** Every month asks for `plan`; `actual` is the result of January, February … */
function row(
  id: string,
  plan: number,
  actual: readonly number[],
  change: Partial<PlanKpi> = {},
  scope: Scope = 0,
  clock = END_OF_SEPTEMBER,
): ForecastRow {
  const adds = (change.aggregationType ?? 'SUM') === 'SUM';
  const total = (values: readonly number[]) => {
    const all = values.reduce((sum, v) => sum + v, 0);
    return values.length ? (adds ? all : all / values.length) : null;
  };
  const value = (v: number) => ({ value: v, source: null });
  const kpi = {
    kpiId: id,
    code: id,
    name: `KPI ${id}`,
    unit: 'thẻ',
    aggregationType: 'SUM',
    direction: 'HIGHER_BETTER',
    ...change,
    year: value(adds ? plan * 12 : plan),
    quarters: [1, 2, 3, 4].map(() => value(adds ? plan * 3 : plan)),
    months: Array.from({ length: 12 }, () => value(plan)),
    progress: {
      year: 2026,
      target: null,
      actual: total(actual),
      actualQuarters: [0, 1, 2, 3].map((q) => total(actual.slice(q * 3, q * 3 + 3))),
      targetQuarters: [],
      actualMonths: Array.from({ length: 12 }, (_, i) => actual[i] ?? null),
    },
  } as unknown as PlanKpi;
  return { kpi, forecast: forecast(kpi, kpi, 2026, scope, clock) };
}
const months = (first: number, then: number, last = then) => [
  ...[first, first, first],
  ...[then, then, then],
  ...[last, last, last],
];
const LOWER = { unit: '%', aggregationType: 'AVG', direction: 'LOWER_BETTER' } as const;

/** Text of an element with one space between its parts. */
const words = (element: Element | null | undefined) =>
  (element as HTMLElement | null)?.innerText.replace(/\s+/g, ' ').trim() ?? '';

function render<T>(type: Type<T>, inputs: Record<string, unknown>) {
  const fixture: ComponentFixture<T> = TestBed.createComponent(type);
  Object.entries(inputs).forEach(([name, value]) => fixture.componentRef.setInput(name, value));
  fixture.detectChanges();
  const page = fixture.nativeElement as HTMLElement;
  return {
    fixture,
    component: fixture.componentInstance,
    page,
    all: (selector: string) => Array.from(page.querySelectorAll<HTMLElement>(selector)),
    text: (selector: string) => words(page.querySelector(selector)),
  };
}

describe('ProgressFiguresComponent', () => {
  const figures = (r: ForecastRow, scope: Scope = 0) =>
    words(render(ProgressFiguresComponent, { row: r, scope }).page);

  it('says how many times faster a KPI has to go, and when it is fast enough', () => {
    // 720 of 1.200 done, 80 a month: 480 are left for 3 months
    expect(figures(row('a', 100, months(80, 80)))).toContain('Gấp 2 lần tốc độ hiện tại');
    expect(figures(row('b', 100, months(80, 100, 150)))).toContain('Đủ để đạt chỉ tiêu');
    expect(figures(row('c', 100, months(150, 150)))).toContain('Cần đạt Đã đạt');
  });

  it('calls a rise good or bad in the direction of the KPI', () => {
    const more = render(ProgressFiguresComponent, {
      row: row('a', 100, months(80, 80, 88)),
      scope: 0,
    });
    expect(more.text('.trend.good')).toBe('▲ 10%');
    const churn = render(ProgressFiguresComponent, {
      row: row('b', 3, months(3, 3, 3.3), LOWER),
      scope: 0,
    });
    expect(churn.text('.trend.bad')).toBe('▲ 10%');
    // an average has a mean of 3 months, no speed and nothing that is still needed
    expect(words(churn.page)).toContain('Bình quân 3 tháng gần nhất');
    expect(words(churn.page)).not.toContain('Cần đạt');
  });

  it('leaves the target beside the result once the period is over', () => {
    const text = figures(row('a', 100, months(80, 80), {}, 1), 1);
    expect(text).toContain('Kết quả quý 1 240');
    expect(text).toContain('Chỉ tiêu 300');
    expect(text).not.toContain('Thực đạt');
  });
});

describe('ProgressBoardComponent', () => {
  const rows = [row('weak', 100, months(80, 80)), row('done', 100, months(150, 150))];

  it('shows the speed and what is needed, and drops both beside a detail', () => {
    const wide = render(ProgressBoardComponent, { rows });
    expect(wide.text('thead')).toBe(
      'KPI Chỉ tiêu Thực đạt Tốc độ Cần đạt/tháng Dự báo Chênh lệch Tỷ lệ đạt',
    );
    expect(wide.all('td.good').map(words)).toEqual(['Đã đạt']);
    const narrow = render(ProgressBoardComponent, { rows, compact: true });
    expect(narrow.text('thead')).toBe('KPI Chỉ tiêu Thực đạt Dự báo Tỷ lệ đạt');
  });

  it('picks a KPI by its line and marks it', () => {
    const board = render(ProgressBoardComponent, { rows, selected: 'weak' });
    const picked: (string | null)[] = [];
    board.component.selected.subscribe((id) => picked.push(id));
    board.all('tbody tr')[1].click();
    board.fixture.detectChanges();
    expect(picked).toEqual(['done']);
    expect(board.all('tr.on').length).toBe(1);
    expect(board.all('.name button')[1].getAttribute('aria-pressed')).toBe('true');
  });
});

describe('ProgressImpactComponent', () => {
  it('cuts a column that is too tall, writes its rate in full numbers and picks it', () => {
    const chart = render(ProgressImpactComponent, {
      rows: [row('weak', 100, months(80, 80)), row('high', 100, months(150, 150))],
    });
    expect(chart.all('.columns b').map(words)).toEqual(['150', '80']);
    expect(chart.all('i.cut').length).toBe(1);
    const picked: (string | null)[] = [];
    chart.component.selected.subscribe((id) => picked.push(id));
    chart.all('.columns button')[1].click();
    expect(picked).toEqual(['weak']);
  });
});

describe('ProgressSecondaryComponent', () => {
  const departments = [
    { id: 'd1', name: 'Phòng 1' },
    { id: 'd2', name: 'Phòng 2' },
  ];
  const line: SecondaryLine = {
    kpi: row('cards', 100, months(80, 80)).kpi,
    departmentId: 'd1',
    target: 30,
    done: 9,
    expected: 24,
    percent: 80,
    level: 'far',
    people: [
      { id: 'an', name: 'An', target: 15, done: 6 },
      { id: 'binh', name: 'Bình', target: 15, done: 3 },
    ],
  };

  it('opens a department by its eye and a KPI by its name', () => {
    const table = render(ProgressSecondaryComponent, { lines: [line], departments });
    const opened: OpenedUnit[] = [];
    table.component.opened.subscribe((unit) => opened.push(unit));
    table.all('.unit .view')[1].click();
    table.all('.name button')[0].click();
    expect(opened).toEqual([
      { departmentId: 'd2', kpiId: null },
      { departmentId: 'd1', kpiId: 'cards' },
    ]);
    expect(table.all('.people span').map(words)).toEqual(['An 6/15', 'Bình 3/15']);
  });

  it('has no line for the department when there is only one, and no forecast when it is over', () => {
    const table = render(ProgressSecondaryComponent, {
      lines: [line],
      departments: departments.slice(0, 1),
      over: true,
    });
    expect(table.all('.unit').length).toBe(0);
    expect(table.text('thead')).toBe('KPI Chỉ tiêu phụ Thực đạt Tỷ lệ đạt');
  });

  it('asks to be loaded again after a failure', () => {
    const table = render(ProgressSecondaryComponent, { lines: null, departments, failed: true });
    let retried = 0;
    table.component.retried.subscribe(() => retried++);
    table.all('.retry')[0].click();
    expect(retried).toBe(1);
  });
});

describe('ProgressSharesComponent', () => {
  const kpi = row('casa', 100, months(80, 80)).kpi;
  const shares = (count: number): Share[] =>
    sharesOf(
      Array.from({ length: count }, (_, i) => ({
        id: `e${i}`,
        name: `Nhân viên ${i}`,
        forecast: row('casa', 10, months(20 - i, 20 - i)).forecast,
      })),
    );

  it('gives the largest part the strongest colour and everybody after the fourth the same one', () => {
    const block = render(ProgressSharesComponent, { kpi, shares: shares(7), people: true });
    expect(block.text('h3')).toBe('Đóng góp theo nhân viên');
    expect(block.all('th i').map((i) => i.dataset['part'])).toEqual([
      ...['1', '2', '3', '4'],
      ...['5', '5', '5'],
    ]);
    expect(block.all('.body > svg path').length).toBe(7);
    expect(block.all('.view').length).toBe(0);
  });

  it('is a short table that opens a department in the box of a KPI', () => {
    const block = render(ProgressSharesComponent, {
      kpi,
      shares: shares(2),
      compact: true,
      openable: true,
    });
    expect(block.page.querySelector('h3, .body > svg')).toBeNull();
    expect(block.text('thead')).toBe('Phòng Đóng góp Tốc độ Chênh lệch Tỷ lệ đạt');
    const opened: string[] = [];
    block.component.opened.subscribe((id) => opened.push(id));
    block.all('.view')[1].click();
    expect(opened).toEqual(['e1']);
  });
});

describe('ProgressQuoteComponent', () => {
  it('opens the KPI in full or one of its departments', () => {
    const r = row('casa', 100, months(80, 80));
    const box = render(ProgressQuoteComponent, {
      row: r,
      scope: 0,
      shares: sharesOf([{ id: 'd1', name: 'Phòng 1', forecast: r.forecast }]),
    });
    const events: string[] = [];
    box.component.opened.subscribe(() => events.push('open'));
    box.component.unitOpened.subscribe((id) => events.push(id));
    box.all('.open')[0].click();
    box.all('.view')[0].click();
    expect(events).toEqual(['open', 'd1']);
  });

  it('has no table for a KPI that no department has', () => {
    const box = render(ProgressQuoteComponent, {
      row: row('casa', 100, months(80, 80)),
      scope: 0,
      shares: [],
    });
    expect(box.page.querySelector('app-progress-shares')).toBeNull();
  });
});

describe('ProgressDetailComponent', () => {
  it('colours each month by its own result and draws the forecast from the last one', () => {
    const detail = render(ProgressDetailComponent, {
      row: row('casa', 100, months(100, 95, 80)),
      scope: 0,
    });
    const levels = detail.all('td[data-level]').map((td) => td.dataset['level']);
    expect(levels).toEqual([
      ...['met', 'met', 'met'],
      ...['short', 'short', 'short'],
      // July to September, the 3 months of the forecast and the year
      ...['far', 'far', 'far', 'far', 'far', 'far', 'far'],
    ]);
    expect(detail.all('td.later').length).toBe(4);
    expect(detail.text('.today')).toBe('Thực đạt');
    expect(detail.page.querySelector('.plot')?.getAttribute('aria-label')).toContain('KPI casa');
  });

  it('keeps the figures and leaves the chart out before the first result', () => {
    const detail = render(ProgressDetailComponent, {
      row: row('casa', 100, [], { ...LOWER }, 0, { done: 0, share: 0 }),
      scope: 0,
    });
    expect(detail.text('.hint')).toContain('càng thấp càng tốt');
    expect(detail.page.querySelector('.plot')).toBeNull();
  });
});

describe('ProgressUnitsComponent', () => {
  const rows = [row('weak', 100, months(80, 80)), row('high', 100, months(150, 150))];

  it('picks a department or the branch, and says nothing of secondary targets while they load', () => {
    const cards = render(ProgressUnitsComponent, {
      units: [
        { id: null, name: 'Toàn chi nhánh', rows, secondary: null },
        { id: 'd1', name: 'Phòng 1', rows, secondary: [] },
      ],
      selected: 'd1',
    });
    expect(cards.all('button').map(words)).toEqual([
      'Toàn chi nhánh 1/2 KPI dự báo đạt 1 chưa đạt',
      'Phòng 1 1/2 KPI dự báo đạt 1 chưa đạt Chưa giao chỉ tiêu phụ',
    ]);
    expect(cards.text('button.on .name')).toBe('Phòng 1');
    const picked: (string | null)[] = [];
    cards.component.picked.subscribe((id) => picked.push(id));
    cards.all('button').forEach((b) => b.click());
    expect(picked).toEqual([null, 'd1']);
  });
});
