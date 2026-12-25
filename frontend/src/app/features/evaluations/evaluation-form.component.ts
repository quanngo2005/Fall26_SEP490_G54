import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { finalize, Observable, Subscription } from 'rxjs';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { EvaluationFormTargetService } from '../../core/evaluation-form-target.service';
import { EvaluationService } from '../../core/evaluation.service';
import {
  DepartmentEmployeeEvaluation,
  EvaluationFormModel,
  EvaluationPeriodOption,
  SubmitEvaluationRequest,
  EvaluationKpiItem,
  FocusKpiSummary,
} from '../../core/evaluation.models';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { AppNumberPipe } from '../../shared/pipes';
import {
  MetricCardComponent,
  UiSelectComponent,
  StatusBadgeComponent,
  RiskSummaryCardComponent,
  CompareSliderComponent,
  ComparePeriodMode,
} from '../../shared/ui';
import { RankingFocusKpiCardComponent } from './department-ranking/ranking-focus-kpi-card/ranking-focus-kpi-card.component';
import { findPreviousPeriod, findSameLastYearPeriod } from '../../core/period-options';
import { serverMessage } from '../campaigns/campaign.utils';
import { saveFile } from '../performance-dashboard/performance-page';

type LoadFailure = 'offline' | 'forbidden' | 'notFound' | 'error';
type SaveMessage = { kind: 'success' | 'error'; text: string };
type PeriodTypeFilter = 'YEAR' | 'QUARTER' | 'MONTH';

const PERIOD_TYPES: readonly PeriodTypeFilter[] = ['YEAR', 'QUARTER', 'MONTH'];

const SCORE_BLOCKER_KEYS: Record<string, string> = {
  MISSING_TARGET: 'scoreBlockerMissingTarget',
  MISSING_SOURCE: 'scoreBlockerMissingSource',
  PARTIAL: 'scoreBlockerPartial',
  GROUP_NOT_APPLICABLE: 'scoreBlockerGroupNotApplicable',
  GROUP_NOT_SCORED: 'scoreBlockerGroupNotScored',
};

@Component({
  selector: 'app-evaluation-form',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    HeaderComponent,
    SidebarComponent,
    AppNumberPipe,
    UiSelectComponent,
    StatusBadgeComponent,
    MetricCardComponent,
    RiskSummaryCardComponent,
    CompareSliderComponent,
    RankingFocusKpiCardComponent,
  ],
  templateUrl: './evaluation-form.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    './evaluation-form.component.scss',
    './evaluation-form.layout.scss',
    './evaluations.layout.scss',
    '../../shared/ui/metric-cards.scss',
    '../../shared/ui/side-cards.scss',
  ],
})
export class EvaluationFormComponent extends LocalizedComponent {
  protected isVnd(unit: string | null | undefined): boolean {
    const normalized = unit?.toUpperCase();
    return normalized === 'VND' || normalized === 'VNĐ';
  }

  private readonly router = inject(Router);
  private readonly evaluationService = inject(EvaluationService);
  private readonly formTarget = inject(EvaluationFormTargetService);
  private readonly destroyRef = inject(DestroyRef);
  private formRequest?: Subscription;
  private focusKpiRequest?: Subscription;
  private rosterRequest?: Subscription;
  private periodsRequest?: Subscription;
  private exportRequest?: Subscription;
  private submitRequest?: Subscription;
  private rosterKey = '';

