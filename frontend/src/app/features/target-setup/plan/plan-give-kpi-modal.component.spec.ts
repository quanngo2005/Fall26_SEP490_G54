import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { PlanDepartmentCell, PlanKpi, YearPlan } from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { PlanGiveKpiModalComponent } from './plan-give-kpi-modal.component';
import { TargetPlanStore } from './target-plan.store';

const none = { value: null, source: null };
const cell = (departmentId: string, given = false, eligible = true): PlanDepartmentCell => ({
  departmentId,
  eligible,
  headcount: 3,
  deptYearId: given ? `dy-${departmentId}` : null,
  year: none,
  quarters: [none, none, none, none],
  history: [],
});
const kpi = (
  kpiId: string,
  code: string,
  groupName: string,
  departments: PlanDepartmentCell[],
  aggregationType: PlanKpi['aggregationType'] = 'SUM',
): PlanKpi => ({
  kpiId,
  code,
  name: `Tên ${code}`,
  unit: 'thẻ',
  aggregationType,
  direction: 'HIGHER_BETTER',
  groupCode: groupName,
  groupName,
  branchYearId: `by-${kpiId}`,
  status: 'DRAFT',
  year: { value: 100, source: 'USER' },
  quarters: [none, none, none, none],
  history: [],
  departments,
});
const plan: YearPlan = {
  branchId: 'br1',
  branchCode: 'CN01',
  year: 2027,
  hasYearPeriod: true,
  status: 'DRAFT',
  historyYears: [2025, 2026],
  departments: [
    { id: 'd1', code: 'P1', name: 'Phòng Một' },
    { id: 'd2', code: 'P2', name: 'Phòng Hai' },
  ],
  kpis: [
    kpi('k1', 'THE', 'Kinh doanh', [cell('d1'), cell('d2')]),
    kpi('k2', 'HO_SO', 'Tuân thủ', [cell('d1'), cell('d2', true)]),
    kpi('k3', 'CASA', 'Kinh doanh', [cell('d1', true), cell('d2', true)]),
    kpi('k4', 'RUI_RO', 'Tuân thủ', [cell('d1', false, false), cell('d2')]),
    kpi('k5', 'KH_ACTIVE', 'Kinh doanh', [], 'NO_AGGREGATION'),
  ],
  catalog: [],
};

describe('PlanGiveKpiModalComponent', () => {
  let fixture: ComponentFixture<PlanGiveKpiModalComponent>;
  let page: HTMLElement;
  let api: jasmine.SpyObj<TargetPlanService>;
  let closed: number;

  beforeEach(() => {
    api = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', ['updateDepartments']);
    api.updateDepartments.and.returnValue(of(plan));
    TestBed.configureTestingModule({
      providers: [TargetPlanStore, { provide: TargetPlanService, useValue: api }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    const store = TestBed.inject(TargetPlanStore);
    store.branchId.set('br1');
    store.setPlan(plan);
    fixture = TestBed.createComponent(PlanGiveKpiModalComponent);
    fixture.componentRef.setInput('departmentId', 'd1');
    closed = 0;
    fixture.componentInstance.closed.subscribe(() => closed++);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  });

  const codes = () => [...page.querySelectorAll('.list .kpi b')].map((b) => b.textContent);
  const box = (selector: string, text: string) =>
    [...page.querySelectorAll(selector)]
      .find((row) => row.textContent?.includes(text))!
      .querySelector('input')!;
  const submit = () => page.querySelector<HTMLButtonElement>('.foot .button-primary')!;
  const press = (input: HTMLElement) => {
    input.click();
    fixture.detectChanges();
  };

  it('offers the KPIs the department can take and says why the others are off', () => {
    expect(codes()).toEqual(['THE', 'CASA', 'HO_SO', 'RUI_RO']);
    expect([box('.row', 'CASA').checked, box('.row', 'CASA').disabled]).toEqual([true, true]);
    expect(page.textContent).toContain('Phòng đã có KPI này');
    expect(box('.row', 'RUI_RO').disabled).toBeTrue();
    expect(page.textContent).toContain('Phòng không có nhân sự phụ trách');
    expect(submit().disabled).toBeTrue();
  });

  it('gives the picked KPIs to every ticked department that does not have them yet', () => {
    press(page.querySelector<HTMLElement>('.row.head input')!);
    press(box('.row-target', 'Tất cả phòng'));
    expect(submit().textContent?.trim()).toBe('Thêm 2 KPI cho 2 phòng');

    press(submit());
    expect(api.updateDepartments).toHaveBeenCalledOnceWith(
      'br1',
      2027,
      [
        { kpiId: 'k1', departmentId: 'd1' },
        { kpiId: 'k1', departmentId: 'd2' },
        { kpiId: 'k2', departmentId: 'd1' },
      ],
      [],
    );
    expect(closed).toBe(1);
  });

  it('narrows the list by group and by text', () => {
    const group = page.querySelector<HTMLSelectElement>('.filters select')!;
    group.value = 'Tuân thủ';
    group.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(codes()).toEqual(['HO_SO', 'RUI_RO']);

    const search = page.querySelector<HTMLInputElement>('.filters input')!;
    search.value = 'casa';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(codes()).toEqual([]);
    expect(page.querySelector('.empty')?.textContent).toBe('Không có KPI phù hợp.');
  });
});
