import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { forkJoin, of, switchMap } from 'rxjs';
import { EvaluationService } from '../../../core/evaluation.service';
import { EvaluationFormTargetService } from '../../../core/evaluation-form-target.service';
import { KpiDefinitionService } from '../../../core/kpi-definition.service';
import { KpiDefinition } from '../../../core/kpi-definition.models';
import {
  BranchApprovalOverview,
  CalibrationEmployeeRow,
  CalibrationOverview,
  DepartmentApprovalSummary,
  EvaluationPeriodOption,
  FocusKpiSummary,
  PeriodRankingRatioConfig,
  PeriodTierRatioSet,
  RankingBoardOverview,
  RankingBoardStaffRow,
  RankingTierCode,
  SubmitCalibrationRequest,
} from '../../../core/evaluation.models';
import { I18nService } from '../../../core/i18n/i18n.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { LayoutIconComponent } from '../../../shared/layout/layout-icon.component';
import {
  ComparePeriodMode,
  CompareSliderComponent,
  SelectOption,
  UiSelectComponent,
} from '../../../shared/ui';
import { findPreviousPeriod, findSameLastYearPeriod } from '../../../core/period-options';
import {
  CompositeSort,
  compositeSortKey,
  DepartmentRankingStaffTableComponent,
  ScoreOrder,
  StaffTableRow,
} from '../department-ranking/department-ranking-staff-table/department-ranking-staff-table.component';
import {
  buildDepartmentTierRows,
  countTiersFromList,
  DepartmentRankingTierTableComponent,
  RankingBoardTierRow,
} from '../department-ranking/department-ranking-tier-table/department-ranking-tier-table.component';
import { RankingFocusKpiCardComponent } from '../department-ranking/ranking-focus-kpi-card/ranking-focus-kpi-card.component';
import {
  DepartmentRankingSummaryTableComponent,
  SummaryStatusLabels,
  SummaryTableEmployeeItem,
} from './department-ranking-summary-table/department-ranking-summary-table.component';

import { RouteStateService } from '../../../core/route-state.service';

