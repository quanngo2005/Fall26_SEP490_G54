import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { of, throwError } from 'rxjs';
import { EmployeePeriod, EmployeePeriodKpi } from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { EmployeePeriodDrawerComponent } from './employee-period-drawer.component';

const point = (label: string, target: number | null, actual: number | null) => ({
  label,
  target,
  actual,
});

function kpi(overrides: Partial<EmployeePeriodKpi> = {}): EmployeePeriodKpi {
  return {
    kpiId: 'k1',
    code: 'KPI_ACC',
    name: 'Mở tài khoản',
    unit: 'TK',
    aggregationType: 'SUM',
    direction: 'HIGHER_BETTER',
    groupName: 'Kinh doanh',
    editable: true,
    target: 207,
    actual: 141,
    expected: 155,
    departmentTarget: 207,
    children: [point('M10', 72, 67), point('M11', 72, 74), point('M12', 63, 0)],
    series: [point('T10', 72, 67), point('T11', 72, 74), point('T12', 63, 0)],
    employees: [
      { employeeId: 'e1', target: 100, actual: 70, expected: 75, derived: false, series: [] },
      { employeeId: 'e2', target: 107, actual: 71, expected: 80, derived: false, series: [] },
      { employeeId: 'e3', target: null, actual: null, expected: null, derived: true, series: [] },
    ],
    ...overrides,
  };
}

function period(overrides: Partial<EmployeePeriod> = {}): EmployeePeriod {
  return {
    departmentId: 'd1',
    departmentName: 'Phòng',
    year: 2026,
    today: '2026-12-08',
    period: {
      code: 'Q4',
      name: 'Quý 4/2026',
      startDate: '2026-10-01',
      endDate: '2026-12-31',
      state: 'CURRENT',
    },
    children: [
      {
        code: 'M10',
        name: 'Tháng 10/2026',
        startDate: '2026-10-01',
        endDate: '2026-10-31',
        state: 'ENDED',
      },
      {
        code: 'M11',
        name: 'Tháng 11/2026',
        startDate: '2026-11-01',
        endDate: '2026-11-30',
        state: 'ENDED',
      },
      {
        code: 'M12',
        name: 'Tháng 12/2026',
        startDate: '2026-12-01',
        endDate: '2026-12-31',
        state: 'CURRENT',
      },
    ],
    editable: true,
    lockedReason: null,
    employees: [
      { id: 'e1', code: 'NV002', name: 'Trần Bình', jobPositionName: 'RM', teamName: 'Team 1' },
      { id: 'e2', code: 'NV004', name: 'Lê Châu', jobPositionName: 'RM', teamName: null },
      { id: 'e3', code: 'NV099', name: 'Người mới', jobPositionName: 'RM', teamName: null },
    ],
    kpis: [
      kpi(),
      kpi({
        kpiId: 'k2',
        code: 'KPI_CSAT',
        aggregationType: 'AVG',
        editable: false,
        groupName: 'Dịch vụ',
      }),
    ],
    ...overrides,
  };
}

