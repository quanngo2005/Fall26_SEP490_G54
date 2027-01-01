import { ComponentFixture, TestBed } from '@angular/core/testing';
import { throwError } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { MySubmissionService } from '../../core/my-submission.service';
import { SubmissionDetail, SubmissionMetricItem } from '../../core/result-submission.models';
import { SubmissionContentComponent } from './submission-content.component';
import { submitted } from './work-panel.testing';

const metric = (id: string, unit: string, value: number): SubmissionMetricItem =>
  ({
    kpiDefinitionId: id,
    kpiCode: id,
    kpiName: `KPI ${id}`,
    unit,
    value,
    denominator: null,
  }) as SubmissionMetricItem;

describe('SubmissionContentComponent', () => {
  let fixture: ComponentFixture<SubmissionContentComponent>;
  let files: jasmine.SpyObj<MySubmissionService>;
  const root = (): HTMLElement => fixture.nativeElement as HTMLElement;

  function show(item: SubmissionDetail, nameMissing = false): void {
    fixture = TestBed.createComponent(SubmissionContentComponent);
    fixture.componentRef.setInput('item', item);
    fixture.componentRef.setInput('nameMissing', nameMissing);
    fixture.detectChanges();
  }

  beforeEach(() => {
    files = jasmine.createSpyObj<MySubmissionService>('MySubmissionService', ['evidence']);
    TestBed.configureTestingModule({
      imports: [SubmissionContentComponent],
      providers: [{ provide: MySubmissionService, useValue: files }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('names every declared value when there is more than one', () => {
    show(submitted({ metrics: [metric('A', 'HĐ', 2), metric('B', 'VND', 12_000_000)] }));

    const lines = [...root().querySelectorAll('p')].map((line) => line.textContent ?? '');
    expect(lines[0]).toContain('KPI A');
    expect(lines[0]).toContain('2 HĐ');
    expect(lines[1]).toContain('KPI B');
  });

  it('mentions a missing note and missing files only when asked', () => {
    show(submitted());
    expect(root().querySelectorAll('p').length).toBe(0);

    show(submitted(), true);
    expect(root().querySelectorAll('p').length).toBe(2);
  });

  it('reports a file that cannot be opened', () => {
    files.evidence.and.returnValue(throwError(() => new Error('gone')));
    show(
      submitted({
        evidences: [
          {
            id: 'f1',
            fileName: 'hop-dong.pdf',
            filePath: '',
            mimeType: null,
            fileSize: null,
            uploadedAt: '',
          },
        ],
      }),
    );
    root().querySelector<HTMLButtonElement>('.files button')!.click();
    fixture.detectChanges();

    expect(files.evidence).toHaveBeenCalledOnceWith('f1');
    expect(root().querySelector('[role="alert"]')).not.toBeNull();
  });
});
