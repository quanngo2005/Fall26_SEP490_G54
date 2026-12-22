import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, fakeAsync, flush, TestBed, tick } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import {
  PlanCellInput,
  PlanDepartmentCell,
  PlanKpi,
  PlanSnapshot,
  PlanValue,
  YearPlan,
} from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { GridNotice } from './plan-grid.component';
import { PlanYearComponent } from './plan-year.component';
import { TargetPlanStore } from './target-plan.store';

const user = (value: number | null): PlanValue => ({
  value,
  source: value === null ? null : 'USER',
});
const imported = (value: number): PlanValue => ({ value, source: 'IMPORTED' });
const values = (...items: (number | null)[]) => items.map(user);
const none = (n: number) => values(...Array.from({ length: n }, () => null));
const lastYear = (actual: number) => [
  {
    year: 2026,
    target: actual,
    actual,
    actualQuarters: [null, null, null, null],
    targetQuarters: [null, null, null, null],
  },
];

const department = (
  departmentId: string,
  year: PlanValue,
  overrides: Partial<PlanDepartmentCell> = {},
): PlanDepartmentCell => ({
  departmentId,
  eligible: true,
  headcount: 2,
  deptYearId: `dy-${departmentId}`,
  year,
  quarters: none(4),
  months: none(12),
  history: lastYear(50),
  ...overrides,
});

const kpi = (kpiId: string, year: PlanValue, overrides: Partial<PlanKpi> = {}): PlanKpi => ({
  kpiId,
  code: `KPI_${kpiId}`,
  name: `Tên ${kpiId}`,
  unit: 'TK',
  aggregationType: 'SUM',
  direction: 'HIGHER_BETTER',
  groupCode: 'G',
  groupName: 'Kinh doanh',
  branchYearId: `by-${kpiId}`,
  status: 'DRAFT',
  year,
  quarters: none(4),
  months: none(12),
  history: lastYear(100),
  departments: [],
  ...overrides,
});

const yearPlan = (...kpis: PlanKpi[]): YearPlan => ({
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
  kpis,
  catalog: [],
});

