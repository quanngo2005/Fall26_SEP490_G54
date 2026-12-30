import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { catchError, EMPTY, finalize, forkJoin, of, Subject, switchMap } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { canViewBranchEvaluations } from '../../core/branch-evaluation.guard';
import { CampaignListOverview } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import {
  DepartmentOverview,
  DepartmentSummary,
  PerformanceCompareMode,
} from '../../core/department.models';
import { DepartmentService } from '../../core/department.service';
import { EvaluationService } from '../../core/evaluation.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { ActionIconComponent } from '../../shared/ui';
import { PerfBranchLineChartComponent } from '../performance-dashboard/performance-branch-line-chart.component';
import { PerfCampaignPaceComponent } from '../performance-dashboard/performance-campaign-pace.component';
import { PerfChildUnitsComponent } from '../performance-dashboard/performance-child-units.component';
import {
  formatSigned,
  formatValue,
  NOT_AVAILABLE,
  toneOf,
} from '../performance-dashboard/performance-display';
import {
  PerfKpiGroup,
  PerfKpiGroupTableComponent,
} from '../performance-dashboard/performance-kpi-group-table.component';
import { PerfMetricCardComponent } from '../performance-dashboard/performance-metric-card.component';
import { kpiOnPlan, saveFile } from '../performance-dashboard/performance-page';
import { PerfPeriodFilterComponent } from '../performance-dashboard/performance-period-filter.component';

const CAMPAIGN_LIST_PAGE_SIZE = 100;

/**
 * Redesigned SCR-PRF-03 Branch Performance dashboard matching
 * `Screen Design/Branch Performance Screen/branch-performance-{main,variation01..03,messages}.svg`.
 * Every figure comes from live APIs (`GET /departments/{id}/overview`, `GET /campaigns`,
 * `GET /evaluation-periods/{id}/focus-kpis`); never substitutes sample data on failure.
 */
@Component({
  selector: 'app-branch-performance',
  imports: [
    HeaderComponent,
    SidebarComponent,
    ActionIconComponent,
    PerfPeriodFilterComponent,
    PerfMetricCardComponent,
    PerfChildUnitsComponent,
    PerfBranchLineChartComponent,
    PerfCampaignPaceComponent,
    PerfKpiGroupTableComponent,
  ],
  templateUrl: './branch-performance.component.html',
  styleUrls: ['./branch-performance.component.scss'],
})
export class BranchPerformanceComponent extends LocalizedComponent {
  private readonly departments = inject(DepartmentService);
  private readonly auth = inject(AuthService);
  private readonly campaignApi = inject(CampaignService);
  private readonly evaluationApi = inject(EvaluationService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reload = new Subject<void>();

  protected readonly canOpenBranchRanking = computed(() =>
    canViewBranchEvaluations(this.auth.currentUser()?.permissions),
  );
  protected readonly branches = signal<DepartmentSummary[]>([]);
  protected readonly overview = signal<DepartmentOverview | null>(null);
  protected readonly focusKpiIds = signal<ReadonlySet<string>>(new Set());
  protected readonly campaigns = signal<CampaignListOverview | null>(null);
  protected readonly campaignsFailed = signal(false);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly exporting = signal(false);
  protected readonly exportFailed = signal(false);

  protected branchId = '';
  protected periodId = '';
  protected compare: PerformanceCompareMode = 'PREVIOUS';

  protected readonly compareName = computed(() => this.overview()?.comparePeriod?.name ?? null);
  protected readonly kpiCount = computed(() => kpiOnPlan(this.overview()));

  protected readonly activePeriodIndex = computed<number | null>(() => {
    const p = this.overview()?.period;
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

  protected readonly kpiGroups = computed<PerfKpiGroup[]>(() =>
    (this.overview()?.performance.kpiGroups ?? []).map((g) => ({
      name: g.name,
      displayOrder: g.displayOrder,
      weights: g.weights,
      kpis: g.kpis,
    })),
  );

  protected readonly campaignCountDisplay = computed(() => {
    const list = this.campaigns();
    if (!list || this.campaignsFailed()) return NOT_AVAILABLE;
    return String(list.campaigns.totalCount);
  });

  constructor() {
    super();
    this.reload
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.failed.set(false);
          return this.departments
            .overview(this.branchId, this.periodId || undefined, this.compare)
            .pipe(
              switchMap((overview) => {
                const pid = overview.period?.id;
                const focus$ = pid
                  ? this.evaluationApi.getPeriodFocusKpis(pid).pipe(catchError(() => of(null)))
                  : of(null);
                return forkJoin({ overview: of(overview), focus: focus$ });
              }),
              catchError(() => {
                this.failed.set(true);
                return EMPTY;
              }),
              finalize(() => this.loading.set(false)),
            );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ overview, focus }) => {
        this.overview.set(overview);
        this.periodId = overview.period?.id ?? '';
        this.focusKpiIds.set(new Set((focus?.focusKpis ?? []).map((k) => k.id)));
      });
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.failed.set(false);
    this.departments
      .list({ levelType: 'BRANCH', pageSize: 100 })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (list) => {
          this.branches.set(list.items);
          this.branchId = list.items[0]?.id ?? '';
          if (this.branchId) {
            this.refresh();
            this.loadCampaigns();
          } else {
            this.loading.set(false);
          }
        },
        error: () => {
          this.failed.set(true);
          this.loading.set(false);
        },
      });
  }

  protected refresh(): void {
    this.reload.next();
  }

  protected onPeriodChange(id: string): void {
    if (this.periodId === id) return;
    this.periodId = id;
    this.refresh();
  }

  protected onCompareChange(mode: PerformanceCompareMode): void {
    if (this.compare === mode) return;
    this.compare = mode;
    this.refresh();
  }

  protected loadCampaigns(): void {
    this.campaignsFailed.set(false);
    this.campaignApi
      .list({ page: 1, pageSize: CAMPAIGN_LIST_PAGE_SIZE })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => this.campaigns.set(result),
        error: () => this.campaignsFailed.set(true),
      });
  }

  protected scrollTo(id: string): void {
    document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  protected openBranchRankingApproval(): void {
    void this.router.navigate(['/branch-performance/evaluations/approval'], {
      state: {
        viewMode: 'all',
        periodId: this.periodId || undefined,
      },
    });
  }

  protected exportExcel(data: DepartmentOverview): void {
    this.exporting.set(true);
    this.exportFailed.set(false);
    this.departments
      .exportOverview(this.branchId, data.period?.id, this.compare)
      .pipe(
        finalize(() => this.exporting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (blob) =>
          saveFile(blob, `hieu-suat-${data.department.code}-${data.period?.code ?? 'na'}.xlsx`),
        error: () => this.exportFailed.set(true),
      });
  }

  protected score(value: number | null | undefined): string {
    return formatValue(this.i18n.currentLanguage(), value, 2);
  }

  protected deltaPill(value: number | null): string | null {
    return this.compareName() == null || value == null
      ? null
      : formatSigned(this.i18n.currentLanguage(), value, 2);
  }

  protected tone(value: number | null) {
    return toneOf(value);
  }

  protected ratio(part: number | null | undefined, whole: number | null | undefined): string {
    return part == null || whole == null || whole === 0 ? NOT_AVAILABLE : `${part} / ${whole}`;
  }
}
