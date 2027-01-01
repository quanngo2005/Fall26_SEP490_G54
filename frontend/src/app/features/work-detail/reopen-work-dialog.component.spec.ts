import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { WorkService } from '../../core/work.service';
import { ReopenWorkDialogComponent } from './reopen-work-dialog.component';
import { detail } from './work-panel.testing';

describe('ReopenWorkDialogComponent', () => {
  let fixture: ComponentFixture<ReopenWorkDialogComponent>;
  let works: jasmine.SpyObj<WorkService>;
  const root = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const text = (): string => root().textContent!.replace(/\s+/g, ' ');
  const stopped = detail({
    status: 'CANCELLED',
    outcome: 'UNREACHABLE',
    closing: { byName: 'A', at: '2027-01-17T09:05:00+07:00', reason: 'Gọi 5 lần' },
  });

  async function settle(): Promise<void> {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }
  async function show(mode: 'reopen' | 'exclude'): Promise<void> {
    fixture = TestBed.createComponent(ReopenWorkDialogComponent);
    fixture.componentRef.setInput('work', stopped);
    fixture.componentRef.setInput('mode', mode);
    await settle();
  }
  async function write(value: string): Promise<void> {
    const box = root().querySelector('textarea')!;
    box.value = value;
    box.dispatchEvent(new Event('input'));
    await settle();
  }
  async function save(): Promise<void> {
    root().querySelector('form')!.dispatchEvent(new Event('submit'));
    await settle();
  }

  beforeEach(() => {
    works = jasmine.createSpyObj<WorkService>('WorkService', [
      'changeStatus',
      'excludeFromOnTimeRate',
    ]);
    works.changeStatus.and.returnValue(of(detail()));
    TestBed.configureTestingModule({ providers: [{ provide: WorkService, useValue: works }] });
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('reopens with a reason; only a note must be written down', async () => {
    await show('reopen');
    expect(text()).toContain('Không liên lạc được');
    await save();
    expect(text()).toContain('Chọn lý do mở lại.');
    const radios = root().querySelectorAll<HTMLInputElement>('input[type=radio]');
    radios[0].click();
    await settle();
    await save();
    expect(text()).toContain('Trường này bắt buộc.');
    expect(works.changeStatus).not.toHaveBeenCalled();
    radios[2].click();
    await settle();
    const saved = jasmine.createSpy();
    fixture.componentInstance.saved.subscribe(saved);
    await save();
    expect(works.changeStatus).toHaveBeenCalledWith('w1', {
      status: 'IN_PROGRESS',
      reasonCode: 'MORE_WORK',
    });
    expect(saved).toHaveBeenCalled();
  });

  it('excludes a stopped work with the reason of the manager', async () => {
    works.excludeFromOnTimeRate.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 403 })),
    );
    await show('exclude');
    expect(text()).toContain('Gọi 5 lần');
    await save();
    expect(works.excludeFromOnTimeRate).not.toHaveBeenCalled();
    await write('Khách đã mất số');
    await save();
    expect(works.excludeFromOnTimeRate).toHaveBeenCalledWith('w1', 'Khách đã mất số');
    expect(text()).toContain('Bạn không có quyền làm việc này.');
  });
});
