import { TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { MySubmissionService } from '../../core/my-submission.service';
import { SubmissionVersionsComponent } from './submission-versions.component';
import { submitted } from './work-panel.testing';

describe('SubmissionVersionsComponent', () => {
  it('tells who decided each version, in the order given', () => {
    TestBed.configureTestingModule({
      imports: [SubmissionVersionsComponent],
      providers: [{ provide: MySubmissionService, useValue: {} }],
    });
    const i18n = TestBed.inject(I18nService);
    i18n.setLanguage('vi');
    const fixture = TestBed.createComponent(SubmissionVersionsComponent);
    fixture.componentRef.setInput('items', [
      submitted({ id: 's3', submissionNo: 3 }),
      submitted({ id: 's2', submissionNo: 2, approvedBy: 'CORE' }),
      submitted({ id: 's1', reviewedByName: 'Trần B', returnReason: 'Thiếu chữ ký' }),
    ]);
    fixture.detectChanges();

    const rows = [...(fixture.nativeElement as HTMLElement).querySelectorAll('li')];
    expect(rows.length).toBe(3);
    expect(rows[0].querySelector('p')).toBeNull();
    expect(rows[1].querySelector('p')?.textContent).toContain(
      i18n.localization.workPanel.results.byCore,
    );
    expect(rows[2].textContent).toContain('Trần B');
    expect(rows[2].textContent).toContain('Thiếu chữ ký');
  });
});
