import { Location } from '@angular/common';
import { HttpParams } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { catchError, EMPTY, finalize, forkJoin, of, Subject, switchMap } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { canViewBranchEvaluations } from '../../core/branch-evaluation.guard';
import { CampaignListOverview, CampaignSummary } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import {
  COMPARE_MODES,
  DepartmentMemberFilter,
  DepartmentMembers,
  DepartmentOverview,
  DepartmentSummary,
  MemberSort,
  MemberStatus,
  PerformanceCompareMode,
} from '../../core/department.models';
import { DepartmentService } from '../../core/department.service';
import { EvaluationService } from '../../core/evaluation.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { RouteStateService } from '../../core/route-state.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { ActionIconComponent } from '../../shared/ui';
import { PerfBranchLineChartComponent } from '../performance-dashboard/performance-branch-line-chart.component';
import { PerfCampaignFunnelComponent } from '../performance-dashboard/performance-campaign-funnel.component';
import { PerfCampaignPaceComponent } from '../performance-dashboard/performance-campaign-pace.component';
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
  PerfKpiGroup,
  PerfKpiGroupTableComponent,
  PerfKpiRow,
} from '../performance-dashboard/performance-kpi-group-table.component';
import { PerfMemberTableComponent } from '../performance-dashboard/performance-member-table.component';
import { PerfMetricCardComponent } from '../performance-dashboard/performance-metric-card.component';
import { kpiOnPlan, saveFile } from '../performance-dashboard/performance-page';
import { PerfPeriodFilterComponent } from '../performance-dashboard/performance-period-filter.component';

const CAMPAIGN_LIST_PAGE_SIZE = 100;

/**
 * Redesigned SCR-PRF-02 Department performance (`/department-performance`).
 * Powered by `GET /departments/{id}/overview` and `/members` (docs/api/DEPARTMENT_CONTRACT.md),
 * enriched with `GET /campaigns` and `GET /evaluation-periods/{id}/focus-kpis`.
 * Preserves URL sync (`?department=<code>&compare=<mode>` + `history.state.periodId`).
 */
@Component({
  selector: 'app-department-view',
  imports: [
    FormsModule,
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
    PerfMemberTableComponent,
  ],
  templateUrl: './department-view.component.html',
  styleUrls: ['./department-view.component.scss'],
})
export class DepartmentViewComponent extends LocalizedComponent {
  private readonly api = inject(DepartmentService);
  private readonly campaignApi = inject(CampaignService);
  private readonly evaluationApi = inject(EvaluationService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);
  private readonly routeState = inject(RouteStateService);
  private readonly router = inject(Router);
  private readonly location = inject(Location);
  private readonly reload = new Subject<void>();
  private readonly reloadMembers = new Subject<void>();

  protected readonly canOpenBranchRanking = computed(() =>
    canViewBranchEvaluations(this.auth.currentUser()?.permissions),
  );
  protected readonly departments = signal<DepartmentSummary[]>([]);
  protected readonly overview = signal<DepartmentOverview | null>(null);
  protected readonly focusKpiIds = signal<ReadonlySet<string>>(new Set());
  protected readonly campaigns = signal<CampaignListOverview | null>(null);
  protected readonly campaignsFailed = signal(false);
  protected readonly members = signal<DepartmentMembers>({
    items: [],
    totalCount: 0,
    page: 1,
    pageSize: 20,
  });
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly membersFailed = signal(false);
  protected readonly exporting = signal(false);
  protected readonly exportFailed = signal(false);
  protected readonly statuses: readonly MemberStatus[] = ['ACTIVE', 'ON_LEAVE', 'INACTIVE'];
  protected readonly sorts: readonly MemberSort[] = ['CHANGE_DESC', 'TOTAL_ASC', 'CODE'];

  protected departmentId = '';
  protected periodId = '';
  protected compare: PerformanceCompareMode = 'PREVIOUS';
  protected keyword = '';
  protected jobPositionId = '';
  protected status: MemberStatus | '' = '';
  protected sort: MemberSort = 'CHANGE_DESC';
  protected page = 1;

  protected readonly compareName = computed(() => this.overview()?.comparePeriod?.name ?? null);
  protected readonly kpiCount = computed(() => kpiOnPlan(this.overview()));

  protected readonly departmentOptions = computed<PerfFilterOption[]>(() =>
    this.departments().map((d) => ({
      value: d.id,
      label: `${d.code} · ${d.name}`,
      shortLabel: d.name,
    })),
  );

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

  protected readonly perfKpiGroups = computed<PerfKpiGroup[]>(() =>
    (this.overview()?.performance.kpiGroups ?? []).map((g) => ({
      name: g.name,
      displayOrder: g.displayOrder,
      weights: g.weights,
      kpis: g.kpis,
    })),
  );

  protected readonly focusKpiRows = computed<PerfKpiRow[]>(() => {
    const ids = this.focusKpiIds();
    return this.perfKpiGroups()
      .flatMap((g) => g.kpis)
      .filter((k) => ids.has(k.kpiDefinitionId));
  });

  protected readonly campaignItems = computed<CampaignSummary[]>(
    () => this.campaigns()?.campaigns?.items ?? [],
  );

