import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { SubmissionDetail } from '../../core/result-submission.models';
import { WorkDetail } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { CloseWorkDialogComponent } from './close-work-dialog.component';
import { code, detail, submitted } from './work-panel.testing';

describe('CloseWorkDialogComponent', () => {
  let fixture: ComponentFixture<CloseWorkDialogComponent>;
  let works: jasmine.SpyObj<WorkService>;
  const root = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const text = (): string => root().textContent!.replace(/\s+/g, ' ');
  const options = (): HTMLInputElement[] =>
    Array.from(root().querySelectorAll<HTMLInputElement>('input[type=radio]'));

  async function show(work: WorkDetail, latest: SubmissionDetail | null = null): Promise<void> {
    fixture = TestBed.createComponent(CloseWorkDialogComponent);
    fixture.componentRef.setInput('work', work);
    fixture.componentRef.setInput('latest', latest);
    await settle();
  }
  async function settle(): Promise<void> {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }
  async function choose(index: number): Promise<void> {
    options()[index].click();
    await settle();
  }
  async function write(reason: string): Promise<void> {
    const box = root().querySelector('textarea')!;
    box.value = reason;
    box.dispatchEvent(new Event('input'));
    await settle();
  }
  async function save(): Promise<void> {
    root().querySelector('form')!.dispatchEvent(new Event('submit'));
    await settle();
  }

  beforeEach(() => {
    works = jasmine.createSpyObj<WorkService>('WorkService', ['changeStatus']);
    works.changeStatus.and.returnValue(of(detail({ status: 'DONE' })));
    TestBed.configureTestingModule({ providers: [{ provide: WorkService, useValue: works }] });
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('asks to withdraw first while the result is under review', async () => {
    await show(detail({ status: 'SUBMITTED' }), submitted());
    const withdraw = jasmine.createSpy();
    fixture.componentInstance.withdraw.subscribe(withdraw);
    expect(text()).toContain('hồ sơ còn chờ thẩm định');
    expect(options().length).toBe(0);
    root().querySelector<HTMLButtonElement>('.button-primary')!.click();
    expect(withdraw).toHaveBeenCalled();
  });

  it('needs an outcome, and a reason when the work stops', async () => {
    await show(detail());
    await save();
    expect(text()).toContain('Chọn kết quả của công việc.');
    await choose(2);
    expect(text()).toContain('Ngừng công việc');
    await save();
    expect(text()).toContain('Ghi lý do ngừng công việc.');
    expect(works.changeStatus).not.toHaveBeenCalled();
    await write(' Gọi 5 lần ');
    await save();
    expect(works.changeStatus).toHaveBeenCalledWith('w1', {
      status: 'CANCELLED',
      outcome: 'UNREACHABLE',
      reason: 'Gọi 5 lần',
    });
  });

  it('warns about a success without a code and leads to the result', async () => {
    await show(detail());
    await choose(0);
    const first = jasmine.createSpy();
    fixture.componentInstance.submitFirst.subscribe(first);
    root().querySelector<HTMLButtonElement>('.warning .link')!.click();
    expect(first).toHaveBeenCalled();
    await save();
    expect(works.changeStatus).toHaveBeenCalledWith('w1', { status: 'DONE', outcome: 'SUCCESS' });
  });

  it('can mark the only waiting code of a refused work as a mistake', async () => {
    await show(detail({ transactions: [code('FT1')] }));
    await choose(1);
    expect(text()).toContain('Mã FT1 còn chờ Core.');
    root().querySelector<HTMLInputElement>('input[type=checkbox]')!.click();
    await settle();
    expect(text()).not.toContain('Mã FT1 còn chờ Core.');
    await write('Gõ nhầm');
    await save();
    expect(works.changeStatus).toHaveBeenCalledWith('w1', {
      status: 'DONE',
      outcome: 'REFUSED',
      reason: 'Gõ nhầm',
      mistakenTransactionIds: ['id-FT1'],
    });
  });

  it('offers only a success for campaign work, and keeps the form when saving fails', async () => {
    works.changeStatus.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409 })));
    await show(detail({ businessCampaignId: 'c1' }));
    expect(options().length).toBe(1);
    await choose(0);
    await save();
    expect(text()).toContain('Công việc vừa thay đổi.');
    expect(root().querySelector<HTMLButtonElement>('.button-primary')!.disabled).toBeFalse();
  });

  it('closes with Escape', async () => {
    await show(detail());
    const closed = jasmine.createSpy();
    fixture.componentInstance.closed.subscribe(closed);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(closed).toHaveBeenCalled();
  });
});
