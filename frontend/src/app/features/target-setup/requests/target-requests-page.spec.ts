import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { By } from '@angular/platform-browser';
import { Router } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { DepartmentService } from '../../../core/department.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { NotificationService } from '../../../core/notification.service';
import { TargetChangeRequest } from '../../../core/target-change.models';
import { TargetChangeService } from '../../../core/target-change.service';
import {
  adjustment,
  changeRequest,
  customers,
  documents,
  shownText,
} from '../../../core/target-change.testing';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { PlanTabsComponent } from './plan-tabs.component';
import { RequestDetailComponent } from './request-detail.component';
import { TargetRequestsPageComponent } from './target-requests-page.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const month = changeRequest();
const ratio = changeRequest({
  id: 'r2',
  departmentId: 'd2',
  departmentName: 'PGD Cổ Linh',
  kind: 'RATIO',
  period: 'Q4',
  kpiName: 'Hồ sơ đúng quy trình',
  unit: '%',
  reasonType: 'HANDOVER',
  lines: [
    { employeeId: 'a', employeeCode: 'NV1', employeeName: 'An', from: 98, to: 95 },
    { employeeId: 'b', employeeCode: 'NV2', employeeName: 'Bình', from: 98, to: 98 },
  ],
});
const extra = changeRequest({
  id: 'r3',
  kind: 'SECONDARY',
  period: 'Q4',
  reasonType: 'NEW_CUSTOMERS',
  lines: [
    { employeeId: 'b', employeeCode: 'NV2', employeeName: 'Bình', from: 2, to: 4 },
    { employeeId: 'c', employeeCode: 'NV3', employeeName: 'Chi', from: 0, to: 2 },
  ],
});
const rejected = changeRequest({
  id: 'r4',
  status: 'REJECTED',
  decidedBy: 'Nguyễn Văn An',
  decidedAt: '2026-11-19T10:00:00',
  decisionNote: 'Chưa rõ lý do',
});

