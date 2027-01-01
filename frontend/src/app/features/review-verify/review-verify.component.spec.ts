import { HttpErrorResponse } from '@angular/common/http';
import { Component, input, output, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, Subject, throwError } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { EmployeeService } from '../../core/employee.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { MySubmissionService } from '../../core/my-submission.service';
import { ResultSubmissionService } from '../../core/result-submission.service';
import { RouteStateService } from '../../core/route-state.service';
import {
  VerificationDecisionPayload,
  VerificationDecisionResult,
  VerificationQueueItem,
} from '../../core/verification.models';
import { VerificationService } from '../../core/verification.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { WorkDetailDrawerComponent } from '../work-board/work-detail-drawer.component';
import { code, submitted } from '../work-detail/work-panel.testing';
import { ReviewVerifyComponent } from './review-verify.component';
import { dossier, queued } from './review-verify.testing';
import { nextAfter, waitingDays } from './review-verify.utils';

@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}
@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-work-detail-drawer', template: 'drawer {{ workId() }}' })
class DrawerStub {
  readonly workId = input.required<string>();
  readonly today = input.required<string>();
  readonly openWork = output<string>();
  readonly closed = output<void>();
  readonly changed = output<void>();
}

describe('ReviewVerifyComponent', () => {
  let fixture: ComponentFixture<ReviewVerifyComponent>;
  let routeState: Subject<unknown>;
  const api = jasmine.createSpyObj<VerificationService>('VerificationService', [
    'queue',
    'dossier',
    'submitDecision',
  ]);
  const submissions = jasmine.createSpyObj<ResultSubmissionService>('ResultSubmissionService', [
    'getSubmissionsByWork',
  ]);
  const root = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const text = (): string => root().textContent!.replace(/\s+/g, ' ');
  const title = (): string => root().querySelector('h2')?.textContent?.trim() ?? '';

  const page = (...items: VerificationQueueItem[]) =>
    of({ items, totalCount: items.length, page: 1, pageSize: 50 });

  function show(): void {
    fixture = TestBed.createComponent(ReviewVerifyComponent);
    fixture.detectChanges();
  }
  function click(label: string): void {
    Array.from(root().querySelectorAll('button'))
      .find((item) => item.textContent?.trim().startsWith(label))!
      .click();
    fixture.detectChanges();
  }
  const sent = (): VerificationDecisionPayload => api.submitDecision.calls.mostRecent().args[1];

  beforeEach(() => {
    routeState = new Subject();
    api.queue.calls.reset();
    api.dossier.calls.reset();
    api.queue.and.returnValue(page(queued('a'), queued('b', { submissionNo: 2 })));
    api.dossier.and.callFake((id) =>
      of(dossier({ customerName: `Khách ${id}` }, { submissionId: id, workId: `w-${id}` })),
    );
    api.submitDecision.and.returnValue(of({ decision: 'APPROVED' } as VerificationDecisionResult));
    submissions.getSubmissionsByWork.and.callFake((workId) =>
      of([submitted({ id: workId.slice(2), workId })]),
    );
    TestBed.configureTestingModule({
      providers: [
        { provide: VerificationService, useValue: api },
        { provide: ResultSubmissionService, useValue: submissions },
        { provide: MySubmissionService, useValue: {} },
        { provide: EmployeeService, useValue: { me: () => of({ id: 'boss' }) } },
        { provide: AuthService, useValue: { currentUser: signal({ permissions: [] }) } },
        { provide: RouteStateService, useValue: { watchState: () => routeState } },
      ],
    });
    TestBed.overrideComponent(ReviewVerifyComponent, {
      remove: { imports: [SidebarComponent, HeaderComponent, WorkDetailDrawerComponent] },
      add: { imports: [SidebarStub, HeaderStub, DrawerStub] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('opens the oldest submission and another one on click', () => {
    show();
    expect(text()).toContain('2 hồ sơ chờ');
    expect(text()).toContain('lần 2');
    expect(title()).toBe('Khách a');
    click('Khách b');
    expect(title()).toBe('Khách b');
  });

  it('opens the submission it was asked for, also when already on the page', () => {
    show();
    routeState.next({ submissionId: 'z' });
    fixture.detectChanges();
    expect(title()).toBe('Khách z');
  });

  it('approves, names the customer and goes to the next submission', () => {
    show();
    api.queue.and.returnValue(page(queued('b')));
    click('Duyệt hồ sơ');
    expect(sent().decision).toBe('APPROVED');
    expect(text()).toContain('Đã duyệt hồ sơ: Khách a · Mở thẻ · WRK-1. KPI chờ file Core.');
    expect(title()).toBe('Khách b');
  });

  it('tells that a wrong code still keeps the KPI away', () => {
    api.queue.and.returnValue(page(queued('a')));
    api.dossier.and.returnValue(
      of(
        dossier(
          { transactions: [code('FT1', 'NOT_MATCHED', 'CUSTOMER_MISMATCH')] },
          { submissionId: 'a', workId: 'w-a' },
        ),
      ),
    );
    show();
    api.queue.and.returnValue(page());
    click('Duyệt hồ sơ');
    expect(text()).toContain('Mã còn sai nên chưa tính KPI.');
    expect(text()).toContain('Không còn hồ sơ nào chờ thẩm định.');
  });

  it('reads the submission again when somebody was faster, and keeps it on other failures', () => {
    show();
    const fail = (status: number, errorCode = ''): Observable<never> =>
      throwError(() => new HttpErrorResponse({ status, error: { errorCode } }));
    api.submitDecision.and.returnValue(fail(409));
    click('Duyệt hồ sơ');
    expect(text()).toContain('Hồ sơ vừa thay đổi.');
    expect(api.dossier).toHaveBeenCalledTimes(2);
    api.submitDecision.and.returnValue(fail(422, 'MAKER_CANNOT_BE_CHECKER'));
    click('Duyệt hồ sơ');
    expect(text()).toContain('Bạn là người nộp');
    api.submitDecision.and.returnValue(fail(400, 'VALIDATION_ERROR'));
    click('Duyệt hồ sơ');
    expect(text()).toContain('đã qua theo ngày của hệ thống');
    api.submitDecision.and.returnValue(fail(500));
    click('Duyệt hồ sơ');
    expect(text()).toContain('Chưa lưu được quyết định.');
    expect(api.dossier).toHaveBeenCalledTimes(2);
    expect(title()).toBe('Khách a');
  });

  it('shows failures of the list and of one submission with a way to try again', () => {
    api.queue.and.returnValue(throwError(() => new Error()));
    show();
    expect(text()).toContain('Chưa tải được danh sách hồ sơ chờ.');
    api.queue.and.returnValue(page(queued('a')));
    api.dossier.and.returnValue(throwError(() => new Error()));
    click('Thử lại');
    expect(text()).toContain('Chưa tải được hồ sơ này.');
    api.dossier.and.returnValue(of(dossier({}, { submissionId: 'a', workId: 'w-a' })));
    click('Thử lại');
    expect(title()).toBe('Trần Thị B');
  });

  it('adds the next page to the list', () => {
    api.queue.and.returnValue(of({ items: [queued('a')], totalCount: 2, page: 1, pageSize: 50 }));
    show();
    api.queue.and.returnValue(of({ items: [queued('b')], totalCount: 2, page: 2, pageSize: 50 }));
    click('Xem thêm');
    expect(api.queue.calls.mostRecent().args).toEqual([2, 50]);
    expect(root().querySelectorAll('.item').length).toBe(2);
    expect(title()).toBe('Khách a');
  });

  it('counts waiting days and picks the neighbour', () => {
    expect(waitingDays('2027-01-15T23:30:00+07:00', '2027-01-18')).toBe(3);
    expect(waitingDays('2027-01-19T00:00:00+07:00', '2027-01-18')).toBe(0);
    const list = [queued('a'), queued('b')];
    expect(nextAfter(list, 'a')).toBe('b');
    expect(nextAfter(list, 'b')).toBe('a');
    expect(nextAfter([queued('a')], 'a')).toBeNull();
  });
});