describe('EmployeePeriodDrawerComponent', () => {
  let api: jasmine.SpyObj<EmployeePlanService>;
  let fixture: ComponentFixture<EmployeePeriodDrawerComponent>;
  let page: HTMLElement;

  const buttonWith = (text: string): HTMLButtonElement =>
    Array.from(page.querySelectorAll('button')).find((b) =>
      b.textContent?.includes(text),
    ) as HTMLButtonElement;
  const typeIn = (input: HTMLInputElement, value: string) => {
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  };

  function create(data = period()): void {
    api = jasmine.createSpyObj<EmployeePlanService>('EmployeePlanService', [
      'getPeriod',
      'savePeriod',
    ]);
    api.getPeriod.and.returnValue(of(data));
    api.savePeriod.and.returnValue(of(data));
    TestBed.configureTestingModule({
      providers: [{ provide: EmployeePlanService, useValue: api }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(EmployeePeriodDrawerComponent);
    fixture.componentRef.setInput('departmentId', 'd1');
    fixture.componentRef.setInput('year', 2026);
    fixture.componentRef.setInput('period', 'Q4');
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  }

  it('loads its own period and shows progress, chart, months and employees', () => {
    create();
    expect(api.getPeriod).toHaveBeenCalledWith('d1', 2026, 'Q4');
    expect(page.querySelector('h2')?.textContent).toContain('Quý 4/2026');
    expect(page.querySelector('.tiles')?.textContent).toContain('207');
    expect(page.querySelector('.tiles')?.textContent).toContain('91%');
    expect(page.querySelectorAll('.chart rect').length).toBe(6);
    expect(page.querySelectorAll('.child').length).toBe(3);
    expect(page.querySelector('tbody')?.textContent).toContain('Trần Bình');
  });

  it('opens a month drawer from the list of months', () => {
    create();
    const opened: string[] = [];
    fixture.componentInstance.openChild.subscribe((code) => opened.push(code));
    (page.querySelectorAll('.child')[2] as HTMLButtonElement).click();
    expect(opened).toEqual(['M12']);
  });

  it('only offers Edit for a period that has not ended', () => {
    create(period({ editable: false, lockedReason: 'Kỳ đã kết thúc: chỉ xem.' }));
    expect(buttonWith('Chỉnh sửa')).toBeUndefined();
    expect(page.textContent).toContain('chỉ xem');
  });

  it('keeps the total and asks for a reason before saving a reallocation', () => {
    create();
    buttonWith('Chỉnh sửa').click();
    fixture.detectChanges();
    const cells = Array.from(page.querySelectorAll<HTMLInputElement>('input.cell'));
    expect(cells.length).toBe(3);

    typeIn(cells[0], '90');
    expect(page.querySelector('.sum')?.textContent).toContain('Đang thiếu 10');
    buttonWith('Lưu điều chỉnh').click();
    fixture.detectChanges();
    expect(page.querySelector('.field-error')?.textContent).toContain('207');

    typeIn(cells[1], '117');
    buttonWith('Lưu điều chỉnh').click();
    fixture.detectChanges();
    expect(page.querySelector('.field-error')?.textContent).toContain('lý do');

    typeIn(page.querySelector('.reason input') as HTMLInputElement, 'Chuyển khách');
    buttonWith('Lưu điều chỉnh').click();
    fixture.detectChanges();
    expect(api.savePeriod).toHaveBeenCalledWith('d1', 2026, 'Q4', 'Chuyển khách', [
      { kpiId: 'k1', employeeId: 'e1', value: 90 },
      { kpiId: 'k1', employeeId: 'e2', value: 117 },
    ]);
    expect(page.querySelector('.message')?.textContent).toContain('2 người');
  });

  it('shows the server message when the save is refused', () => {
    create();
    api.savePeriod.and.returnValue(
      throwError(
        () =>
          new HttpErrorResponse({ status: 409, error: { message: 'Kỳ đã khoá', errors: null } }),
      ),
    );
    buttonWith('Chỉnh sửa').click();
    fixture.detectChanges();
    const cells = Array.from(page.querySelectorAll<HTMLInputElement>('input.cell'));
    typeIn(cells[0], '101');
    typeIn(cells[1], '106');
    typeIn(page.querySelector('.reason input') as HTMLInputElement, 'x');
    buttonWith('Lưu điều chỉnh').click();
    fixture.detectChanges();
    expect(page.querySelector('.field-error')?.textContent).toContain('Kỳ đã khoá');
  });

  it('switches KPI and cancels an edit', () => {
    create();
    const select = page.querySelector('select') as HTMLSelectElement;
    select.value = 'k2';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(buttonWith('Chỉnh sửa')).toBeUndefined();

    select.value = 'k1';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    buttonWith('Chỉnh sửa').click();
    fixture.detectChanges();
    buttonWith('Huỷ').click();
    fixture.detectChanges();
    expect(page.querySelector('input.cell')).toBeNull();
  });

  it('reports a failed load', () => {
    api = jasmine.createSpyObj<EmployeePlanService>('EmployeePlanService', [
      'getPeriod',
      'savePeriod',
    ]);
    api.getPeriod.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
    TestBed.configureTestingModule({
      providers: [{ provide: EmployeePlanService, useValue: api }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(EmployeePeriodDrawerComponent);
    fixture.componentRef.setInput('departmentId', 'd1');
    fixture.componentRef.setInput('year', 2026);
    fixture.componentRef.setInput('period', 'YEAR');
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Không tải được');
  });
});