  constructor() {
    super();
    this.reload
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.failed.set(false);
          return forkJoin({
            overview: this.api.overview(
              this.departmentId,
              this.periodId || undefined,
              this.compare,
            ),
            members: this.api.members(this.departmentId, this.memberFilter()),
          }).pipe(
            switchMap(({ overview, members }) => {
              const pid = overview.period?.id;
              const focus$ = pid
                ? this.evaluationApi.getPeriodFocusKpis(pid).pipe(catchError(() => of(null)))
                : of(null);
              return forkJoin({ overview: of(overview), members: of(members), focus: focus$ });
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
      .subscribe(({ overview, members, focus }) => {
        this.overview.set(overview);
        this.members.set(members);
        this.membersFailed.set(false);
        this.periodId = overview.period?.id ?? '';
        this.focusKpiIds.set(new Set((focus?.focusKpis ?? []).map((k) => k.id)));
        this.syncUrl(overview);
      });

    this.reloadMembers
      .pipe(
        switchMap(() => {
          this.membersFailed.set(false);
          return this.api.members(this.departmentId, this.memberFilter()).pipe(
            catchError(() => {
              this.membersFailed.set(true);
              return EMPTY;
            }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((members) => this.members.set(members));

    this.loadDepartments();
  }

  protected loadDepartments(): void {
    this.loading.set(true);
    this.failed.set(false);
    this.api
      .list({ pageSize: 100 })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (list) => {
          this.departments.set(list.items);
          const query = this.route.snapshot.queryParamMap;
          const requestedCode = query.get('department');
          const legacyId = query.get('departmentId');
          this.periodId = this.routeState.value('periodId') ?? '';
          const compare = query.get('compare');
          this.compare = COMPARE_MODES.find((mode) => mode === compare) ?? 'PREVIOUS';
          this.departmentId =
            list.items.find((d) => d.code === requestedCode)?.id ??
            list.items.find((d) => d.id === legacyId)?.id ??
            list.items.find((d) => d.levelType === 'DEPARTMENT')?.id ??
            list.items[0]?.id ??
            '';
          if (this.departmentId) {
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

  protected refresh(): void {
    this.page = 1;
    this.reload.next();
  }

  protected onDepartmentChange(id: string): void {
    if (!id || id === this.departmentId) return;
    this.departmentId = id;
    this.periodId = '';
    this.refresh();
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

  protected filterMembers(): void {
    this.page = 1;
    this.reloadMembers.next();
  }

  protected nextPage(delta: number): void {
    this.page += delta;
    this.reloadMembers.next();
  }

  protected totalPages(): number {
    const { totalCount, pageSize } = this.members();
    return Math.max(1, Math.ceil(totalCount / (pageSize || 1)));
  }

  protected scrollTo(id: string): void {
    document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  protected open(route: string): void {
    void this.router.navigateByUrl(route);
  }

  protected exportExcel(data: DepartmentOverview): void {
    this.exporting.set(true);
    this.exportFailed.set(false);
    this.api
      .exportOverview(this.departmentId, data.period?.id, this.compare)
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

  protected ratio(part: number | null, whole: number | null): string {
    return part == null || whole == null || whole === 0 ? NOT_AVAILABLE : `${part} / ${whole}`;
  }

  protected myQueue(data: DepartmentOverview): number {
    const op = data.operational;
    return op.pendingReview + op.overdue + (op.escalated ?? 0);
  }

  protected statusLabel(status: MemberStatus): string {
    const text = this.localization.departmentPerformance;
    switch (status) {
      case 'ACTIVE':
        return text.statusActive;
      case 'ON_LEAVE':
        return text.statusOnLeave;
      case 'INACTIVE':
        return text.statusInactive;
      default:
        return text.statusTerminated;
    }
  }

  protected sortLabel(sort: MemberSort): string {
    const text = this.localization.departmentPerformance;
    switch (sort) {
      case 'TOTAL_ASC':
        return text.sortTotalAsc;
      case 'CODE':
        return text.sortCode;
      default:
        return text.sortChangeDesc;
    }
  }

  private memberFilter(): DepartmentMemberFilter {
    return {
      keyword: this.keyword || undefined,
      jobPositionId: this.jobPositionId || undefined,
      status: this.status || undefined,
      periodId: this.periodId || undefined,
      compare: this.compare,
      sort: this.sort,
      page: this.page,
    };
  }

  private syncUrl(data: DepartmentOverview): void {
    const params = new HttpParams({
      fromObject: {
        department: data.department.code,
        compare: this.compare,
      },
    });
    this.location.replaceState(
      this.location.path().split('?')[0],
      params.toString(),
      data.period ? { periodId: data.period.id } : {},
    );
  }

  protected openRankingAction(): void {
    if (this.canOpenBranchRanking()) {
      void this.router.navigate(['/branch-performance/evaluations/approval'], {
        state: {
          viewMode: 'single',
          departmentId: this.departmentId || undefined,
          periodId: this.periodId || undefined,
        },
      });
    } else {
      void this.router.navigate(['/evaluations/department-ranking']);
    }
  }
}
