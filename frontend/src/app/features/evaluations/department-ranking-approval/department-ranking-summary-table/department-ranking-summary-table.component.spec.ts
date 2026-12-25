import { ComponentFixture, TestBed } from '@angular/core/testing';
import {
  DepartmentRankingSummaryTableComponent,
  SummaryTableEmployeeItem,
} from './department-ranking-summary-table.component';

describe('DepartmentRankingSummaryTableComponent', () => {
  let component: DepartmentRankingSummaryTableComponent;
  let fixture: ComponentFixture<DepartmentRankingSummaryTableComponent>;

  const sampleItems: SummaryTableEmployeeItem[] = [
    {
      emp: {
        employeeId: 'emp-1',
        employeeCode: 'NV021',
        fullName: 'Phan Thùy Linh',
        jobPositionId: 'pos-1',
        jobPositionTitle: 'RM',
        departmentId: 'd-1',
        departmentName: 'PGD Cổ Linh',
        businessScore: 82,
        serviceQualityScore: 80,
        operationsScore: 83,
        qualitativeScore: null,
        totalScore: 81.6,
        rank: 1,
        proposedTier: 'A3',
        calibratedTier: 'A2',
        isAdjusted: true,
        adjustmentReason: 'Vượt kế hoạch huy động',
        coachingFlag: false,
        disciplinaryFlag: null,
        evaluationStatus: 'SUBMITTED',
        evaluationId: 'ev-1',
        calculatedAt: '2026-10-01T00:00:00Z',
        riskPenalty: 1.5,
      },
      scoreDelta: 4.6,
      draftTier: 'A2',
      draftReason: 'Vượt kế hoạch huy động',
      isTierChanged: true,
      lockedTiers: [],
      canAdjust: true,
      achievedCriteria: 4,
      totalCriteria: 5,
      incentiveKpiCount: 2,
      riskEventCount: 1,
    },
    {
      emp: {
        employeeId: 'emp-2',
        employeeCode: 'NV015',
        fullName: 'Trịnh Hoài Nam',
        jobPositionId: 'pos-dm',
        jobPositionTitle: 'Giám đốc PGD',
        departmentId: 'd-1',
        departmentName: 'PGD Cổ Linh',
        businessScore: null,
        serviceQualityScore: null,
        operationsScore: null,
        qualitativeScore: null,
        totalScore: null,
        rank: 2,
        proposedTier: null,
        calibratedTier: null,
        isAdjusted: false,
        adjustmentReason: null,
        coachingFlag: false,
        disciplinaryFlag: null,
        evaluationStatus: 'NOT_STARTED',
        evaluationId: null,
        calculatedAt: null,
        isDepartmentManager: true,
      },
      scoreDelta: null,
      draftTier: null,
      draftReason: '',
      isTierChanged: false,
      lockedTiers: ['A1', 'A2', 'A3', 'B', 'C'],
      canAdjust: false,
      achievedCriteria: null,
      totalCriteria: null,
      incentiveKpiCount: null,
      riskEventCount: null,
    },
  ];

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DepartmentRankingSummaryTableComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(DepartmentRankingSummaryTableComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('departmentName', 'PGD Cổ Linh');
    fixture.componentRef.setInput('items', sampleItems);
    fixture.componentRef.setInput('isSubmitted', true);
    fixture.detectChanges();
  });

  it('renders compact summary stats, localized NOT_STARTED status, DM tag, and penalty pill', () => {
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Tổng: 2 NV');
    expect(text).toContain('Đã xếp hạng: 1/2');
    expect(text).toContain('Phan Thùy Linh');
    const dmBtn = fixture.nativeElement.querySelector('.staff-link-dm') as HTMLButtonElement | null;
    expect(dmBtn?.textContent?.trim()).toBe('Trịnh Hoài Nam');
    expect(text).toContain('Chưa chốt');
    expect(text).toContain('4/5');
    expect(text).toContain('THƯỞNG CHỈ TIÊU');
    expect(text).toContain('-1,5');
    expect(text).toContain('Vượt kế hoạch huy động');
  });

  it('emits openDepartment, openEmployee, tierChange, and reasonChange', () => {
    const deptSpy = spyOn(component.openDepartment, 'emit');
    const empSpy = spyOn(component.openEmployee, 'emit');
    const tierSpy = spyOn(component.tierChange, 'emit');
    const reasonSpy = spyOn(component.reasonChange, 'emit');

    (fixture.nativeElement.querySelector('.summary-open-btn') as HTMLButtonElement).click();
    expect(deptSpy).toHaveBeenCalled();

    (fixture.nativeElement.querySelector('.staff-link') as HTMLButtonElement).click();
    expect(empSpy).toHaveBeenCalledWith('emp-1');

    fixture.componentRef.setInput('adjusting', true);
    fixture.componentRef.setInput('locked', false);
    fixture.detectChanges();

    const select = fixture.nativeElement.querySelector('.tier-select') as HTMLSelectElement;
    select.value = 'A1';
    select.dispatchEvent(new Event('change'));
    expect(tierSpy).toHaveBeenCalledWith({ employeeId: 'emp-1', tier: 'A1' });

    const input = fixture.nativeElement.querySelector('.reason-input') as HTMLInputElement;
    input.value = 'Lý do mới';
    input.dispatchEvent(new Event('input'));
    expect(reasonSpy).toHaveBeenCalledWith({ employeeId: 'emp-1', reason: 'Lý do mới' });
  });

  it('shows the API rank, a dash when not ranked, lifecycle flags and the tier explanation', () => {
    const [first, second] = sampleItems;
    fixture.componentRef.setInput('items', [
      {
        ...first,
        emp: {
          ...first.emp,
          rank: 2,
          isStale: true,
          isCalibrationOutdated: true,
          scoreTier: 'A2',
          tierCap: 'A3',
        },
      },
      {
        ...second,
        emp: {
          ...second.emp,
          rank: null,
          rankExclusionReason: 'Đã nghỉ việc trước ngày cuối kỳ',
          isUnpublishedAtLock: true,
        },
      },
    ]);
    fixture.detectChanges();

    const rankCells = fixture.nativeElement.querySelectorAll(
      'tbody .col-idx',
    ) as NodeListOf<HTMLElement>;
    expect(rankCells[0].textContent?.trim()).toBe('2');
    expect(rankCells[1].textContent?.trim()).toBe(component.localization.evaluations.emptyValue);
    expect(rankCells[1].title).toBe('Đã nghỉ việc trước ngày cuối kỳ');

    const text = fixture.nativeElement.textContent as string;
    const lifecycle = component.localization.evaluations.lifecycle;
    expect(text).toContain(lifecycle.flagStale);
    expect(text).toContain(lifecycle.flagCalibrationOutdated);
    expect(text).toContain(lifecycle.flagUnpublishedAtLock);

    const proposed = fixture.nativeElement.querySelector(
      'tbody td.center-col span[title]',
    ) as HTMLElement;
    expect(proposed.title).toContain('A2');
    expect(proposed.title).toContain('A3');
  });

  it('offers a tier select only on rows that can be calibrated and never counts a missing tier', () => {
    fixture.componentRef.setInput('adjusting', true);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelectorAll('.tier-select').length).toBe(1);
    expect(component.tierSummary().B).toBe(0);
    expect(component.tierSummary().A2).toBe(1);
  });
});