describe('TargetRequestsPageComponent', () => {
  const live = new Subject<void>();
  let api: jasmine.SpyObj<TargetChangeService>;
  let navigate: jasmine.Spy;
  let fixture: ComponentFixture<TargetRequestsPageComponent>;
  let page: HTMLElement;

  const text = (selector: string): string => shownText(page.querySelector(selector));
  const click = (selector: string, label: string): void => {
    [...page.querySelectorAll<HTMLButtonElement>(selector)]
      .find((b) => b.textContent?.includes(label))!
      .click();
    settle();
  };
  const settle = (): void => {
    fixture.detectChanges();
    TestBed.tick();
    fixture.detectChanges();
  };

  function create(requests: TargetChangeRequest[] = [month, ratio, extra, rejected]): void {
    api.received.and.returnValue(of(requests));
    api.detail.and.callFake((id) => {
      const request = requests.find((r) => r.id === id)!;
      return of({
        request,
        adjustment: adjustment({ kpis: [request.kind === 'RATIO' ? documents() : customers()] }),
      });
    });
    TestBed.configureTestingModule({
      providers: [
        { provide: TargetChangeService, useValue: api },
        { provide: NotificationService, useValue: { targetChanges: live } },
        {
          provide: DepartmentService,
          useValue: {
            list: () =>
              of({ items: [{ id: 'b1', levelType: 'BRANCH' }], totalCount: 1, totalPages: 1 }),
          },
        },
      ],
    }).overrideComponent(TargetRequestsPageComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(TargetRequestsPageComponent);
    page = fixture.nativeElement as HTMLElement;
    settle();
  }

  beforeEach(() => {
    jasmine.clock().install();
    jasmine.clock().mockDate(new Date(2026, 10, 20, 10));
    api = jasmine.createSpyObj<TargetChangeService>('TargetChangeService', [
      'received',
      'detail',
      'decide',
    ]);
  });

  afterEach(() => jasmine.clock().uninstall());

  it('opens the first waiting request with what it does to the month', () => {
    create();
    expect(api.received).toHaveBeenCalledWith('b1');
    const { debugElement } = fixture;
    expect(debugElement.query(By.directive(PlanTabsComponent)).componentInstance.waiting()).toBe(3);
    expect(
      debugElement.query(By.directive(RequestDetailComponent)).componentInstance.detail().request
        .id,
    ).toBe('r1');
    expect(page.querySelectorAll('ul[aria-label] li').length).toBe(3);
    expect(text('app-plan-tabs')).toContain('Yêu cầu chờ duyệt 3');
    expect(text('app-request-detail header')).toContain('Tháng 11/2026 · ngày 20/30');
    const summary = text('app-request-detail dl');
    expect(summary).toContain('Chỉ tiêu phòng tháng 11 24 Giữ nguyên');
    expect(summary).toContain('Thực đạt tháng 11 22 / 24 91,6%');
    // Bình had 9 of 8; with 10 to reach nobody but Chi is there
    expect(summary).toContain('Nhân viên đạt tháng 11 2 → 1 / 3');
    expect(summary).toContain('Tỷ lệ đạt của An 62,5% → 83,3% Tăng 20,8 điểm');
    expect(text('.reason')).toContain('Phân công lại công việc An nhận thêm việc');
    const rows = [...page.querySelectorAll('app-adjust-grid tbody tr')];
    expect(rows[0].textContent).toContain('An');
    expect(rows[0].textContent).toContain('−2');
    expect(rows.at(-1)?.textContent).toContain('Cả phòng');
  });

  it('shows a ratio against the department and a secondary target against the forecast', () => {
    create();
    click('ul button', 'Hồ sơ đúng quy trình');
    expect(text('app-request-detail header')).toContain('KPI tỷ lệ thấp hơn chỉ tiêu phòng');
    const level = text('app-request-detail dl');
    expect(level).toContain('Chỉ tiêu phòng quý 4 98% Giữ nguyên');
    expect(level).toContain('Nhân viên thấp hơn phòng 0 → 1 An');
    expect(text('app-adjust-grid')).toContain('Thấp hơn 3 điểm');

    click('ul button', 'Giao thêm chỉ tiêu phụ');
    const added = text('app-request-detail dl');
    expect(added).toContain('Chỉ tiêu phòng quý 4 48 Giữ nguyên');
    expect(added).toContain('Chỉ tiêu phụ của phòng 2 → 6 Giao thêm 4');
    expect(added).toContain('Dự báo chỉ tiêu phụ');
  });

  it('approves, and moves on to the next request', () => {
    create();
    api.decide.and.returnValue(of({ ...month, status: 'APPROVED' }));
    click('app-request-detail button', 'Duyệt');
    expect(api.decide).toHaveBeenCalledWith('r1', 'approve', null);
    expect(text('.message')).toBe('Đã duyệt yêu cầu Khách hàng mới.');
    expect(text('app-plan-tabs')).toContain('Yêu cầu chờ duyệt 2');
    expect(text('app-request-detail header')).toContain('Hồ sơ đúng quy trình');
  });

  it('needs a comment to reject', () => {
    create();
    click('app-request-detail button', 'Từ chối');
    expect(text('app-request-detail [role=alert]')).toBe('Nhập ý kiến trước khi từ chối.');
    expect(api.decide).not.toHaveBeenCalled();

    const input = page.querySelector<HTMLInputElement>('app-request-detail input')!;
    input.value = '  Chưa có cam kết ';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    api.decide.and.returnValue(of({ ...month, status: 'REJECTED' }));
    click('app-request-detail button', 'Từ chối');
    expect(api.decide).toHaveBeenCalledWith('r1', 'reject', 'Chưa có cam kết');
    expect(text('.message')).toBe('Đã từ chối yêu cầu Khách hàng mới.');
    // the comment belonged to that request
    expect(page.querySelector<HTMLInputElement>('app-request-detail input')!.value).toBe('');
  });

  it('says why an answer was refused and reads the requests again', () => {
    create();
    api.decide.and.returnValue(
      throwError(
        () => new HttpErrorResponse({ status: 409, error: { message: 'Chỉ tiêu đã thay đổi.' } }),
      ),
    );
    click('app-request-detail button', 'Duyệt');
    expect(text('.message')).toBe('Không thực hiện được: Chỉ tiêu đã thay đổi.');
    expect(api.received).toHaveBeenCalledTimes(2);
  });

  it('shows answered requests without the buttons, and what expired only when there is any', () => {
    create();
    expect(text('.tools')).not.toContain('Hết hiệu lực');
    click('.tools button', 'Từ chối');
    expect(text('.closed')).toBe('Từ chối Nguyễn Văn An 10:00 19/11 Chưa rõ lý do');
    expect(page.querySelector('.answer')).toBeNull();
    // the year around an answered change has moved on
    expect(text('app-adjust-grid')).not.toContain('Cả năm 2026');

    api.received.and.returnValue(of([changeRequest({ status: 'EXPIRED' })]));
    live.next();
    settle();
    expect(text('.tools')).toContain('Hết hiệu lực 1');
    expect(page.textContent).toContain('Không có yêu cầu nào.');
  });

  it('filters by department and kind', () => {
    create();
    page.querySelectorAll<HTMLButtonElement>('.tools app-ui-select button')[0].click();
    fixture.detectChanges();
    [...page.querySelectorAll<HTMLElement>('li[role=option]')]
      .find((o) => o.textContent?.includes('PGD Cổ Linh'))!
      .click();
    settle();
    expect(page.querySelectorAll('ul[aria-label] li').length).toBe(1);
    click('app-plan-tabs button', 'Kế hoạch');
    expect(navigate).toHaveBeenCalledWith(['/target-setup']);
  });

  it('says when the requests or one of them cannot be read', () => {
    create();
    api.detail.and.returnValue(throwError(() => new Error('offline')));
    click('ul button', 'Hồ sơ đúng quy trình');
    expect(text('.split .state-card')).toContain('Không tải được');
    api.received.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 403, error: {} })),
    );
    fixture = TestBed.createComponent(TargetRequestsPageComponent);
    page = fixture.nativeElement as HTMLElement;
    settle();
    expect(text('[role=alert]')).toContain('Bạn không quản lý chi nhánh nào.');
  });
});