  readonly form = signal<EvaluationFormModel | null>(null);
  readonly focusKpiIds = signal<ReadonlySet<string>>(new Set());
  readonly focusKpis = signal<FocusKpiSummary[]>([]);
  readonly maxCommentLength = computed(() => this.form()?.formSettings.maxCommentLength ?? null);
  readonly periods = signal<EvaluationPeriodOption[]>([]);
  readonly selectedEmployeeId = signal<string | null>(null);
  readonly selectedPeriodId = signal<string | null>(null);
  readonly selectedComparePeriodId = signal<string | null>(null);
  readonly selectedPeriodType = signal<PeriodTypeFilter>('MONTH');
  readonly periodTypes = PERIOD_TYPES;
  readonly periodOptions = computed<EvaluationPeriodOption[]>(() => {
    const items = this.periods();
    const current = this.form()?.period;
    if (!current || items.some((period) => period.id === current.id)) {
      return items;
    }
    return [
      {
        id: current.id,
        code: current.code,
        name: current.name,
        startDate: current.startDate,
        endDate: current.endDate,
        periodType: current.periodType,
        status: current.status,
        isActive: current.status === 'OPEN',
      },
      ...items,
    ];
  });
  readonly filteredPeriods = computed<EvaluationPeriodOption[]>(() => {
    const type = this.selectedPeriodType();
    return this.periodOptions().filter((period) => period.periodType === type);
  });
  readonly compareMode = signal<ComparePeriodMode>('PREVIOUS');

  readonly currentPeriod = computed(() => {
    const p = this.form()?.period;
    if (!p) return null;
    return this.periodOptions().find((opt) => opt.id === p.id) ?? null;
  });

  readonly previousPeriod = computed(() =>
    findPreviousPeriod(this.currentPeriod(), this.compareOptions()),
  );

  readonly sameLastYearPeriod = computed(() =>
    findSameLastYearPeriod(this.currentPeriod(), this.periodOptions()),
  );

  readonly hasPreviousPeriod = computed(() => !!this.previousPeriod());
  readonly hasSameLastYearPeriod = computed(() => !!this.sameLastYearPeriod());

  readonly compareOptions = computed<EvaluationPeriodOption[]>(
    () => this.form()?.compareOptions ?? [],
  );
  readonly periodTypeOptions = computed(() =>
    this.periodTypes.map((type) => ({ value: type, label: this.periodTypeLabel(type) })),
  );
  readonly periodSelectOptions = computed(() =>
    this.filteredPeriods().map((p) => ({ value: p.id, label: `${p.code} · ${p.name}` })),
  );
  readonly compareSelectOptions = computed(() =>
    this.compareOptions().map((p) => ({
      value: p.id,
      label: `${this.localization.evaluationForm.periodComparePrefix}${p.name}`,
    })),
  );
  readonly loading = signal(false);
  readonly failure = signal<LoadFailure | null>(null);
  readonly saving = signal(false);
  readonly exporting = signal(false);
  readonly saveMessage = signal<SaveMessage | null>(null);

  readonly roster = signal<DepartmentEmployeeEvaluation[]>([]);
  readonly commentInput = signal('');

  readonly commentLength = computed(() => this.commentInput().length);

  readonly rosterIndex = computed(() => {
    const employeeId = this.form()?.employee.id;
    return this.roster().findIndex((row) => row.employeeId === employeeId);
  });

  readonly hasRosterNavigation = computed(() => this.rosterIndex() >= 0);

  readonly canSubmit = computed(() => !!this.form()?.canEdit && !this.saving());
  readonly completeBlocked = computed(() => this.commentInput().trim().length === 0);

  /** The comment differs from what the loaded form holds, so leaving would lose it. */
  readonly hasUnsavedChanges = computed(() => {
    const form = this.form();
    if (!form || !form.canEdit) return false;
    return this.commentInput() !== (form.currentEvaluation.comment ?? '');
  });

  readonly stateText = computed(() => {
    const text = this.localization.evaluationForm;
    if (this.loading()) return text.loading;
    switch (this.failure()) {
      case 'offline':
        return text.offline;
      case 'forbidden':
        return text.forbidden;
      case 'notFound':
        return text.notFound;
      case 'error':
        return text.loadError;
      default:
        return '';
    }
  });

  readonly charCounterText = computed(() =>
    this.i18n.translate('evaluationForm.charCounter', {
      current: this.commentLength(),
      max: this.maxCommentLength() ?? 0,
    }),
  );

  readonly navIndicatorText = computed(() =>
    this.i18n.translate('evaluationForm.navIndicator', {
      current: this.rosterIndex() + 1,
      total: this.roster().length,
    }),
  );

