import { Component, computed, DestroyRef, inject, input, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { catchError, finalize, forkJoin, of, Subject, switchMap } from 'rxjs';
import { CampaignListOverview, CampaignSummary } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import {
  DepartmentOverview,
  DepartmentYearlyTrend,
  PerformanceCompareMode,
} from '../../core/department.models';
import { DepartmentService } from '../../core/department.service';
import { EvaluationFormTargetService } from '../../core/evaluation-form-target.service';
import {
  DepartmentEvaluationDashboard,
  DepartmentEvaluationKpiGroup,
  DepartmentEvaluationSelectOption,
  DepartmentEvaluationStaffRow,
  EvaluationPeriodOption,
  FocusKpiSummary,
  RankingBoardOverview,
} from '../../core/evaluation.models';
import { EvaluationService } from '../../core/evaluation.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { findPreviousPeriod, findSameLastYearPeriod } from '../../core/period-options';
import { RouteStateService } from '../../core/route-state.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { ActionIconComponent } from '../../shared/ui';
import { PerfBranchLineChartComponent } from '../performance-dashboard/performance-branch-line-chart.component';
import { PerfCampaignFunnelComponent } from '../performance-dashboard/performance-campaign-funnel.component';
import { PerfCampaignPaceComponent } from '../performance-dashboard/performance-campaign-pace.component';
import { PerfConversionDonutComponent } from '../performance-dashboard/performance-conversion-donut.component';
import {
  formatSigned,
  formatValue,
  NOT_AVAILABLE,
  toneOf,
} from '../performance-dashboard/performance-display';
import {
  PerfFilterDropdownComponent,
  PerfFilterOption,
} from '../performance-dashboard/performance-filter-dropdown.component';
import { PerfFocusKpiCardComponent } from '../performance-dashboard/performance-focus-kpi-card.component';
import {
  KpiEmployeeContribution,
  PerfKpiDrilldownDrawerComponent,
} from '../performance-dashboard/performance-kpi-drilldown-drawer.component';
import {
  DeptRiskSummary,
  PerfKpiGroup,
  PerfKpiGroupTableComponent,
  PerfKpiRow,
} from '../performance-dashboard/performance-kpi-group-table.component';
import { PerfMetricCardComponent } from '../performance-dashboard/performance-metric-card.component';
import { saveFile } from '../performance-dashboard/performance-page';
import { PerfPeriodFilterComponent } from '../performance-dashboard/performance-period-filter.component';
import {
  PerfStaffRow,
  PerfStaffTableComponent,
  StaffBonusKpiDetail,
  StaffFocusKpiDetail,
} from '../performance-dashboard/performance-staff-table.component';
import {
  PerfTierDonutComponent,
  TierDistributionSlice,
} from '../performance-dashboard/performance-tier-donut.component';

export type PeriodTypeFilter = 'YEAR' | 'QUARTER' | 'MONTH';

const ALLOWED_PERIOD_TYPES: readonly PeriodTypeFilter[] = ['YEAR', 'QUARTER', 'MONTH'];
const CAMPAIGN_LIST_PAGE_SIZE = 100;

function roundKpi(value: number): number {
  return Math.round(value * 100) / 100;
}

function sumScores(scores: (number | null | undefined)[]): number | null {
  const valid = scores.filter((s): s is number => s != null);
  if (valid.length === 0) return null;
  return roundKpi(valid.reduce((acc, s) => acc + s, 0));
}

/**
 * Redesigned Department Performance dashboard (`/evaluations` for DM, `/branch-performance/evaluations` for BM)
 * matching `Screen Design/Department Performance Screen/department-performance-{main,variation01..04,messages}.svg`.
 *
 * Uses live APIs:
 * - `EvaluationService.departmentDashboard` / `branchDashboard` (primary source)
 * - `EvaluationService.rankingBoard` (optional enrichment for Focus KPIs, Bonus counts, Risk events, KPI drilldown)
 * - `DepartmentService.overview` (optional enrichment for Regular vs Campaign split per KPI)
 * - `CampaignService.list` (independent section with local error + retry)
 */
@Component({
  selector: 'app-evaluations',
  standalone: true,
  imports: [
    HeaderComponent,
    SidebarComponent,
    ActionIconComponent,
    PerfPeriodFilterComponent,
    PerfFilterDropdownComponent,
    PerfMetricCardComponent,
    PerfKpiGroupTableComponent,
    PerfBranchLineChartComponent,
    PerfFocusKpiCardComponent,
    PerfCampaignPaceComponent,
    PerfCampaignFunnelComponent,
    PerfStaffTableComponent,
    PerfConversionDonutComponent,
    PerfTierDonutComponent,
    PerfKpiDrilldownDrawerComponent,
  ],
  templateUrl: './evaluations.component.html',
  styleUrls: ['./evaluations.component.scss'],
})
export class EvaluationsComponent extends LocalizedComponent implements OnInit {
  protected readonly evaluationService = inject(EvaluationService);
  private readonly departmentService = inject(DepartmentService);
  private readonly campaignService = inject(CampaignService);
  protected readonly formTarget = inject(EvaluationFormTargetService);
  protected readonly router = inject(Router);
  protected readonly route = inject(ActivatedRoute);
  private readonly routeState = inject(RouteStateService);
  protected readonly destroyRef = inject(DestroyRef);

  private readonly enrichmentTrigger = new Subject<{
    departmentId: string;
    periodId: string;
    comparePeriodId: string | null;
    compareMode: PerformanceCompareMode;
  }>();

  readonly isBranchMode = input<boolean>(false);

  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly exporting = signal(false);
  readonly exportFailed = signal(false);
  readonly dashboard = signal<DepartmentEvaluationDashboard | null>(null);
  readonly rankingBoard = signal<RankingBoardOverview | null>(null);
  readonly deptOverview = signal<DepartmentOverview | null>(null);
  readonly campaigns = signal<CampaignListOverview | null>(null);
  readonly campaignsFailed = signal(false);

  readonly selectedDepartmentId = signal<string | null>(null);
  readonly selectedPeriodId = signal<string | null>(null);
  readonly selectedComparePeriodId = signal<string | null>(null);
  readonly compareMode = signal<PerformanceCompareMode>('PREVIOUS');
  readonly selectedKpi = signal<PerfKpiRow | null>(null);

  readonly isTeam = computed(() => this.dashboard()?.department?.isTeam ?? false);

  readonly departmentName = computed(
    () =>
      this.dashboard()?.department.name ?? this.localization.evaluations.dashboard.breadcrumbDept,
  );

  readonly availableDepartments = computed<DepartmentEvaluationSelectOption[]>(
    () => this.dashboard()?.availableDepartments ?? [],
  );

  readonly departmentFilterOptions = computed<PerfFilterOption[]>(() =>
    this.availableDepartments().map((d) => ({
      value: d.id,
      label: `${d.code} · ${d.name}`,
      shortLabel: d.name,
    })),
  );

  readonly currentPeriod = computed<EvaluationPeriodOption | null>(
    () => this.dashboard()?.period ?? null,
  );

  readonly comparePeriod = computed<EvaluationPeriodOption | null>(
    () => this.dashboard()?.comparePeriod ?? null,
  );

  readonly availablePeriods = computed<EvaluationPeriodOption[]>(() =>
    (this.dashboard()?.availablePeriods ?? []).filter((p) =>
      ALLOWED_PERIOD_TYPES.includes(p.periodType as PeriodTypeFilter),
    ),
  );

  readonly compareOptions = computed<EvaluationPeriodOption[]>(() => {
    const currentType = this.currentPeriod()?.periodType ?? 'MONTH';
    return (this.dashboard()?.compareOptions ?? []).filter((p) => p.periodType === currentType);
  });

  readonly previousPeriod = computed(() =>
    findPreviousPeriod(this.currentPeriod(), this.compareOptions()),
  );

  readonly sameLastYearPeriod = computed(() =>
    findSameLastYearPeriod(this.currentPeriod(), this.availablePeriods()),
  );

  readonly hasPreviousPeriod = computed(() => !!this.previousPeriod());
  readonly hasSameLastYearPeriod = computed(() => !!this.sameLastYearPeriod());

  readonly activePeriodIndex = computed<number | null>(() => {
    const p = this.currentPeriod();
    if (!p) return null;
    if (p.periodType === 'QUARTER') {
      const m = /-Q(\d)$/.exec(p.code);
      return m ? Number(m[1]) : Math.floor((Number(p.startDate.slice(5, 7)) - 1) / 3) + 1;
    }
    if (p.periodType === 'MONTH') {
      const m = /-M?0?(\d{1,2})$/.exec(p.code);
      return m ? Number(m[1]) : Number(p.startDate.slice(5, 7));
    }
    return null;
  });

  readonly focusKpis = computed<FocusKpiSummary[]>(() => this.dashboard()?.focusKpis ?? []);
  readonly focusKpiIds = computed<ReadonlySet<string>>(
    () => new Set(this.focusKpis().map((k) => k.id)),
  );

  readonly yearlyTrend = computed<DepartmentYearlyTrend | null>(
    () => this.dashboard()?.performance.yearlyTrend ?? null,
  );

  readonly kpiGroups = computed<DepartmentEvaluationKpiGroup[]>(
    () => this.dashboard()?.performance.kpiGroups ?? [],
  );

  readonly allKpis = computed(() => this.kpiGroups().flatMap((g) => g.kpis));
  readonly metCount = computed(
    () => this.allKpis().filter((k) => (k.achievementPercent ?? 0) >= 100).length,
  );
  readonly totalKpiCount = computed(() => this.allKpis().length);

  readonly totalScore = computed(() => sumScores(this.allKpis().map((k) => k.score)));
  readonly previousTotalScore = computed(() =>
    sumScores(this.allKpis().map((k) => k.previousScore)),
  );
  readonly totalScoreChange = computed(() => {
    const cur = this.totalScore();
    const prev = this.previousTotalScore();
    return cur === null || prev === null ? null : roundKpi(cur - prev);
  });

  readonly departmentScore = computed<number | null>(
    () => this.dashboard()?.performance.average ?? null,
  );
  readonly departmentScoreDelta = computed<number | null>(
    () => this.dashboard()?.performance.changeFromPrevious ?? null,
  );
  readonly totalStaffCount = computed(() => this.dashboard()?.performance.totalEmployeeCount ?? 0);

  /** Maps `kpiDefinitionId` -> `campaignActualValue` from `DepartmentService.overview` when available. */
  private readonly campaignActualByKpiId = computed<ReadonlyMap<string, number | null>>(() => {
    const map = new Map<string, number | null>();
    for (const g of this.deptOverview()?.performance.kpiGroups ?? []) {
      for (const k of g.kpis) {
        map.set(k.kpiDefinitionId, k.campaignActualValue);
      }
    }
    return map;
  });

  readonly perfKpiGroups = computed<PerfKpiGroup[]>(() => {
    const campMap = this.campaignActualByKpiId();
    return this.kpiGroups().map((g) => {
      const groupScore = sumScores(g.kpis.map((k) => k.score));
      const prevGroupScore = sumScores(g.kpis.map((k) => k.previousScore));
      const groupDelta =
        groupScore != null && prevGroupScore != null ? roundKpi(groupScore - prevGroupScore) : null;
      return {
        name: g.name,
        displayOrder: g.displayOrder,
        weightPercent: g.weightPercent,
        score: groupScore ?? g.averageScore,
        scoreDelta: groupDelta,
        kpis: g.kpis.map<PerfKpiRow>((k) => ({
          kpiDefinitionId: k.kpiDefinitionId,
          code: k.code,
          name: k.name,
          unit: k.unit,
          direction: k.direction,
          targetValue: k.targetValue,
          actualValue: k.actualValue,
          campaignActualValue: campMap.get(k.kpiDefinitionId) ?? null,
          achievementPercent: k.achievementPercent,
          previousAchievementPercent: k.previousAchievementPercent,
          achievementChange: k.changeFromPreviousPercent,
          weight: k.weight,
          score: k.score ?? null,
          previousScore: k.previousScore ?? null,
        })),
      };
    });
  });

  readonly focusKpiRows = computed<PerfKpiRow[]>(() => {
    const ids = this.focusKpiIds();
    return this.perfKpiGroups()
      .flatMap((g) => g.kpis)
      .filter((k) => ids.has(k.kpiDefinitionId));
  });

  readonly deptRiskSummary = computed<DeptRiskSummary | null>(() => {
    const board = this.rankingBoard();
    if (!board) return null;
    const chips: { employeeCode: string; count: number }[] = [];
    let totalEvents = 0;
    let totalPenalty = 0;
    for (const row of board.staffRows) {
      const count = row.riskEvents?.length ?? row.riskEventCount?.value ?? 0;
      if (count > 0) {
        chips.push({ employeeCode: row.employeeCode, count });
        totalEvents += count;
      }
      const penalty = row.riskPenalty?.value ?? 0;
      if (penalty > 0) totalPenalty += penalty;
    }
    return {
      totalEvents,
      totalPenalty: roundKpi(totalPenalty),
      chips,
    };
  });

  readonly campaignItems = computed<CampaignSummary[]>(
    () => this.campaigns()?.campaigns?.items ?? [],
  );

  readonly campaignTotals = computed(() => {
    const list = this.campaignItems();
    const handled = list.reduce((s, c) => s + (c.customerHandled || 0), 0);
    const closed = list.reduce((s, c) => s + (c.customerClosed || 0), 0);
    return {
      handled,
      closed,
      rate: handled > 0 ? (closed / handled) * 100 : null,
    };
  });

  readonly conversionCardDisplay = computed(() => {
    if (this.campaignsFailed()) return NOT_AVAILABLE;
    const rate = this.campaignTotals().rate;
    return rate == null ? NOT_AVAILABLE : `${formatValue(this.i18n.currentLanguage(), rate, 1)}%`;
  });

  readonly groupColumnNames = computed<string[]>(
    () => this.dashboard()?.profileGroups.map((g) => g.name) ?? [],
  );

  readonly staff = computed<DepartmentEvaluationStaffRow[]>(
    () => this.dashboard()?.staffRows ?? [],
  );

  readonly perfStaffRows = computed<PerfStaffRow[]>(() => {
    const boardByEmp = new Map(
      (this.rankingBoard()?.staffRows ?? []).map((r) => [r.employeeId, r]),
    );
    return this.staff().map<PerfStaffRow>((row) => {
      const rb = boardByEmp.get(row.employeeId);
      const groupScores: Record<string, number | null> = {};
      let weakestName: string | null = null;
      let weakestVal = Number.POSITIVE_INFINITY;
      for (const g of row.groupScores) {
        groupScores[g.groupName] = g.score;
        if (g.score != null && g.score < weakestVal) {
          weakestVal = g.score;
          weakestName = g.groupName;
        }
      }

      const focusDetails: StaffFocusKpiDetail[] | undefined = rb?.focusKpiDetails?.map((f) => ({
        kpiName: f.kpiName,
        actualValue: f.actualValue,
        targetValue: f.targetValue,
        unit: f.unit,
        isAchieved: f.isAchieved,
      }));

      const bonusDetails: StaffBonusKpiDetail[] | undefined = rb?.criteria
        ?.filter((c) => c.isIncentiveEligible)
        .map((c) => ({
          kpiName: c.kpiName,
          actualValue: c.actualValue,
          targetValue: c.targetValue,
          unit: c.unit,
          achievementPercent:
            c.actualValue != null && c.targetValue > 0
              ? (c.actualValue / c.targetValue) * 100
              : null,
        }));

      return {
        employeeId: row.employeeId,
        employeeCode: row.employeeCode,
        fullName: row.fullName,
        groupScores,
        weakestGroupName: weakestName,
        focusMet: rb?.focusKpisMet ?? null,
        focusTotal: rb?.focusKpisTotal ?? null,
        focusDetails,
        bonusCount: rb?.incentiveKpiCount ?? (bonusDetails ? bonusDetails.length : null),
        bonusDetails,
        riskPenalty: rb?.riskPenalty?.value ?? null,
        riskEvents: rb?.riskEvents?.map((e) => ({
          code: e.code,
          description: e.description,
        })),
        totalScore: row.totalScore,
        scoreDelta: row.scoreDelta,
        tierCode: row.tierCode,
        canOpenForm: row.canOpenForm,
      };
    });
  });

  readonly tierSlices = computed<TierDistributionSlice[]>(() =>
    (this.dashboard()?.tierDistribution.tiers ?? []).map((t) => ({
      tierCode: t.tierCode,
      count: t.count,
      percent: t.percent,
    })),
  );

  readonly selectedKpiContributions = computed<KpiEmployeeContribution[]>(() => {
    const kpi = this.selectedKpi();
    const board = this.rankingBoard();
    if (!kpi || !board) return [];
    const matched = board.staffRows
      .map((row) => {
        const crit = row.criteria.find((c) => c.kpiName === kpi.name);
        if (!crit) return null;
        return {
          employeeId: row.employeeId,
          employeeCode: row.employeeCode,
          fullName: row.fullName,
          actualValue: crit.actualValue,
        };
      })
      .filter((item): item is NonNullable<typeof item> => item !== null);
    const sumActual = matched.reduce((s, r) => s + Math.max(0, r.actualValue ?? 0), 0);
    return matched.map((r) => ({
      employeeId: r.employeeId,
      employeeCode: r.employeeCode,
      fullName: r.fullName,
      regularValue: r.actualValue,
      campaignValue: null,
      actualValue: r.actualValue,
      sharePercent:
        r.actualValue != null && sumActual > 0
          ? (Math.max(0, r.actualValue) / sumActual) * 100
          : null,
    }));
  });

  constructor() {
    super();
    this.enrichmentTrigger
      .pipe(
        switchMap(({ departmentId, periodId, comparePeriodId, compareMode }) =>
          forkJoin({
            board: this.evaluationService
              .rankingBoard(periodId, departmentId, comparePeriodId)
              .pipe(catchError(() => of(null))),
            overview: this.departmentService
              .overview(departmentId, periodId, compareMode)
              .pipe(catchError(() => of(null))),
          }),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ board, overview }) => {
        this.rankingBoard.set(board);
        this.deptOverview.set(overview);
      });
  }

  ngOnInit(): void {
    const q = this.route.snapshot.queryParamMap;
    const initialDeptId =
      this.routeState.value('departmentId') ?? q.get('departmentId') ?? q.get('department');
    if (initialDeptId) {
      this.selectedDepartmentId.set(initialDeptId);
    }
    this.loadDashboard(null, null, initialDeptId);
    this.loadCampaigns();
  }

  loadDashboard(
    periodId?: string | null,
    comparePeriodId?: string | null,
    departmentId?: string | null,
  ): void {
    this.loading.set(true);
    this.error.set(null);
    const deptToLoad = departmentId !== undefined ? departmentId : this.selectedDepartmentId();
    const req$ = this.isBranchMode()
      ? this.evaluationService.branchDashboard(periodId, comparePeriodId, deptToLoad)
      : this.evaluationService.departmentDashboard(periodId, comparePeriodId);

    req$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (data) => {
        this.dashboard.set(data);
        this.selectedDepartmentId.set(data.department.id);
        this.selectedPeriodId.set(data.period?.id ?? null);
        this.selectedComparePeriodId.set(data.comparePeriod?.id ?? null);
        this.loading.set(false);
        if (data.period?.id) {
          this.enrichmentTrigger.next({
            departmentId: data.department.id,
            periodId: data.period.id,
            comparePeriodId: data.comparePeriod?.id ?? null,
            compareMode: this.compareMode(),
          });
        }
      },
      error: () => {
        this.error.set(this.localization.evaluations.dashboard.loadError);
        this.loading.set(false);
      },
    });
  }

  loadCampaigns(): void {
    this.campaignsFailed.set(false);
    this.campaignService
      .list({ page: 1, pageSize: CAMPAIGN_LIST_PAGE_SIZE })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => this.campaigns.set(result),
        error: () => this.campaignsFailed.set(true),
      });
  }

  onDepartmentSelected(value: string): void {
    const deptId = value || null;
    if (deptId === this.selectedDepartmentId()) return;
    this.selectedDepartmentId.set(deptId);
    this.selectedKpi.set(null);
    this.loadDashboard(this.selectedPeriodId(), this.selectedComparePeriodId(), deptId);
  }

  onPeriodValueSelected(value: string): void {
    const periodId = value || null;
    if (periodId === this.selectedPeriodId()) return;
    this.selectedPeriodId.set(periodId);
    this.selectedComparePeriodId.set(null);
    this.selectedKpi.set(null);
    this.loadDashboard(periodId, null, this.selectedDepartmentId());
  }

  onCompareModeChanged(mode: PerformanceCompareMode): void {
    this.compareMode.set(mode);
    const targetPeriod =
      mode === 'SAME_LAST_YEAR' ? this.sameLastYearPeriod() : this.previousPeriod();
    const compareId = targetPeriod?.id ?? null;
    this.selectedComparePeriodId.set(compareId);
    this.loadDashboard(this.selectedPeriodId(), compareId, this.selectedDepartmentId());
  }

  openDepartmentRanking(): void {
    if (this.isBranchMode()) {
      const periodId = this.selectedPeriodId();
      void this.router.navigate(
        ['/branch-performance/evaluations/approval'],
        periodId ? { state: { periodId } } : undefined,
      );
    } else {
      void this.router.navigate(['/evaluations/department-ranking']);
    }
  }

  exportExcel(): void {
    const data = this.dashboard();
    if (!data || this.exporting()) return;
    this.exporting.set(true);
    this.exportFailed.set(false);
    const export$ = this.isBranchMode()
      ? this.evaluationService.exportBranchDashboard(
          this.selectedPeriodId(),
          this.selectedComparePeriodId(),
          this.selectedDepartmentId(),
        )
      : this.evaluationService.exportDepartmentDashboard(
          this.selectedPeriodId(),
          this.selectedComparePeriodId(),
        );

    export$
      .pipe(
        finalize(() => this.exporting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (blob) =>
          saveFile(
            blob,
            `danh-gia-phong-${data.department.code}-${data.period?.code ?? 'na'}.xlsx`,
          ),
        error: () => this.exportFailed.set(true),
      });
  }

  openKpiDrawer(kpi: PerfKpiRow): void {
    this.selectedKpi.set(kpi);
  }

  onStaffRowSelected(row: PerfStaffRow): void {
    const match = this.staff().find((s) => s.employeeId === row.employeeId);
    if (match) {
      this.openStaffForm(match);
    }
  }

  openStaffForm(row: DepartmentEvaluationStaffRow): void {
    const periodId = this.currentPeriod()?.id;
    if (!periodId) return;
    this.formTarget.save({ employeeId: row.employeeId, periodId });
    void this.router.navigate(['/evaluations/form']);
  }

  scrollTo(id: string): void {
    document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  protected deptScoreDisplay(): string {
    const val = this.totalScore() ?? this.departmentScore();
    return formatValue(this.i18n.currentLanguage(), val, 2);
  }

  protected deptScoreDeltaPill(): string | null {
    if (!this.comparePeriod()) return null;
    const delta = this.totalScore() != null ? this.totalScoreChange() : this.departmentScoreDelta();
    return delta == null ? null : formatSigned(this.i18n.currentLanguage(), delta, 2);
  }

  protected deptScoreTone() {
    const delta = this.totalScore() != null ? this.totalScoreChange() : this.departmentScoreDelta();
    return toneOf(delta);
  }

  protected avgStaffDisplay(): string {
    return formatValue(this.i18n.currentLanguage(), this.departmentScore(), 1);
  }

  protected ratio(part: number, whole: number): string {
    return whole <= 0 ? NOT_AVAILABLE : `${part} / ${whole}`;
  }
}
