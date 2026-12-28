import { Component } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { EmployeePlan } from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { EmployeeDetail } from '../../../core/employee.models';
import { EmployeeService } from '../../../core/employee.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { MyTargetFeedback } from '../../../core/my-targets.models';
import { MyTargetsService } from '../../../core/my-targets.service';
import { NotificationService } from '../../../core/notification.service';
import { adjustment, customers, shownText } from '../../../core/target-change.testing';
import { TargetChangeService } from '../../../core/target-change.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { EmployeeFeedbackPageComponent } from './employee-feedback-page.component';
import { FeedbackButtonComponent } from './feedback-button.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const feedback = (more: Partial<MyTargetFeedback> = {}): MyTargetFeedback => ({
  id: 'f1',
  year: 2026,
  kpiId: 'k1',
  kpiCode: 'KPI_NEW_CUST',
  kpiName: 'Khách hàng mới',
  unit: 'KH',
  aggregationType: 'SUM',
  employeeId: 'a',
  employeeCode: 'NV1',
  employeeName: 'An',
  reason: 'Dời 5 khách sang quý 4',
  currentYear: 96,
  currentQuarters: [24, 24, 24, 24],
  proposedYear: 90,
  proposedQuarters: [24, 24, 19, 23],
  reply: null,
  repliedByName: null,
  repliedAt: null,
  createdAt: '2026-11-18T02:20:00Z',
  ...more,
});
const answered = feedback({
  id: 'f2',
  employeeId: 'b',
  employeeName: 'Bình',
  proposedYear: null,
  proposedQuarters: [null, null, null, null],
  reply: 'Đã ghi nhận',
  repliedByName: 'Đức',
  repliedAt: '2026-11-19T02:20:00Z',
});

describe('EmployeeFeedbackPageComponent', () => {
  let api: jasmine.SpyObj<MyTargetsService>;
  let navigate: jasmine.Spy;
  let live: Subject<unknown>;
  let fixture: ComponentFixture<EmployeeFeedbackPageComponent>;
  let page: HTMLElement;

  const row = (name: string) =>
    [...page.querySelectorAll('tbody tr')].find((r) => r.textContent?.includes(name));
  const button = (text: string) =>
    [...page.querySelectorAll('button')].find((b) => b.textContent?.includes(text))!;
  const click = (text: string) => {
    button(text).click();
    fixture.detectChanges();
  };

  function create(list: MyTargetFeedback[], year: string | null = '2026'): void {
    api.received.and.returnValue(of(list));
    TestBed.configureTestingModule({
      providers: [
        { provide: MyTargetsService, useValue: api },
        { provide: NotificationService, useValue: { targetChanges: live } },
        {
          provide: TargetChangeService,
          useValue: { adjustment: () => of(adjustment({ kpis: [customers()] })) },
        },
        {
          provide: EmployeePlanService,
          useValue: { get: () => throwError(() => new Error('down')) as unknown as EmployeePlan },
        },
        {
          provide: EmployeeService,
          useValue: {
            me: () => of({ departmentId: 'd1', departmentName: 'PGD Hàng Đậu' } as EmployeeDetail),
          },
        },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap(year ? { year } : {}) } },
        },
      ],
    }).overrideComponent(EmployeeFeedbackPageComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(EmployeeFeedbackPageComponent);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  }

  beforeEach(() => {
    jasmine.clock().install();
    jasmine.clock().mockDate(new Date(2026, 10, 20, 10));
    live = new Subject();
    api = jasmine.createSpyObj<MyTargetsService>('MyTargetsService', ['received', 'reply']);
  });
  afterEach(() => jasmine.clock().uninstall());

  it('opens the first one to answer, with the numbers in effect next to the proposed ones', () => {
    create([answered, feedback()]);
    expect(shownText(row('An'))).toContain('24 → 19');
    expect(shownText(row('An'))).toContain('96 → 90 −6');
    expect(shownText(row('An'))).toContain('Chưa trả lời');
    expect(shownText(row('Bình'))).toContain('Đã trả lời');
    expect(shownText(row('Bình'))).not.toContain('→');
    const panel = shownText(page.querySelector('.talk'));
    expect(panel).toContain('Dời 5 khách sang quý 4');
    // without the plan of the department last year is not known, the rest still shows
    expect(panel).toContain('Quý 4/2025 —');
    expect(page.querySelector('app-adjust-sheet')?.textContent).toContain('1 góp ý chưa trả lời');
  });

  it('sends a reply once there is one', () => {
    create([feedback()]);
    expect(button('Gửi trả lời').disabled).toBeTrue();
    const box = page.querySelector('textarea')!;
    box.value = ' Đồng ý ';
    box.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    api.reply.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 500, error: { message: 'Lỗi' } })),
    );
    click('Gửi trả lời');
    expect(page.querySelector('.message')?.textContent).toContain('Không gửi được: Lỗi');
    expect(page.querySelector('textarea')?.value).toBe(' Đồng ý ');

    api.reply.and.returnValue(of({ ...answered, id: 'f1', employeeName: 'An', reply: 'Đồng ý' }));
    click('Gửi trả lời');
    expect(api.reply).toHaveBeenCalledWith('f1', 'Đồng ý');
    expect(page.querySelector('.message')?.textContent).toContain('Đã trả lời An.');
    expect(page.querySelector('textarea')).toBeNull();
    expect(page.querySelector('.answer')?.textContent).toContain('Đồng ý');
    expect(page.querySelector('app-adjust-sheet')?.textContent).toContain('Đã trả lời hết');
  });

  it('filters by status and goes to the adjusting of the KPI', () => {
    create([feedback(), answered]);
    click('Đã trả lời');
    expect(row('An')).toBeUndefined();
    click('Tất cả');
    click('Điều chỉnh chỉ tiêu');
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026, 'adjust'], {
      queryParams: { kpi: 'k1' },
    });
  });

  it('starts with the year still to answer when a notification opens it', () => {
    create([answered, feedback({ id: 'f3', year: 2027 })], null);
    expect(page.querySelector('.breadcrumb')?.textContent).toContain('2027');
    expect(shownText(row('An'))).toContain('Chưa trả lời');
    expect(row('Bình')).toBeUndefined();
  });

  it('says when there is nothing, when it fails, and reloads on a live notification', () => {
    create([]);
    expect(page.textContent).toContain('Không có góp ý nào.');
    api.received.and.returnValue(throwError(() => new Error('down')));
    live.next(null);
    fixture.detectChanges();
    expect(page.textContent).toContain('Không tải được góp ý.');
    api.received.and.returnValue(of([feedback()]));
    click('Thử lại');
    expect(row('An')).toBeDefined();
  });

  it('counts what is left to answer on the button of the plan', () => {
    api.received.and.returnValue(of([feedback(), answered, feedback({ id: 'f3', year: 2027 })]));
    TestBed.configureTestingModule({ providers: [{ provide: MyTargetsService, useValue: api }] });
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    TestBed.inject(I18nService).setLanguage('vi');
    const own = TestBed.createComponent(FeedbackButtonComponent);
    own.componentRef.setInput('department', 'd1');
    own.componentRef.setInput('year', 2026);
    own.detectChanges();
    const el = own.nativeElement as HTMLElement;
    expect(shownText(el.querySelector('button'))).toBe('Góp ý 1');
    el.querySelector('button')!.click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026, 'feedback']);
  });
});