  readonly scorePillText = computed(() => {
    const difference = this.form()?.previousPeriod?.scoreDifference ?? null;
    if (difference === null) return null;
    const sign = difference > 0 ? '+' : difference < 0 ? '-' : '';
    return `${sign}${this.i18n.formatNumber(Math.abs(difference), 2)}`;
  });

  readonly scorePillClass = computed(() =>
    (this.form()?.previousPeriod?.scoreDifference ?? 0) < 0 ? 'pill-warning' : 'pill-success',
  );

  readonly tierPillText = computed(() => {
    const tier = this.form()?.currentEvaluation.finalTierCode;
    return tier ? this.i18n.translate('evaluationForm.proposedTier', { tier }) : null;
  });

  readonly criteriaPillText = computed(() => {
    const rate = this.form()?.criteriaSummary.achievedRatePercent ?? null;
    if (rate === null) return this.localization.evaluations.emptyValue;
    return this.i18n.translate('evaluationForm.criteriaPill', {
      percent: this.i18n.formatNumber(rate, 0),
    });
  });

  readonly criteriaValueText = computed(() => {
    const summary = this.form()?.criteriaSummary;
    if (!summary || summary.totalCount === 0) return this.localization.evaluations.emptyValue;
    return `${summary.achievedCount} / ${summary.totalCount}`;
  });

  readonly slaValueText = computed(() => {
    const rate = this.form()?.slaSummary.onTimeRatePercent ?? null;
    if (rate === null) return this.localization.evaluations.emptyValue;
    return `${this.i18n.formatNumber(rate, 1)}%`;
  });

  readonly riskCountPillText = computed(() =>
    this.i18n.translate('evaluationForm.riskCountPill', {
      count: this.form()?.riskEvents.length ?? 0,
    }),
  );

  readonly pendingPillText = computed(() =>
    this.i18n.translate('evaluationForm.attentionCount', {
      count: this.form()?.pendingSubmissionCount ?? 0,
    }),
  );

  readonly appealPillText = computed(() =>
    this.i18n.translate('evaluationForm.attentionCount', {
      count: this.form()?.openAppealCount ?? 0,
    }),
  );

  readonly quantitativeMetaText = computed(() => {
    const form = this.form();
    return form
      ? this.i18n.translate('evaluationForm.quantitativeMeta', {
          profile: form.profile.name,
          period: form.period.code,
        })
      : '';
  });

  /** Why the total is held back (P5D-04), one plain sentence per blocker. */
  readonly scoreBlockerLines = computed<string[]>(() =>
    (this.form()?.summary.blockers ?? []).map((blocker) => {
      const params = {
        group: blocker.groupName,
        kpi: blocker.kpiName ?? blocker.kpiCode ?? this.localization.evaluations.emptyValue,
        code: blocker.code,
      };
      const key = SCORE_BLOCKER_KEYS[blocker.code] ?? 'scoreBlockerOther';
      return this.i18n.translate(`evaluations.lifecycle.${key}`, params);
    }),
  );

  readonly tierText = computed(() => {
    const tier = this.form()?.currentEvaluation.finalTierCode;
    return tier
      ? this.i18n.translate('evaluationForm.proposedTier', { tier })
      : this.localization.evaluations.emptyValue;
  });

  readonly tierToneClass = computed(() => {
    const tier = this.form()?.currentEvaluation.finalTierCode;
    if (!tier) return '';
    if (tier.startsWith('A')) return 'tier-a';
    return `tier-${tier.toLowerCase()}`;
  });

  readonly criteriaToneClass = computed(() => {
    const summary = this.form()?.criteriaSummary;
    if (!summary || summary.totalCount === 0) return '';
    const rate = (summary.achievedCount * 100) / summary.totalCount;
    if (rate >= 80) return 'tone-good';
    if (rate >= 50) return 'tone-warn';
    return 'tone-bad';
  });