export type AllDepartmentSort = 'scoreDesc' | 'scoreAsc' | 'deltaDesc';
@Component({
  selector: 'app-department-ranking-approval',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    RouterModule,
    HeaderComponent,
    SidebarComponent,
    LayoutIconComponent,
    UiSelectComponent,
    CompareSliderComponent,
    DepartmentRankingStaffTableComponent,
    DepartmentRankingTierTableComponent,
    RankingFocusKpiCardComponent,
    DepartmentRankingSummaryTableComponent,
  ],
  templateUrl: './department-ranking-approval.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    '../department-ranking/department-ranking.component.scss',
    '../department-ranking/department-ranking.component.part2.scss',
    '../department-ranking/department-ranking.popup.scss',
    '../evaluations.layout.scss',
    './department-ranking-approval.component.scss',
    './department-ranking-approval.component.part2.scss',
    './department-ranking-approval.component.part3.scss',
  ],
})
export class DepartmentRankingApprovalComponent implements OnInit {
  private readonly evaluationService = inject(EvaluationService);
  private readonly formTarget = inject(EvaluationFormTargetService);
  private readonly kpiDefinitionService = inject(KpiDefinitionService);
  private readonly i18n = inject(I18nService);
  private readonly routeState = inject(RouteStateService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  periodId = signal<string>('');
  selectedPeriodType = signal<string>('MONTH');
  selectedComparePeriodId = signal<string | null>(null);
  periods = signal<EvaluationPeriodOption[]>([]);

  selectedDepartmentId = signal<string | null>(null);
  allDeptSort = signal<AllDepartmentSort>('scoreDesc');

  branchOverview = signal<BranchApprovalOverview | null>(null);
  calibrationData = signal<CalibrationOverview | null>(null);

  // View Mode: 'all' (tất cả phòng - mặc định) vs 'single' (từng phòng)
  viewMode = signal<'single' | 'all'>('all');
  expandedDeptIds = signal<Set<string>>(new Set<string>());
  deptCalibrations = signal<Map<string, CalibrationOverview>>(new Map());
  deptRankingBoards = signal<Map<string, RankingBoardOverview>>(new Map());
  loadingDeptCalibrations = signal<Set<string>>(new Set<string>());

  // Single-department full ranking board (reusing DM staff table & filters)
  singleRankingBoard = signal<RankingBoardOverview | null>(null);
  loadingSingleBoard = signal<boolean>(false);
  savingSingleDept = signal<boolean>(false);
  singlePendingTier = signal<ReadonlyMap<string, RankingTierCode>>(new Map());
  singlePendingReason = signal<ReadonlyMap<string, string>>(new Map());
  statusFilter = signal<string>('all');
  scoreOrder = signal<ScoreOrder>('desc');
  compositeSort = signal<CompositeSort>('none');
  publishingPeriod = signal<boolean>(false);

  savingRatioConfig = signal<boolean>(false);
  ratioConfig = signal<PeriodRankingRatioConfig | null>(null);
  allocationCountDraft = signal<Record<'A1' | 'A2' | 'A3' | 'B' | 'C', number>>({
    A1: 0,
    A2: 0,
    A3: 0,
    B: 0,
    C: 0,
  });
  toleranceDraft = signal<number>(5);

  ratioSumError = computed<string | null>(() => {
    const d = this.allocationCountDraft();
    const vals = [d.A1, d.A2, d.A3, d.B, d.C];
    if (vals.some((v) => v < 0 || v > 100)) {
      return this.t()['allocationRangeError'] || 'Số lượng phân bổ mỗi hạng phải từ 0 đến 100.';
    }
    const sum = d.A1 + d.A2 + d.A3 + d.B + d.C;
    if (sum <= 0) {
      return this.t()['allocationCountZeroError'] || 'Tổng số lượng phân bổ phải lớn hơn 0.';
    }
    const tol = this.toleranceDraft();
    if (tol < 5 || tol > 10) {
      return this.t()['toleranceRangeError'] || 'Ngưỡng chênh lệch cho phép phải từ 5% đến 10%.';
    }
    return null;
  });

  convertedRatios = computed<PeriodTierRatioSet>(() =>
    this.ratiosFromCounts(this.allocationCountDraft()),
  );

  convertedRatioTotal = computed<number>(() => {
    const r = this.convertedRatios();
    return (
      Math.round((r.a1Percent + r.a2Percent + r.a3Percent + r.bPercent + r.cPercent) * 10) / 10
    );
  });

  ratioTierRows = computed(() => {
    const rc = this.ratioConfig()?.realtimeCounts;
    const d = this.allocationCountDraft();
    const cv = this.convertedRatios();
    return [
      {
        tier: 'A1' as const,
        badgeClass: 'tier-a',
        realtimeCount: rc?.['A1'] ?? 0,
        draftCount: d.A1,
        convertedPercent: cv.a1Percent,
      },
      {
        tier: 'A2' as const,
        badgeClass: 'tier-a',
        realtimeCount: rc?.['A2'] ?? 0,
        draftCount: d.A2,
        convertedPercent: cv.a2Percent,
      },
      {
        tier: 'A3' as const,
        badgeClass: 'tier-a',
        realtimeCount: rc?.['A3'] ?? 0,
        draftCount: d.A3,
        convertedPercent: cv.a3Percent,
      },
      {
        tier: 'B' as const,
        badgeClass: 'tier-b',
        realtimeCount: rc?.['B'] ?? 0,
        draftCount: d.B,
        convertedPercent: cv.bPercent,
      },
      {
        tier: 'C' as const,
        badgeClass: 'tier-c',
        realtimeCount: rc?.['C'] ?? 0,
        draftCount: d.C,
        convertedPercent: cv.cPercent,
      },
    ];
  });

  realtimeStaffTotal = computed<number>(() => {
    const cfg = this.ratioConfig();
    if (!cfg) return 0;
    if (cfg.realtimeStaffCount > 0) return cfg.realtimeStaffCount;
    const rc = cfg.realtimeCounts;
    return (
      (rc?.['A1'] ?? 0) +
      (rc?.['A2'] ?? 0) +
      (rc?.['A3'] ?? 0) +
      (rc?.['B'] ?? 0) +
      (rc?.['C'] ?? 0)
    );
  });

  allocationCountTotal = computed<number>(() => {
    const d = this.allocationCountDraft();
    return d.A1 + d.A2 + d.A3 + d.B + d.C;
  });

  // Focus KPIs (KPI trọng tâm của kỳ)
  focusKpis = signal<FocusKpiSummary[]>([]);
  displayedFocusKpis = computed<FocusKpiSummary[]>(() =>
    this.viewMode() === 'single'
      ? (this.calibrationData()?.departmentFocusKpis ?? [])
      : this.focusKpis(),
  );
  availableKpis = signal<KpiDefinition[]>([]);
  isEditingFocusKpis = signal<boolean>(false);
  focusKpiDraftIds = signal<string[]>([]);
  focusKpisDirty = signal<boolean>(false);
  savingFocusKpis = signal<boolean>(false);

  currentPeriod = computed<EvaluationPeriodOption | undefined>(() => {
    const pid = this.periodId();
    return this.periods().find((p) => p.id === pid);
  });

  isPeriodLocked = computed<boolean>(() => {
    const ov = this.branchOverview();
    if (ov?.isStaticSnapshot) return true;
    const ovStatus = ov?.period?.status;
    if (ovStatus === 'LOCKED' || ovStatus === 'CLOSED') return true;
    const period = this.currentPeriod();
    if (!period) return false;
    return period.status === 'LOCKED' || period.status === 'CLOSED';
  });

  isPeriodPublished = computed<boolean>(() => {
    const ov = this.branchOverview();
    if (ov?.isPublished) return true;
    const depts = ov?.departments ?? [];
    return depts.length > 0 && depts.every((d) => d.status === 'FINAL');
  });

  loadingOverview = signal<boolean>(false);
  loadingCalibration = signal<boolean>(false);
  errorMessage = signal<string | null>(null);
  toastMessage = signal<string | null>(null);
  toastType = signal<'success' | 'error'>('success');
  private toastTimer?: ReturnType<typeof setTimeout>;

  // Reject modal
  isRejectModalOpen = signal<boolean>(false);
  rejectReason = signal<string>('');
  rejectError = signal<string | null>(null);
  rejectSubmitting = signal<boolean>(false);

  // Approve modal
  isApproveModalOpen = signal<boolean>(false);
  approveNote = signal<string>('');
  approveSubmitting = signal<boolean>(false);

  // Finalize / Publish modal
  isLockModalOpen = signal<boolean>(false);
  lockSignatureToken = signal<string>('');
  lockApprovalComments = signal<string>('');
  lockError = signal<string | null>(null);
  lockSubmitting = signal<boolean>(false);

  // Branch-wide BM adjustment & anchored Duyệt popover
  readonly tierChoices: RankingTierCode[] = ['A1', 'A2', 'A3', 'B', 'C'];
  isAdjustingBranch = signal<boolean>(false);
  branchDraftTier = signal<Map<string, RankingTierCode>>(new Map());
  branchDraftReason = signal<Map<string, string>>(new Map());
  approvePopoverOpen = signal<boolean>(false);
  approvingDept = signal<boolean>(false);
  compareOverview = signal<BranchApprovalOverview | null>(null);
  compareCalibrations = signal<Map<string, CalibrationOverview>>(new Map());

  get localization() {
    return this.i18n.localization;
  }

  protected readonly t = computed(() => {
    return this.i18n.localization.evaluations.departmentApproval;
  });

  headerTitle = computed<string>(() => {
    return (
      this.branchOverview()?.period?.name || this.t()['pageTitle'] || 'Phê duyệt xếp hạng chi nhánh'
    );
  });

  protected readonly tLock = computed(() => {
    return this.i18n.localization.evaluations.branchPeriods;
  });

  readonly periodTypes = computed(() => [...new Set(this.periods().map((p) => p.periodType))]);

  periodTypeLabel(type: string): string {
    const dict = (this.localization.evaluations.departmentRanking.periodTypes ?? {}) as Record<
      string,
      string
    >;
    return dict[type] ?? type;
  }

  readonly periodTypeOptions = computed<SelectOption[]>(() =>
    this.periodTypes().map((type) => ({
      value: type,
      label: this.periodTypeLabel(type),
    })),
  );

  readonly filteredPeriods = computed(() =>
    this.periods().filter((p) => p.periodType === this.selectedPeriodType()),
  );

  readonly periodOptions = computed<SelectOption[]>(() =>
    this.filteredPeriods().map((p) => ({ value: p.id, label: p.name })),
  );

  readonly compareMode = signal<ComparePeriodMode>('PREVIOUS');

  readonly previousPeriod = computed(() =>
    findPreviousPeriod(this.currentPeriod(), this.comparePeriods()),
  );

  readonly sameLastYearPeriod = computed(() =>
    findSameLastYearPeriod(this.currentPeriod(), this.periods()),
  );

  readonly hasPreviousPeriod = computed(() => !!this.previousPeriod());
  readonly hasSameLastYearPeriod = computed(() => !!this.sameLastYearPeriod());

  readonly comparePeriods = computed(() =>
    this.filteredPeriods().filter((p) => p.id !== this.periodId()),
  );

  readonly comparePeriodOptions = computed<SelectOption[]>(() => [
    {
      value: '',
      label: this.localization.evaluations.departmentRanking.compareNone,
    },
    ...this.comparePeriods().map((period) => ({
      value: period.id,
      label: period.name,
    })),
  ]);

  selectedDepartment = computed<DepartmentApprovalSummary | null>(() => {
    const deptId = this.selectedDepartmentId();
    const depts = this.branchOverview()?.departments ?? [];
    return depts.find((d) => d.departmentId === deptId) ?? null;
  });

  departmentSelectOptions = computed<SelectOption[]>(() => {
    return (this.branchOverview()?.departments ?? []).map((d) => {
      const statusLabel =
        d.status === 'APPROVED' || d.status === 'FINAL'
          ? ` (${this.t()['statusApproved'] || 'Đã duyệt'})`
          : d.status === 'IN_REVIEW'
            ? ` (${this.t()['statusPending'] || 'Chờ duyệt'})`
            : ` (${this.t()['statusNotSubmitted'] || 'Chưa gửi'})`;
      return {
        value: d.departmentId,
        label: `${d.departmentCode} · ${d.departmentName}${statusLabel}`,
      };
    });
  });

  tierTableRows = computed<RankingBoardTierRow[]>(() => {
    const singleBoard = this.singleRankingBoard();
    const targetRatios = this.ratioConfig()?.configuredRatios ?? singleBoard?.targetRatios ?? null;
    const tolerance =
      this.ratioConfig()?.deviationTolerancePercent ??
      singleBoard?.deviationTolerancePercent ??
      this.toleranceDraft();

    if (singleBoard && singleBoard.staffRows.length > 0) {
      const counts = countTiersFromList(this.singleStaffTableRows().map((r) => r.finalTier));
      return buildDepartmentTierRows(targetRatios, counts, singleBoard.staffRows.length, tolerance);
    }

    const roster = this.calibrationData()?.rankedRoster ?? [];
    const counts = this.isDepartmentSubmitted()
      ? countTiersFromList(roster.map((r) => r.calibratedTier))
      : {};
    return buildDepartmentTierRows(targetRatios, counts, roster.length, tolerance);
  });

  totalQuotaSlots = computed<number | string>(() => {
    const total =
      this.singleRankingBoard()?.staffRows?.length ??
      this.calibrationData()?.rankedRoster?.length ??
      0;
    return total > 0 ? total : '-';
  });

  totalQuotaActual = computed<number | string>(() => {
    const singleCount = this.singleRankingBoard()?.staffRows?.length;
    if (singleCount != null && singleCount > 0) return singleCount;
    return this.calibrationData()?.rankedRoster?.length ?? '-';
  });

  allSlotsFilled = computed<boolean>(() => {
    return this.tierTableRows().length > 0;
  });

  tierBlockers = computed<string[]>(() => {
    const q = this.calibrationData()?.quota;
    if (!q) return [];
    if (!q.isCompliant && q.complianceNote) {
      return [q.complianceNote];
    }
    return [];
  });

  allDeptSortOptions = computed<SelectOption[]>(() => [
    { value: 'scoreDesc', label: this.t()['sortDeptScoreDesc'] || 'Điểm cao → thấp' },
    { value: 'scoreAsc', label: this.t()['sortDeptScoreAsc'] || 'Điểm thấp → cao' },
    { value: 'deltaDesc', label: this.t()['sortDeptDeltaDesc'] || 'Chênh lệch lớn nhất' },
  ]);

  sortedAllDepartments = computed<DepartmentApprovalSummary[]>(() => {
    const depts = [...(this.branchOverview()?.departments ?? [])];
    const mode = this.allDeptSort();
    if (mode === 'scoreAsc') {
      return depts.sort((a, b) => {
        const sa = a.evaluatedEmployees > 0 ? a.averageScore : Number.POSITIVE_INFINITY;
        const sb = b.evaluatedEmployees > 0 ? b.averageScore : Number.POSITIVE_INFINITY;
        return sa - sb;
      });
    }
    if (mode === 'deltaDesc') {
      return depts.sort((a, b) => {
        const da = this.getDeptScoreDelta(a);
        const db = this.getDeptScoreDelta(b);
        const absA = da === null ? -1 : Math.abs(da);
        const absB = db === null ? -1 : Math.abs(db);
        if (absA !== absB) return absB - absA;
        return b.averageScore - a.averageScore;
      });
    }
    return depts.sort((a, b) => {
      const sa = a.evaluatedEmployees > 0 ? a.averageScore : Number.NEGATIVE_INFINITY;
      const sb = b.evaluatedEmployees > 0 ? b.averageScore : Number.NEGATIVE_INFINITY;
      return sb - sa;
    });
  });

  statusFilterOptions = computed<SelectOption[]>(() => {
    const dict = this.localization.evaluations.departmentRanking;
    return [
      { value: 'all', label: dict.statusFilterAll || 'Tất cả trạng thái' },
      { value: 'DRAFT', label: this.localization.evaluationForm.statusDraft },
      { value: 'CALCULATED', label: this.localization.evaluationForm.statusCalculated },
      { value: 'SUBMITTED', label: this.localization.evaluationForm.statusSubmitted },
      { value: 'DISPUTED', label: this.localization.evaluationForm.statusDisputed },
      { value: 'FINAL', label: this.localization.evaluationForm.statusFinal },
    ];
  });

  scoreOrderOptions = computed<SelectOption[]>(() => {
    const dict = this.localization.evaluations.departmentRanking;
    return [
      { value: 'desc', label: dict.sortScoreDesc || 'Điểm cao → thấp' },
      { value: 'asc', label: dict.sortScoreAsc || 'Điểm thấp → cao' },
    ];
  });

  compositeSortOptions = computed<SelectOption[]>(() => {
    const dict = this.localization.evaluations.departmentRanking;
    return [
      { value: 'none', label: dict.sortComposite || 'Sắp xếp tổng hợp' },
      { value: 'scoreChange', label: dict.sortScoreChange || 'Thay đổi điểm' },
      { value: 'criteria', label: dict.sortCriteria || 'Tiêu chí đạt' },
      { value: 'risk', label: dict.sortRisk || 'Sự kiện rủi ro' },
    ];
  });

  singleDisplayRows = computed<RankingBoardStaffRow[]>(() => {
    const rows = this.singleRankingBoard()?.staffRows ?? [];
    const status = this.statusFilter();
    const filtered = rows.filter((row) => status === 'all' || row.evaluationStatus === status);
    const composite = this.compositeSort();
    if (composite === 'none') {
      const direction = this.scoreOrder() === 'desc' ? -1 : 1;
      return [...filtered].sort((a, b) => {
        const diff = (a.quantitativeScore.value ?? 0) - (b.quantitativeScore.value ?? 0);
        return diff === 0 ? a.rank - b.rank : diff * direction;
      });
    }
    const direction = composite === 'risk' ? 1 : -1;
    return [...filtered].sort((a, b) => {
      const keyA = compositeSortKey(a, composite);
      const keyB = compositeSortKey(b, composite);
      if (keyA === keyB) return a.rank - b.rank;
      if (keyA === null) return 1;
      if (keyB === null) return -1;
      return (keyA - keyB) * direction;
    });
  });

  singleStaffTableRows = computed<StaffTableRow[]>(() => {
    const pendingTier = this.singlePendingTier();
    const pendingReason = this.singlePendingReason();
    const locked = this.isPeriodLocked();
    return this.singleDisplayRows().map((row) => {
      const finalTier = pendingTier.get(row.employeeId) ?? row.finalTier ?? row.systemTier;
      const reason = pendingReason.get(row.employeeId) ?? row.adjustmentReason ?? '';
      const isChanged =
        finalTier !== null &&
        ((row.systemTier !== null && finalTier !== row.systemTier) ||
          (row.finalTier !== null && finalTier !== row.finalTier));
      return {
        row,
        finalTier,
        reason,
        isChanged,
        isReasonMissing: isChanged && !reason.trim(),
        canAdjust: !locked && row.evaluationStatus !== 'DISPUTED',
      };
    });
  });

  hasSinglePendingChanges = computed<boolean>(
    () => this.singlePendingTier().size > 0 || this.singlePendingReason().size > 0,
  );

  isCurrentDeptDmRanked = computed<boolean>(() => {
    const rows = this.singleRankingBoard()?.staffRows ?? [];
    const dmRows = rows.filter((r) => r.isDepartmentManager);
    if (dmRows.length === 0) return true;
    const pending = this.singlePendingTier();
    return dmRows.every(
      (dm) =>
        dm.finalTier !== null && dm.evaluationStatus !== 'DRAFT' && !pending.has(dm.employeeId),
    );
  });

  canApproveCurrentDept = computed<boolean>(() => {
    if (this.isBranchFinalized()) return false;
    const dept = this.selectedDepartment();
    return (
      dept != null &&
      dept.status === 'IN_REVIEW' &&
      this.isCurrentDeptDmRanked() &&
      !this.hasSinglePendingChanges()
    );
  });

  isDepartmentSubmitted = computed<boolean>(() => {
    const dept = this.selectedDepartment();
    return (
      dept != null &&
      (dept.status === 'IN_REVIEW' || dept.status === 'APPROVED' || dept.status === 'FINAL')
    );
  });

  canRejectCurrentDept = computed<boolean>(() => {
    const dept = this.selectedDepartment();
    return dept != null && dept.status === 'IN_REVIEW';
  });

  canPublish = computed<boolean>(() => {
    const ov = this.branchOverview();
    return ov != null && ov.canFinalize;
  });

  publishHintText = computed<string>(() => {
    const depts = this.branchOverview()?.departments ?? [];
    const approved = depts.filter((d) => d.status === 'APPROVED' || d.status === 'FINAL').length;
    const total = depts.length;
    return (this.t()['publishHint'] || 'Mở khi {approved}/{total} phòng đã duyệt và kiểm tra đạt.')
      .replace('{approved}', String(approved))
      .replace('{total}', String(total));
  });

  isBranchFinalized = computed<boolean>(() => {
    return this.isPeriodLocked();
  });

  hasSubmittedDepartments = computed<boolean>(() => {
    const depts = this.branchOverview()?.departments ?? [];
    return depts.some((d) => this.isDeptSubmitted(d.status));
  });

  hasPendingBranchChanges = computed<boolean>(() => {
    return this.branchDraftTier().size > 0 || this.branchDraftReason().size > 0;
  });

  branchFinalizeWarnings = computed<string[]>(() => {
    const warnings: string[] = [];
    const ov = this.branchOverview();
    if (!ov || this.isPeriodLocked()) return warnings;

    if (ov.publishBlockers !== undefined) {
      for (const backendBlocker of ov.publishBlockers) {
        if (!warnings.includes(backendBlocker)) {
          warnings.push(backendBlocker);
        }
      }
    } else {
      const depts = ov.departments ?? [];
      const unsubmitted = depts.filter((d) => !this.isDeptSubmitted(d.status));
      if (unsubmitted.length > 0) {
        const names = unsubmitted.map((d) => d.departmentName).join(', ');
        warnings.push(`Còn ${unsubmitted.length} phòng ban chưa gửi xếp hạng: ${names}.`);
      }

      if ((ov.disputedPendingCount ?? 0) > 0) {
        warnings.push(`Còn ${ov.disputedPendingCount} khiếu nại điểm đang chờ xử lý.`);
      }

      const totalDms = this.totalDmEmployees();
      const rankedDms = this.rankedDmCount();
      if (totalDms > 0 && rankedDms < totalDms) {
        warnings.push(
          `Còn ${totalDms - rankedDms}/${totalDms} Trưởng phòng (DM) chưa được BM xếp hạng.`,
        );
      }
    }

    const missingReasonCount = this.countBranchMissingReasons();
    if (missingReasonCount > 0) {
      warnings.push(`Có ${missingReasonCount} nhân sự đã điều chỉnh hạng nhưng chưa nhập lý do.`);
    }

    return warnings;
  });

  closePeriodWarnings = computed<string[]>(() => {
    const warnings: string[] = [];
    const ov = this.branchOverview();
    if (!ov || this.isPeriodLocked()) return warnings;

    if ((ov.disputedPendingCount ?? 0) > 0) {
      warnings.push(`Còn ${ov.disputedPendingCount} khiếu nại điểm đang chờ xử lý.`);
    }
    if (!this.isPeriodPublished()) {
      warnings.push(
        this.t()['closeRequiresFinalHint'] ||
          'Chỉ mở khi 100% xếp hạng (phòng ban & DM) đã Publish sang trạng thái Final.',
      );
    }
    for (const blocker of ov.closeBlockers ?? []) {
      if (!warnings.includes(blocker)) {
        warnings.push(blocker);
      }
    }
    return warnings;
  });

  canPublishPeriod = computed<boolean>(() => {
    if (this.isPeriodLocked()) return false;
    const ov = this.branchOverview();
    if (!ov) return false;
    if (ov.canPublish !== undefined) {
      return ov.canPublish && this.countBranchMissingReasons() === 0;
    }
    return this.branchFinalizeWarnings().length === 0;
  });

  canClosePeriod = computed<boolean>(() => {
    if (this.isPeriodLocked()) return false;
    const ov = this.branchOverview();
    if (!ov || !this.isPeriodPublished()) return false;
    if (this.branchFinalizeWarnings().length > 0) return false;
    if (ov.canClosePeriod !== undefined) {
      return ov.canClosePeriod;
    }
    return this.closePeriodWarnings().length === 0;
  });

  totalBranchEmployees = computed<number>(() => {
    const ov = this.branchOverview();
    return ov?.totalStaffEmployees ?? ov?.totalEmployees ?? 0;
  });

  totalDmEmployees = computed<number>(() => {
    return this.branchOverview()?.totalDmEmployees ?? 0;
  });

  rankedDmCount = computed<number>(() => {
    return this.branchOverview()?.rankedDmCount ?? 0;
  });

  onPeriodTypeSelected(type: string): void {
    this.selectedPeriodType.set(type);
    const first = this.periods().find((p) => p.periodType === type);
    if (first) {
      this.onPeriodValueSelected(first.id);
    }
  }

  onPeriodValueSelected(newPeriodId: string): void {
    if (!newPeriodId || newPeriodId === this.periodId()) return;
    this.periodId.set(newPeriodId);
    this.compareOverview.set(null);
    this.compareCalibrations.set(new Map());
    this.syncComparePeriodId();
    void this.router.navigate(['/branch-performance/evaluations/approval'], {
      state: { periodId: newPeriodId },
    });
    this.loadBranchOverview();
  }

  onComparePeriodSelected(comparePeriodId: string): void {
    this.selectedComparePeriodId.set(comparePeriodId || null);
    this.loadCompareData();
  }

  onCompareModeChanged(mode: ComparePeriodMode): void {
    this.compareMode.set(mode);
    this.syncComparePeriodId();
    this.loadCompareData();
  }

  private syncComparePeriodId(): void {
    const mode = this.compareMode();
    const target = mode === 'SAME_LAST_YEAR' ? this.sameLastYearPeriod() : this.previousPeriod();
    this.selectedComparePeriodId.set(target?.id ?? null);
  }

  private loadCompareData(): void {
    const comparePid = this.selectedComparePeriodId();
    this.compareOverview.set(null);
    this.compareCalibrations.set(new Map());
    if (!comparePid) return;

    this.loadCompareOverview(comparePid);
    const selectedDept = this.selectedDepartmentId();
    if (this.viewMode() === 'single' && selectedDept) {
      this.loadCompareCalibration(comparePid, selectedDept);
      this.loadSingleRankingBoard(selectedDept);
    }
    for (const deptId of this.expandedDeptIds()) {
      this.loadCompareCalibration(comparePid, deptId);
    }
  }

  private loadCompareOverview(comparePid: string): void {
    this.evaluationService.getBranchApprovals(comparePid).subscribe({
      next: (overview) => {
        if (this.selectedComparePeriodId() === comparePid) {
          this.compareOverview.set(overview);
        }
      },
      error: () => {
        if (this.selectedComparePeriodId() === comparePid) {
          this.compareOverview.set(null);
        }
      },
    });
  }

  private loadCompareCalibration(comparePid: string, deptId: string): void {
    if (!comparePid || !deptId) return;
    this.evaluationService.getCalibration(comparePid, deptId, undefined, true).subscribe({
      next: (calib) => {
        if (this.selectedComparePeriodId() === comparePid) {
          this.compareCalibrations.update((map) => new Map(map).set(deptId, calib));
        }
      },
      error: () => {
        // No comparison data available for this department/period.
      },
    });
  }

  ngOnInit(): void {
    const qp = this.route.snapshot.queryParamMap;
    const sViewMode = this.routeState.value('viewMode') ?? qp.get('viewMode');
    const sDeptId = this.routeState.value('departmentId') ?? qp.get('departmentId');
    const sPeriodId = this.routeState.value('periodId') ?? qp.get('periodId');
    if (sDeptId) {
      this.selectedDepartmentId.set(sDeptId);
    }
    if (sViewMode === 'single' || sViewMode === 'all') {
      this.viewMode.set(sViewMode);
    } else if (sDeptId) {
      this.viewMode.set('single');
    }
    if (sPeriodId) {
      this.periodId.set(sPeriodId);
    }
    if (qp.keys.length > 0) {
      void this.router.navigate([], {
        relativeTo: this.route,
        queryParams: {},
        replaceUrl: true,
        state:
          typeof history === 'undefined' ? undefined : (history.state as Record<string, unknown>),
      });
    }

    this.evaluationService
      .periods()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (periods) => {
          this.periods.set(periods);
          const pid = this.periodId();
          if (pid) {
            const match = periods.find((p) => p.id === pid);
            if (match) {
              this.selectedPeriodType.set(match.periodType);
            }
            this.syncComparePeriodId();
            this.loadBranchOverview();
          } else if (periods.length > 0) {
            const first = periods.find((p) => p.status === 'OPEN') ?? periods[0];
            this.periodId.set(first.id);
            this.selectedPeriodType.set(first.periodType);
            this.syncComparePeriodId();
            this.loadBranchOverview();
          }
        },
      });

