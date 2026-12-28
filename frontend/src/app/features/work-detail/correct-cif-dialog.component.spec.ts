import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { ResultSubmissionService } from '../../core/result-submission.service';
import { WorkDetail } from '../../core/work.models';
import { CorrectCifDialogComponent } from './correct-cif-dialog.component';

describe('CorrectCifDialogComponent', () => {
  const api = { correctCustomerCif: jasmine.createSpy('correctCustomerCif') };
  let fixture: ComponentFixture<CorrectCifDialogComponent>;
  let element: HTMLElement;
  let events: string[];

  beforeEach(async () => {
    api.correctCustomerCif.calls.reset();
    api.correctCustomerCif.and.returnValue(of({ workId: 'w1', workStatus: 'DONE', items: [] }));
    await TestBed.configureTestingModule({
      imports: [CorrectCifDialogComponent],
      providers: [{ provide: ResultSubmissionService, useValue: api }],
    }).compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(CorrectCifDialogComponent);
    fixture.componentRef.setInput('work', {
      id: 'w1',
      code: 'WK-1',
      customerCif: 'CIF-OLD',
    } as WorkDetail);
    events = [];
    fixture.componentInstance.saved.subscribe(() => events.push('saved'));
    fixture.componentInstance.locked.subscribe(() => events.push('locked'));
    element = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    await fixture.whenStable();
  });

  function save(cif: string, reason: string): void {
    const type = (selector: string, value: string) => {
      const field = element.querySelector<HTMLInputElement>(selector)!;
      field.value = value;
      field.dispatchEvent(new Event('input'));
    };
    type('#cif-new', cif);
    type('#cif-reason', reason);
    element.querySelector('form')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
  }

  const refuse = (errorCode: string) =>
    api.correctCustomerCif.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 409, error: { errorCode } })),
    );

  it('needs a different CIF and a reason before it calls the server', () => {
    save('', '');
    expect(element.textContent).toContain('Nhập CIF đúng của khách.');
    expect(element.textContent).toContain('Nhập lý do sửa.');
    save(' cif-old ', 'Gõ nhầm');
    expect(element.textContent).toContain('CIF này trùng với CIF hiện tại.');
    expect(api.correctCustomerCif).not.toHaveBeenCalled();
  });

  it('saves the trimmed CIF and reason', () => {
    save(' cif-new ', ' Gõ nhầm ');
    expect(api.correctCustomerCif).toHaveBeenCalledOnceWith('w1', 'CIF-NEW', 'Gõ nhầm');
    expect(events).toEqual(['saved']);
  });

  it('sends a CIF of another campaign customer to the department manager', () => {
    refuse('CAMPAIGN_CUSTOMER_CIF_TAKEN');
    save('CIF-NEW', 'Gõ nhầm');
    expect(element.querySelector('#cif-new-error')?.textContent).toContain('trưởng phòng');
    expect(events).toEqual([]);
  });

  it('reports a work that was confirmed meanwhile', () => {
    refuse('WORK_CUSTOMER_CIF_LOCKED');
    save('CIF-NEW', 'Gõ nhầm');
    expect(events).toEqual(['locked']);
  });
});