  readonly slaToneClass = computed(() => {
    const rate = this.form()?.slaSummary.onTimeRatePercent ?? null;
    if (rate === null) return '';
    if (rate >= 90) return 'tone-good';
    if (rate >= 70) return 'tone-warn';
    return 'tone-bad';
  });

  constructor() {
    super();
    const target = this.formTarget.read();
    if (!target) {
      this.failure.set('notFound');
      return;
    }
    this.selectedEmployeeId.set(target.employeeId);
    this.selectedPeriodId.set(target.periodId);
    this.loadPeriods();
    this.loadForm(this.evaluationService.form(target.employeeId, target.periodId));
  }

  periodTypeLabel(type: PeriodTypeFilter): string {
    const dict = this.localization.evaluationForm.periodTypes as Record<string, string>;
    return dict[type] ?? type;
  }

  /** Colour follows the configured met/near thresholds supplied by the backend. */
  scoreToneClass(score: number | null): string {
    const settings = this.form()?.formSettings;
    if (score === null || !settings) return '';
    if (score >= settings.kpiMetThresholdPercent) return 'tone-good';
    if (score >= settings.kpiNearThresholdPercent) return 'tone-warn';
    return 'tone-bad';
  }

  /** KPI points are on the 100-point scale, so the tone follows the baseline flag, not the % thresholds. */
  kpiPointsToneClass(item: { isBaselineMet?: boolean; isIncentiveEligible?: boolean }): string {
    return item.isBaselineMet ? 'tone-good' : 'tone-bad';
  }

  /** The actual-points cell turns green once the KPI reaches its incentive cap. */
  kpiCapToneClass(item: EvaluationKpiItem): string {
    return item.isIncentiveEligible ? 'tone-good' : '';
  }

  /** Actual / target in the KPI's own unit, e.g. "22 / 20 account". */
  kpiActualTarget(item: EvaluationKpiItem): string {
    const empty = this.localization.evaluations.emptyValue;
    const format = (value: number | null): string =>
      value === null
        ? empty
        : this.isVnd(item.unit)
          ? this.i18n.formatBillion(value)
          : String(value);
    const actual = format(item.actualValue);
    const target = format(item.targetValue);
    return `${actual} / ${target} ${item.unit}`.trim();
  }

  onPrev(): void {
    this.openRosterEntry(this.rosterIndex() - 1);
  }

  onNext(): void {
    this.openRosterEntry(this.rosterIndex() + 1);
  }

  onSaveDraft(): void {
    this.submit(true);
  }

  onCompleteEvaluation(): void {
    if (this.completeBlocked()) {
      this.saveMessage.set({
        kind: 'error',
        text: this.localization.evaluationForm.completeRequirements,
      });
      return;
    }
    this.submit(false);
  }

  onBackToList(): void {
    if (!this.confirmLeave()) return;
    void this.router.navigate(['/evaluations']);
  }

  onPeriodChange(periodId: string): void {
    this.switchPeriod(periodId);
  }

  onPeriodTypeChange(value: string): void {
    const nextType = value as PeriodTypeFilter;
    this.selectedPeriodType.set(nextType);
    const matching = this.periodOptions().filter((p) => p.periodType === nextType);
    const now = new Date();
    const today = [
      now.getFullYear(),
      String(now.getMonth() + 1).padStart(2, '0'),
      String(now.getDate()).padStart(2, '0'),
    ].join('-');
    const current = matching.find((p) => p.startDate <= today && today <= p.endDate);
    const targetPeriod = current ?? matching.find((p) => p.isActive) ?? matching[0];
    if (targetPeriod) {
      this.switchPeriod(targetPeriod.id);
    }
  }

  onCompareChange(value: string): void {
    const compareId = value || null;
    const employeeId = this.form()?.employee.id ?? this.selectedEmployeeId();
    const periodId = this.selectedPeriodId();
    if (!employeeId || !periodId || compareId === this.selectedComparePeriodId()) return;
    if (!this.confirmLeave()) return;
    this.exportRequest?.unsubscribe();
    this.exporting.set(false);
    this.selectedComparePeriodId.set(compareId);
    this.loadForm(this.evaluationService.form(employeeId, periodId, compareId));
  }

