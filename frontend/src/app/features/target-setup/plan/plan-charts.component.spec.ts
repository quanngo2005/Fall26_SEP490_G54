import { TestBed } from '@angular/core/testing';
import { I18nService } from '../../../core/i18n/i18n.service';
import { niceStep, PlanPeriodChartComponent } from './plan-charts.component';

type Series = (number | null)[];

describe('PlanPeriodChartComponent', () => {
  beforeEach(() => TestBed.inject(I18nService).setLanguage('vi'));

  function draw(inputs: { target: Series; actual: Series; plan: Series; planActual?: Series }) {
    const fixture = TestBed.createComponent(PlanPeriodChartComponent);
    fixture.componentRef.setInput('planYear', 2027);
    fixture.componentRef.setInput('heading', 'Mở thẻ theo quý');
    fixture.componentRef.setInput('format', (v: number) => `${v} thẻ`);
    Object.entries(inputs).forEach(([name, value]) => fixture.componentRef.setInput(name, value));
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  const texts = (root: HTMLElement, selector: string) =>
    [...root.querySelectorAll(selector)].map((e) => e.textContent?.trim());

  const quarters = {
    target: [20, 24, 26, 30, 25, 28, 30, 37],
    actual: [22, 23, 28, 31, 24, 30, null, 40],
    plan: [30, 33, null, null],
  };

  it('draws a target line continued by the dashed plan and an actual line', () => {
    const root = draw(quarters);
    const lines = [...root.querySelectorAll('polyline')];
    const points = (l: SVGPolylineElement) => l.getAttribute('points')!.split(' ').length;

    // target 8, plan (from the last target) 3, actual broken at the missing Q3/2026: 6 (Q4 alone has no line)
    expect(lines.map(points)).toEqual([8, 3, 6]);
    expect(lines.map((l) => l.hasAttribute('stroke-dasharray'))).toEqual([false, true, false]);
    expect(texts(root, 'text.value')).toEqual(['30', '33']);
    expect(texts(root, 'text.year')).toEqual(['2025', '2026', '2027']);
    expect(root.querySelector('figcaption')?.textContent).toContain('Chỉ tiêu 2027');
  });

  it('tells the target, the actual and the percent reached of a period', () => {
    const titles = texts(draw(quarters), 'circle title');

    expect(titles).toContain('Q4/2026 · Mục tiêu 37 thẻ · Thực đạt 40 thẻ · đạt 108%');
    expect(titles).toContain('Q3/2026 · Mục tiêu 30 thẻ');
  });

  it('continues the actual line into the plan year', () => {
    const root = draw({ ...quarters, planActual: [27, null, null, null] });

    expect(texts(root, 'circle title')).toContain(
      'Q1/2027 · Mục tiêu 30 thẻ · Thực đạt 27 thẻ · đạt 90%',
    );
  });

  it('names 12 months a year', () => {
    const root = draw({
      target: Array.from({ length: 24 }, () => 10),
      actual: Array.from({ length: 24 }, () => 11),
      plan: Array.from({ length: 12 }, () => 12),
    });
    const titles = texts(root, 'circle title');

    expect(titles).toContain('T12/2026 · Mục tiêu 10 thẻ · Thực đạt 11 thẻ · đạt 110%');
    expect(titles).toContain('T1/2027 · Mục tiêu 12 thẻ');
  });

  it('shows only the title line when there is no number', () => {
    const none: Series = [null, null, null, null];
    const root = draw({ target: [...none, ...none], actual: [...none, ...none], plan: none });

    expect(root.textContent).toContain('Mở thẻ theo quý');
    expect(root.querySelector('svg')).toBeNull();
    expect(root.querySelector('figcaption')).toBeNull();
  });

  it('uses round y-axis steps', () => {
    expect(niceStep(8.8 / 3)).toBe(5);
    expect(niceStep(2.2)).toBe(2.5);
    expect(niceStep(1700)).toBe(2000);
    expect(texts(draw(quarters), 'text.end')).toEqual(['0', '20', '40', '60']);
  });
});
