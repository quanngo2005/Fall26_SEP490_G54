import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { finalize } from 'rxjs';
import { EvaluationFormTargetService } from '../../../core/evaluation-form-target.service';
import { EvaluationService } from '../../../core/evaluation.service';
import {
  EvaluationPeriodOption,
  RankingBoardOverview,
  RankingBoardStaffRow,
  RankingTierCode,
  SaveRankingBoardRequest,
} from '../../../core/evaluation.models';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { LayoutIconComponent } from '../../../shared/layout/layout-icon.component';
import {
  StatusBadgeComponent,
  UiSelectComponent,
  CompareSliderComponent,
  ComparePeriodMode,
} from '../../../shared/ui';
import { findPreviousPeriod, findSameLastYearPeriod } from '../../../core/period-options';
import { saveFile } from '../../performance-dashboard/performance-page';
import {
  CompositeSort,
  compositeSortKey,
  DepartmentRankingStaffTableComponent,
  ScoreOrder,
  StaffTableRow,
} from './department-ranking-staff-table/department-ranking-staff-table.component';
export type { CompositeSort, ScoreOrder };
import {
  buildDepartmentTierRows,
  countTiersFromList,
  DepartmentRankingTierTableComponent,
  RankingBoardTierRow,
} from './department-ranking-tier-table/department-ranking-tier-table.component';
import { RankingFocusKpiCardComponent } from './ranking-focus-kpi-card/ranking-focus-kpi-card.component';
import {
  calibrationRefusal,
  compareNullableScore,
  compareOfficialRank,
} from '../evaluation-lifecycle.utils';

const TIER_CLASS: Record<RankingTierCode, string> = {
  A1: 'tier-a',
  A2: 'tier-a',
  A3: 'tier-a',
  B: 'tier-b',
  C: 'tier-c',
};

