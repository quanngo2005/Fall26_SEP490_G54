import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { PlanKpi, YearPlan } from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { TargetPlanStore } from './target-plan.store';

const branch = { id: 'd1', code: 'D1', name: 'Phòng 1' };

function kpi(overrides: Partial<PlanKpi> = {}): PlanKpi {
  return {
    kpiId: 'k1',
    code: 'DU_NO',
    name: 'Giải ngân',
    unit: 'VND',
    aggregationType: 'SUM',
    direction: 'HIGHER_BETTER',
    groupCode: 'KD',
    groupName: 'Kinh doanh',
    branchYearId: 'by1',
    status: 'DRAFT',
    year: { value: 100, source: 'USER' },
    quarters: [0, 1, 2, 3].map(() => ({ value: null, source: null })),
    history: [],
    departments: [
      {
        departmentId: 'd1',
        eligible: true,
        headcount: 2,
        deptYearId: 'dy1',
        year: { value: 40, source: 'USER' },
        quarters: [0, 1, 2, 3].map(() => ({ value: null, source: null })),
        history: [],
      },
    ],
    ...overrides,
  };
}

function plan(kpis: PlanKpi[]): YearPlan {
  return {
    branchId: 'br1',
    branchCode: 'BR1',
    year: 2027,
    hasYearPeriod: true,
    status: 'DRAFT',
    historyYears: [],
    departments: [branch],
    kpis,
    catalog: [],
  };
}

describe('TargetPlanStore: KPIs made in a draft', () => {
  let api: jasmine.SpyObj<TargetPlanService>;
  let store: TargetPlanStore;

  beforeEach(() => {
    api = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', [
      'saveCells',
      'saveQuarters',
      'listDrafts',
      'createDraft',
    ]);
    api.saveCells.and.returnValue(of(plan([kpi()])));
    api.saveQuarters.and.returnValue(of(plan([kpi()])));
    api.listDrafts.and.returnValue(of([]));
    TestBed.configureTestingModule({
      providers: [TargetPlanStore, { provide: TargetPlanService, useValue: api }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    store = TestBed.inject(TargetPlanStore);
    store.branchId.set('br1');
    store.setPlan(plan([kpi()]));
  });

  it('adds a draft KPI to the plan without calling the API', () => {
    store.addTempKpi({
      code: 'KPI_FX',
      name: 'Ngoại tệ',
      unit: 'VND',
      aggregationType: 'SUM',
      direction: 'HIGHER_BETTER',
      groupName: 'Nháp',
    });
    expect(store.plan()!.kpis.map((k) => k.kpiId)).toEqual(['k1', 'temp:KPI_FX']);
    expect(api.saveCells).not.toHaveBeenCalled();
  });

  it('keeps draft KPIs when the server sends the plan again', () => {
    store.addTempKpi({
      code: 'KPI_FX',
      name: 'Ngoại tệ',
      unit: 'VND',
      aggregationType: 'SUM',
      direction: 'HIGHER_BETTER',
      groupName: 'Nháp',
    });
    store.setPlan(plan([kpi()]));
    expect(store.plan()!.kpis.some((k) => k.kpiId === 'temp:KPI_FX')).toBeTrue();
  });

  it('keeps a draft KPI number local and sends only catalogue numbers', () => {
    store.addTempKpi({
      code: 'KPI_FX',
      name: 'Ngoại tệ',
      unit: 'VND',
      aggregationType: 'SUM',
      direction: 'HIGHER_BETTER',
      groupName: 'Nháp',
    });
    store.saveCells([
      { kpiId: 'temp:KPI_FX', departmentId: 'd1', value: 7, source: 'USER' },
      { kpiId: 'k1', departmentId: 'd1', value: 9, source: 'USER' },
    ]);
    const temp = store.plan()!.kpis.find((k) => k.kpiId === 'temp:KPI_FX')!;
    expect(temp.departments[0].year.value).toBe(7);
    expect(api.saveCells).toHaveBeenCalledOnceWith('br1', 2027, [
      { kpiId: 'k1', departmentId: 'd1', value: 9, source: 'USER' },
    ]);
  });

  it('puts the draft KPI definition into the snapshot of a version', () => {
    store.addTempKpi({
      code: 'KPI_FX',
      name: 'Ngoại tệ',
      unit: 'VND',
      aggregationType: 'SUM',
      direction: 'HIGHER_BETTER',
      groupName: 'Nháp',
    });
    const snapshot = store.snapshot();
    expect(snapshot.kpiIds).toEqual(['k1']);
    expect(snapshot.tempKpis.map((d) => d.code)).toEqual(['KPI_FX']);
  });
});