  onCompareModeChanged(mode: ComparePeriodMode): void {
    this.compareMode.set(mode);
    const target = mode === 'SAME_LAST_YEAR' ? this.sameLastYearPeriod() : this.previousPeriod();
    this.onCompareChange(target?.id ?? '');
  }

  onExportExcel(): void {
    const form = this.form();
    if (!form || this.exporting() || this.loading()) return;

    this.exportRequest?.unsubscribe();
    this.exporting.set(true);
    this.saveMessage.set(null);
    this.exportRequest = this.evaluationService
      .exportEvaluationForm(form.employee.id, form.period.id, this.selectedComparePeriodId())
      .pipe(
        finalize(() => this.exporting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (blob) => {
          saveFile(
            blob,
            `danh-gia-nhan-vien-${this.safeFilePart(form.employee.employeeCode)}-${this.safeFilePart(form.period.code)}.xlsx`,
          );
        },
        error: () => {
          this.saveMessage.set({
            kind: 'error',
            text: this.localization.evaluationForm.exportError,
          });
        },
      });
  }

  private safeFilePart(value: string): string {
    return value.replace(/[\\/:*?"<>|]+/g, '-');
  }

  private switchPeriod(nextPeriodId: string | null): boolean {
    const employeeId = this.form()?.employee.id ?? this.selectedEmployeeId();
    if (!nextPeriodId || !employeeId || nextPeriodId === this.selectedPeriodId()) return false;
    if (!this.confirmLeave()) return false;
    this.exportRequest?.unsubscribe();
    this.exporting.set(false);
    this.selectedPeriodId.set(nextPeriodId);
    this.selectedComparePeriodId.set(null);
    this.formTarget.save({ employeeId, periodId: nextPeriodId });
    this.loadForm(this.evaluationService.form(employeeId, nextPeriodId));
    return true;
  }

  /** True when there is nothing to lose or the reviewer agrees to discard the unsaved input. */
  private confirmLeave(): boolean {
    return !this.hasUnsavedChanges() || confirm(this.localization.evaluationForm.confirmDiscard);
  }

  private openRosterEntry(index: number): void {
    const target = this.roster()[index];
    const periodId = this.selectedPeriodId() ?? this.form()?.period.id;
    if (!target || !periodId) return;
    if (!this.confirmLeave()) return;
    // The address stays the same, so the next employee is loaded here instead of by navigating.
    this.exportRequest?.unsubscribe();
    this.exporting.set(false);
    this.selectedEmployeeId.set(target.employeeId);
    this.formTarget.save({ employeeId: target.employeeId, periodId });
    this.loadForm(this.evaluationService.form(target.employeeId, periodId));
  }

  private loadPeriods(): void {
    this.periodsRequest?.unsubscribe();
    this.periodsRequest = this.evaluationService
      .periods()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (items) => this.periods.set(items.filter((period) => period.periodType !== 'DAY')),
        error: () => this.periods.set([]),
      });
  }

