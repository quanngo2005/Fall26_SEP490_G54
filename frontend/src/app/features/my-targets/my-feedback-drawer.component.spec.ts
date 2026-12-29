import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { MyTargetFeedback, MyTargetKpi } from '../../core/my-targets.models';
import { MyTargetsService } from '../../core/my-targets.service';
import { MyFeedbackDrawerComponent } from './my-feedback-drawer.component';

const KPI: MyTargetKpi = {
  kpiId: 'k1',
  kpiCode: 'KPI_ACC_OPEN',
  kpiName: 'Số tài khoản mở mới',
  unit: 'TK',
  aggregationType: 'SUM',
  year: 126,
  q1: 27,
  q2: 33,
  q3: 32,
  q4: 34,
  previousYearTarget: 120,
  previousYearActual: 205,
  previousYearQuarters: [47, 50, 52, null],
  changed: false,
  changedOldValue: null,
  changedNewValue: null,
  hasFeedback: true,
  feedbackAnswered: true,
  secondary: { year: 6, quarters: [3, 3, 0, 0] },
};
const SENT: MyTargetFeedback = {
  id: 'f1',
  year: 2027,
  kpiId: 'k1',
  kpiCode: 'KPI_ACC_OPEN',
  kpiName: 'Số tài khoản mở mới',
  unit: 'TK',
  aggregationType: 'SUM',
  employeeId: 'e1',
  employeeCode: 'NV1',
  employeeName: 'An',
  reason: 'Tháng 2 nghỉ Tết',
  currentYear: 126,
  currentQuarters: [27, 33, 32, 34],
  proposedYear: 126,
  proposedQuarters: [22, 38, 32, 34],
  reply: 'Đồng ý',
  repliedByName: 'Trần Minh Đức',
  repliedAt: '2027-01-18T07:05:00Z',
  createdAt: '2027-01-18T02:20:00Z',
};

describe('MyFeedbackDrawerComponent', () => {
  let api: jasmine.SpyObj<MyTargetsService>;
  let fixture: ComponentFixture<MyFeedbackDrawerComponent>;
  let page: HTMLElement;
  let sent: jasmine.Spy;
  const shown = (el: Element | null) => (el?.textContent ?? '').replace(/\s+/g, ' ').trim();

  function create(kpi: Partial<MyTargetKpi> = {}): void {
    TestBed.configureTestingModule({ providers: [{ provide: MyTargetsService, useValue: api }] });
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(MyFeedbackDrawerComponent);
    fixture.componentRef.setInput('kpi', { ...KPI, ...kpi });
    fixture.componentRef.setInput('year', 2027);
    fixture.componentRef.setInput('manager', 'Trần Minh Đức');
    sent = jasmine.createSpy('sent');
    fixture.componentInstance.sent.subscribe(sent);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  }
  const type = (label: string, value: string) => {
    const box = page.querySelector<HTMLInputElement>(`[aria-label="Đề xuất ${label}"]`)!;
    box.value = value;
    box.dispatchEvent(new Event('input'));
  };
  const reason = (value: string) => {
    const box = page.querySelector('textarea')!;
    box.value = value;
    box.dispatchEvent(new Event('input'));
  };
  const send = () => {
    page.querySelector<HTMLButtonElement>('.button-primary')!.click();
    fixture.detectChanges();
  };

  beforeEach(() => {
    api = jasmine.createSpyObj<MyTargetsService>('MyTargetsService', ['feedback', 'myFeedback']);
    api.feedback.and.returnValue(of(SENT));
    api.myFeedback.and.returnValue(of([SENT]));
  });

  it('shows the numbers, the secondary target, and what was said before with the reply', () => {
    create();
    const rows = [...page.querySelectorAll('tbody tr')].map((tr) =>
      [...tr.children].map(shown).join(' ').replace(/ +/g, ' ').trim(),
    );
    expect(rows[0]).toBe('Được giao 27 33 32 34 126');
    expect(rows[1]).toBe('Chỉ tiêu phụ +3 +3 +6');
    expect(rows[2]).toBe('Thực đạt 2026 47 50 52 — 205');
    const [mine, reply] = [...page.querySelectorAll('article')].map(shown);
    expect(mine).toContain('Quý 1 27 → 22');
    expect(mine).toContain('Quý 2 33 → 38');
    expect(mine).not.toContain('Cả năm');
    expect(mine).toContain('Tháng 2 nghỉ Tết');
    expect(reply).toContain('Trần Minh Đức');
    expect(reply).toContain('Đồng ý');
  });

  it('needs a reason, and keeps what was assigned in the quarters left empty', () => {
    create();
    send();
    expect(page.querySelector('[role=alert]')?.textContent).toContain('Lý do góp ý là bắt buộc');
    reason('Nghỉ Tết dài');
    type('Quý 1', '22');
    type('Quý 2', '38');
    send();
    expect(api.feedback).toHaveBeenCalledWith(2027, {
      kpiId: 'k1',
      reason: 'Nghỉ Tết dài',
      proposedYear: 126,
      proposedQ1: 22,
      proposedQ2: 38,
      proposedQ3: 32,
      proposedQ4: 34,
    });
    expect(sent).toHaveBeenCalled();
  });

  it('refuses a year its quarters do not make, and a number it cannot read', () => {
    create();
    reason('Giảm');
    type('Quý 1', '22');
    type('Cả năm', '126');
    send();
    expect(page.querySelector('[role=alert]')?.textContent).toContain('Tổng 4 quý phải bằng');
    type('Quý 1', 'abc');
    send();
    expect(page.querySelector('[role=alert]')?.textContent).toContain('không hợp lệ');
    expect(api.feedback).not.toHaveBeenCalled();
  });

  it('may propose the year alone, and money in triệu', () => {
    create({ unit: 'VND', aggregationType: 'BALANCE', secondary: null });
    reason('Có khách lớn');
    type('Cả năm', '34.000');
    send();
    expect(api.feedback.calls.mostRecent().args[1]).toEqual(
      jasmine.objectContaining({ proposedYear: 34e9, proposedQ1: null, proposedQ4: null }),
    );
    type('Quý 4', '33.000');
    send();
    expect(page.querySelector('[role=alert]')?.textContent).toContain('Quý 4 phải bằng cả năm');
  });

  it('says what the server refuses, and when the conversation cannot be loaded', () => {
    api.myFeedback.and.returnValue(throwError(() => new Error('down')));
    api.feedback.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 422, error: { message: 'Sai tổng' } })),
    );
    create();
    expect(page.textContent).toContain('Không tải được góp ý đã gửi.');
    reason('Giảm');
    send();
    expect(page.querySelector('.form-error')?.textContent).toContain('Sai tổng');
    expect(sent).not.toHaveBeenCalled();
  });
});
