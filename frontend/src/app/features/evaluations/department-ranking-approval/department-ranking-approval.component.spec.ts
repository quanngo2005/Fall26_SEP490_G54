import { Component, input } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { of } from 'rxjs';
import { DepartmentRankingApprovalComponent } from './department-ranking-approval.component';
import { EvaluationService } from '../../../core/evaluation.service';
import { KpiDefinitionService } from '../../../core/kpi-definition.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { Localization } from '../../../core/i18n/i18n.models';
import {
  BranchApprovalOverview,
  CalibrationOverview,
  DepartmentApprovalResult,
  CalibrationDecisionResult,
  FinalizePeriodResult,
} from '../../../core/evaluation.models';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { LayoutIconComponent } from '../../../shared/layout/layout-icon.component';
import { provideRouteState } from '../../../core/route-state.testing';

@Component({ selector: 'app-header', standalone: true, template: '' })
class StubHeaderComponent {
  readonly title = input<string>();
}

@Component({ selector: 'app-sidebar', standalone: true, template: '' })
class StubSidebarComponent {}

@Component({ selector: 'app-layout-icon', standalone: true, template: '' })
class StubIconComponent {
  readonly name = input<string>();
}

describe('DepartmentRankingApprovalComponent', () => {
  let component: DepartmentRankingApprovalComponent;
  let fixture: ComponentFixture<DepartmentRankingApprovalComponent>;
  let evaluationServiceSpy: jasmine.SpyObj<EvaluationService>;
  let i18nServiceSpy: jasmine.SpyObj<I18nService>;
  let router: Router;

  const mockOverview: BranchApprovalOverview = {
    period: {
      id: 'p-1',
      code: 'Q3-2026',
      name: 'Quý 3/2026 - Chi nhánh Quận 1',
      periodType: 'QUARTER',
      status: 'IN_REVIEW',
      startDate: '2026-07-01',
      endDate: '2099-12-31',
    },
    totalEmployees: 20,
    totalEvaluated: 20,
    totalTierACount: 2,
    branchTierAPercent: 10,
    branchCapPercent: 10,
    isBranchCapCompliant: true,
    canFinalize: false,
    disputedPendingCount: 1,
    departments: [
      {
        departmentId: 'd-1',
        departmentName: 'Phòng Khách hàng Cá nhân',
        departmentCode: 'KHCN',
        totalEmployees: 12,
        evaluatedEmployees: 12,
        status: 'IN_REVIEW',
        submittedAt: '2026-10-02T10:00:00Z',
        managerName: 'Trưởng phòng A',
        averageScore: 88.5,
        tierACount: 1,
        tierAPercent: 8.3,
        tierBCount: 6,
        tierCCount: 4,
        tierDCount: 1,
        isQuotaCompliant: true,
        reviewerComment: null,
      },
      {
        departmentId: 'd-2',
        departmentName: 'Phòng Khách hàng Doanh nghiệp',
        departmentCode: 'KHDN',
        totalEmployees: 8,
        evaluatedEmployees: 8,
        status: 'APPROVED',
        submittedAt: '2026-10-01T09:00:00Z',
        managerName: 'Trưởng phòng B',
        averageScore: 89.0,
        tierACount: 1,
        tierAPercent: 12.5,
        tierBCount: 4,
        tierCCount: 2,
        tierDCount: 1,
        isQuotaCompliant: true,
        reviewerComment: null,
      },
    ],
  };

  const mockCalibration: CalibrationOverview = {
    department: {
      id: 'd-1',
      code: 'KHCN',
      name: 'Phòng Khách hàng Cá nhân',
      managerName: 'Trưởng phòng A',
    },
    period: {
      id: 'p-1',
      code: 'Q3-2026',
      name: 'Quý 3/2026',
      periodType: 'QUARTER',
      status: 'IN_REVIEW',
      startDate: '2026-07-01',
      endDate: '2099-12-31',
    },
    quota: {
      totalEmployees: 12,
      maxTierAQuota: 1,
      proposedTierACount: 1,
      calibratedTierACount: 1,
      calibratedTierAPercent: 8.3,
      calibratedTierBCount: 6,
      calibratedTierBPercent: 50,
      calibratedTierCCount: 4,
      calibratedTierCPercent: 33.3,
      calibratedTierDCount: 1,
      calibratedTierDPercent: 8.3,
      isCompliant: true,
      complianceNote: 'Tuân thủ phân bổ',
    },
    rankedRoster: [
      {
        employeeId: 'emp-1',
        employeeCode: 'NV001',
        fullName: 'Nguyễn Văn A',
        jobPositionId: 'pos-teller',
        jobPositionTitle: 'Teller',
        departmentId: 'd-1',
        departmentName: 'Phòng Khách hàng Cá nhân',
        businessScore: 90,
        serviceQualityScore: 95,
        operationsScore: 92,
        qualitativeScore: null,
        totalScore: 92.5,
        rank: 1,
        proposedTier: 'A',
        calibratedTier: 'A',
        isAdjusted: false,
        adjustmentReason: null,
        coachingFlag: false,
        disciplinaryFlag: null,
        evaluationStatus: 'IN_REVIEW',
        evaluationId: 'evl-1',
        calculatedAt: '2026-10-01T00:00:00Z',
      },
      {
        employeeId: 'emp-2',
        employeeCode: 'NV002',
        fullName: 'Trần Thị B',
        jobPositionId: 'pos-sales',
        jobPositionTitle: 'Sales Officer',
        departmentId: 'd-1',
        departmentName: 'Phòng Khách hàng Cá nhân',
        businessScore: 85,
        serviceQualityScore: 82,
        operationsScore: 85,
        qualitativeScore: null,
        totalScore: 84.0,
        rank: 2,
        proposedTier: 'B',
        calibratedTier: 'A',
        isAdjusted: true,
        adjustmentReason: 'Hoàn thành vượt bậc chỉ tiêu huy động vốn',
        coachingFlag: false,
        disciplinaryFlag: null,
        evaluationStatus: 'IN_REVIEW',
        evaluationId: 'evl-2',
        calculatedAt: '2026-10-01T00:00:00Z',
      },
    ],
    canSubmit: false,
    overallStatus: 'IN_REVIEW',
    disputedPendingCount: 1,
  };

  beforeEach(async () => {
    evaluationServiceSpy = jasmine.createSpyObj('EvaluationService', [
      'getBranchApprovals',
      'getCalibration',
      'approveDepartment',
      'rejectDepartment',
      'saveBranchAdjustments',
      'finalize',
      'periods',
      'getPeriodFocusKpis',
      'updatePeriodFocusKpis',
      'publishPeriodResults',
      'rankingBoard',
      'getPeriodRankingRatioConfig',
      'updatePeriodRankingRatioConfig',
    ]);

    i18nServiceSpy = jasmine.createSpyObj('I18nService', ['formatNumber'], {
      localization: {
        evaluationForm: {
          statusDraft: 'Bản nháp',
          statusCalculated: 'Đã tính',
          statusSubmitted: 'Đã gửi',
          statusDisputed: 'Đang khiếu nại',
          statusFinal: 'Đã chốt',
          statusNotStarted: 'Chưa chốt',
        },
        myEvaluation: {
          statusSubmitted: 'Đã gửi',
          statusFinal: 'Hoàn thành',
        },
        evaluations: {
          emptyValue: '-',
          departmentRanking: {
            colStt: 'STT',
            colId: 'MÃ NV',
            colName: 'HỌ VÀ TÊN',
            colStatus: 'TRẠNG THÁI',
            colSla: 'ĐÚNG HẠN',
            colTarget: 'TIÊU CHÍ',
            colIncentive: 'INCENTIVE',
            colRisk: 'RỦI RO',
            colPenalty: 'ĐIỂM PHẠT',
            colScore: 'ĐIỂM',
            colSystemTier: 'HỆ THỐNG',
            colFinalTier: 'HẠNG CHỐT',
            colReason: 'LÝ DO',
            badgeDm: 'DM',
            badgePip: 'PIP',
            reasonRequired: 'Bắt buộc nhập lý do',
            hoverOnTime: '{onTime}/{total}',
            hoverCriteria: '{achieved}/{total}',
            hoverRiskTitle: '{count} rủi ro',
            hoverIncentiveTitle: '{count} incentive',
            sortLabel: 'Sắp xếp',
            statusFilterAria: 'Lọc trạng thái',
            statusFilterAll: 'Tất cả trạng thái',
            sortScoreAria: 'Sắp xếp điểm',
            sortScoreDesc: 'Điểm cao → thấp',
            sortScoreAsc: 'Điểm thấp → cao',
            sortCompositeAria: 'Sắp xếp tổng hợp',
            sortComposite: 'Sắp xếp tổng hợp',
            sortScoreChange: 'Thay đổi điểm',
            sortSla: 'Đúng hạn SLA',
            sortCriteria: 'Tiêu chí đạt',
            sortRisk: 'Sự kiện rủi ro',
            periodTypeAria: 'Loại kỳ',
            periodAria: 'Kỳ',
            comparePeriodAria: 'So sánh kỳ',
            periodTypeMonth: 'Kỳ tháng',
            periodTypeQuarter: 'Kỳ quý',
            periodTypeYear: 'Kỳ năm',
            comparePeriodNone: 'Không so sánh',
            comparePeriodWith: 'So với: {period}',
          },
          myEvaluation: {
            statusSubmitted: 'Đã gửi',
            statusFinal: 'Hoàn thành',
          },
          evaluationForm: {
            statusDraft: 'Bản nháp',
            statusCalculated: 'Đã tính',
            statusSubmitted: 'Đã gửi',
            statusDisputed: 'Khiếu nại',
            statusFinal: 'Hoàn thành',
          },
          departmentApproval: {
            pageTitle: 'Phê duyệt xếp hạng chi nhánh',
            breadcrumbHome: 'Trang chủ',
            breadcrumbPeriods: 'Kỳ đánh giá',
            departmentsTitle: 'PHÒNG',
            statusApproved: 'Đã duyệt',
            statusPending: 'Chờ duyệt',
            statusSubmittedAt: 'gửi',
            statusNotSubmitted: 'Chưa gửi',
            btnPublishResults: 'Publish kết quả',
            publishHint: 'Mở khi {approved}/{total} phòng đã duyệt và kiểm tra đạt.',
            btnReject: 'Trả về',
            btnApprove: 'Duyệt',
            rejectModalTitle: 'Yêu cầu hiệu chuẩn lại phòng ban',
            rejectReasonLabel: 'Ý kiến chỉ đạo / Lý do trả về',
            rejectReasonPlaceholder: 'Nhập ý kiến chỉ đạo cụ thể để Trưởng phòng điều chỉnh...',
            rejectReasonMinLength: 'Lý do trả về phải có ít nhất 10 ký tự.',
            rejectModalCancel: 'Hủy',
            rejectModalConfirm: 'Xác nhận trả về',
            approveModalTitle: 'Phê duyệt xếp hạng phòng ban',
            approveModalMessage:
              'Bạn có chắc chắn muốn phê duyệt kết quả xếp hạng của phòng ban này không?',
            approveModalNoteLabel: 'Ghi chú phê duyệt (không bắt buộc)',
            approveModalNotePlaceholder: 'Nhập ghi chú phê duyệt...',
            approveModalCancel: 'Hủy',
            approveModalConfirm: 'Xác nhận duyệt',
            approveSuccess: 'Đã phê duyệt kết quả xếp hạng phòng ban thành công.',
            rejectSuccess: 'Đã trả hồ sơ về Trưởng phòng để hiệu chuẩn lại.',
            tabHiddenSuffix: 'ẩn',
            colIndex: '#',
            colEmployee: 'NHÂN VIÊN',
            colTotalPe: 'ĐIỂM PE',
            colProposed: 'ĐỀ XUẤT',
            colFinalized: 'TP CHỐT',
            colManagerReason: 'LÝ DO TRƯỞNG PHÒNG',
            quotaRatioPrefix: 'So với phân bổ tier:',
            quotaMatched: 'Khớp',
            footnote:
              'Giám đốc chi nhánh chỉ Duyệt hoặc Trả về, không sửa tier trực tiếp. Bấm tên nhân viên → SCR-PRF-05 (truy vết điểm).',
            loading: 'Đang tải dữ liệu xếp hạng...',
          },
          branchPeriods: {
            modalTitle: 'Khóa và công bố kỳ đánh giá',
            lockConfirm:
              'Hành động này sẽ khóa toàn bộ kết quả đánh giá của chi nhánh và công bố tới nhân viên. Không thể hoàn tác sau khi xác nhận.',
            signatureToken: 'Mã PIN / Token xác thực phê duyệt',
            signaturePlaceholder: 'Nhập mã PIN xác thực...',
            approvalComments: 'Ý kiến phê duyệt của Giám đốc',
            commentsPlaceholder: 'Nhập ý kiến phê duyệt...',
            cancel: 'Hủy',
            confirmFinalize: 'Xác nhận khóa và công bố',
            lockSuccess: 'Khóa kỳ đánh giá thành công.',
          },
        },
      } as unknown as Localization,
    });

    evaluationServiceSpy.getBranchApprovals.and.returnValue(of(mockOverview));
    evaluationServiceSpy.getCalibration.and.returnValue(of(mockCalibration));

    evaluationServiceSpy.periods.and.returnValue(
      of([
        {
          id: 'p-1',
          code: 'Q3-2026',
          name: 'Quý 3/2026',
          startDate: '2026-07-01',
          endDate: '2099-12-31',
          periodType: 'QUARTER',
          status: 'IN_REVIEW',
          isActive: true,
        },
      ]),
    );
    evaluationServiceSpy.getPeriodFocusKpis.and.returnValue(of({ periodId: 'p-1', focusKpis: [] }));
    evaluationServiceSpy.updatePeriodFocusKpis.and.returnValue(
      of({ periodId: 'p-1', focusKpis: [] }),
    );
    evaluationServiceSpy.rankingBoard.and.returnValue(
      of({
        departmentId: 'd-1',
        departmentName: 'Kinh doanh',
        periodId: 'p-1',
        periodCode: 'Q3-2026',
        periodName: 'Quý 3/2026',
        comparePeriodId: null,
        comparePeriodCode: null,
        rankingLockDay: 20,
        rankingLockDate: '2026-10-20',
        isLocked: true,
        canSendToDirector: true,
        isSentToDirector: true,
        sendBlockers: [],
        tiers: [],
        generatedAt: '2026-10-28T00:00:00Z',
        staffRows: [
          {
            employeeId: 'dm-1',
            rank: 1,
            employeeCode: 'DM001',
            fullName: 'Trưởng Phòng 1',
            onTimeSla: { value: 98, previousValue: null, change: null },
            onTimeCompletedCount: 10,
            completedWithDeadlineCount: 10,
            achievedCriteria: 5,
            totalCriteria: 5,
            criteria: [],
            riskEventCount: { value: 0, previousValue: null, change: null },
            riskEvents: [],
            riskPenalty: { value: 0, previousValue: null, change: null },
            quantitativeScore: { value: 91.5, previousValue: null, change: null },
            systemTier: 'A1',
            finalTier: 'A1',
            adjustmentReason: null,
            evaluationStatus: 'CALCULATED',
            isDepartmentManager: true,
          },
          {
            employeeId: 'emp-1',
            rank: 2,
            employeeCode: 'NV001',
            fullName: 'Nguyễn Văn A',
            onTimeSla: { value: 95, previousValue: null, change: null },
            onTimeCompletedCount: 9,
            completedWithDeadlineCount: 10,
            achievedCriteria: 4,
            totalCriteria: 5,
            criteria: [],
            riskEventCount: { value: 0, previousValue: null, change: null },
            riskEvents: [],
            riskPenalty: { value: 0, previousValue: null, change: null },
            quantitativeScore: { value: 88, previousValue: null, change: null },
            systemTier: 'A2',
            finalTier: 'A2',
            adjustmentReason: null,
            evaluationStatus: 'SUBMITTED',
            isDepartmentManager: false,
          },
        ],
      }),
    );
    evaluationServiceSpy.publishPeriodResults.and.returnValue(
      of({
        periodId: 'p-1',
        periodStatus: 'IN_REVIEW',
        publishedAt: '2026-10-28T00:00:00Z',
        totalPublishedEvaluations: 10,
        message: 'Published',
      }),
    );
    evaluationServiceSpy.getPeriodRankingRatioConfig.and.returnValue(
      of({
        periodId: 'p-1',
        configuredRatios: {
          a1Percent: 10,
          a2Percent: 15,
          a3Percent: 15,
          bPercent: 45,
          cPercent: 15,
        },
        deviationTolerancePercent: 5,
        publishedAt: null,
        realtimeRatios: { a1Percent: 16, a2Percent: 19, a3Percent: 10, bPercent: 40, cPercent: 15 },
        realtimeStaffCount: 31,
        realtimeCounts: { A1: 5, A2: 6, A3: 3, B: 12, C: 5 },
      }),
    );
    evaluationServiceSpy.updatePeriodRankingRatioConfig.and.returnValue(
      of({
        periodId: 'p-1',
        configuredRatios: {
          a1Percent: 16,
          a2Percent: 19,
          a3Percent: 10,
          bPercent: 40,
          cPercent: 15,
        },
        deviationTolerancePercent: 5,
        publishedAt: '2026-10-28T00:00:00Z',
        realtimeRatios: { a1Percent: 16, a2Percent: 19, a3Percent: 10, bPercent: 40, cPercent: 15 },
        realtimeStaffCount: 31,
        realtimeCounts: { A1: 5, A2: 6, A3: 3, B: 12, C: 5 },
      }),
    );
    i18nServiceSpy.formatNumber.and.callFake((val: number) => String(val));

    const kpiDefinitionServiceSpy = jasmine.createSpyObj('KpiDefinitionService', ['list']);
    kpiDefinitionServiceSpy.list.and.returnValue(
      of({ items: [], totalCount: 0, page: 1, pageSize: 100 }),
    );

    await TestBed.configureTestingModule({
      imports: [DepartmentRankingApprovalComponent],
      providers: [
        provideRouter([]),
        { provide: EvaluationService, useValue: evaluationServiceSpy },
        { provide: KpiDefinitionService, useValue: kpiDefinitionServiceSpy },
        { provide: I18nService, useValue: i18nServiceSpy },
        ...provideRouteState({ periodId: 'p-1' }).providers,
      ],
    })
      .overrideComponent(DepartmentRankingApprovalComponent, {
        remove: {
          imports: [HeaderComponent, SidebarComponent, LayoutIconComponent],
        },
        add: {
          imports: [StubHeaderComponent, StubSidebarComponent, StubIconComponent],
        },
      })
      .compileComponents();

    router = TestBed.inject(Router);
    spyOn(router, 'navigate');

    fixture = TestBed.createComponent(DepartmentRankingApprovalComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('should create and load branch overview', () => {
    expect(component).toBeTruthy();
    expect(evaluationServiceSpy.getBranchApprovals).toHaveBeenCalledWith('p-1');
    expect(component.branchOverview()).toEqual(mockOverview);
    expect(component.selectedDepartmentId()).toBe('d-1');
  });

  it('should auto-load calibration for first department', () => {
    expect(evaluationServiceSpy.getCalibration).toHaveBeenCalledWith('p-1', 'd-1', undefined, true);
    expect(component.calibrationData()).toEqual(mockCalibration);
  });

  it('should sort all departments by score desc, score asc, and largest delta', () => {
    component.onAllDeptSortSelected('scoreDesc');
    expect(component.sortedAllDepartments()[0].departmentId).toBe('d-2');

    component.onAllDeptSortSelected('scoreAsc');
    expect(component.sortedAllDepartments()[0].departmentId).toBe('d-1');

    component.onAllDeptSortSelected('deltaDesc');
    expect(component.sortedAllDepartments().length).toBe(2);
  });

  it('should show TP CHOT and reason columns only when department is submitted', () => {
    component.setViewMode('single');
    // d-1 is IN_REVIEW (submitted)
    expect(component.isDepartmentSubmitted()).toBeTrue();
    fixture.detectChanges();
    const headers = fixture.nativeElement.querySelectorAll(
      '.ranking-table th',
    ) as NodeListOf<HTMLTableCellElement>;
    const headerTexts = Array.from(headers).map((h) => h.textContent?.trim());
    expect(headerTexts).toContain('INCENTIVE');
    expect(headerTexts).toContain('HỆ THỐNG');
    expect(headerTexts).toContain('HẠNG CHỐT');
    expect(headerTexts).toContain('LÝ DO');
  });

  it('should open and submit approve modal successfully', () => {
    const approveResult: DepartmentApprovalResult = {
      departmentId: 'd-1',
      periodId: 'p-1',
      status: 'APPROVED',
      approvedEvaluationsCount: 12,
      message: 'Phê duyệt thành công',
    };
    evaluationServiceSpy.approveDepartment.and.returnValue(of(approveResult));

    component.openApproveModal();
    expect(component.isApproveModalOpen()).toBeTrue();

    component.approveNote.set('Đồng ý xếp hạng');
    component.submitApproveDepartment();

    expect(evaluationServiceSpy.approveDepartment).toHaveBeenCalledWith('d-1', {
      periodId: 'p-1',
      note: 'Đồng ý xếp hạng',
    });
    expect(component.isApproveModalOpen()).toBeFalse();
    expect(component.toastMessage()).toContain('thành công');
  });

  it('should validate reject reason minlength and submit reject successfully', () => {
    const rejectResult: CalibrationDecisionResult = {
      departmentId: 'd-1',
      periodId: 'p-1',
      status: 'RECALIBRATION_REQUESTED',
      message: 'Đã trả về',
    };
    evaluationServiceSpy.rejectDepartment.and.returnValue(of(rejectResult));

    component.openRejectModal();
    expect(component.isRejectModalOpen()).toBeTrue();

    // Less than 10 chars
    component.rejectReason.set('Ngắn');
    component.submitRejectDepartment();
    expect(component.rejectError()).toBeTruthy();
    expect(evaluationServiceSpy.rejectDepartment).not.toHaveBeenCalled();

    // Valid >= 10 chars
    component.rejectReason.set('Cần điều chỉnh lại tỷ lệ A do vượt trần.');
    component.submitRejectDepartment();

    expect(evaluationServiceSpy.rejectDepartment).toHaveBeenCalledWith('d-1', {
      periodId: 'p-1',
      reason: 'Cần điều chỉnh lại tỷ lệ A do vượt trần.',
    });
    expect(component.isRejectModalOpen()).toBeFalse();
  });

  it('should submit lock period successfully', () => {
    const lockResult: FinalizePeriodResult = {
      periodId: 'p-1',
      periodStatus: 'LOCKED',
      finalizedAt: '2026-10-02T10:00:00Z',
      totalEvaluationsFinalized: 20,
      message: 'Khóa thành công',
    };
    evaluationServiceSpy.finalize.and.returnValue(of(lockResult));

    component.openLockModal();
    component.lockSignatureToken.set('123456');
    component.lockApprovalComments.set('Đồng ý khóa kết quả');
    component.submitLockPeriod();

    expect(evaluationServiceSpy.finalize).toHaveBeenCalledWith({
      periodId: 'p-1',
      signatureToken: '123456',
      approvalComments: 'Đồng ý khóa kết quả',
    });
    expect(component.isLockModalOpen()).toBeFalse();
  });

  it('should navigate to evaluations/form when clicking employee link', () => {
    component.navigateToTraceability('emp-1');
    expect(router.navigate).toHaveBeenCalledWith(['/evaluations/form']);
  });

  it('should switch viewMode between single and all', () => {
    expect(component.viewMode()).toBe('all');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Phân bố xếp hạng phòng');

    component.setViewMode('single');
    expect(component.viewMode()).toBe('single');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Phân bố xếp hạng phòng');

    component.setViewMode('all');
    expect(component.viewMode()).toBe('all');
  });

  it('should toggle department expansion and load calibration in all view', () => {
    expect(component.isDepartmentExpanded('d-1')).toBeFalse();
    component.toggleExpandDepartment('d-1');
    expect(component.isDepartmentExpanded('d-1')).toBeTrue();
    expect(evaluationServiceSpy.getCalibration).toHaveBeenCalledWith('p-1', 'd-1', undefined, true);

    component.toggleExpandDepartment('d-1');
    expect(component.isDepartmentExpanded('d-1')).toBeFalse();
  });

  it('should NOT consider past period with status OPEN as locked until LOCKED or CLOSED', () => {
    component.periods.set([
      {
        id: 'p-past',
        code: 'PER-PAST',
        name: 'Tháng 10/2026',
        startDate: '2026-10-01',
        endDate: '2026-10-31',
        periodType: 'MONTH',
        status: 'OPEN',
        isActive: true,
      },
    ]);
    component.periodId.set('p-past');
    expect(component.isPeriodLocked()).toBeFalse();
  });

  it('should allow BM to adjust submitted rankings, save on Submitted status, show Message warnings, and finalize via Duyệt popover', () => {
    evaluationServiceSpy.saveBranchAdjustments.and.returnValue(
      of({
        departmentId: 'd-1',
        periodId: 'p-1',
        status: 'Submitted',
        adjustedCount: 1,
        message: 'OK',
      }),
    );
    evaluationServiceSpy.finalize.and.returnValue(
      of({
        periodId: 'p-1',
        periodCode: 'Q3-2026',
        periodStatus: 'LOCKED',
        finalizedAt: '2026-11-27T08:00:00Z',
        totalEvaluationsFinalized: 20,
        message: 'Locked',
      }),
    );

    // Message warnings present before finalizing (missing period quota, disputedPendingCount = 1)
    expect(component.branchFinalizeWarnings().length).toBeGreaterThan(0);

    // Start adjusting
    component.startBranchAdjusting();
    expect(component.isAdjustingBranch()).toBeTrue();
    expect(component.isDepartmentExpanded('d-1')).toBeTrue();

    // Change tier & reason for emp-1 in mockCalibration
    component.onBranchEmpTierChange('emp-1', 'B');
    component.onBranchEmpReasonChange('emp-1', 'Điều chỉnh theo chi nhánh');
    expect(component.hasPendingBranchChanges()).toBeTrue();

    // Open anchored Duyệt popover and confirm final approval
    component.openApprovePopover();
    expect(component.approvePopoverOpen()).toBeTrue();

    evaluationServiceSpy.periods.and.returnValue(
      of([
        {
          id: 'p-1',
          code: 'Q3-2026',
          name: 'Quý 3/2026',
          startDate: '2026-07-01',
          endDate: '2099-12-31',
          periodType: 'QUARTER',
          status: 'LOCKED',
          isActive: false,
        },
      ]),
    );
    component.confirmFinalApprove();

    expect(evaluationServiceSpy.finalize).toHaveBeenCalledWith({ periodId: 'p-1' });
    expect(component.isBranchFinalized()).toBeTrue();
  });

  it('should not lock period when endDate passed while status is still OPEN/IN_REVIEW, and lock only when LOCKED/CLOSED', () => {
    component.periods.set([
      {
        id: 'p-1',
        code: 'M10-2026',
        name: 'Tháng 10/2026',
        startDate: '2026-10-01',
        endDate: '2020-01-31',
        periodType: 'MONTH',
        status: 'IN_REVIEW',
        isActive: true,
      },
    ]);
    expect(component.isPeriodLocked()).toBeFalse();

    component.periods.set([
      {
        id: 'p-1',
        code: 'M10-2026',
        name: 'Tháng 10/2026',
        startDate: '2026-10-01',
        endDate: '2020-01-31',
        periodType: 'MONTH',
        status: 'LOCKED',
        isActive: false,
      },
    ]);
    expect(component.isPeriodLocked()).toBeTrue();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.static-locked-banner')).not.toBeNull();
  });

  it('should rank DM inside single-department view, save, enforce DM-ranked guard before approving dept, and support DM-style filters', () => {
    evaluationServiceSpy.saveBranchAdjustments.and.returnValue(
      of({
        departmentId: 'd-1',
        periodId: 'p-1',
        status: 'Submitted',
        adjustedCount: 1,
        message: 'Saved',
      }),
    );

    component.setViewMode('single');
    expect(evaluationServiceSpy.rankingBoard).toHaveBeenCalled();

    // Unranked DM blocks Chốt phòng
    const curBoard = component.singleRankingBoard()!;
    component.singleRankingBoard.set({
      ...curBoard,
      staffRows: curBoard.staffRows.map((r) =>
        r.isDepartmentManager ? { ...r, finalTier: null } : r,
      ),
    });
    expect(component.isCurrentDeptDmRanked()).toBeFalse();
    expect(component.canApproveCurrentDept()).toBeFalse();

    // BM ranks DM and saves via single-department Lưu button
    const dmRow = component.singleRankingBoard()!.staffRows[0];
    component.onSingleTierChange({ row: dmRow, tier: 'A2' });
    component.onSingleReasonChange({ row: dmRow, reason: 'Cân đối chi nhánh' });
    component.saveSingleDepartmentRanking();
    expect(evaluationServiceSpy.saveBranchAdjustments).toHaveBeenCalledWith(
      jasmine.objectContaining({
        departmentId: 'd-1',
        periodId: 'p-1',
        isDraft: false,
      }),
    );

    // DM-style filters & sorting work in single view
    component.onStatusFilterSelected('SUBMITTED');
    expect(component.singleDisplayRows().length).toBe(1);
    component.onStatusFilterSelected('all');
    component.onScoreOrderSelected('asc');
    expect(component.singleDisplayRows()[0].employeeId).toBe('emp-1');

    component.publishPeriodResults();
    expect(evaluationServiceSpy.publishPeriodResults).toHaveBeenCalledWith({ periodId: 'p-1' });
  });

  it('enforces Publish and Close guards (requires 100% FINAL before Hard-Lock)', () => {
    component.branchOverview.set({
      ...mockOverview,
      branchCapPercent: 20,
      totalEmployees: 31,
      totalStaffEmployees: 31,
      totalDmEmployees: 4,
      rankedDmCount: 2,
      isPublished: false,
      canPublish: false,
      canClosePeriod: false,
      publishBlockers: ['Còn 2/4 Trưởng phòng (DM) chưa được Giám đốc chi nhánh xếp hạng.'],
      closeBlockers: ['Còn 35 đánh giá chưa ở trạng thái FINAL.'],
    });

    expect(component.totalBranchEmployees()).toBe(31);
    expect(component.totalDmEmployees()).toBe(4);
    expect(component.canPublishPeriod()).toBeFalse();
    expect(component.canClosePeriod()).toBeFalse();
    expect(component.closePeriodWarnings().length).toBeGreaterThan(0);

    // Once all rankings are Published to FINAL -> Close/Hard-Lock unlocks
    component.branchOverview.set({
      ...mockOverview,
      branchCapPercent: 20,
      totalEmployees: 31,
      totalStaffEmployees: 31,
      totalDmEmployees: 4,
      rankedDmCount: 4,
      isPublished: true,
      canPublish: true,
      canClosePeriod: true,
      publishBlockers: [],
      closeBlockers: [],
      disputedPendingCount: 0,
    });
    expect(component.canClosePeriod()).toBeTrue();
    expect(component.closePeriodWarnings().length).toBe(0);
  });

  it('shows realtime staff counts, clamps allocation counts to [0, 100], and converts counts to department ratios on save/send', () => {
    expect(evaluationServiceSpy.getPeriodRankingRatioConfig).toHaveBeenCalledWith('p-1');
    expect(component.realtimeStaffTotal()).toBe(31);
    expect(component.ratioTierRows().map((r) => r.realtimeCount)).toEqual([5, 6, 3, 12, 5]);

    // Clamps < 0 to 0 and > 100 to 100
    component.onAllocationCountChange('A1', '-5');
    expect(component.allocationCountDraft().A1).toBe(0);
    component.onAllocationCountChange('A2', '150');
    expect(component.allocationCountDraft().A2).toBe(100);

    // Set exact counts: 2, 3, 5, 10, 0 -> total 20 => 10%, 15%, 25%, 50%, 0%
    component.onAllocationCountChange('A1', '2');
    component.onAllocationCountChange('A2', '3');
    component.onAllocationCountChange('A3', '5');
    component.onAllocationCountChange('B', '10');
    component.onAllocationCountChange('C', '0');
    expect(component.allocationCountTotal()).toBe(20);
    expect(component.ratioTierRows().map((r) => r.convertedPercent)).toEqual([10, 15, 25, 50, 0]);
    expect(component.convertedRatioTotal()).toBe(100);

    // Tolerance FE guard: < 5 triggers error, blur clamps to [5, 10]
    component.onToleranceChange('3');
    expect(component.ratioSumError()).toContain('5%');
    component.onToleranceBlur('3');
    expect(component.toleranceDraft()).toBe(5);
    component.onToleranceChange('15');
    expect(component.toleranceDraft()).toBe(10);

    component.onToleranceChange('7');
    component.saveRatioConfig(false);
    expect(evaluationServiceSpy.updatePeriodRankingRatioConfig).toHaveBeenCalledWith(
      jasmine.objectContaining({
        periodId: 'p-1',
        a1Percent: 10,
        a2Percent: 15,
        a3Percent: 25,
        bPercent: 50,
        cPercent: 0,
        publishToDepartments: false,
        deviationTolerancePercent: 7,
      }),
    );

    component.onToleranceChange('7');
    component.saveRatioConfig(true);
    expect(evaluationServiceSpy.updatePeriodRankingRatioConfig).toHaveBeenCalledWith(
      jasmine.objectContaining({
        periodId: 'p-1',
        a1Percent: 10,
        a2Percent: 15,
        a3Percent: 25,
        bPercent: 50,
        cPercent: 0,
        publishToDepartments: true,
        deviationTolerancePercent: 7,
      }),
    );

    // Locked period hides inputs and action buttons, displaying static values
    component.branchOverview.set({
      ...mockOverview,
      period: { ...mockOverview.period, status: 'CLOSED' },
    });
    fixture.detectChanges();
    const settingsCard = fixture.nativeElement.querySelector(
      '.ranking-settings-card',
    ) as HTMLElement;
    expect(settingsCard.querySelector('input[type="number"]')).toBeNull();
    expect(settingsCard.querySelector('.settings-footer-actions')).toBeNull();
    expect(settingsCard.querySelector('.tolerance-static-val')?.textContent?.trim()).toBe('±5%');
  });

  it('splits right panel into Ranking Settings and System Notifications cards without duplicate warnings or close-period error list', () => {
    component.branchOverview.set({
      ...mockOverview,
      totalStaffEmployees: 26,
      totalDmEmployees: 4,
      rankedDmCount: 1,
      isPublished: false,
      canPublish: false,
      canClosePeriod: false,
      publishBlockers: ['Còn 3/4 Trưởng phòng (DM) chưa được Giám đốc chi nhánh xếp hạng.'],
      closeBlockers: ['Còn 27 đánh giá chưa ở trạng thái FINAL.'],
      disputedPendingCount: 0,
    });
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Cài đặt xếp hạng');
    expect(text).toContain('Thông báo hệ thống');
    expect(text).not.toContain('Điều kiện Đóng kỳ');
    expect(component.branchFinalizeWarnings()).toEqual([
      'Còn 3/4 Trưởng phòng (DM) chưa được Giám đốc chi nhánh xếp hạng.',
    ]);
    expect(component.canClosePeriod()).toBeFalse();
  });
});
