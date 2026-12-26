import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { EmployeeDetail } from '../../../core/employee.models';
import { EmployeeService } from '../../../core/employee.service';
import { EmployeeRevision } from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { TargetPlanService } from '../../../core/target-plan.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { EmployeeRevisionPageComponent } from './employee-revision-page.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const revision = (overrides: Partial<EmployeeRevision> = {}): EmployeeRevision => ({
  versionId: 'v3',
  number: 3,
  name: 'Dời Q4',
  reasonType: 'MARKET',
  reason: 'Thị trường chậm',
  document: null,
  status: 'WAITING',
  confirmedAt: null,
  departmentCount: 2,
  confirmedCount: 0,
  changes: [
    {
      kpiId: 'k1',
      kpiCode: 'KPI_CARD',
      unit: 'thẻ',
      periodCode: '2026-Q4',
      oldValue: 290,
      newValue: 270,
    },
    {
      kpiId: 'k2',
      kpiCode: 'KPI_CSAT',
      unit: 'điểm',
      periodCode: '2026',
      oldValue: 4.5,
      newValue: 4.6,
    },
  ],
  kpis: [
    {
      kpiId: 'k1',
      code: 'KPI_CARD',
      name: 'Mở thẻ',
      unit: 'thẻ',
      aggregationType: 'SUM',
      direction: 'HIGHER_BETTER',
      quarters: [{ periodId: 'q4', code: '2026-Q4', index: 4, oldValue: 290, newValue: 270 }],
      employees: [
        {
          employeeId: 'e1',
          code: 'NV1',
          name: 'An',
          current: [100],
          achieved: [40],
          suggested: [93],
          confirmed: null,
        },
        {
          employeeId: 'e2',
          code: 'NV2',
          name: 'Bình',
          current: [190],
          achieved: [100],
          suggested: [177],
          confirmed: null,
        },
      ],
    },
  ],
  ...overrides,
});