    this.routeState
      .watch('periodId')
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((pid) => {
        if (pid && pid !== this.periodId()) {
          this.periodId.set(pid);
          const match = this.periods().find((p) => p.id === pid);
          if (match) {
            this.selectedPeriodType.set(match.periodType);
          }
          this.syncComparePeriodId();
          this.loadBranchOverview();
        }
      });

    this.destroyRef.onDestroy(() => {
      if (this.toastTimer) clearTimeout(this.toastTimer);
    });
  }

  loadBranchOverview(): void {
    const pid = this.periodId();
    if (!pid) return;

    this.loadingOverview.set(true);
    this.errorMessage.set(null);
    this.deptCalibrations.set(new Map());
    this.deptRankingBoards.set(new Map());
    this.loadPeriodRatioConfig(pid);
    this.loadPeriodFocusKpis(pid);

    const comparePid = this.selectedComparePeriodId();
    if (comparePid) {
      this.loadCompareOverview(comparePid);
    } else {
      this.compareOverview.set(null);
    }

    this.evaluationService.getBranchApprovals(pid).subscribe({
      next: (overview) => {
        this.branchOverview.set(overview);
        this.loadingOverview.set(false);

        // Auto select first department if none selected
        if (!this.selectedDepartmentId() && overview.departments.length > 0) {
          this.selectDepartment(overview.departments[0].departmentId);
        } else if (this.selectedDepartmentId()) {
          this.loadDepartmentCalibration(this.selectedDepartmentId()!);
          this.loadSingleRankingBoard(this.selectedDepartmentId()!);
        }
      },
      error: () => {
        this.errorMessage.set(this.t()['errorLoad'] || 'Không thể tải dữ liệu xếp hạng phòng ban.');
        this.loadingOverview.set(false);
      },
    });
  }

  selectDepartment(deptId: string): void {
    this.selectedDepartmentId.set(deptId);
    this.singlePendingTier.set(new Map());
    this.singlePendingReason.set(new Map());
    this.loadDepartmentCalibration(deptId);
    this.loadSingleRankingBoard(deptId);
  }

  onAllDeptSortSelected(value: string): void {
    if (value === 'scoreAsc' || value === 'deltaDesc' || value === 'scoreDesc') {
      this.allDeptSort.set(value);
    }
  }

  onStatusFilterSelected(value: string): void {
    this.statusFilter.set(value || 'all');
  }

  onScoreOrderSelected(value: string): void {
    this.scoreOrder.set(value === 'asc' ? 'asc' : 'desc');
    this.compositeSort.set('none');
  }

  onCompositeSortSelected(value: string): void {
    this.compositeSort.set((value as CompositeSort) || 'none');
  }

  loadSingleRankingBoard(deptId: string): void {
    const pid = this.periodId();
    if (!pid || !deptId) return;

    this.loadingSingleBoard.set(true);
    this.evaluationService.rankingBoard(pid, deptId, this.selectedComparePeriodId()).subscribe({
      next: (board) => {
        this.singleRankingBoard.set(board);
        this.loadingSingleBoard.set(false);
      },
      error: () => {
        this.singleRankingBoard.set(null);
        this.loadingSingleBoard.set(false);
      },
    });
  }

  canEditSingleDepartment = computed<boolean>(() => {
    return !this.isPeriodLocked() && this.isDepartmentSubmitted();
  });

  onSingleTierChange(event: { row: RankingBoardStaffRow; tier: RankingTierCode }): void {
    if (!this.canEditSingleDepartment()) return;
    this.singlePendingTier.update((m) => {
      const next = new Map(m);
      next.set(event.row.employeeId, event.tier);
      return next;
    });
  }

  onSingleReasonChange(event: { row: RankingBoardStaffRow; reason: string }): void {
    if (!this.canEditSingleDepartment()) return;
    this.singlePendingReason.update((m) => {
      const next = new Map(m);
      next.set(event.row.employeeId, event.reason);
      return next;
    });
  }

  saveSingleDepartmentRanking(): void {
    const pid = this.periodId();
    const deptId = this.selectedDepartmentId();
    const board = this.singleRankingBoard();
    if (!pid || !deptId || !board || !this.canEditSingleDepartment() || this.savingSingleDept()) {
      return;
    }

    const rows = this.singleStaffTableRows();
    if (rows.some((r) => r.isReasonMissing)) {
      this.showToast('Vui lòng nhập lý do điều chỉnh cho các nhân sự đã đổi hạng.', 'error');
      return;
    }

    const pendingTier = this.singlePendingTier();
    const pendingReason = this.singlePendingReason();
    const adjustments = rows
      .filter(
        (r) =>
          r.finalTier !== null &&
          (pendingTier.has(r.row.employeeId) ||
            pendingReason.has(r.row.employeeId) ||
            r.row.isDepartmentManager),
      )
      .map((r) => ({
        employeeId: r.row.employeeId,
        calibratedTier: r.finalTier!,
        reason: r.reason.trim() || null,
      }));

    if (adjustments.length === 0) {
      this.showToast('Chưa có thay đổi nào để lưu.', 'success');
      return;
    }

    this.savingSingleDept.set(true);
    this.evaluationService
      .saveBranchAdjustments({
        departmentId: deptId,
        periodId: pid,
        adjustments,
        isDraft: false,
      })
      .subscribe({
        next: (res) => {
          this.savingSingleDept.set(false);
          this.singlePendingTier.set(new Map());
          this.singlePendingReason.set(new Map());
          this.showToast(
            this.t()['saveSingleDeptSuccess'] ||
              res.message ||
              'Đã lưu xếp hạng phòng ban thành công.',
            'success',
          );
          this.loadSingleRankingBoard(deptId);
          this.loadDepartmentCalibration(deptId);
          this.loadBranchOverview();
        },
        error: (err: { error?: { message?: string } }) => {
          this.savingSingleDept.set(false);
          this.showToast(err?.error?.message || 'Lỗi khi lưu xếp hạng phòng ban.', 'error');
        },
      });
  }

  loadDepartmentCalibration(deptId: string): void {
    const pid = this.periodId();
    if (!pid || !deptId) return;

    this.loadingCalibration.set(true);
    this.evaluationService.getCalibration(pid, deptId, undefined, true).subscribe({
      next: (calib) => {
        this.calibrationData.set(calib);
        this.loadingCalibration.set(false);
      },
      error: () => {
        this.calibrationData.set(null);
        this.loadingCalibration.set(false);
      },
    });

    const comparePid = this.selectedComparePeriodId();
    if (comparePid && !this.compareCalibrations().has(deptId)) {
      this.loadCompareCalibration(comparePid, deptId);
    }
  }

  setViewMode(mode: 'single' | 'all'): void {
    this.viewMode.set(mode);
    const comparePid = this.selectedComparePeriodId();
    if (mode === 'single') {
      const deptId = this.selectedDepartmentId();
      if (deptId) {
        this.loadSingleRankingBoard(deptId);
        if (comparePid && !this.compareCalibrations().has(deptId)) {
          this.loadCompareCalibration(comparePid, deptId);
        }
      }
    } else if (mode === 'all' && comparePid) {
      for (const deptId of this.expandedDeptIds()) {
        if (!this.compareCalibrations().has(deptId)) {
          this.loadCompareCalibration(comparePid, deptId);
        }
      }
    }
  }

  toggleExpandDepartment(deptId: string): void {
    const set = new Set(this.expandedDeptIds());
    if (set.has(deptId)) {
      set.delete(deptId);
    } else {
      set.add(deptId);
      if (!this.deptCalibrations().has(deptId)) {
        this.loadDepartmentCalibrationForExpand(deptId);
      }
    }
    this.expandedDeptIds.set(set);
  }

  isDepartmentExpanded(deptId: string): boolean {
    return this.expandedDeptIds().has(deptId);
  }

  isDeptSubmitted(status: string): boolean {
    return status === 'IN_REVIEW' || status === 'APPROVED' || status === 'FINAL';
  }

  getDeptRoster(deptId: string): CalibrationEmployeeRow[] {
    return this.deptCalibrations().get(deptId)?.rankedRoster ?? [];
  }

  get summaryStatusLabels(): SummaryStatusLabels {
    const f = this.localization.evaluationForm;
    return {
      draft: f.statusDraft,
      calculated: f.statusCalculated,
      submitted: f.statusSubmitted,
      disputed: f.statusDisputed,
      final: f.statusFinal,
      notStarted: f.statusNotStarted,
    };
  }

  getDeptSummaryItems(deptId: string): SummaryTableEmployeeItem[] {
    const staffRows = this.deptRankingBoards().get(deptId)?.staffRows ?? [];
    const staffById = new Map(staffRows.map((r) => [r.employeeId, r]));
    return this.getDeptRoster(deptId).map((emp) => {
      const staff = staffById.get(emp.employeeId);
      return {
        emp,
        scoreDelta: this.getEmpScoreDelta(deptId, emp),
        draftTier: this.getEmpDraftTier(emp),
        draftReason: this.getEmpDraftReason(emp),
        isTierChanged: this.isEmpTierChanged(emp),
        lockedTiers: this.tierChoices.filter((tier) => this.isBranchEmpTierLocked(emp, tier)),
        achievedCriteria: staff?.achievedCriteria ?? null,
        totalCriteria: staff?.totalCriteria ?? null,
        incentiveKpiCount: staff?.incentiveKpiCount ?? null,
        riskEventCount: staff?.riskEventCount?.value ?? null,
      };
    });
  }

  openDepartmentDetail(deptId: string): void {
    this.selectDepartment(deptId);
    this.setViewMode('single');
  }

  isDeptRosterLoading(deptId: string): boolean {
    return this.loadingDeptCalibrations().has(deptId);
  }

  startBranchAdjusting(): void {
    if (this.isBranchFinalized()) return;
    this.isAdjustingBranch.set(true);

    const submittedDepts = (this.branchOverview()?.departments ?? []).filter((d) =>
      this.isDeptSubmitted(d.status),
    );
    const expanded = new Set(this.expandedDeptIds());
    for (const dept of submittedDepts) {
      expanded.add(dept.departmentId);
      if (!this.deptCalibrations().has(dept.departmentId)) {
        this.loadDepartmentCalibrationForExpand(dept.departmentId);
      }
    }
    this.expandedDeptIds.set(expanded);
  }

  cancelBranchAdjusting(): void {
    this.isAdjustingBranch.set(false);
    this.branchDraftTier.set(new Map());
    this.branchDraftReason.set(new Map());
  }

  getEmpDraftTier(emp: CalibrationEmployeeRow): RankingTierCode {
    return (
      this.branchDraftTier().get(emp.employeeId) ??
      ((emp.calibratedTier || emp.proposedTier || 'B') as RankingTierCode)
    );
  }

  getEmpDraftReason(emp: CalibrationEmployeeRow): string {
    return this.branchDraftReason().get(emp.employeeId) ?? emp.adjustmentReason ?? '';
  }

  isEmpTierChanged(emp: CalibrationEmployeeRow): boolean {
    const draftTier = this.getEmpDraftTier(emp);
    const baseTier = emp.proposedTier || emp.calibratedTier || 'B';
    return draftTier !== baseTier;
  }

  isBranchEmpTierLocked(emp: CalibrationEmployeeRow, tier: RankingTierCode): boolean {
    const maxTier = (emp as CalibrationEmployeeRow & { maxAllowedTier?: string | null })
      .maxAllowedTier;
    if (!maxTier) return false;
    const order: Record<string, number> = { A1: 1, A2: 2, A3: 3, B: 4, C: 5 };
    const tierOrder = order[tier] ?? 99;
    const maxOrder = order[maxTier] ?? 1;
    return tierOrder < maxOrder;
  }

  onBranchEmpTierChange(empId: string, tier: string): void {
    if (this.isBranchFinalized()) return;
    this.branchDraftTier.update((m) => {
      const next = new Map(m);
      next.set(empId, tier as RankingTierCode);
      return next;
    });
  }

  onBranchEmpReasonChange(empId: string, reason: string): void {
    if (this.isBranchFinalized()) return;
    this.branchDraftReason.update((m) => {
      const next = new Map(m);
      next.set(empId, reason);
      return next;
    });
  }

  getDeptTierCount(dept: DepartmentApprovalSummary, tier: RankingTierCode): number {
    if (!this.isDeptSubmitted(dept.status)) return 0;
    const calib = this.deptCalibrations().get(dept.departmentId);
    if (calib) {
      return calib.rankedRoster.filter((emp) => this.getEmpDraftTier(emp) === tier).length;
    }
    switch (tier) {
      case 'A1':
        return dept.tierA1Count ?? 0;
      case 'A2':
        return dept.tierA2Count ?? 0;
      case 'A3':
        return dept.tierA3Count ?? 0;
      case 'B':
        return dept.tierBCount ?? 0;
      case 'C':
        return dept.tierCCount ?? 0;
    }
  }

  private countBranchMissingReasons(): number {
    let missing = 0;
    const depts = this.branchOverview()?.departments ?? [];
    for (const dept of depts) {
      if (!this.isDeptSubmitted(dept.status)) continue;
      const roster = this.getDeptRoster(dept.departmentId);
      for (const emp of roster) {
        if (this.isEmpTierChanged(emp) && !this.getEmpDraftReason(emp).trim()) {
          missing++;
        }
      }
    }
    return missing;
  }

  private buildBranchAdjustmentRequests(): SubmitCalibrationRequest[] {
    const pid = this.periodId();
    if (!pid) return [];

    const draftTiers = this.branchDraftTier();
    const draftReasons = this.branchDraftReason();
    const depts = this.branchOverview()?.departments ?? [];
    const requests: SubmitCalibrationRequest[] = [];

    for (const dept of depts) {
      if (!this.isDeptSubmitted(dept.status)) continue;
      const calib = this.deptCalibrations().get(dept.departmentId);
      if (!calib) continue;

      const deptModified = calib.rankedRoster.some(
        (emp) => draftTiers.has(emp.employeeId) || draftReasons.has(emp.employeeId),
      );
      if (!deptModified) continue;

      requests.push({
        departmentId: dept.departmentId,
        periodId: pid,
        isDraft: false,
        adjustments: calib.rankedRoster.map((emp) => ({
          employeeId: emp.employeeId,
          calibratedTier: this.getEmpDraftTier(emp),
          reason: this.isEmpTierChanged(emp) ? this.getEmpDraftReason(emp).trim() || null : null,
          coachingFlag: emp.coachingFlag,
        })),
      });
    }

    return requests;
  }

  openApprovePopover(): void {
    if (this.isBranchFinalized() || this.lockSubmitting()) return;
    this.approvePopoverOpen.set(true);
  }

  closeApprovePopover(): void {
    this.approvePopoverOpen.set(false);
  }

  publishPeriodResults(): void {
    const pid = this.periodId();
    if (!pid || this.isPeriodLocked() || this.publishingPeriod() || this.lockSubmitting()) return;
    if (this.countBranchMissingReasons() > 0) {
      this.showToast('Vui lòng nhập lý do điều chỉnh cho các nhân sự đã đổi hạng.', 'error');
      return;
    }

    this.publishingPeriod.set(true);
    const requests = this.buildBranchAdjustmentRequests();
    const save$ =
      requests.length > 0
        ? forkJoin(requests.map((req) => this.evaluationService.saveBranchAdjustments(req)))
        : of([]);

    save$
      .pipe(switchMap(() => this.evaluationService.publishPeriodResults({ periodId: pid })))
      .subscribe({
        next: (res) => {
          this.publishingPeriod.set(false);
          this.approvePopoverOpen.set(false);
          this.isAdjustingBranch.set(false);
          this.branchDraftTier.set(new Map());
          this.branchDraftReason.set(new Map());
          this.deptCalibrations.set(new Map());
          this.deptRankingBoards.set(new Map());
          this.showToast(
            this.t()['publishPeriodSuccess'] ||
              res.message ||
              'Đã Publish toàn kỳ sang trạng thái Final.',
            'success',
          );
          this.loadBranchOverview();
          for (const deptId of this.expandedDeptIds()) {
            this.loadDepartmentCalibrationForExpand(deptId);
          }
        },
        error: (err: { error?: { message?: string } }) => {
          this.publishingPeriod.set(false);
          this.showToast(err?.error?.message || 'Chưa thể Publish toàn kỳ.', 'error');
        },
      });
  }

  confirmFinalApprove(): void {
    const pid = this.periodId();
    if (!pid || this.isBranchFinalized() || this.lockSubmitting()) return;
    if (this.countBranchMissingReasons() > 0) {
      this.approvePopoverOpen.set(false);
      this.showToast('Vui lòng nhập lý do điều chỉnh cho các nhân sự đã đổi hạng.', 'error');
      return;
    }

    this.lockSubmitting.set(true);
    const requests = this.buildBranchAdjustmentRequests();
    const save$ =
      requests.length > 0
        ? forkJoin(requests.map((req) => this.evaluationService.saveBranchAdjustments(req)))
        : of([]);

    save$.pipe(switchMap(() => this.evaluationService.finalize({ periodId: pid }))).subscribe({
      next: (res) => {
        this.lockSubmitting.set(false);
        this.approvePopoverOpen.set(false);
        this.isAdjustingBranch.set(false);
        this.branchDraftTier.set(new Map());
        this.branchDraftReason.set(new Map());
        this.deptCalibrations.set(new Map());
        this.deptRankingBoards.set(new Map());
        this.showToast(
          res.message || 'Đã ghi nhận kết quả cuối cùng và khóa kỳ đánh giá.',
          'success',
        );
        this.evaluationService.periods().subscribe({
          next: (list) => this.periods.set(list ?? []),
        });
        this.loadBranchOverview();
        for (const deptId of this.expandedDeptIds()) {
          this.loadDepartmentCalibrationForExpand(deptId);
        }
      },
      error: (err: { error?: { message?: string } }) => {
        this.lockSubmitting.set(false);
        this.approvePopoverOpen.set(false);
        this.showToast(
          err?.error?.message || 'Chưa thể ghi nhận kết quả cuối cùng. Vui lòng kiểm tra cảnh báo.',
          'error',
        );
      },
    });
  }

  loadDepartmentCalibrationForExpand(deptId: string): void {
    const pid = this.periodId();
    if (!pid || !deptId) return;

    this.loadingDeptCalibrations.update((s) => new Set(s).add(deptId));
    this.evaluationService.getCalibration(pid, deptId, undefined, true).subscribe({
      next: (calib) => {
        this.deptCalibrations.update((map) => new Map(map).set(deptId, calib));
        this.loadingDeptCalibrations.update((s) => {
          const next = new Set(s);
          next.delete(deptId);
          return next;
        });
      },
      error: () => {
        this.loadingDeptCalibrations.update((s) => {
          const next = new Set(s);
          next.delete(deptId);
          return next;
        });
      },
    });

    const comparePid = this.selectedComparePeriodId();
    this.evaluationService.rankingBoard(pid, deptId, comparePid)?.subscribe({
      next: (board) => {
        if (board) {
          this.deptRankingBoards.update((map) => new Map(map).set(deptId, board));
        }
      },
      error: () => {
        // Optional enrichment for summary metrics; calibration roster remains primary.
      },
    });
    if (comparePid && !this.compareCalibrations().has(deptId)) {
      this.loadCompareCalibration(comparePid, deptId);
    }
  }

  approveCurrentDept(): void {
    const pid = this.periodId();
    const dept = this.selectedDepartment();
    if (!pid || !dept || !this.canApproveCurrentDept() || this.approvingDept()) return;

    this.approvingDept.set(true);
    this.evaluationService.approveDepartment(dept.departmentId, { periodId: pid }).subscribe({
      next: (res) => {
        this.approvingDept.set(false);
        this.deptCalibrations.update((map) => {
          const next = new Map(map);
          next.delete(dept.departmentId);
          return next;
        });
        this.showToast(res.message || 'Đã chốt kết quả xếp hạng phòng ban thành công.', 'success');
        this.loadBranchOverview();
      },
      error: (err: { error?: { message?: string } }) => {
        this.approvingDept.set(false);
        this.showToast(err?.error?.message || 'Chưa thể chốt phòng ban.', 'error');
      },
    });
  }

  getDeptScoreDelta(dept: DepartmentApprovalSummary): number | null {
    if (dept.evaluatedEmployees <= 0) return null;
    const prevDept = this.compareOverview()?.departments.find(
      (d) => d.departmentId === dept.departmentId,
    );
    if (!prevDept || prevDept.evaluatedEmployees <= 0) return null;
    return Math.round((dept.averageScore - prevDept.averageScore) * 10) / 10;
  }

  getEmpScoreDelta(deptId: string, emp: CalibrationEmployeeRow): number | null {
    if (!deptId || emp.totalScore == null) return null;
    const prevEmp = this.compareCalibrations()
      .get(deptId)
      ?.rankedRoster.find((r) => r.employeeId === emp.employeeId);
    if (!prevEmp || prevEmp.totalScore == null) return null;
    return Math.round((emp.totalScore - prevEmp.totalScore) * 10) / 10;
  }

  formatDelta(delta: number): string {
    return `${delta > 0 ? '▲' : '▼'} ${this.formatNumber(Math.abs(delta), 1)}`;
  }

  loadPeriodRatioConfig(periodId: string): void {
    if (!periodId) return;
    this.evaluationService.getPeriodRankingRatioConfig(periodId).subscribe({
      next: (cfg) => {
        this.ratioConfig.set(cfg);
        this.allocationCountDraft.set(
          this.countsFromRatios(cfg.configuredRatios, cfg.realtimeStaffCount),
        );
        this.toleranceDraft.set(cfg.deviationTolerancePercent);
      },
      error: () => {
        this.ratioConfig.set(null);
      },
    });
  }

  onAllocationKeyDown(event: KeyboardEvent): void {
    if (['-', '+', 'e', 'E', '.', ','].includes(event.key)) {
      event.preventDefault();
    }
  }

  onAllocationCountChange(
    tier: 'A1' | 'A2' | 'A3' | 'B' | 'C',
    inputEl: HTMLInputElement | string,
  ): void {
    const raw = typeof inputEl === 'string' ? inputEl : inputEl.value;
    const parsed = Number(raw);
    const clamped = Number.isFinite(parsed) ? Math.max(0, Math.min(100, Math.floor(parsed))) : 0;
    if (typeof inputEl !== 'string' && raw !== '' && Number(raw) !== clamped) {
      inputEl.value = String(clamped);
    }
    this.allocationCountDraft.update((cur) => ({ ...cur, [tier]: clamped }));
  }

  onToleranceChange(inputEl: HTMLInputElement | string): void {
    const raw = typeof inputEl === 'string' ? inputEl : inputEl.value;
    if (raw === '') {
      this.toleranceDraft.set(0);
      return;
    }
    const parsed = Number(raw);
    const clamped = Number.isFinite(parsed) ? Math.max(0, Math.min(10, Math.floor(parsed))) : 5;
    if (typeof inputEl !== 'string' && Number(raw) !== clamped) {
      inputEl.value = String(clamped);
    }
    this.toleranceDraft.set(clamped);
  }

  onToleranceBlur(inputEl: HTMLInputElement | string): void {
    const raw = typeof inputEl === 'string' ? inputEl : inputEl.value;
    const parsed = Number(raw);
    const clamped = Number.isFinite(parsed) ? Math.max(5, Math.min(10, Math.floor(parsed))) : 5;
    if (typeof inputEl !== 'string') {
      inputEl.value = String(clamped);
    }
    this.toleranceDraft.set(clamped);
  }

  countsFromRatios(
    ratios: PeriodTierRatioSet,
    totalStaff: number,
  ): Record<'A1' | 'A2' | 'A3' | 'B' | 'C', number> {
    if (totalStaff <= 0) {
      return { A1: 0, A2: 0, A3: 0, B: 0, C: 0 };
    }
    const tiers: Array<{ key: 'A1' | 'A2' | 'A3' | 'B' | 'C'; pct: number }> = [
      { key: 'A1', pct: ratios.a1Percent },
      { key: 'A2', pct: ratios.a2Percent },
      { key: 'A3', pct: ratios.a3Percent },
      { key: 'B', pct: ratios.bPercent },
      { key: 'C', pct: ratios.cPercent },
    ];
    const exact = tiers.map((t) => ({
      key: t.key,
      raw: (Math.max(0, t.pct) / 100) * totalStaff,
      floor: Math.floor((Math.max(0, t.pct) / 100) * totalStaff),
    }));
    let remainder = totalStaff - exact.reduce((acc, x) => acc + x.floor, 0);
    const byFrac = [...exact].sort((a, b) => b.raw - b.floor - (a.raw - a.floor));
    const result: Record<'A1' | 'A2' | 'A3' | 'B' | 'C', number> = {
      A1: 0,
      A2: 0,
      A3: 0,
      B: 0,
      C: 0,
    };
    for (const item of exact) {
      result[item.key] = Math.min(100, item.floor);
    }
    for (const item of byFrac) {
      if (remainder <= 0) break;
      if (result[item.key] < 100) {
        result[item.key] += 1;
        remainder -= 1;
      }
    }
    return result;
  }

  ratiosFromCounts(counts: Record<'A1' | 'A2' | 'A3' | 'B' | 'C', number>): PeriodTierRatioSet {
    const total = counts.A1 + counts.A2 + counts.A3 + counts.B + counts.C;
    if (total <= 0) {
      return { a1Percent: 0, a2Percent: 0, a3Percent: 0, bPercent: 0, cPercent: 0 };
    }
    const entries: Array<{ key: keyof PeriodTierRatioSet; count: number; pct: number }> = [
      { key: 'a1Percent', count: counts.A1, pct: Math.round((counts.A1 / total) * 1000) / 10 },
      { key: 'a2Percent', count: counts.A2, pct: Math.round((counts.A2 / total) * 1000) / 10 },
      { key: 'a3Percent', count: counts.A3, pct: Math.round((counts.A3 / total) * 1000) / 10 },
      { key: 'bPercent', count: counts.B, pct: Math.round((counts.B / total) * 1000) / 10 },
      { key: 'cPercent', count: counts.C, pct: Math.round((counts.C / total) * 1000) / 10 },
    ];
    const sum = Math.round(entries.reduce((acc, e) => acc + e.pct, 0) * 10) / 10;
    const diff = Math.round((100 - sum) * 10) / 10;
    if (diff !== 0) {
      const largest = [...entries].filter((e) => e.count > 0).sort((a, b) => b.count - a.count)[0];
      if (largest) {
        largest.pct = Math.max(0, Math.round((largest.pct + diff) * 10) / 10);
      }
    }
    const map = Object.fromEntries(entries.map((e) => [e.key, e.pct])) as Record<
      keyof PeriodTierRatioSet,
      number
    >;
    return {
      a1Percent: map.a1Percent,
      a2Percent: map.a2Percent,
      a3Percent: map.a3Percent,
      bPercent: map.bPercent,
      cPercent: map.cPercent,
    };
  }

  saveRatioConfig(publishToDepartments = true): void {
    const pid = this.periodId();
    if (!pid || this.savingRatioConfig() || this.isPeriodLocked() || this.ratioSumError()) return;

    this.savingRatioConfig.set(true);
    const ratios = this.ratiosFromCounts(this.allocationCountDraft());
    const ratioReq$ = this.evaluationService.updatePeriodRankingRatioConfig({
      periodId: pid,
      a1Percent: ratios.a1Percent,
      a2Percent: ratios.a2Percent,
      a3Percent: ratios.a3Percent,
      bPercent: ratios.bPercent,
      cPercent: ratios.cPercent,
      deviationTolerancePercent: this.toleranceDraft(),
      publishToDepartments,
    });
    const focusReq$ = this.focusKpisDirty()
      ? this.evaluationService.updatePeriodFocusKpis(
          pid,
          this.focusKpis().map((k) => k.id),
        )
      : of(null);

    forkJoin({ cfg: ratioReq$, focusRes: focusReq$ }).subscribe({
      next: ({ cfg, focusRes }) => {
        this.savingRatioConfig.set(false);
        this.ratioConfig.set(cfg);
        this.toleranceDraft.set(cfg.deviationTolerancePercent);
        if (focusRes) {
          this.focusKpis.set(focusRes.focusKpis ?? []);
          this.focusKpisDirty.set(false);
        }
        this.showToast(
          publishToDepartments
            ? this.t()['ratioConfigSaveSuccess'] ||
                'Đã gửi tỷ lệ xếp hạng chuẩn và ngưỡng chênh lệch cho các phòng ban.'
            : this.t()['ratioDraftSaveSuccess'] || 'Đã lưu cài đặt xếp hạng.',
          'success',
        );
        if (publishToDepartments) {
          this.loadBranchOverview();
        }
      },
      error: (err: { error?: { message?: string } }) => {
        this.savingRatioConfig.set(false);
        this.showToast(err?.error?.message || 'Lỗi khi lưu cài đặt xếp hạng.', 'error');
      },
    });
  }

  loadPeriodFocusKpis(periodId: string): void {
    if (!periodId) return;
    this.evaluationService.getPeriodFocusKpis(periodId).subscribe({
      next: (res) => {
        this.focusKpis.set(res?.focusKpis ?? []);
        this.focusKpisDirty.set(false);
      },
      error: () => {
        this.focusKpis.set([]);
      },
    });
  }

  startEditFocusKpis(): void {
    if (this.isPeriodLocked()) return;
    this.focusKpiDraftIds.set(this.focusKpis().map((k) => k.id));
    this.isEditingFocusKpis.set(true);
    if (this.availableKpis().length === 0) {
      this.kpiDefinitionService.list({ status: 'ACTIVE', pageSize: 100 }).subscribe({
        next: (res) => this.availableKpis.set(res.items ?? []),
        error: () => this.availableKpis.set([]),
      });
    }
  }

  cancelEditFocusKpis(): void {
    this.isEditingFocusKpis.set(false);
  }

  toggleFocusKpiDraft(kpiId: string): void {
    const current = this.focusKpiDraftIds();
    if (current.includes(kpiId)) {
      this.focusKpiDraftIds.set(current.filter((id) => id !== kpiId));
      return;
    }
    if (current.length >= 5) {
      this.showToast('Chỉ được chọn tối đa 5 KPI trọng tâm cho mỗi kỳ.', 'error');
      return;
    }
    this.focusKpiDraftIds.set([...current, kpiId]);
  }

  saveFocusKpis(): void {
    if (this.isPeriodLocked()) return;
    const draftIds = this.focusKpiDraftIds();
    const existingById = new Map(this.focusKpis().map((k) => [k.id, k]));
    const availById = new Map(this.availableKpis().map((k) => [k.id, k]));
    const nextKpis: FocusKpiSummary[] = [];
    for (const id of draftIds) {
      const fromAvail = availById.get(id);
      if (fromAvail) {
        nextKpis.push({
          id: fromAvail.id,
          code: fromAvail.code,
          name: fromAvail.name,
          unit: fromAvail.unit,
        });
      } else {
        const fromExisting = existingById.get(id);
        if (fromExisting) nextKpis.push(fromExisting);
      }
    }
    this.focusKpis.set(nextKpis);
    this.focusKpisDirty.set(true);
    this.isEditingFocusKpis.set(false);
  }

  openApproveModal(): void {
    this.approveNote.set('');
    this.isApproveModalOpen.set(true);
  }

  closeApproveModal(): void {
    this.isApproveModalOpen.set(false);
    this.approveNote.set('');
  }

  submitApproveDepartment(): void {
    const deptId = this.selectedDepartmentId();
    const pid = this.periodId();
    if (!deptId || !pid) return;

    this.approveSubmitting.set(true);
    this.evaluationService
      .approveDepartment(deptId, { periodId: pid, note: this.approveNote().trim() || null })
      .subscribe({
        next: (res) => {
          this.approveSubmitting.set(false);
          this.closeApproveModal();
          this.showToast(this.t()['approveSuccess'] || res.message, 'success');
          this.loadBranchOverview();
        },
        error: (err: { error?: { message?: string } }) => {
          this.approveSubmitting.set(false);
          this.showToast(err?.error?.message || 'Lỗi phê duyệt phòng ban.', 'error');
        },
      });
  }

  openRejectModal(): void {
    this.rejectReason.set('');
    this.rejectError.set(null);
    this.isRejectModalOpen.set(true);
  }

  closeRejectModal(): void {
    this.isRejectModalOpen.set(false);
    this.rejectReason.set('');
    this.rejectError.set(null);
  }

  submitRejectDepartment(): void {
    const reason = this.rejectReason().trim();
    if (reason.length < 10) {
      this.rejectError.set(
        this.t()['rejectReasonMinLength'] || 'Lý do trả về phải có ít nhất 10 ký tự.',
      );
      return;
    }

    const deptId = this.selectedDepartmentId();
    const pid = this.periodId();
    if (!deptId || !pid) return;

    this.rejectSubmitting.set(true);
    this.rejectError.set(null);

    this.evaluationService.rejectDepartment(deptId, { periodId: pid, reason }).subscribe({
      next: (res) => {
        this.rejectSubmitting.set(false);
        this.closeRejectModal();
        this.showToast(this.t()['rejectSuccess'] || res.message, 'success');
        this.loadBranchOverview();
      },
      error: (err: { error?: { message?: string } }) => {
        this.rejectSubmitting.set(false);
        this.rejectError.set(err?.error?.message || 'Lỗi khi yêu cầu hiệu chuẩn lại.');
      },
    });
  }

  openLockModal(): void {
    this.lockSignatureToken.set('');
    this.lockApprovalComments.set('');
    this.lockError.set(null);
    this.isLockModalOpen.set(true);
  }

  closeLockModal(): void {
    this.isLockModalOpen.set(false);
    this.lockError.set(null);
  }

  submitLockPeriod(): void {
    const pid = this.periodId();
    if (!pid) return;

    this.lockSubmitting.set(true);
    this.lockError.set(null);

    this.evaluationService
      .finalize({
        periodId: pid,
        signatureToken: this.lockSignatureToken().trim() || null,
        approvalComments: this.lockApprovalComments().trim() || null,
      })
      .subscribe({
        next: (res) => {
          this.lockSubmitting.set(false);
          this.closeLockModal();
          this.showToast(
            this.tLock().lockSuccess || res.message || 'Khóa kỳ đánh giá thành công.',
            'success',
          );
          this.evaluationService.periods().subscribe({
            next: (list) => this.periods.set(list ?? []),
          });
          this.loadBranchOverview();
        },
        error: (err: { error?: { message?: string } }) => {
          this.lockSubmitting.set(false);
          this.lockError.set(err?.error?.message || 'Lỗi khi khóa kỳ đánh giá.');
        },
      });
  }

  navigateToTraceability(employeeId: string): void {
    const periodId = this.periodId();
    if (!periodId) return;
    this.formTarget.save({ employeeId, periodId });
    void this.router.navigate(['/evaluations/form']);
  }

  formatDate(dateStr?: string | null): string {
    if (!dateStr) return '';
    try {
      const d = new Date(dateStr);
      return `${String(d.getDate()).padStart(2, '0')}/${String(d.getMonth() + 1).padStart(2, '0')}/${d.getFullYear()}`;
    } catch {
      return '';
    }
  }

  formatScore(score?: number | null): string {
    if (score == null) return '-';
    return score.toLocaleString('vi-VN', { minimumFractionDigits: 1, maximumFractionDigits: 1 });
  }

  formatNumber(value: number | null | undefined, maxDecimals = 1): string {
    if (value === null || value === undefined) return '-';
    return this.i18n.formatNumber(value, maxDecimals);
  }

  private showToast(message: string, type: 'success' | 'error'): void {
    this.toastMessage.set(message);
    this.toastType.set(type);
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toastMessage.set(null), 4000);
  }
}