@Component({
  selector: 'app-department-ranking',
  standalone: true,
  imports: [
    CommonModule,
    HeaderComponent,
    SidebarComponent,
    LayoutIconComponent,
    StatusBadgeComponent,
    UiSelectComponent,
    CompareSliderComponent,
    RankingFocusKpiCardComponent,
    DepartmentRankingStaffTableComponent,
    DepartmentRankingTierTableComponent,
  ],
  templateUrl: './department-ranking.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    './department-ranking.component.scss',
    './department-ranking.component.part2.scss',
    './department-ranking.popup.scss',
    '../evaluations.layout.scss',
  ],
})
export class DepartmentRankingComponent extends LocalizedComponent implements OnInit {
  private readonly evaluationService = inject(EvaluationService);
  private readonly formTarget = inject(EvaluationFormTargetService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  get emptyValue(): string {
    return this.localization.evaluations.emptyValue;
  }

  formatNumber(value: number, maxDecimals?: number): string {
    return this.i18n.formatNumber(value, maxDecimals);
  }

  signed(value: number, maxDecimals: number): string {
    const sign = value > 0 ? '+' : '−';
    return `${sign}${this.i18n.formatNumber(Math.abs(value), maxDecimals)}`;
  }

  lockNoticeText(): string {
    const board = this.board();
    if (!board) return '';
    if (board.isTeam) {
      return this.localization.evaluations.departmentRanking.teamLockNotice;
    }
    if (board.isSentToDirector) {
      return this.localization.evaluations.departmentRanking.noticeSent;
    }
    if (board.isLocked) {
      return this.localization.evaluations.departmentRanking.noticeLocked;
    }
    const [year, month, day] = board.rankingLockDate.split('-');
    return this.i18n.translate('evaluations.departmentRanking.noticeScheduled', {
      date: `${day}/${month}/${year}`,
    });
  }

  lockNoticeTone(): 'sent' | 'locked' | 'pending' {
    const board = this.board();
    if (board?.isSentToDirector) return 'sent';
    return board?.isLocked ? 'locked' : 'pending';
  }

  staffFooterText(): string {
    return this.i18n.translate('evaluations.departmentRanking.staffFooter', {
      total: this.staffRows().length,
    });
  }

  periodTypeLabel(type: string): string {
    const dict = this.localization.evaluations.departmentRanking.periodTypes as Record<
      string,
      string
    >;
    return dict[type] ?? type;
  }

  readonly periods = signal<EvaluationPeriodOption[]>([]);
  readonly selectedPeriodId = signal<string | null>(null);
  readonly selectedComparePeriodId = signal<string | null>(null);
  readonly selectedPeriodType = signal<string>('');

  readonly board = signal<RankingBoardOverview | null>(null);
  readonly loading = signal<boolean>(false);
  readonly saving = signal<boolean>(false);
  readonly bulkCalculating = signal<boolean>(false);
  readonly publishingNumbers = signal<boolean>(false);
  readonly exporting = signal<boolean>(false);
  readonly sending = signal<boolean>(false);
  readonly errorMessage = signal<string | null>(null);
  readonly toastMessage = signal<string | null>(null);
  readonly toastType = signal<'success' | 'error'>('success');
  readonly confirmSendOpen = signal<boolean>(false);
  readonly confirmCancelOpen = signal<boolean>(false);
  readonly departmentDeviationReason = signal<string>('');
  /** True while the manager is calibrating tiers; shows the system tier and reason columns. */
  readonly adjusting = signal<boolean>(false);

  /** Edits made on the page that have not been saved yet, keyed by employee id. */
  private readonly pendingTier = signal<ReadonlyMap<string, RankingTierCode>>(new Map());
  private readonly pendingReason = signal<ReadonlyMap<string, string>>(new Map());

  readonly periodTypes = computed(() => [...new Set(this.periods().map((p) => p.periodType))]);

  readonly periodTypeOptions = computed(() =>
    this.periodTypes().map((type) => ({ value: type, label: this.periodTypeLabel(type) })),
  );

  readonly periodOptions = computed(() =>
    this.filteredPeriods().map((period) => ({ value: period.id, label: period.name })),
  );

  readonly comparePeriodOptions = computed(() => [
    { value: '', label: this.localization.evaluations.departmentRanking.compareNone },
    ...this.comparePeriods().map((period) => ({ value: period.id, label: period.name })),
  ]);

  readonly scoreOrderOptions = computed(() => [
    { value: 'desc', label: this.localization.evaluations.departmentRanking.sortScoreDesc },
    { value: 'asc', label: this.localization.evaluations.departmentRanking.sortScoreAsc },
  ]);

  readonly compositeSortOptions = computed(() => {
    const dict = this.localization.evaluations.departmentRanking;
    return [
      { value: 'none', label: dict.sortComposite },
      { value: 'scoreChange', label: dict.sortScoreChange },
      { value: 'criteria', label: dict.sortCriteria },
      { value: 'risk', label: dict.sortRisk },
    ];
  });

  readonly filteredPeriods = computed(() =>
    this.periods().filter((p) => p.periodType === this.selectedPeriodType()),
  );

  readonly comparePeriods = computed(() =>
    this.filteredPeriods().filter((p) => p.id !== this.selectedPeriodId()),
  );

  readonly compareMode = signal<ComparePeriodMode>('PREVIOUS');

  readonly currentPeriod = computed(
    () => this.periods().find((p) => p.id === this.selectedPeriodId()) ?? null,
  );

  readonly previousPeriod = computed(() =>
    findPreviousPeriod(this.currentPeriod(), this.comparePeriods()),
  );

  readonly sameLastYearPeriod = computed(() =>
    findSameLastYearPeriod(this.currentPeriod(), this.periods()),
  );

  readonly hasPreviousPeriod = computed(() => !!this.previousPeriod());
  readonly hasSameLastYearPeriod = computed(() => !!this.sameLastYearPeriod());

  readonly staffRows = computed<RankingBoardStaffRow[]>(() => this.board()?.staffRows ?? []);

  readonly scoreOrder = signal<ScoreOrder>('desc');
  readonly compositeSort = signal<CompositeSort>('none');
  readonly statusFilter = signal<string>('all');

  readonly statusFilterOptions = computed(() => {
    const dict = this.localization.evaluations.departmentRanking;
    return [
      { value: 'all', label: dict.statusFilterAll },
      { value: 'DRAFT', label: this.localization.evaluationForm.statusDraft },
      { value: 'CALCULATED', label: this.localization.evaluationForm.statusCalculated },
      { value: 'DISPUTED', label: this.localization.evaluationForm.statusDisputed },
    ];
  });

  /** Staff rows in the chosen order; the composite sort wins when set, otherwise the score order applies. */
  readonly displayRows = computed<RankingBoardStaffRow[]>(() => {
    const composite = this.compositeSort();
    const status = this.statusFilter();
    const rows = this.staffRows().filter(
      (row) => status === 'all' || row.evaluationStatus === status,
    );
    if (composite === 'none') {
      const direction = this.scoreOrder() === 'desc' ? -1 : 1;
      return rows.sort(
        (a, b) =>
          compareNullableScore(a.quantitativeScore.value, b.quantitativeScore.value, direction) ||
          compareOfficialRank(a.rank, b.rank),
      );
    }
    const direction = composite === 'risk' ? 1 : -1;
    return rows.sort((a, b) => {
      const keyA = compositeSortKey(a, composite);
      const keyB = compositeSortKey(b, composite);
      if (keyA === keyB) return compareOfficialRank(a.rank, b.rank);
      if (keyA === null) return 1;
      if (keyB === null) return -1;
      return (keyA - keyB) * direction;
    });
  });

  /** Tier table rows: standardized A1..C distribution from BM target ratios when present, or board tiers fallback. */
  readonly tierTableRows = computed<RankingBoardTierRow[]>(() => {
    const board = this.board();
    const rows = this.staffRows();
    const total = rows.length;
    if (board?.targetRatios) {
      const pending = this.pendingTier();
      const counts = countTiersFromList(
        rows.map((r) => pending.get(r.employeeId) ?? r.finalTier ?? r.systemTier),
      );
      return buildDepartmentTierRows(
        board.targetRatios,
        counts,
        total,
        board.deviationTolerancePercent ?? 5,
      );
    }
    return (board?.tiers ?? []).map((tier) => {
      const isTierA = tier.tierCode.startsWith('A');
      return {
        tier: tier.tierCode,
        headcount: tier.headcount,
        actualCount: tier.actualCount,
        isFilled: isTierA ? tier.isFilled : true,
        share: tier.headcount === null || total === 0 ? null : (tier.headcount / total) * 100,
        isFlex: !isTierA,
      };
    });
  });

  readonly totalSlots = computed(() => {
    if (this.board()?.targetRatios) {
      return this.staffRows().length;
    }
    return this.tierTableRows().reduce((sum, row) => sum + (row.headcount ?? 0), 0);
  });

  readonly totalActual = computed(() =>
    this.tierTableRows().reduce((sum, row) => sum + row.actualCount, 0),
  );

  readonly allSlotsFilled = computed(() => {
    const rows = this.tierTableRows();
    return rows.length > 0 && rows.filter((row) => !row.isFlex).every((row) => row.isFilled);
  });

  readonly lockReached = computed(() => this.board()?.isLocked ?? false);

  readonly isTeam = computed(() => this.board()?.isTeam ?? false);

  readonly canSend = computed(() => this.board()?.canSendToDirector ?? false);

  readonly isPeriodLocked = computed(() => {
    const status = this.board()?.periodStatus ?? this.currentPeriod()?.status;
    return status === 'LOCKED' || status === 'CLOSED' || (this.board()?.isStaticSnapshot ?? false);
  });

  readonly isAllFinal = computed(() => {
    const rows = this.staffRows();
    return rows.length > 0 && rows.every((r) => r.evaluationStatus === 'FINAL');
  });

  readonly canBulkCalculate = computed(() => {
    if (this.isPeriodLocked() || this.isAllFinal() || !this.lockReached()) return false;
    return (
      this.board()?.hasDraftEvaluations ??
      this.staffRows().some((r) => r.evaluationStatus === 'DRAFT')
    );
  });

  readonly canPublishNumbers = computed(
    () =>
      !this.isPeriodLocked() &&
      !this.isAllFinal() &&
      this.staffRows().some((r) => r.evaluationStatus === 'CALCULATED'),
  );

  /** Editable while period is not locked/closed and evaluations are not all FINAL. */
  readonly isCurrentPeriod = computed(() => !this.isPeriodLocked() && !this.isAllFinal());

  /** Adjustable while DRAFT, CALCULATED or SUBMITTED, with a system tier, not published and the period open. */
  canAdjustRow(row: RankingBoardStaffRow): boolean {
    if (this.isPeriodLocked() || row.isPublished || row.systemTier === null) return false;
    return (
      row.evaluationStatus === 'DRAFT' ||
      row.evaluationStatus === 'CALCULATED' ||
      row.evaluationStatus === 'SUBMITTED'
    );
  }

  readonly staffTableRows = computed<StaffTableRow[]>(() =>
    this.displayRows().map((row) => {
      const finalTier = this.finalTierOf(row);
      const isChanged = this.isTierChanged(row);
      return {
        row,
        finalTier,
        reason: this.reasonOf(row),
        isChanged,
        isReasonMissing: this.isReasonMissing(row),
        canAdjust: this.canAdjustRow(row),
      };
    }),
  );

  readonly sendBlockers = computed(() => this.board()?.sendBlockers ?? []);

  readonly actualDepartmentRatios = computed(() => {
    const nonPip = this.staffRows().filter((r) => !r.isDepartmentManager && !r.isOnPip);
    const total = nonPip.length;
    const count = (code: RankingTierCode) =>
      nonPip.filter((r) => (this.finalTierOf(r) ?? r.systemTier) === code).length;
    const pct = (c: number) => (total > 0 ? Math.round((c * 1000) / total) / 10 : 0);
    return {
      a1Percent: pct(count('A1')),
      a2Percent: pct(count('A2')),
      a3Percent: pct(count('A3')),
      bPercent: pct(count('B')),
      cPercent: pct(count('C')),
    };
  });

  readonly liveExceededRatioTiers = computed<string[]>(() => {
    const target = this.board()?.targetRatios;
    if (!target) return [];
    const tol = this.board()?.deviationTolerancePercent ?? 0;
    const actual = this.actualDepartmentRatios();
    const exceeded: string[] = [];
    if (actual.a1Percent > target.a1Percent + tol) exceeded.push('A1');
    if (actual.a2Percent > target.a2Percent + tol) exceeded.push('A2');
    if (actual.a3Percent > target.a3Percent + tol) exceeded.push('A3');
    return exceeded;
  });

  readonly needsDepartmentDeviationReason = computed(
    () => this.liveExceededRatioTiers().length > 0,
  );

  readonly departmentDeviationMissing = computed(
    () =>
      this.needsDepartmentDeviationReason() && this.departmentDeviationReason().trim().length === 0,
  );

  ngOnInit(): void {
    this.evaluationService
      .periods()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (periods) => {
          this.periods.set(periods);
          const first = periods[0] ?? null;
          if (!first) return;
          this.selectedPeriodType.set(first.periodType);
          this.selectedPeriodId.set(first.id);
          this.loadBoard(first.id, null);
        },
        error: () =>
          this.errorMessage.set(this.localization.evaluations.departmentRanking.loadError),
      });
  }

  onPeriodTypeSelected(periodType: string): void {
    this.selectedPeriodType.set(periodType);
    const first = this.periods().find((p) => p.periodType === periodType);
    if (first) this.onPeriodSelected(first.id);
  }

  onPeriodValueSelected(periodId: string): void {
    if (periodId) this.onPeriodSelected(periodId);
  }

  onComparePeriodSelected(value: string): void {
    const comparePeriodId = value || null;
    const periodId = this.selectedPeriodId();
    if (!periodId) return;
    this.selectedComparePeriodId.set(comparePeriodId);
    this.loadBoard(periodId, comparePeriodId);
  }

  onCompareModeChanged(mode: ComparePeriodMode): void {
    this.compareMode.set(mode);
    const target = mode === 'SAME_LAST_YEAR' ? this.sameLastYearPeriod() : this.previousPeriod();
    const comparePeriodId = target?.id ?? null;
    const periodId = this.selectedPeriodId();
    if (!periodId) return;
    this.selectedComparePeriodId.set(comparePeriodId);
    this.loadBoard(periodId, comparePeriodId);
  }

  saveDraft(): void {
    const request = this.buildRequest();
    if (!request || this.saving()) return;
    this.saving.set(true);
    this.evaluationService
      .saveRankingBoardDraft(request)
      .pipe(
        finalize(() => this.saving.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (board) => {
          this.applyBoard(board);
          this.showToast(this.localization.evaluations.departmentRanking.draftSaved, 'success');
        },
        error: (error: { error?: { errorCode?: string; message?: string } }) =>
          this.showToast(
            calibrationRefusal(error) ?? this.localization.evaluations.departmentRanking.saveError,
            'error',
          ),
      });
  }

  bulkCalculate(): void {
    const board = this.board();
    if (!board || this.bulkCalculating() || this.isPeriodLocked() || this.isAllFinal()) return;
    this.bulkCalculating.set(true);
    this.evaluationService
      .bulkCalculateRankingBoard({
        departmentId: board.departmentId,
        periodId: board.periodId,
      })
      .pipe(
        finalize(() => this.bulkCalculating.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (res) => {
          this.showToast(
            this.i18n.translate('evaluations.departmentRanking.bulkCalculateSuccess', {
              count: res.calculatedCount,
            }),
            'success',
          );
          if (!this.isTeam()) {
            this.publishNumbers();
          } else {
            this.reloadBoard();
          }
        },
        error: () =>
          this.showToast(
            this.localization.evaluations.departmentRanking.bulkCalculateError,
            'error',
          ),
      });
  }

  publishNumbers(): void {
    const board = this.board();
    if (!board || this.publishingNumbers() || this.isPeriodLocked() || this.isAllFinal()) return;
    this.publishingNumbers.set(true);
    this.evaluationService
      .publishDepartmentNumbers({
        departmentId: board.departmentId,
        periodId: board.periodId,
      })
      .pipe(
        finalize(() => this.publishingNumbers.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (res) => {
          this.showToast(
            res.publishedCount > 0
              ? this.i18n.translate('evaluations.departmentRanking.publishNumbersSuccess', {
                  days: res.appealWindowDays,
                })
              : this.i18n.translate('evaluations.departmentRanking.publishNumbersUnchanged'),
            'success',
          );
          this.reloadBoard();
        },
        error: () =>
          this.showToast(
            this.localization.evaluations.departmentRanking.publishNumbersError,
            'error',
          ),
      });
  }

  exportExcel(): void {
    const periodId = this.selectedPeriodId();
    const departmentId = this.board()?.departmentId;
    if (!periodId || !departmentId || this.exporting()) return;
    this.exporting.set(true);
    this.evaluationService
      .exportRankingBoard(periodId, departmentId)
      .pipe(
        finalize(() => this.exporting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (blob) => saveFile(blob, `xep-hang-phong-${this.board()?.periodCode ?? 'ky'}.xlsx`),
        error: () =>
          this.showToast(this.localization.evaluations.departmentRanking.exportError, 'error'),
      });
  }

  toggleAdjusting(): void {
    if (this.adjusting()) {
      this.confirmCancelOpen.set(true);
      return;
    }
    const periodId = this.selectedPeriodId();
    const departmentId = this.board()?.departmentId;
    if (!periodId || !departmentId || this.saving()) return;
    this.saving.set(true);
    this.evaluationService
      .autoAssignRankingBoard({ departmentId, periodId })
      .pipe(
        finalize(() => this.saving.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (board) => {
          this.applyBoard(board);
          this.adjusting.set(true);
        },
        error: () =>
          this.showToast(this.localization.evaluations.departmentRanking.saveError, 'error'),
      });
  }

  closeConfirmCancel(): void {
    this.confirmCancelOpen.set(false);
  }

  onScoreOrderSelected(value: string): void {
    this.scoreOrder.set(value as ScoreOrder);
    this.compositeSort.set('none');
  }

  onCompositeSortSelected(value: string): void {
    this.compositeSort.set(value as CompositeSort);
  }

  onStatusFilterSelected(value: string): void {
    this.statusFilter.set(value);
  }

  confirmCancelAdjusting(): void {
    this.confirmCancelOpen.set(false);
    this.adjusting.set(false);
    const request = this.buildCancelRequest();
    if (!request || this.saving()) {
      this.pendingTier.set(new Map());
      this.pendingReason.set(new Map());
      return;
    }
    this.saving.set(true);
    this.evaluationService
      .saveRankingBoardDraft(request)
      .pipe(
        finalize(() => this.saving.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (board) => this.applyBoard(board),
        error: () =>
          this.showToast(this.localization.evaluations.departmentRanking.saveError, 'error'),
      });
  }

  openConfirmSend(): void {
    this.confirmSendOpen.set(true);
  }

  closeConfirmSend(): void {
    this.confirmSendOpen.set(false);
  }

  confirmSend(): void {
    const request = this.buildRequest();
    if (!request || this.sending()) return;
    if (this.staffRows().some((r) => this.isReasonMissing(r))) {
      this.confirmSendOpen.set(false);
      this.showToast(this.localization.evaluations.departmentRanking.reasonRequired, 'error');
      return;
    }
    if (this.departmentDeviationMissing()) {
      this.confirmSendOpen.set(false);
      this.showToast(
        this.localization.evaluations.departmentRanking.departmentDeviationReasonRequired,
        'error',
      );
      return;
    }
    this.sending.set(true);
    this.evaluationService
      .sendRankingBoardToDirector(request)
      .pipe(
        finalize(() => {
          this.sending.set(false);
          this.confirmSendOpen.set(false);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => {
          this.showToast(this.localization.evaluations.departmentRanking.sentToast, 'success');
          this.reloadBoard();
        },
        error: (error: { status?: number; error?: { message?: string } }) => {
          const message =
            error.error?.message ||
            (error.status === 409
              ? this.localization.evaluations.departmentRanking.sendBlocked
              : this.localization.evaluations.departmentRanking.sendError);
          this.showToast(message, 'error');
          this.reloadBoard();
        },
      });
  }

  finalTierOf(row: RankingBoardStaffRow): RankingTierCode | null {
    return this.pendingTier().get(row.employeeId) ?? row.finalTier;
  }

  reasonOf(row: RankingBoardStaffRow): string {
    return this.pendingReason().get(row.employeeId) ?? row.adjustmentReason ?? '';
  }

  isTierChanged(row: RankingBoardStaffRow): boolean {
    const final = this.finalTierOf(row);
    return final !== null && final !== row.systemTier;
  }

  isReasonMissing(row: RankingBoardStaffRow): boolean {
    return this.isTierChanged(row) && this.reasonOf(row).trim() === '';
  }

  setFinalTier(row: RankingBoardStaffRow, tier: RankingTierCode): void {
    this.pendingTier.update((map) => new Map(map).set(row.employeeId, tier));
  }

  setReason(row: RankingBoardStaffRow, reason: string): void {
    this.pendingReason.update((map) => new Map(map).set(row.employeeId, reason));
  }

  onStaffTierChange(event: { row: RankingBoardStaffRow; tier: RankingTierCode }): void {
    this.setFinalTier(event.row, event.tier);
  }

  onStaffReasonChange(event: { row: RankingBoardStaffRow; reason: string }): void {
    this.setReason(event.row, event.reason);
  }

  openEmployeeForm(row: RankingBoardStaffRow): void {
    const periodId = this.selectedPeriodId();
    if (!periodId) return;
    this.formTarget.save({ employeeId: row.employeeId, periodId });
    void this.router.navigate(['/evaluations/form']);
  }

  tierClass(tier: RankingTierCode | null): string {
    return tier ? TIER_CLASS[tier] : '';
  }

  private onPeriodSelected(periodId: string): void {
    this.selectedPeriodId.set(periodId);
    this.selectedComparePeriodId.set(null);
    this.loadBoard(periodId, null);
  }

  private loadBoard(periodId: string, comparePeriodId: string | null): void {
    this.loading.set(true);
    this.errorMessage.set(null);
    this.evaluationService
      .rankingBoard(periodId, null, comparePeriodId)
      .pipe(
        finalize(() => this.loading.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (board) => {
          this.applyBoard(board);
          this.restoreAdjusting(board);
        },
        error: () =>
          this.errorMessage.set(this.localization.evaluations.departmentRanking.loadError),
      });
  }

  private applyBoard(board: RankingBoardOverview): void {
    this.board.set(board);
    this.selectedComparePeriodId.set(board.comparePeriodId);
    this.pendingTier.set(new Map());
    this.pendingReason.set(new Map());
    this.departmentDeviationReason.set(board.departmentDeviationReason ?? '');
  }

  private restoreAdjusting(board: RankingBoardOverview): void {
    this.adjusting.set(
      board.staffRows.some(
        (row) =>
          (row.finalTier !== null && row.finalTier !== row.systemTier) || !!row.adjustmentReason,
      ),
    );
  }

  private reloadBoard(): void {
    const periodId = this.selectedPeriodId();
    if (periodId) this.loadBoard(periodId, this.selectedComparePeriodId());
  }

  private buildCancelRequest(): SaveRankingBoardRequest | null {
    const board = this.board();
    if (!board) return null;
    const adjustments = board.staffRows
      .filter(
        (row) =>
          row.systemTier !== null && (row.finalTier !== row.systemTier || !!row.adjustmentReason),
      )
      .map((row) => ({
        employeeId: row.employeeId,
        finalTier: row.systemTier as RankingTierCode,
        reason: null,
      }));
    const devReason = this.departmentDeviationReason().trim();
    return {
      departmentId: board.departmentId,
      periodId: board.periodId,
      adjustments,
      ...(devReason ? { departmentDeviationReason: devReason } : {}),
    };
  }

  private buildRequest(): SaveRankingBoardRequest | null {
    const board = this.board();
    if (!board) return null;
    const adjustments = this.staffRows().flatMap((row) => {
      const finalTier = this.finalTierOf(row);
      if (!finalTier) return [];
      return [
        {
          employeeId: row.employeeId,
          finalTier,
          reason: this.isTierChanged(row) ? this.reasonOf(row).trim() || null : null,
        },
      ];
    });
    const devReason = this.departmentDeviationReason().trim();
    return {
      departmentId: board.departmentId,
      periodId: board.periodId,
      adjustments,
      ...(devReason ? { departmentDeviationReason: devReason } : {}),
    };
  }

  private showToast(message: string, type: 'success' | 'error'): void {
    this.toastType.set(type);
    this.toastMessage.set(message);
  }
}
