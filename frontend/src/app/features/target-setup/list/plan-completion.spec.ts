import { ComponentFixture, TestBed } from '@angular/core/testing';
import { NEVER, of, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { PlanCompletion } from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { ringPaths, smoothPath } from './completion-chart';
import { PlanCompletionComponent } from './plan-completion.component';

const completion: PlanCompletion = {
  year: 2026,
  quarter: null,
  startedMonths: 4,
  kpiCount: 26,
  met: 14,
  near: 11,
  low: 0,
  noData: 1,
  groups: [
    {
      name: 'Kinh doanh',
      kpiCount: 20,
      percent: 98.3,
      lowest: { code: 'EB', name: 'Kích hoạt eBanking', percent: 95.6 },
    },
    { name: 'Tuân thủ', kpiCount: 3, percent: 100, lowest: null },
    { name: 'Dịch vụ', kpiCount: 3, percent: null, lowest: null },
  ],
  trend: { kpiCount: 15, actual: [10, 20, 30, 40], plan: [22, 46, 71, 100] },
};
const firstQuarter: PlanCompletion = {
  ...completion,
  quarter: 1,
  met: 11,
  near: 14,
  trend: { kpiCount: 15, actual: [45, 77.3, 98.2], plan: [30, 60, 100] },
};

describe('PlanCompletionComponent', () => {
  let api: jasmine.SpyObj<TargetPlanService>;
  let fixture: ComponentFixture<PlanCompletionComponent>;
  let host: HTMLElement;

  function create(): void {
    fixture = TestBed.createComponent(PlanCompletionComponent);
    fixture.componentRef.setInput('unitId', 'd1');
    fixture.componentRef.setInput('year', 2026);
    fixture.detectChanges();
    host = fixture.nativeElement as HTMLElement;
  }

  const openPeriods = (): HTMLElement[] => {
    (host.querySelector('.ui-select-trigger') as HTMLButtonElement).click();
    fixture.detectChanges();
    return Array.from(host.querySelectorAll<HTMLElement>('.ui-select-option'));
  };
  const pick = (index: number): void => {
    openPeriods()[index].click();
    fixture.detectChanges();
  };
  const chart = (): SVGElement => host.querySelector('.chart') as SVGElement;
  const press = (key: string): void => {
    chart().dispatchEvent(new KeyboardEvent('keydown', { key }));
    fixture.detectChanges();
  };

  beforeEach(() => {
    api = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', ['completion']);
    api.completion.and.returnValue(of(completion));
    TestBed.configureTestingModule({
      providers: [{ provide: TargetPlanService, useValue: api }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('shows the results that exist, the running total and the groups', () => {
    create();

    expect(api.completion).toHaveBeenCalledOnceWith('d1', 2026, null);
    expect(host.querySelector('.ring-value')?.textContent).toBe('14/26');
    const legend = Array.from(host.querySelectorAll('.ring li')).map((li) => li.textContent);
    expect(legend.length).toBe(3);
    expect(legend.join()).not.toContain('Chưa đạt');
    expect(host.querySelector('.big')?.textContent).toContain('40%');
    expect(host.querySelector('.big')?.textContent).toContain('Còn thiếu 60%');
    const groups = Array.from(host.querySelectorAll('.group')).map((g) => g.textContent);
    expect(groups[0]).toContain('98,3%');
    expect(groups[0]).toContain('Thấp nhất: Kích hoạt eBanking');
    expect(groups[1]).toContain('Tất cả KPI đều đạt');
    expect(groups[2]).toContain('Chưa có số');
  });

  it('marks a month with the arrow keys, with the plan at a quarter end only', () => {
    create();
    expect(host.querySelector('.tip')).toBeNull();

    press('ArrowLeft');
    expect(host.querySelector('.tip')?.textContent).toContain('Tháng 4');
    expect(host.querySelector('.tip')?.textContent).not.toContain('Kế hoạch');

    press('ArrowLeft');
    expect(host.querySelector('.tip')?.textContent).toContain('Tháng 3');
    expect(host.querySelector('.tip')?.textContent).toContain('22%');

    press('ArrowRight');
    press('ArrowRight');
    expect(host.querySelector('.tip')?.textContent).toContain('Tháng 4');
  });

  it('follows the pointer and stops at the last month with results', () => {
    create();
    const box = chart().getBoundingClientRect();
    const move = (share: number): void => {
      chart().dispatchEvent(
        new PointerEvent('pointermove', { clientX: box.left + box.width * share }),
      );
      fixture.detectChanges();
    };

    move(0.01);
    expect(host.querySelector('.tip')?.textContent).toContain('Tháng 1');
    move(0.99);
    expect(host.querySelector('.tip')?.textContent).toContain('Tháng 4');
    chart().dispatchEvent(new PointerEvent('pointerleave'));
    fixture.detectChanges();
    expect(host.querySelector('.tip')).toBeNull();
  });

  it('offers the year and its quarters, without the ones that have not started', () => {
    create();
    expect(host.querySelector('.ui-select-trigger')?.textContent).toContain('Cả năm');

    const options = openPeriods();
    expect(options.length).toBe(5);
    expect(options[1].textContent).toContain('Quý 1');
    expect(options[1].textContent).toContain('Tháng 1 – 3');
    expect(options.map((o) => o.classList.contains('is-disabled'))).toEqual([
      false,
      false,
      false,
      true,
      true,
    ]);
  });

  it('shows the picked quarter in all three parts, and the year again', () => {
    create();
    api.completion.and.returnValue(of(firstQuarter));
    pick(1);

    expect(api.completion).toHaveBeenCalledWith('d1', 2026, 1);
    expect(host.querySelector('.ring-value')?.textContent).toBe('11/26');
    const titles = Array.from(host.querySelectorAll('section h3')).map((h) =>
      h.textContent?.trim(),
    );
    expect(titles).toEqual([
      'KPI đạt chỉ tiêu quý 1',
      'Lũy kế thực hiện so với chỉ tiêu quý 1',
      'Theo nhóm KPI · quý 1',
    ]);
    expect(host.querySelector('.legend')?.textContent).toContain('Kế hoạch theo tháng');
    expect(host.querySelector('.big')?.textContent).toContain('98,2%');
    const months = Array.from(host.querySelectorAll('.x-label')).map((m) => m.textContent?.trim());
    expect(months).toEqual(['T1', 'T2', 'T3']);
    expect(host.querySelectorAll('.point-label').length).toBe(2);

    api.completion.and.returnValue(of(completion));
    pick(0);
    expect(api.completion.calls.mostRecent().args).toEqual(['d1', 2026, null]);
    expect(host.querySelectorAll('.x-label').length).toBe(12);
    expect(host.querySelector('.point-label')).toBeNull();
  });

  it('names the months of a later quarter by their place in the year', () => {
    api.completion.and.returnValue(
      of({
        ...firstQuarter,
        quarter: 2,
        trend: { kpiCount: 15, actual: [40], plan: [30, 60, 100] },
      }),
    );
    create();

    press('ArrowLeft');
    expect(host.querySelector('.tip-title')?.textContent).toContain('Tháng 4');
    expect(host.querySelector('.tip')?.textContent).toContain('30%');
  });

  it('keeps the numbers and titles on screen until the picked quarter has arrived', () => {
    create();
    api.completion.and.returnValue(NEVER);
    pick(1);

    expect(host.querySelector('.ring-value')?.textContent).toBe('14/26');
    expect(host.querySelector('.results h3')?.textContent).toBe('KPI đạt chỉ tiêu');
  });

  it('keeps the period after a failure, for the retry and for another pick', () => {
    create();
    api.completion.and.returnValue(throwError(() => new Error('down')));
    pick(1);
    expect(host.querySelector('[role=alert]')).not.toBeNull();
    expect(host.querySelector('.ui-select-trigger')?.textContent).toContain('Quý 1');

    api.completion.and.returnValue(of(firstQuarter));
    (host.querySelector('[role=alert] button') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(api.completion.calls.mostRecent().args).toEqual(['d1', 2026, 1]);
    expect(host.querySelector('.ring-value')?.textContent).toBe('11/26');
  });

  it('says so when nothing is published or nothing adds up', () => {
    api.completion.and.returnValue(of({ ...completion, kpiCount: 0 }));
    create();
    expect(host.textContent).toContain('Năm này chưa có KPI đã phát hành.');

    api.completion.and.returnValue(
      of({ ...completion, trend: { kpiCount: 0, actual: [], plan: [] } }),
    );
    create();
    expect(host.querySelector('.chart')).toBeNull();
    expect(host.textContent).toContain('Chưa có thực đạt để cộng dồn.');
  });

  it('offers to retry after a failure', () => {
    api.completion.and.returnValues(
      throwError(() => new Error('down')),
      of(completion),
    );
    create();
    expect(host.querySelector('[role=alert]')).not.toBeNull();

    (host.querySelector('button') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(host.querySelector('.ring-value')?.textContent).toBe('14/26');
  });
});

describe('completion chart geometry', () => {
  it('draws nothing for a zero and two circles for a single value', () => {
    const paths = ringPaths([5, 0]);
    expect(paths[0].match(/M/g)?.length).toBe(2);
    expect(paths[1]).toBe('');
    expect(ringPaths([1, 3])[1]).toContain('0 1 1');
  });

  it('draws two equal halves the short way round', () => {
    for (const path of ringPaths([13, 13])) {
      expect(path).toContain('A84 84 0 0 1');
      expect(path).toContain('A65 65 0 0 0');
    }
  });

  it('keeps a flat stretch flat', () => {
    expect(
      smoothPath([
        { x: 0, y: 10 },
        { x: 3, y: 10 },
        { x: 6, y: 4 },
      ]),
    ).toContain('C1 10 2 10 3 10');
    expect(smoothPath([{ x: 0, y: 0 }])).toBe('');
  });
});