describe('EmployeeRevisionPageComponent', () => {
  let api: jasmine.SpyObj<EmployeePlanService>;
  let plans: jasmine.SpyObj<TargetPlanService>;
  let navigate: jasmine.Spy;
  let fixture: ComponentFixture<EmployeeRevisionPageComponent>;
  let page: HTMLElement;

  const buttonWith = (text: string): HTMLButtonElement =>
    Array.from(page.querySelectorAll('button')).find((b) =>
      b.textContent?.includes(text),
    ) as HTMLButtonElement;

  function create(initial: EmployeeRevision | null | Error): void {
    api = jasmine.createSpyObj<EmployeePlanService>('EmployeePlanService', [
      'getRevision',
      'confirmRevision',
    ]);
    api.getRevision.and.returnValue(
      initial instanceof Error ? throwError(() => initial) : of(initial),
    );
    plans = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', ['versionDocument']);
    const employees = jasmine.createSpyObj<EmployeeService>('EmployeeService', ['me']);
    employees.me.and.returnValue(
      of({ departmentId: 'd1', departmentName: 'Phòng A' } as EmployeeDetail),
    );
    TestBed.configureTestingModule({
      providers: [
        { provide: EmployeePlanService, useValue: api },
        { provide: EmployeeService, useValue: employees },
        { provide: TargetPlanService, useValue: plans },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ year: '2026' }) } },
        },
      ],
    }).overrideComponent(EmployeeRevisionPageComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(EmployeeRevisionPageComponent);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  }

  it('shows the changed numbers and prefills the suggestion that adds up', () => {
    create(revision());
    expect(api.getRevision).toHaveBeenCalledWith('d1', 2026);
    expect(page.querySelector('h1')?.textContent).toContain('Xác nhận phiên bản #3 · 2026');
    expect(page.textContent).toContain('Lý do: Thị trường thay đổi · Thị trường chậm');
    expect(page.textContent).toContain('0/2 phòng đã xác nhận');
    expect(page.textContent).toContain('KPI_CSAT');
    const inputs = page.querySelectorAll<HTMLInputElement>('td input');
    expect(Array.from(inputs).map((i) => i.value)).toEqual(['93', '177']);
    expect(page.textContent).toContain('✓ Khớp số mới');
    expect(buttonWith('Xác nhận').disabled).toBeFalse();
  });

  it('shows rounded money and keeps the full number to edit', () => {
    const money = revision().kpis[0];
    create(
      revision({
        kpis: [
          {
            ...money,
            unit: 'VND',
            employees: [
              { ...money.employees[0], current: [100_600_000], suggested: [93_400_000] },
              money.employees[1],
            ],
          },
        ],
      }),
    );
    expect(page.textContent).toContain('Đơn vị: triệu đồng');
    expect(page.querySelector<HTMLInputElement>('td input')?.value).toBe('93,4');
    expect(page.textContent).toContain('101');
    expect(page.textContent).not.toContain('100,6');
  });

  it('blocks confirming until the total matches, then confirms and shows the state', () => {
    create(revision());
    const input = page.querySelectorAll<HTMLInputElement>('td input')[0];
    input.value = '100';
    input.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(page.textContent).toContain('✗ Tổng phải bằng 270');
    expect(buttonWith('Xác nhận').disabled).toBeTrue();
    input.value = 'abc';
    input.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(page.textContent).toContain('Số không hợp lệ');

    input.value = '93';
    input.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    buttonWith('Điền theo tỷ lệ hiện tại').click();
    const confirmed = revision({
      status: 'CONFIRMED',
      confirmedCount: 1,
      kpis: revision().kpis.map((k) => ({
        ...k,
        employees: k.employees.map((e) => ({ ...e, confirmed: e.suggested })),
      })),
    });
    api.confirmRevision.and.returnValue(of(confirmed));
    buttonWith('Xác nhận').click();
    fixture.detectChanges();
    expect(api.confirmRevision).toHaveBeenCalledWith('d1', 'v3', [
      { kpiId: 'k1', employeeId: 'e1', values: [93] },
      { kpiId: 'k1', employeeId: 'e2', values: [177] },
    ]);
    expect(page.textContent).toContain('Số mới có hiệu lực khi mọi phòng bị đổi đã xác nhận');
    expect(page.textContent).toContain('1/2 phòng đã xác nhận');
    expect(buttonWith('Xác nhận lại')).toBeTruthy();

    api.confirmRevision.and.returnValue(
      of(revision({ status: 'APPLIED', confirmedCount: 2, kpis: [], changes: [] })),
    );
    buttonWith('Xác nhận lại').click();
    fixture.detectChanges();
    expect(page.textContent).toContain('Phiên bản đã có hiệu lực');
    expect(page.querySelector('td input')).toBeNull();
  });

  it('keeps everyone at the department level of a ratio, except who the branch manager let off', () => {
    const employee = (id: string, current: number, suggested: number) => ({
      employeeId: id,
      code: id,
      name: `Tên ${id}`,
      current: [current],
      achieved: [id === 'e1' ? 88.2 : null],
      suggested: [suggested],
      confirmed: null,
    });
    create(
      revision({
        kpis: [
          {
            kpiId: 'k4',
            code: 'KPI_DOC',
            name: 'Hồ sơ đúng quy trình',
            unit: '%',
            aggregationType: 'RATIO',
            direction: 'HIGHER_BETTER',
            quarters: [{ periodId: 'q4', code: '2026-Q4', index: 4, oldValue: 98, newValue: 99 }],
            employees: [employee('e1', 98, 99), employee('e2', 95, 95)],
          },
        ],
      }),
    );
    // e2 already had less than the department before this version
    expect(page.textContent).toContain('✓ Khớp chỉ tiêu phòng');
    expect(buttonWith('Xác nhận').disabled).toBeFalse();
    expect(page.querySelector('tbody td.num + td.num + td.num')?.textContent).toContain('90%');

    const input = page.querySelector<HTMLInputElement>('td input')!;
    input.value = '97';
    input.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(page.textContent).toContain('✗ Có nhân viên thấp hơn chỉ tiêu phòng');
    expect(buttonWith('Xác nhận').disabled).toBeTrue();

    buttonWith('Theo chỉ tiêu phòng').click();
    fixture.detectChanges();
    expect(buttonWith('Xác nhận').disabled).toBeFalse();
  });

  it('shows the document behind the version and opens its file', () => {
    create(
      revision({
        document: {
          number: '1287/QĐ',
          date: '2026-11-18',
          fileName: 'QD-1287.pdf',
          fileSize: 253_952,
        },
      }),
    );
    expect(page.textContent).toContain('1287/QĐ');
    expect(page.textContent).toContain('18/11/2026');
    expect(page.textContent).toContain('248 KB');
    const open = spyOn(window, 'open');
    plans.versionDocument.and.returnValue(of(new Blob(['x'], { type: 'application/pdf' })));
    page.querySelector<HTMLButtonElement>('[title="Xem file"]')!.click();
    expect(plans.versionDocument).toHaveBeenCalledOnceWith('v3');
    expect(open).toHaveBeenCalled();

    plans.versionDocument.and.returnValue(throwError(() => new Error('down')));
    page.querySelector<HTMLButtonElement>('[title="Xem file"]')!.click();
    fixture.detectChanges();
    expect(page.textContent).toContain('Không mở được file.');
  });

  it('shows the server error and a back link when nothing waits', () => {
    create(revision());
    api.confirmRevision.and.returnValue(
      throwError(
        () =>
          new HttpErrorResponse({ status: 400, error: { success: false, message: 'Sai tổng' } }),
      ),
    );
    buttonWith('Xác nhận').click();
    fixture.detectChanges();
    expect(page.textContent).toContain('Không lưu được: Sai tổng');

    TestBed.resetTestingModule();
    create(null);
    expect(page.textContent).toContain('Không có phiên bản nào đang chờ phòng xác nhận.');
    buttonWith('Danh sách năm').click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation']);
  });

  it('offers a retry when the version cannot be loaded', () => {
    create(new Error('down'));
    expect(page.textContent).toContain('Không tải được phiên bản.');
    // nobody holds the KPI, but its change is still shown in triệu
    const balance = {
      kpiId: 'k3',
      kpiCode: 'KPI_AVG_BAL',
      unit: 'VND',
      periodCode: '2026-Q4',
      oldValue: 25_000_000_000,
      newValue: 24_500_000_000,
    };
    api.getRevision.and.returnValue(of(revision({ kpis: [], changes: [balance] })));
    buttonWith('Thử lại').click();
    fixture.detectChanges();
    expect(page.textContent).toContain('Không có chỉ tiêu nhân viên nào phải chia lại');
    expect(page.textContent).toContain('25.000');
    expect(page.textContent).toContain('24.500');
    expect(page.textContent).not.toContain('25.000.000.000');
  });
});
