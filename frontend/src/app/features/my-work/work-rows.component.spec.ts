import { ComponentFixture, TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { WorkListItem } from '../../core/work.models';
import { submission, TODAY, work } from './my-work.testing';
import { WorkActionEvent } from './my-work.utils';
import { WorkRowsComponent } from './work-rows.component';

describe('WorkRowsComponent', () => {
  let fixture: ComponentFixture<WorkRowsComponent>;
  const root = () => fixture.nativeElement as HTMLElement;
  const text = () => root().textContent!.replace(/\s+/g, ' ');

  function render(works: WorkListItem[], inputs: Record<string, unknown> = {}): void {
    fixture = TestBed.createComponent(WorkRowsComponent);
    TestBed.inject(I18nService).setLanguage('vi');
    for (const [name, value] of Object.entries({ works, today: TODAY, me: 'e1', ...inputs })) {
      fixture.componentRef.setInput(name, value);
    }
    fixture.detectChanges();
  }

  it('cuts the page where the group changes and shows the count of the whole group', () => {
    render(
      [
        work({ id: 'a', group: 'LATE', effectiveDeadline: '2027-01-10' }),
        work({ id: 'b' }),
        work({ id: 'c', effectiveDeadline: null }),
      ],
      { layout: 'groups', groupCounts: { LATE: 1, NEXT: 12 } },
    );
    expect(text()).toContain('Quá hạn 1');
    expect(text()).toContain('Sắp tới 12');
    expect(text()).toContain('quá 8 ngày');
    expect(text()).toContain('còn 2 ngày');
  });

  it('sends the action of the button, and "view" for a click on the row', () => {
    render([work()]);
    const events: WorkActionEvent['action'][] = [];
    fixture.componentInstance.act.subscribe((event) => events.push(event.action));
    const buttons = [...root().querySelectorAll<HTMLButtonElement>('tbody button')];
    buttons.find((button) => button.textContent!.includes('Nộp kết quả'))!.click();
    root().querySelector<HTMLElement>('tbody tr')!.click();
    expect(events).toEqual(['submit', 'view']);
  });

  it('names the assignee and the source for a manager, in both languages', () => {
    render([work({ campaignCode: 'CD-01', businessCampaignId: 'c1' }), work({ id: 'w2' })], {
      layout: 'team',
      me: 'm1',
    });
    expect(text()).toContain('Nguyễn Văn A');
    expect(text()).toContain('CD-01');
    expect(text()).toContain('Chuyển việc');
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(text()).not.toContain('Chuyển việc');
  });

  it('shows the version, the day it was sent and what Core said about the code', () => {
    const kpi = (status: 'CONFIRMED' | 'NEEDS_REVIEW' | 'WAITING_CORE', reason: string | null) => ({
      status,
      matchedCount: 1,
      totalCount: 2,
      reason,
    });
    render(
      [
        work({ id: 'a', transactionCode: 'GD01', kpi: kpi('CONFIRMED', null) }),
        work({ id: 'b', transactionCode: 'GD02', kpi: kpi('NEEDS_REVIEW', 'PRODUCT_MISMATCH') }),
        work({ id: 'c', transactionCode: 'GD03', kpi: kpi('WAITING_CORE', null) }),
      ].map((item) => ({ ...item, latestSubmission: submission('APPROVED') })),
      { layout: 'results' },
    );
    expect(text()).toContain('Lần nộp 2');
    expect(text()).toContain('GD01');
    expect(text()).toContain('1/2');
  });

  it('keeps an ended work out of the deadline colours and shows its outcome', () => {
    render([work({ column: 'CLOSED', status: 'DONE', group: 'WON', outcome: 'SUCCESS' })], {
      layout: 'groups',
      showOutcome: true,
      groupCounts: { WON: 1 },
    });
    expect(text()).toContain('Thành công');
  });
});