  private loadForm(request: Observable<EvaluationFormModel>, keepMessage = false): void {
    this.formRequest?.unsubscribe();
    this.loading.set(true);
    this.failure.set(null);
    if (!keepMessage) this.saveMessage.set(null);
    this.formRequest = request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (form) => {
        this.form.set(form);
        this.selectedEmployeeId.set(form.employee.id);
        this.selectedPeriodId.set(form.period.id);
        this.selectedComparePeriodId.set(form.comparePeriod?.id ?? null);
        this.selectedPeriodType.set(form.period.periodType as PeriodTypeFilter);
        this.commentInput.set(form.currentEvaluation.comment ?? '');
        this.loading.set(false);
        this.loadRoster(form);
        this.loadFocusKpis(form.period.id);
      },
      error: (error: unknown) => {
        const status = error instanceof HttpErrorResponse ? error.status : null;
        this.form.set(null);
        this.failure.set(
          status === 0
            ? 'offline'
            : status === 403
              ? 'forbidden'
              : status === 404
                ? 'notFound'
                : 'error',
        );
        this.loading.set(false);
      },
    });
  }

  private loadFocusKpis(periodId: string): void {
    this.focusKpiRequest?.unsubscribe();
    this.focusKpiRequest = this.evaluationService
      .getPeriodFocusKpis(periodId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.focusKpis.set(result.focusKpis);
          this.focusKpiIds.set(new Set(result.focusKpis.map((kpi) => kpi.id)));
        },
        error: () => {
          this.focusKpis.set([]);
          this.focusKpiIds.set(new Set());
        },
      });
  }

  isFocusKpi(item: EvaluationKpiItem): boolean {
    return this.focusKpiIds().has(item.kpiDefinitionId);
  }

  /** Capped KPIs show the points they kept; the points before the cap appear on hover. */
  kpiCapTitle(item: EvaluationKpiItem): string | null {
    if (!item.isIncentiveEligible || item.weightedActualPoints == null) return null;
    return `${this.localization.evaluationForm.capTooltipPrefix} ${item.weightedActualPoints.toFixed(2)}`;
  }

  /** Score change against the compared period; null when there is nothing to compare. */
  scoreDelta(item: EvaluationKpiItem): { value: number; text: string } | null {
    if (item.componentScore === null || item.previousComponentScore == null) return null;
    const value = item.componentScore - item.previousComponentScore;
    const sign = value > 0 ? '▲ +' : value < 0 ? '▼ -' : '';
    const text = `${sign}${this.i18n.formatNumber(Math.abs(value), 2)}`;
    return { value, text };
  }

  cappedActualPoints(item: EvaluationKpiItem): number | null {
    if (item.weightedActualPoints == null) return null;
    if (!item.isIncentiveEligible || item.capPoints == null) return item.weightedActualPoints;
    return Math.min(item.weightedActualPoints, item.capPoints);
  }

  /**
   * Previous/Next walk the same roster as the evaluation list: the caller's own department and everything beneath it.
   * No departmentId is sent, so the backend defaults to the caller's department; the roster stays empty when the
   * caller may not read it.
   */
  private loadRoster(form: EvaluationFormModel): void {
    const key = form.period.id;
    if (key === this.rosterKey) return;
    this.rosterKey = key;
    this.rosterRequest?.unsubscribe();
    this.roster.set([]);
    this.rosterRequest = this.evaluationService
      .departmentEmployees(form.period.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (rows) => this.roster.set(rows),
        error: () => this.roster.set([]),
      });
  }

  private submit(isDraft: boolean): void {
    const form = this.form();
    if (!form || !this.canSubmit()) return;

    const request: SubmitEvaluationRequest = {
      employeeId: form.employee.id,
      periodId: form.period.id,
      comment: this.commentInput().trim() || null,
      coachingPlan: form.currentEvaluation.coachingPlan,
      coachingRequired: form.currentEvaluation.coachingRequired,
      isDraft,
    };

    this.submitRequest?.unsubscribe();
    this.saving.set(true);
    this.saveMessage.set(null);
    this.submitRequest = this.evaluationService
      .submit(request)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.saveMessage.set({
            kind: 'success',
            text: isDraft
              ? this.localization.evaluationForm.saveDraftSuccess
              : this.localization.evaluationForm.completeSuccess,
          });
          this.loadForm(
            this.evaluationService.form(
              form.employee.id,
              form.period.id,
              this.selectedComparePeriodId(),
            ),
            true,
          );
        },
        error: (error: unknown) => {
          this.saving.set(false);
          this.saveMessage.set({ kind: 'error', text: this.saveErrorText(error) });
        },
      });
  }

  private saveErrorText(error: unknown): string {
    const text = this.localization.evaluationForm;
    const status = error instanceof HttpErrorResponse ? error.status : null;
    switch (status) {
      case 0:
        return text.offline;
      case 400:
        return serverMessage(error) ?? text.saveError;
      case 403:
        return text.saveForbidden;
      case 409:
        return text.saveConflict;
      default:
        return text.saveError;
    }
  }
}