describe('TargetPlanStore numbers and assigned targets', () => {
  let api: jasmine.SpyObj<TargetPlanService>;
  let store: TargetPlanStore;

  beforeEach(() => {
    localStorage.removeItem('bpms_target_plan_prefs');
    api = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', [
      'get',
      'updateKpis',
      'updateDepartments',
      'saveCells',
      'saveQuarters',
      'saveMonths',
      'getDraft',
    ]);
    TestBed.configureTestingModule({
      providers: [TargetPlanStore, { provide: TargetPlanService, useValue: api }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    store = TestBed.inject(TargetPlanStore);
    store.branchId.set('br1');
  });

  /** Puts the plan on screen; every write answers with it. */
  function show(...kpis: PlanKpi[]): void {
    const plan = yearPlan(...kpis);
    api.updateKpis.and.returnValue(of(plan));
    api.updateDepartments.and.returnValue(of(plan));
    api.saveCells.and.returnValue(of(plan));
    api.saveQuarters.and.returnValue(of(plan));
    api.saveMonths.and.returnValue(of(plan));
    store.setPlan(plan);
  }

  const sentCells = () => api.saveCells.calls.mostRecent().args[2];

  it('shows rounded numbers with the unit in words and keeps the full number to type', () => {
    expect(store.format(2_681_855_600_000, 'VND')).toBe('2.681.856');
    expect(store.raw(2_681_855_600_000, 'VND')).toBe('2.681.855,6');
    expect(store.withUnit(2_681_855_600_000, 'VND')).toBe('2.681.856 triệu đồng');
    expect(store.withUnit(12, 'TK')).toBe('12 tài khoản');
    store.setPrefs({ money: 'ty' });
    expect(store.withUnit(2_681_855_600_000, 'VND')).toBe('2.681,86 tỷ đồng');
  });

  it('lets a done message go after 5 seconds and keeps an error', fakeAsync(() => {
    store.notify('ok', 'Đã lưu');
    tick(4999);
    expect(store.message()?.text).toBe('Đã lưu');
    tick(1);
    expect(store.message()).toBeNull();

    store.notify('ok', 'Đã lưu');
    store.notify('error', 'Hỏng');
    tick(5000);
    expect(store.message()).toEqual({ kind: 'error', text: 'Hỏng' });
  }));

  describe('assigned branch numbers', () => {
    it('cannot be typed over or taken out of the year, unlike a typed one', () => {
      show(kpi('a', imported(100)), kpi('b', user(80)));
      const [assigned, typed] = store.kpis();
      expect(store.hasAssigned()).toBeTrue();
      expect([store.branchEditable(assigned), store.removable(assigned)]).toEqual([false, false]);
      expect([store.branchEditable(typed), store.removable(typed)]).toEqual([true, true]);
    });

    it('stops the suggestion of the other branch numbers, while departments are still filled', () => {
      const open = kpi('b', user(null), { departments: [department('d1', user(null))] });
      show(open);
      expect(store.branchFor(open)).toBe(110);

      show(
        kpi('a', imported(100), {
          departments: [department('d1', user(null)), department('d2', user(null))],
        }),
        open,
      );
      expect(store.branchFor(open)).toBeNull();
      expect(store.fillEmptyYear()).toBe(2);
      expect(sentCells().map((c) => [c.kpiId, c.departmentId, c.value])).toEqual([
        ['a', 'd1', 50],
        ['a', 'd2', 50],
      ]);
    });

    it('is left alone when the suggestions are cleared', () => {
      show(
        kpi('a', imported(100), {
          departments: [department('d1', { value: 100, source: 'SUGGESTED' })],
        }),
      );
      expect(store.clearSuggestedYear()).toBe(1);
      expect(sentCells()).toEqual([{ kpiId: 'a', departmentId: 'd1', value: null, source: null }]);
    });
  });

  describe('opening a saved version', () => {
    const cell = (
      kpiId: string,
      departmentId: string | null,
      value: number,
      source: PlanCellInput['source'] = 'USER',
    ): PlanCellInput => ({ kpiId, departmentId, value, source });

    function open(snapshot: Partial<PlanSnapshot>): void {
      api.getDraft.and.returnValue(
        of({
          id: 'v1',
          name: 'Bản 1',
          updatedAt: '',
          updatedByName: null,
          branchId: 'br1',
          year: 2027,
          payload: JSON.stringify({ version: 1, ...snapshot }),
        }),
      );
      store.openVersion('v1');
      flush();
    }

    it('keeps the assigned KPI and number, and removes the other KPIs it does not have', fakeAsync(() => {
      show(
        kpi('a', imported(100), { departments: [department('d1', user(100))] }),
        kpi('b', user(80)),
      );
      open({ kpiIds: ['c'], cells: [cell('c', null, 30)], quarters: [], departments: [] });

      expect(api.updateKpis).toHaveBeenCalledOnceWith('br1', 2027, ['c'], ['b']);
      expect(api.updateDepartments).not.toHaveBeenCalled();
      expect(sentCells()).toEqual([cell('c', null, 30)]);
      expect(store.activeDraftId()).toBe('v1');
    }));

    it('changes the departments of an assigned KPI but not its branch number', fakeAsync(() => {
      show(kpi('a', imported(100), { departments: [department('d1', user(100))] }));
      open({
        kpiIds: ['a'],
        cells: [cell('a', null, 90), cell('a', 'd1', 90)],
        quarters: [],
        departments: [{ kpiId: 'a', departmentId: 'd1' }],
      });

      expect(api.updateKpis).not.toHaveBeenCalled();
      expect(sentCells()).toEqual([cell('a', 'd1', 90)]);
    }));

    it('cannot assign a number: one that was imported comes back as typed', fakeAsync(() => {
      show(kpi('a', user(80)));
      open({
        kpiIds: ['a'],
        cells: [cell('a', null, 100, 'IMPORTED')],
        quarters: [],
        departments: [],
      });

      expect(sentCells()).toEqual([cell('a', null, 100)]);
    }));

    it('restores the branch quarters only when they add up to the assigned number', fakeAsync(() => {
      const quarters = [
        { kpiId: 'a', departmentId: null, quarters: [25, 25, 25, 25], sources: null },
      ];
      show(kpi('a', imported(120)));
      open({ kpiIds: ['a'], cells: [cell('a', null, 100)], quarters, departments: [] });
      expect(api.saveQuarters).not.toHaveBeenCalled();

      show(kpi('a', imported(100)));
      open({ kpiIds: ['a'], cells: [cell('a', null, 100)], quarters, departments: [] });
      expect(api.saveQuarters).toHaveBeenCalledOnceWith('br1', 2027, quarters);
      expect(api.saveCells).not.toHaveBeenCalled();
    }));

    it('reloads what the server kept when a step fails', fakeAsync(() => {
      show(kpi('a', user(80)));
      const kept = yearPlan(kpi('a', user(70)));
      api.get.and.returnValue(of(kept));
      api.saveCells.and.returnValue(
        throwError(() => new HttpErrorResponse({ status: 400, error: { message: 'Sai số.' } })),
      );
      open({ kpiIds: ['a'], cells: [cell('a', null, 90)], quarters: [], departments: [] });

      expect(store.plan()).toBe(kept);
      expect(store.message()?.kind).toBe('error');
      expect(store.message()?.text).toContain('Sai số.');
    }));
  });

  describe('suggestions', () => {
    it('gives the branch number of an average KPI to every empty department', () => {
      show(
        kpi('a', user(98), {
          unit: '%',
          aggregationType: 'AVG',
          departments: [department('d1', user(null)), department('d2', user(95))],
        }),
      );
      expect(store.splitChanges(store.kpis()[0])).toEqual([
        { kpiId: 'a', departmentId: 'd1', value: 98, source: 'SUGGESTED' },
      ]);
    });

    it('counts the quarters it fills, not the rows', () => {
      show(kpi('a', user(100), { quarters: values(40, null, null, null) }));
      expect(store.fillEmptyQuarters()).toBe(3);
      const [row] = api.saveQuarters.calls.mostRecent().args[2];
      expect(row.quarters[0]).toBe(40);
      expect(row.quarters.reduce<number>((s, v) => s + (v ?? 0), 0)).toBe(100);
    });

    it('fills the empty months, and clears them again by department', () => {
      const quarters = values(30, 30, 30, 30);
      const split = (id: string, months = none(12)) =>
        department(id, user(120), { quarters, months });
      show(kpi('a', user(240), { departments: [split('d1'), split('d2')] }));
      expect(store.fillEmptyMonths(undefined, 1)).toBe(6);
      expect(api.saveMonths.calls.mostRecent().args[2]).toEqual([
        { kpiId: 'a', departmentId: 'd1', quarter: 1, months: [10, 10, 10] },
        { kpiId: 'a', departmentId: 'd2', quarter: 1, months: [10, 10, 10] },
      ]);

      const months = [...values(10, 10, 10, 5), ...none(8)];
      show(kpi('a', user(240), { departments: [split('d1', months), split('d2', months)] }));
      expect(store.monthClearCount()).toBe(8);
      expect(store.monthClearCount((_, scope) => scope === 'd1')).toBe(4);
      store.clearMonths((_, scope) => scope === 'd1');
      expect(api.saveMonths.calls.mostRecent().args[2]).toEqual([
        { kpiId: 'a', departmentId: 'd1', quarter: 1, months: [null, null, null] },
        { kpiId: 'a', departmentId: 'd1', quarter: 2, months: [null, null, null] },
      ]);
    });
  });

  describe('in the year table', () => {
    let fixture: ComponentFixture<PlanYearComponent>;
    let notices: GridNotice[];

    beforeEach(() => {
      show(kpi('a', imported(100)), kpi('b', user(80)));
      notices = [];
      fixture = TestBed.createComponent(PlanYearComponent);
      fixture.componentInstance.notify.subscribe((n) => notices.push(n));
      fixture.detectChanges();
    });

    const row = (id: string) =>
      fixture.nativeElement.querySelector(`tr[data-row="${id}"]`) as HTMLElement;
    function edit(cell: HTMLElement): void {
      cell.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, detail: 1 }));
      cell.dispatchEvent(new MouseEvent('dblclick', { bubbles: true }));
      fixture.detectChanges();
    }

    it('shows an assigned number as read only, without a button to remove its KPI', () => {
      const assigned = row('a').querySelector('.tone-imp') as HTMLElement;
      expect(assigned.textContent).toContain('100');
      edit(assigned);
      expect(notices).toEqual([{ kind: 'error', text: 'Ô này chỉ đọc.' }]);
      expect(row('a').querySelector('.remove')).toBeNull();

      expect(row('b').querySelector('.remove')).not.toBeNull();
      edit(row('b').querySelector('.tone-user.ed') as HTMLElement);
      expect(row('b').querySelector('input.grid-editor')).not.toBeNull();
    });
  });
});
