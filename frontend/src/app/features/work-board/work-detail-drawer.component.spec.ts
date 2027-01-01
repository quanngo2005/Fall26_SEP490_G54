import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { EmployeeService } from '../../core/employee.service';
import { HandoverService } from '../../core/handover.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { MySubmissionService } from '../../core/my-submission.service';
import { ResultSubmissionService } from '../../core/result-submission.service';
import { WorkDetail } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import {
  code,
  detail,
  submissionContext,
  submitted,
  TODAY,
} from '../work-detail/work-panel.testing';
import { WorkDetailDrawerComponent } from './work-detail-drawer.component';

describe('WorkDetailDrawerComponent', () => {
  let fixture: ComponentFixture<WorkDetailDrawerComponent>;
  let works: jasmine.SpyObj<WorkService>;
  let api: jasmine.SpyObj<ResultSubmissionService>;
  let me = 'e1';
  const changed = jasmine.createSpy('changed');
  const root = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const text = (): string => root().textContent!.replace(/\s+/g, ' ');
  const button = (label: string): HTMLButtonElement | undefined =>
    Array.from(root().querySelectorAll('button')).find((b) => b.textContent!.trim() === label);

  async function settle(): Promise<void> {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }
  async function show(work: WorkDetail, startSubmit = false): Promise<void> {
    works.detail.and.returnValue(of(work));
    fixture = TestBed.createComponent(WorkDetailDrawerComponent);
    fixture.componentRef.setInput('workId', work.id);
    fixture.componentRef.setInput('today', TODAY);
    fixture.componentRef.setInput('startSubmit', startSubmit);
    fixture.componentInstance.changed.subscribe(changed);
    await settle();
  }
  async function click(label: string): Promise<void> {
    button(label)!.click();
    await settle();
  }

  beforeEach(() => {
    me = 'e1';
    changed.calls.reset();
    works = jasmine.createSpyObj<WorkService>('WorkService', [
      'detail',
      'activities',
      'serviceHistory',
      'changeStatus',
      'setChecklistItem',
    ]);
    works.activities.and.returnValue(of([]));
    works.serviceHistory.and.returnValue(
      of({ customerCif: '0001', unavailableReason: null, items: [] }),
    );
    works.changeStatus.and.returnValue(of(detail()));
    api = jasmine.createSpyObj<ResultSubmissionService>('ResultSubmissionService', [
      'getSubmissionsByWork',
      'getSubmissionContext',
      'withdraw',
      'removeTransactionCode',
    ]);
    api.getSubmissionsByWork.and.returnValue(of([]));
    api.getSubmissionContext.and.returnValue(of(submissionContext()));
    TestBed.configureTestingModule({
      providers: [
        { provide: WorkService, useValue: works },
        { provide: ResultSubmissionService, useValue: api },
        { provide: EmployeeService, useValue: { me: () => of({ id: me }) } },
        { provide: HandoverService, useValue: { recipients: () => of([]) } },
        { provide: MySubmissionService, useValue: {} },
      ],
    });
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('shows the customer, the service and the facts', async () => {
    await show(
      detail({
        customerPhone: '0900000001',
        businessCampaignId: 'c1',
        businessCampaignCode: 'CD-1',
        businessCampaignName: 'Chiến dịch thẻ',
        creationSource: 'SELF',
        description: 'Gọi trước',
      }),
    );
    expect(root().querySelector('h2')!.textContent).toContain('Trần Thị B');
    expect(text()).toContain('Mở thẻ tín dụng Gold · WRK-1');
    expect(root().querySelector('a')!.getAttribute('href')).toBe('tel:0900000001');
    expect(text()).toContain('CD-1 Chiến dịch thẻ');
    expect(text()).toContain('Tự tạo, không tính vào tỷ lệ đúng hạn');
    expect(text()).toContain('Gọi trước');
  });

  it('starts a new work, says so and refreshes the list', async () => {
    await show(detail({ status: 'NEW' }));
    await click('Bắt đầu');
    expect(works.changeStatus).toHaveBeenCalledWith('w1', { status: 'IN_PROGRESS' });
    expect(text()).toContain('Đã bắt đầu: Trần Thị B · Mở thẻ tín dụng Gold · WRK-1.');
    expect(changed).toHaveBeenCalledTimes(1);
    expect(works.detail).toHaveBeenCalledTimes(2);
  });

  it('opens the submit dialog at once only when the work can be submitted', async () => {
    await show(detail(), true);
    expect(root().querySelector('app-submit-result-dialog')).not.toBeNull();
    await show(detail({ status: 'SUBMITTED' }), true);
    expect(root().querySelector('app-submit-result-dialog')).toBeNull();
  });

  it('locks what a pending result blocks and withdraws it', async () => {
    api.getSubmissionsByWork.and.returnValue(of([submitted()]));
    api.withdraw.and.returnValue(of({ submissionId: 's1', workId: 'w1', status: 'WITHDRAWN' }));
    await show(detail({ status: 'SUBMITTED' }));
    expect(button('Đóng hoặc ngừng')!.disabled).toBeTrue();
    expect(text()).toContain('Hồ sơ còn chờ thẩm định');
    await click('Thu hồi hồ sơ');
    expect(api.withdraw).toHaveBeenCalledWith('s1');
    expect(text()).toContain('Đã thu hồi hồ sơ');
  });

  it('shows a refused action and reloads the work', async () => {
    api.removeTransactionCode.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 409 })),
    );
    await show(detail({ transactions: [code('FT1'), code('FT2')] }));
    await click('Gỡ');
    expect(api.removeTransactionCode).toHaveBeenCalledWith('w1', 'id-FT1');
    expect(text()).toContain('Công việc vừa thay đổi.');
    expect(works.detail).toHaveBeenCalledTimes(2);
    expect(changed).not.toHaveBeenCalled();
  });

  it('gives the manager review, transfer and exclusion, never the work of the employee', async () => {
    me = 'boss';
    api.getSubmissionsByWork.and.returnValue(of([submitted()]));
    const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    await show(detail({ status: 'SUBMITTED', canEditPlan: true }));
    expect(button('Thu hồi hồ sơ')).toBeUndefined();
    expect(button('Chuyển công việc')!.disabled).toBeTrue();
    expect(button('Sửa kế hoạch')).toBeDefined();
    await click('Thẩm định');
    expect(navigate).toHaveBeenCalledWith(['/review-verify'], {
      state: { submissionId: 's1' },
      onSameUrlNavigation: 'reload',
    });

    await show(detail({ status: 'CANCELLED', outcome: 'DISCONTINUED' }));
    await click('Loại khỏi tỷ lệ đúng hạn');
    expect(root().querySelector('app-reopen-work-dialog')).not.toBeNull();
  });

  it('opens the close, reopen, CIF, handover and plan dialogs', async () => {
    await show(detail({ canEditPlan: true }));
    for (const [label, selector] of [
      ['Đóng hoặc ngừng', 'app-close-work-dialog'],
      ['Sửa', 'app-correct-cif-dialog'],
      ['Đề nghị bàn giao', 'app-handover-dialog'],
      ['Sửa kế hoạch', 'app-work-plan-dialog'],
    ]) {
      await click(label);
      expect(root().querySelector(selector)).withContext(selector).not.toBeNull();
      document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
      await settle();
      expect(root().querySelector(selector)).withContext(selector).toBeNull();
    }
    await show(detail({ status: 'DONE', outcome: 'SUCCESS', canReopen: true }));
    await click('Mở lại');
    expect(root().querySelector('app-reopen-work-dialog')).not.toBeNull();
  });

  it('ticks the checklist and takes the tick back when it fails', async () => {
    const items = [{ id: 'i1', title: 'Gọi khách', isDone: false, sortOrder: 1, doneAt: null }];
    const work = detail({ checklistItems: items, canUpdateChecklist: true });
    works.setChecklistItem.and.returnValue(
      of({ ...work, checklistItems: [{ ...items[0], isDone: true }] }),
    );
    await show(work);
    const box = (): HTMLInputElement => root().querySelector('.checklist input')!;
    box().click();
    await settle();
    expect(text()).toContain('1/1 mục đã xong');
    works.setChecklistItem.and.returnValue(throwError(() => new Error()));
    await show(work);
    box().click();
    await settle();
    expect(box().checked).toBeFalse();
  });

  it('keeps the panel when only the submissions fail, and retries a failed work', async () => {
    api.getSubmissionsByWork.and.returnValue(throwError(() => new Error()));
    await show(detail());
    expect(text()).toContain('Chưa tải được các lần nộp.');
    await show(detail());
    works.detail.and.returnValue(throwError(() => new Error()));
    fixture.componentRef.setInput('workId', 'w2');
    await settle();
    expect(text()).toContain('Không tải được công việc này.');
    works.detail.and.returnValue(of(detail({ id: 'w2' })));
    await click('Thử lại');
    expect(text()).toContain('WRK-1');
  });

  it('closes with Escape', async () => {
    await show(detail());
    const closed = jasmine.createSpy();
    fixture.componentInstance.closed.subscribe(closed);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(closed).toHaveBeenCalled();
  });
});
