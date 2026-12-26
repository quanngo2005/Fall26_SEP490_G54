import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { By } from '@angular/platform-browser';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { EmployeeDetail } from '../../../core/employee.models';
import { EmployeeService } from '../../../core/employee.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { NotificationService } from '../../../core/notification.service';
import { TargetChangeService } from '../../../core/target-change.service';
import { changeRequest, shownText } from '../../../core/target-change.testing';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import {
  RequestIconComponent,
  RequestStatusComponent,
} from '../../target-setup/adjust/request-badges.component';
import { EmployeeRequestsPageComponent } from './employee-requests-page.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

describe('EmployeeRequestsPageComponent', () => {
  const live = new Subject<void>();
  let api: jasmine.SpyObj<TargetChangeService>;
  let navigate: jasmine.Spy;
  let fixture: ComponentFixture<EmployeeRequestsPageComponent>;
  let page: HTMLElement;

  const rows = (): string[] => [...page.querySelectorAll('tbody tr')].map(shownText);
  const click = (text: string): void => {
    [...page.querySelectorAll('button')].find((b) => b.textContent?.includes(text))!.click();
    fixture.detectChanges();
  };

  beforeEach(() => {
    api = jasmine.createSpyObj<TargetChangeService>('TargetChangeService', ['sent', 'withdraw']);
    api.sent.and.returnValue(
      of([
        changeRequest(),
        changeRequest({
          id: 'r2',
          kind: 'RATIO',
          period: 'Q4',
          kpiName: 'Tỷ lệ KH rời bỏ',
          unit: '%',
          direction: 'LOWER_BETTER',
          status: 'APPROVED',
          decisionNote: 'Đồng ý',
          lines: [{ employeeId: 'a', employeeCode: 'NV1', employeeName: 'An', from: 3, to: 4 }],
        }),
        changeRequest({
          id: 'r3',
          kind: 'SECONDARY',
          period: 'Q4',
          status: 'EXPIRED',
          lines: [{ employeeId: 'a', employeeCode: 'NV1', employeeName: 'An', from: 0, to: 6 }],
        }),
      ]),
    );
    TestBed.configureTestingModule({
      providers: [
        { provide: TargetChangeService, useValue: api },
        { provide: NotificationService, useValue: { targetChanges: live } },
        {
          provide: EmployeeService,
          useValue: {
            me: () => of({ departmentId: 'd1', departmentName: 'PGD Hàng Đậu' } as EmployeeDetail),
          },
        },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ year: '2026' }) } },
        },
      ],
    }).overrideComponent(EmployeeRequestsPageComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(EmployeeRequestsPageComponent);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  });

  it('says what each request changes and where it stands', () => {
    const [month, ratio, extra] = rows();
    expect(month).toContain('Đổi chỉ tiêu giữa nhân viên Khách hàng mới Tháng 11/2026');
    expect(month).toContain('NV2 8 → 10, NV1 8 → 6 09:20 20/11 Chờ duyệt');
    expect(ratio).toContain('KPI tỷ lệ cao hơn chỉ tiêu phòng');
    expect(ratio).toContain('NV1 3% → 4%');
    expect(ratio).toContain('Đã duyệt Đồng ý');
    expect(extra).toContain('Chỉ tiêu phụ +6 khách hàng');
    expect(extra).toContain('Hết hiệu lực');
    // only one that waits can be taken back
    expect(page.querySelectorAll('tbody button').length).toBe(1);
    const kinds = fixture.debugElement.queryAll(By.directive(RequestIconComponent));
    expect(kinds.map((k) => k.nativeElement.dataset.kind)).toEqual(['MONTH', 'RATIO', 'SECONDARY']);
    const states = fixture.debugElement.queryAll(By.directive(RequestStatusComponent));
    expect(states.map((s) => s.nativeElement.dataset.status)).toEqual([
      'PENDING',
      'APPROVED',
      'EXPIRED',
    ]);
  });

  it('filters by status and KPI, and opens the other tab', () => {
    click('Đã duyệt');
    expect(rows().length).toBe(1);
    click('Tất cả');
    const search = page.querySelector<HTMLInputElement>('input[type=search]')!;
    search.value = 'rời bỏ';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(rows().length).toBe(1);
    click('Giao thêm');
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026, 'secondary']);
    click('2026');
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026]);
  });

  it('takes a request back after asking', () => {
    const ask = spyOn(window, 'confirm').and.returnValues(false, true, true);
    api.withdraw.and.returnValue(of(undefined));
    click('Rút lại');
    expect(api.withdraw).not.toHaveBeenCalled();
    expect(ask).toHaveBeenCalledWith('Rút lại yêu cầu Khách hàng mới, tháng 11/2026?');
    click('Rút lại');
    expect(api.withdraw).toHaveBeenCalledWith('r1');
    expect(page.querySelector('.message')?.textContent).toContain('Đã rút lại');

    api.withdraw.and.returnValue(
      throwError(
        () => new HttpErrorResponse({ status: 409, error: { message: 'Yêu cầu đã được xử lý.' } }),
      ),
    );
    click('Rút lại');
    expect(page.querySelector('.message')?.textContent).toContain('Yêu cầu đã được xử lý.');
    expect(api.sent).toHaveBeenCalledTimes(3);
  });

  it('reads the list again when an answer arrives, and says when it cannot', () => {
    api.sent.and.returnValue(throwError(() => new Error('offline')));
    live.next();
    fixture.detectChanges();
    expect(page.querySelector('[role=alert]')?.textContent).toContain('Không tải được danh sách');
    api.sent.and.returnValue(of([]));
    click('Thử lại');
    expect(rows()).toEqual(['Không có yêu cầu nào.']);
  });
});
