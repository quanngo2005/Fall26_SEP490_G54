import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, Subject, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { TargetImportPreview } from '../../../core/target-assignment.models';
import { TargetAssignmentService } from '../../../core/target-assignment.service';
import { TargetPlanService } from '../../../core/target-plan.service';
import { CheckedPlanFile, PlanFileComponent } from './plan-file.component';

const preview = (valid: number, invalid: number): TargetImportPreview => ({
  fileName: 'a.xlsx',
  branchId: 'br1',
  year: 2028,
  summary: {
    total: valid + invalid,
    valid,
    invalid,
    create: valid,
    update: 0,
    unchanged: 0,
    notAssigned: 0,
    overwritten: 0,
  },
  quarterRatios: { q1: null, q2: null, q3: null, q4: null },
  kpisNotInFile: [],
  rows: Array.from({ length: invalid }, (_, i) => ({
    rowNumber: 8 + i,
    kpiCode: 'KPI_TRAINING',
    kpiName: null,
    unit: '%',
    value: 120,
    previousYearValue: null,
    delta: null,
    deltaPercent: null,
    action: 'INVALID' as const,
    errors: [{ column: 'Năm nay', code: 'TARGET_IMPORT_INVALID_VALUE', message: 'Quá 100%' }],
    warnings: [],
  })),
});

describe('PlanFileComponent', () => {
  let fixture: ComponentFixture<PlanFileComponent>;
  let page: HTMLElement;
  let targets: jasmine.SpyObj<TargetAssignmentService>;
  let plans: jasmine.SpyObj<TargetPlanService>;
  let checked: (CheckedPlanFile | null)[];
  let blocked: boolean[];

  beforeEach(() => {
    targets = jasmine.createSpyObj<TargetAssignmentService>('TargetAssignmentService', [
      'importPreview',
    ]);
    plans = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', ['downloadTemplate']);
    TestBed.configureTestingModule({
      providers: [
        { provide: TargetAssignmentService, useValue: targets },
        { provide: TargetPlanService, useValue: plans },
      ],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(PlanFileComponent);
    fixture.componentRef.setInput('branchId', 'br1');
    fixture.componentRef.setInput('year', 2028);
    checked = [];
    blocked = [];
    fixture.componentInstance.checked.subscribe((file) => checked.push(file));
    fixture.componentInstance.blocked.subscribe((value) => blocked.push(value));
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  });

  function pick(name: string): void {
    const files = new DataTransfer();
    files.items.add(new File(['x'], name));
    const field = page.querySelector<HTMLInputElement>('input[type="file"]')!;
    field.files = files.files;
    field.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  }

  // the language is kept in the browser, also for the next test
  afterEach(() => TestBed.inject(I18nService).setLanguage('vi'));

  it('keeps only the answer for the year on screen', () => {
    const first = new Subject<TargetImportPreview>();
    const second = new Subject<TargetImportPreview>();
    targets.importPreview.and.returnValues(first, second);
    pick('a.xlsx');
    expect(page.textContent).toContain('Đang kiểm tra file');
    expect(blocked.at(-1)).toBeTrue();

    fixture.componentRef.setInput('year', 2029);
    fixture.detectChanges();
    expect(targets.importPreview.calls.mostRecent().args[1]).toBe(2029);
    first.next(preview(3, 0));
    expect(checked.at(-1)).toBeNull();

    second.next(preview(20, 0));
    fixture.detectChanges();
    expect(checked.at(-1)).toEqual(jasmine.objectContaining({ valid: 20, invalid: 0 }));
    expect(blocked.at(-1)).toBeFalse();
  });

  it('stays blocked when no row can be used, until the file is taken out', () => {
    targets.importPreview.and.returnValue(of(preview(0, 2)));
    pick('a.xlsx');
    expect(page.querySelectorAll('.rows li').length).toBe(2);
    expect(page.querySelector('.rows em')?.textContent).toBe('Quá 100%');
    expect([checked.at(-1), blocked.at(-1)]).toEqual([null, true]);

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(page.querySelector('.rows em')?.textContent).not.toBe('Quá 100%');

    page.querySelector<HTMLButtonElement>('.picked button')!.click();
    fixture.detectChanges();
    expect(page.querySelector('.rows')).toBeNull();
    expect(blocked.at(-1)).toBeFalse();
  });

  it('names the KPIs that leave the plan and warns of the numbers it replaces', () => {
    const result = preview(20, 0);
    result.summary.overwritten = 2;
    result.kpisNotInFile = ['A', 'B', 'C', 'D', 'E'].map((code) => ({
      kpiCode: `KPI_${code}`,
      kpiName: code,
      hasTypedNumbers: false,
    }));
    targets.importPreview.and.returnValue(of(result));
    pick('a.xlsx');

    expect(page.querySelector('.others')?.textContent).toContain(
      'Bỏ 5 KPI không được giao khỏi kế hoạch: KPI_A, KPI_B, KPI_C, KPI_D, +1',
    );
    expect(page.querySelector('.replaces')?.textContent).toContain('2 KPI đang có số khác');
  });

  it('says why a file, a check or the template failed', () => {
    const alert = () => page.querySelector('[role="alert"]')?.textContent;
    pick('a.pdf');
    expect(alert()).toBe('File phải có đuôi .xlsx.');
    expect(targets.importPreview).not.toHaveBeenCalled();

    targets.importPreview.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 500, error: null })),
    );
    pick('a.xlsx');
    expect(alert()).toBe('Không kiểm tra được file. Vui lòng thử lại.');

    plans.downloadTemplate.and.returnValue(throwError(() => new Error('x')));
    page.querySelector<HTMLButtonElement>('.head button')!.click();
    fixture.detectChanges();
    expect(plans.downloadTemplate).toHaveBeenCalledOnceWith('br1', 2028);
    expect(alert()).toBe(TestBed.inject(I18nService).localization.targetPlan.templateFailed);
  });
});
