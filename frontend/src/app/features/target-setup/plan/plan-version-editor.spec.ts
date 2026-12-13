import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { PlanVersionDetail, VersionRow, VersionValue } from '../../../core/target-plan.models';
import { TargetOverviewService } from '../../../core/target-overview.service';
import { TargetPlanService } from '../../../core/target-plan.service';
import {
  parseAmount,
  PlanVersionEditorComponent,
  versionValue,
} from './plan-version-editor.component';

const val = (value: number, applied = value, editable = true): VersionValue => ({
  value,
  applied,
  editable,
});

function row(departmentId: string | null, month12: VersionValue): VersionRow {
  return {
    departmentId,
    year: val(400),
    quarters: [val(100, 100, false), val(100), val(100), val(100)],
    months: [...Array.from({ length: 11 }, () => val(33)), month12],
  };
}

function detail(
  status: PlanVersionDetail['status'] = 'DRAFT',
  month12 = val(34),
): PlanVersionDetail {
  return {
    id: 'v2',
    number: 2,
    name: 'Giảm T12',
    status,
    reason: status === 'DRAFT' ? null : 'Thị trường',
    branchId: 'b',
    year: 2026,
    branchYearId: 'by',
    periods: [],
    kpis: [
      {
        kpiId: 'k',
        code: 'MO_THE',
        name: 'Mở thẻ',
        unit: 'thẻ',
        aggregationType: 'SUM',
        branch: row(null, month12),
        departments: [row('d1', month12)],
      },
    ],
    departments: [
      {
        departmentId: 'd1',
        name: 'Phòng 1',
        changed: status !== 'DRAFT',
        hasEmployeeTargets: true,
        status: status === 'PENDING_DM' ? 'WAITING_DM' : 'UNCHANGED',
      },
    ],
  };
}

describe('version editor helpers', () => {
  it('reads a row at a column and parses typed amounts', () => {
    const r = row('d1', val(34));
    expect(versionValue(r, { type: 'YEAR', index: 1 }).value).toBe(400);
    expect(versionValue(r, { type: 'QUARTER', index: 1 }).editable).toBeFalse();
    expect(versionValue(r, { type: 'MONTH', index: 12 }).value).toBe(34);
    expect(parseAmount('1.200,5')).toBe(1200.5);
    expect(parseAmount('')).toBeNull();
    expect(parseAmount('-3')).toBeNull();
  });
});

describe('PlanVersionEditorComponent', () => {
  let fixture: ComponentFixture<PlanVersionEditorComponent>;
  let api: jasmine.SpyObj<TargetPlanService>;
  let overview: jasmine.SpyObj<TargetOverviewService>;
  const text = () => fixture.nativeElement.textContent as string;
  const button = (label: string) =>
    (Array.from(fixture.nativeElement.querySelectorAll('button')) as HTMLButtonElement[]).find(
      (b) => b.textContent?.includes(label),
    )!;

  function create(version: PlanVersionDetail): void {
    api = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', [
      'getVersion',
      'saveVersionCells',
      'versionImpact',
      'applyVersion',
      'deleteVersion',
    ]);
    overview = jasmine.createSpyObj<TargetOverviewService>('TargetOverviewService', [
      'remindDepartmentManager',
    ]);
    api.getVersion.and.returnValue(of(version));
    TestBed.configureTestingModule({
      providers: [
        { provide: TargetPlanService, useValue: api },
        { provide: TargetOverviewService, useValue: overview },
      ],
    });
    fixture = TestBed.createComponent(PlanVersionEditorComponent);
    fixture.componentRef.setInput('versionId', 'v2');
    fixture.detectChanges();
  }

  it('edits an open month of a department and leaves the branch and closed periods read-only', () => {
    create(detail());
    expect(text()).toContain('Phiên bản #2 – Giảm T12');
    (fixture.nativeElement.querySelectorAll('thead th button')[3] as HTMLButtonElement).click();
    fixture.detectChanges();
    const inputs = fixture.nativeElement.querySelectorAll(
      'td input',
    ) as NodeListOf<HTMLInputElement>;
    // the department row only: quarter 4 and its 3 months
    expect(inputs.length).toBe(4);
    api.saveVersionCells.and.returnValue(of(detail('DRAFT', val(30, 34))));
    inputs[3].value = '30';
    inputs[3].dispatchEvent(new Event('change'));
    fixture.detectChanges();

    expect(api.saveVersionCells).toHaveBeenCalledWith('v2', [
      { kpiId: 'k', departmentId: 'd1', periodType: 'MONTH', index: 12, value: 30 },
    ]);
    expect(text()).toContain('đang: 34');
  });

  it('previews the impact, requires a reason and applies', () => {
    create(detail());
    api.versionImpact.and.returnValue(
      of({
        departments: [
          {
            kpiId: 'k',
            kpiCode: 'MO_THE',
            departmentId: 'd1',
            departmentName: 'Phòng 1',
            periodCode: '2026-12',
            oldValue: 34,
            newValue: 30,
          },
        ],
        employees: [
          {
            employeeId: 'e',
            employeeCode: 'NV1',
            employeeName: 'A',
            departmentId: 'd1',
            kpiId: 'k',
            kpiCode: 'MO_THE',
            periodCode: '2026-12',
            oldValue: 34,
            newValue: 30,
            actual: 32,
            oldPercent: 94.1,
            newPercent: 106.7,
            belowActual: true,
          },
        ],
      }),
    );
    button('Xem trước ảnh hưởng').click();
    fixture.detectChanges();
    expect(text()).toContain('34 → 30');
    expect(fixture.nativeElement.querySelector('tr.warn')).not.toBeNull();

    button('Áp dụng phiên bản').click();
    fixture.detectChanges();
    expect(api.applyVersion).not.toHaveBeenCalled();
    expect(text()).toContain('Cần nhập lý do');

    const reason = fixture.nativeElement.querySelector('textarea') as HTMLTextAreaElement;
    reason.value = 'Thị trường';
    reason.dispatchEvent(new Event('input'));
    api.applyVersion.and.returnValue(of(detail('PENDING_DM')));
    button('Áp dụng phiên bản').click();
    fixture.detectChanges();
    expect(api.applyVersion).toHaveBeenCalledWith('v2', 'Thị trường');
    expect(text()).toContain('Chờ trưởng phòng');
  });

  it('reminds a waiting manager and closes', () => {
    create(detail('PENDING_DM'));
    overview.remindDepartmentManager.and.returnValue(
      of({ departmentId: 'd1', sentAt: '2026-12-13T08:00:00Z' }),
    );
    button('Nhắc').click();
    fixture.detectChanges();
    expect(overview.remindDepartmentManager).toHaveBeenCalledWith('by', 'd1');
    expect(text()).toContain('Đã gửi nhắc');

    let closed = false;
    fixture.componentInstance.closed.subscribe(() => (closed = true));
    button('Đóng').click();
    expect(closed).toBeTrue();
  });

  it('discards a draft after a confirm and shows server errors', () => {
    create(detail());
    spyOn(window, 'confirm').and.returnValue(true);
    api.deleteVersion.and.returnValue(of(undefined));
    let closed = false;
    fixture.componentInstance.closed.subscribe(() => (closed = true));
    button('Xoá bản nháp').click();
    expect(closed).toBeTrue();

    api.versionImpact.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 409, error: { message: 'Kỳ đã khoá' } })),
    );
    button('Xem trước ảnh hưởng').click();
    fixture.detectChanges();
    expect(text()).toContain('Kỳ đã khoá');
  });
});
