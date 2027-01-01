import { ComponentFixture, TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { submission, summary, TODAY, work } from './my-work.testing';
import { BoardColumns, WorkCardsComponent } from './work-cards.component';

describe('WorkCardsComponent', () => {
  let fixture: ComponentFixture<WorkCardsComponent>;
  const root = () => fixture.nativeElement as HTMLElement;
  const column = (index: number) => root().querySelectorAll<HTMLElement>('.column')[index];

  function render(columns: Partial<BoardColumns>): void {
    fixture = TestBed.createComponent(WorkCardsComponent);
    TestBed.inject(I18nService).setLanguage('vi');
    const inputs = {
      columns: { NEW: [], DOING: [], REVIEW: [], CLOSED: [], ...columns },
      counts: summary().columns,
      today: TODAY,
      me: 'e1',
    };
    for (const [name, value] of Object.entries(inputs)) fixture.componentRef.setInput(name, value);
    fixture.detectChanges();
  }

  it('says a column is empty only when the count says so', () => {
    render({});
    expect(column(2).querySelector('.none')!.textContent).toContain('Không có hồ sơ nào đang chờ');
    expect(column(1).querySelector('.none')!.textContent).toContain('Đang tải');
  });

  it('shows why a result came back, and no empty colon without a reason', () => {
    const back = { group: 'FIX' as const, status: 'REJECTED' as const };
    render({
      DOING: [
        work({ id: 'a', ...back, latestSubmission: submission('UNDER_REVIEW', 'Thiếu chữ ký') }),
        work({ id: 'b', ...back, latestSubmission: submission('UNDER_REVIEW') }),
        work({
          id: 'c',
          group: 'FIX',
          wrongCode: { transactionCode: 'GD9', reason: 'CUSTOMER_MISMATCH' },
        }),
      ],
    });
    const says = [...root().querySelectorAll('.say')].map((say) => say.textContent!.trim());
    expect(says[0]).toBe('Bị trả lại: Thiếu chữ ký');
    expect(says[1]).toBe('Bị trả lại');
    expect(says[2]).toContain('GD9');
  });

  it('keeps the closed column folded until it is opened', () => {
    render({ CLOSED: [work({ column: 'CLOSED', status: 'DONE', group: 'WON' })] });
    expect(column(3).classList).toContain('is-folded');
    column(3).querySelector<HTMLButtonElement>('.fold')!.click();
    fixture.detectChanges();
    expect(column(3).classList).not.toContain('is-folded');
  });

  it('asks for the rest of a column and for the action of a card', () => {
    const late = work({ effectiveDeadline: '2027-01-10' });
    render({ DOING: [late, work({ id: 'w2', effectiveDeadline: null })] });
    const more = jasmine.createSpy();
    const act = jasmine.createSpy();
    fixture.componentInstance.more.subscribe(more);
    fixture.componentInstance.act.subscribe(act);
    const button = column(1).querySelector<HTMLButtonElement>('.more')!;
    expect(button.textContent).toContain('7');
    button.click();
    expect(more).toHaveBeenCalledOnceWith('DOING');
    column(1).querySelector<HTMLButtonElement>('footer button')!.click();
    column(1).querySelector<HTMLElement>('.card')!.click();
    expect(act.calls.allArgs().map(([event]) => event.action)).toEqual(['submit', 'view']);
  });

  it('names when a waiting result was sent', () => {
    render({
      REVIEW: [
        work({ column: 'REVIEW', status: 'SUBMITTED', latestSubmission: submission('SUBMITTED') }),
      ],
    });
    expect(column(2).querySelector('.date')!.textContent).toContain('chờ 3 ngày');
  });
});
