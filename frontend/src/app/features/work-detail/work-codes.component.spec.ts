import { TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { WorkCodesComponent } from './work-codes.component';
import { code } from './work-panel.testing';

describe('WorkCodesComponent', () => {
  it('shows what Core says and lets only the removable codes be taken off', () => {
    TestBed.configureTestingModule({ imports: [WorkCodesComponent] });
    const i18n = TestBed.inject(I18nService);
    i18n.setLanguage('vi');
    const fixture = TestBed.createComponent(WorkCodesComponent);
    const waiting = code('FT1');
    const matched = code('FT2', 'MATCHED');
    const wrong = code('FT3', 'NOT_MATCHED', 'PRODUCT_MISMATCH');
    const removed = jasmine.createSpy('remove');
    fixture.componentInstance.remove.subscribe(removed);
    fixture.componentRef.setInput('codes', [waiting, matched, wrong]);
    fixture.componentRef.setInput('removable', [waiting]);
    fixture.detectChanges();

    const names = i18n.localization.workPanel.codes.status;
    const rows = [...(fixture.nativeElement as HTMLElement).querySelectorAll('li')];
    expect(rows[0].textContent).toContain(names.IN_REVIEW);
    expect(rows[1].textContent).toContain(names.MATCHED);
    expect(rows[2].textContent).toContain(names.NOT_MATCHED);
    expect(rows[2].textContent).toContain(i18n.localization.myWork.codeReason.PRODUCT_MISMATCH);
    expect(rows.map((row) => row.querySelectorAll('button').length)).toEqual([1, 0, 0]);
    rows[0].querySelector('button')!.click();
    expect(removed).toHaveBeenCalledOnceWith(waiting);
  });
});
