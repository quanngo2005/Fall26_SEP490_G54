import { ComponentFixture, TestBed } from '@angular/core/testing';
import { I18nService } from '../../../../core/i18n/i18n.service';
import { RankingBoardStaffRow } from '../../../../core/evaluation.models';
import {
  DepartmentRankingStaffTableComponent,
  StaffTableRow,
} from './department-ranking-staff-table.component';

describe('DepartmentRankingStaffTableComponent', () => {
  let component: DepartmentRankingStaffTableComponent;
  let fixture: ComponentFixture<DepartmentRankingStaffTableComponent>;
  let i18n: I18nService;

  const sampleStaff: RankingBoardStaffRow = {
    rank: 1,
    employeeId: 'emp-1',
    employeeCode: 'NV001',
    fullName: 'Nguyễn Văn A',
    onTimeSla: { value: 95, previousValue: 90, change: 5 },
    onTimeCompletedCount: 19,
    completedWithDeadlineCount: 20,
    achievedCriteria: 3,
    totalCriteria: 4,
    criteria: [
      { kpiName: 'Doanh số', actualValue: 120, targetValue: 100, unit: '%', isAchieved: true },
    ],
    riskEventCount: { value: 1, previousValue: 0, change: 1 },
    riskEvents: [{ code: 'R-01', description: 'Trễ hạn', severity: 'LOW' }],
    riskPenalty: { value: 0.5, previousValue: 0, change: 0.5 },
    quantitativeScore: { value: 92.5, previousValue: 90, change: 2.5 },
    systemTier: 'A1',
    finalTier: 'A2',
    adjustmentReason: 'Điều chỉnh cân đối',
    evaluationStatus: 'CALCULATED',
    focusKpisMet: 1,
    focusKpisTotal: 2,
    maxAllowedTier: 'A2',
  };

  const tableRows: StaffTableRow[] = [
    {
      row: sampleStaff,
      finalTier: 'A2',
      reason: 'Điều chỉnh cân đối',
      isChanged: true,
      isReasonMissing: false,
      canAdjust: true,
    },
  ];

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DepartmentRankingStaffTableComponent],
      providers: [I18nService],
    }).compileComponents();

    i18n = TestBed.inject(I18nService);
    i18n.setLanguage('vi');
    fixture = TestBed.createComponent(DepartmentRankingStaffTableComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('rows', tableRows);
    fixture.componentRef.setInput('editable', true);
    fixture.detectChanges();
  });

  it('renders staff rows and reacts to VI/EN language switches', () => {
    expect(component).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Nguyễn Văn A');
    expect(component.onTimeText(sampleStaff)).toContain('19');
    expect(component.criteriaTitleText(sampleStaff)).toContain('3');
    expect(component.riskTitleText(sampleStaff)).toContain('1');

    const viEmpty = component.emptyValue;
    i18n.setLanguage('en');
    fixture.detectChanges();
    expect(component.emptyValue).toBeDefined();
    expect(viEmpty).toBeDefined();
  });

  it('emits tierChange and reasonChange and enforces maxAllowedTier lock', () => {
    const tierSpy = spyOn(component.tierChange, 'emit');
    const reasonSpy = spyOn(component.reasonChange, 'emit');

    component.onTierSelected(sampleStaff, {
      target: { value: 'B' },
    } as unknown as Event);
    expect(tierSpy).toHaveBeenCalledWith({ row: sampleStaff, tier: 'B' });

    component.onReasonInput(sampleStaff, {
      target: { value: 'Lý do mới' },
    } as unknown as Event);
    expect(reasonSpy).toHaveBeenCalledWith({ row: sampleStaff, reason: 'Lý do mới' });

    // Reason modal open -> draft -> confirm
    component.openReasonModal(tableRows[0]);
    expect(component.editingReasonItem()).toBe(tableRows[0]);
    component.onReasonDraftInput('  Lý do qua popup  ');
    component.confirmReasonModal();
    expect(reasonSpy).toHaveBeenCalledWith({ row: sampleStaff, reason: 'Lý do qua popup' });
    expect(component.editingReasonItem()).toBeNull();

    expect(component.isTierLocked(sampleStaff, 'A1')).toBeTrue();
    expect(component.isTierLocked(sampleStaff, 'A2')).toBeFalse();
    expect(component.isTierLocked(sampleStaff, 'B')).toBeFalse();
    expect(component.deltaTone(5, true)).toBe('good');
    expect(component.deltaTone(1, false)).toBe('bad');
    expect(component.deltaTone(0, true)).toBeNull();
    expect(component.tierClass('A1')).toBe('tier-a');
    expect(component.tierClass('B')).toBe('tier-b');
    expect(component.tierClass('C')).toBe('tier-c');
    expect(component.tierClass(null)).toBe('');
    expect(component.focusGateTooltip(sampleStaff)).toContain('1/2');
  });

  it('limits the calibration select to one step from the system tier and below the cap', () => {
    const row: RankingBoardStaffRow = {
      ...sampleStaff,
      systemTier: 'A3',
      finalTier: 'A3',
      tierCap: 'A3',
    };
    const item: StaffTableRow = { ...tableRows[0], row, finalTier: 'A3', isChanged: false };
    expect(component.tierOptionsFor(item)).toEqual(['A3', 'B']);
    expect(component.isTierAllowed(row, 'A2')).toBeFalse();

    // A tier picked before the limits stays visible but cannot be picked again
    const outdated: StaffTableRow = { ...item, finalTier: 'A1' };
    expect(component.tierOptionsFor(outdated)).toEqual(['A1', 'A3', 'B']);
    expect(component.isTierAllowed(row, 'A1')).toBeFalse();

    fixture.componentRef.setInput('rows', [outdated]);
    fixture.componentRef.setInput('adjusting', true);
    fixture.detectChanges();
    const options = Array.from(
      fixture.nativeElement.querySelectorAll(
        '.tier-select-input option',
      ) as NodeListOf<HTMLOptionElement>,
    );
    expect(options.map((o) => [o.value, o.disabled])).toEqual([
      ['A1', true],
      ['A3', false],
      ['B', false],
    ]);
  });

  it('shows a dash for an unranked row, lifecycle flags and the tier explanation', () => {
    const row: RankingBoardStaffRow = {
      ...sampleStaff,
      rank: null,
      rankExclusionReason: 'Đã nghỉ việc trước ngày cuối kỳ',
      scoreTier: 'A1',
      tierCap: 'A2',
      focusPendingReason: 'Chưa đủ KPI trọng tâm',
      isStale: true,
      isCalibrationOutdated: true,
      isUnpublishedAtLock: true,
    };
    fixture.componentRef.setInput('rows', [{ ...tableRows[0], row }]);
    fixture.detectChanges();

    const rankCell = fixture.nativeElement.querySelector('tbody .stt-col') as HTMLElement;
    expect(rankCell.textContent?.trim()).toBe(component.emptyValue);
    expect(rankCell.title).toBe('Đã nghỉ việc trước ngày cuối kỳ');

    const text = fixture.nativeElement.textContent as string;
    const lifecycle = component.localization.evaluations.lifecycle;
    expect(text).toContain(lifecycle.flagStale);
    expect(text).toContain(lifecycle.flagCalibrationOutdated);
    expect(text).toContain(lifecycle.flagUnpublishedAtLock);

    const explanation = component.tierExplanation(row);
    expect(explanation).toContain('A1');
    expect(explanation).toContain('A2');
    expect(explanation).toContain('Chưa đủ KPI trọng tâm');

    i18n.setLanguage('en');
    expect(component.tierExplanation(row)).toContain('Score tier: A1');
  });
});
